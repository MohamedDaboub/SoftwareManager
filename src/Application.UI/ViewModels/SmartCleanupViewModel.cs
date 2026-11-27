using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Cleanup;
using Application.Analysis.Disk;
using Application.Core.Models;
using Application.Storage;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class CleanupItemViewModel : ObservableObject
{
    public CleanupRecommendation Recommendation { get; }

    [ObservableProperty]
    private bool _isSelected;

    public InstalledSoftware Item => Recommendation.Item;
    public CleanupCategory Category => Recommendation.Category;
    public string Name => Item.Name;
    public string? Publisher => Item.Publisher;
    public string? DisplayVersion => Item.DisplayVersion;
    public long? EstimatedSizeBytes => Recommendation.EstimatedSizeBytes;
    public string Advice => Recommendation.Advice;
    public IReadOnlyList<string> Reasons => Recommendation.Reasons;
    public IReadOnlyList<string> Dependents => Recommendation.Dependents;
    public bool ManagedByVisualStudio => Recommendation.ManagedByVisualStudio;
    public bool CanBeSelected => Recommendation.CanBeSelected;

    public string ReasonsSummary => string.Join(" • ", Reasons);
    public string DependentsSummary => Dependents.Count > 0 ? string.Join(", ", Dependents) : "Aucune dépendance identifiée";

    public CleanupItemViewModel(CleanupRecommendation recommendation)
    {
        Recommendation = recommendation;
        // Par défaut, sélectionner uniquement les éléments classés « Probablement inutile »
        _isSelected = recommendation.Category == CleanupCategory.LikelyUnneeded && recommendation.CanBeSelected;
    }
}

public partial class SmartCleanupViewModel : ObservableObject
{
    private readonly CleanupAnalyzer _analyzer;
    private readonly UninstallPlanner _planner;
    private readonly UninstallExecutor _executor;
    private readonly IDialogService _dialogService;
    private readonly ISoftwareStorage _storage;
    private readonly DiskSpaceAnalyzer _diskAnalyzer;
    private readonly Func<Task> _refreshParentCallback;
    private readonly string _exclusionsFilePath;

    private IReadOnlyList<InstalledSoftware> _currentSoftwareList = Array.Empty<InstalledSoftware>();
    private readonly HashSet<string> _excludedIds = new(StringComparer.OrdinalIgnoreCase);

    // --- 1. Recommandations & Profils ---
    [ObservableProperty]
    private ObservableCollection<UserProfileDefinition> _availableProfiles = new(UserProfileDefinition.GetAllProfiles());

    [ObservableProperty]
    private UserProfileDefinition _selectedProfile;

    [ObservableProperty]
    private ObservableCollection<CleanupItemViewModel> _recommendations = new();

    [ObservableProperty]
    private ObservableCollection<CleanupItemViewModel> _filteredRecommendations = new();

    [ObservableProperty]
    private ObservableCollection<CleanupExclusionItem> _exclusionsList = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private CleanupItemViewModel? _selectedItem;

    public bool HasSelection => SelectedItem != null;

    [ObservableProperty]
    private bool _isDryRun = false;

    [ObservableProperty]
    private string _selectedCategoryFilter = "Tous";

    [ObservableProperty]
    private int _selectedCount;

    [ObservableProperty]
    private string _freedSpaceFormatted = "0 o";

    [ObservableProperty]
    private int _unknownSizeCount;

    // --- 2. Tableau de bord Espace Disque & Ventilation ---
    [ObservableProperty]
    private ObservableCollection<DiskDriveInfo> _drives = new();

    [ObservableProperty]
    private DiskDriveInfo? _selectedDrive;

    [ObservableProperty]
    private DiskCategoryBreakdown? _categoryBreakdown;

    [ObservableProperty]
    private bool _isAnalyzingDisk;

    // --- 3. Gros Dossiers & Fichiers ---
    [ObservableProperty]
    private ObservableCollection<LargeFolderItem> _largeFolders = new();

    [ObservableProperty]
    private ObservableCollection<LargeFileItem> _largeFiles = new();

    [ObservableProperty]
    private DiskScanStatistics? _scanStatistics;

    [ObservableProperty]
    private bool _isScanningLargeItems;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    public IReadOnlyList<string> CategoryFilters { get; } = new[]
    {
        "Tous",
        "Probablement inutile",
        "À vérifier",
        "Potentiellement nécessaire",
        "Composant système protégé"
    };

    public SmartCleanupViewModel(
        CleanupAnalyzer analyzer,
        UninstallPlanner planner,
        UninstallExecutor executor,
        IDialogService dialogService,
        ISoftwareStorage storage,
        DiskSpaceAnalyzer diskAnalyzer,
        Func<Task> refreshParentCallback)
    {
        _analyzer = analyzer;
        _planner = planner;
        _executor = executor;
        _dialogService = dialogService;
        _storage = storage;
        _diskAnalyzer = diskAnalyzer;
        _refreshParentCallback = refreshParentCallback;

        _selectedProfile = AvailableProfiles[0]; // Standard par défaut

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseDir = Path.Combine(appData, "SoftwareManager");
        Directory.CreateDirectory(baseDir);
        _exclusionsFilePath = Path.Combine(baseDir, "Exclusions.json");

        LoadExclusions();
        RefreshDrives();
    }

    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware> allSoftware)
    {
        _currentSoftwareList = allSoftware;
        RunAnalysis();
        _ = RefreshDiskDashboardAsync();
    }

    [RelayCommand]
    public void ClearSelection()
    {
        SelectedItem = null;
    }

    [RelayCommand]
    public void SelectProfile(UserProfileDefinition profile)
    {
        SelectedProfile = profile;
        RunAnalysis();
    }

    [RelayCommand]
    public void CheckDependencies()
    {
        RunAnalysis();
        _dialogService.ShowMessage("Vérification des dépendances", "L'analyse des dépendances et relations entre composants et outils a été actualisée.");
    }

    private void RunAnalysis()
    {
        var rawRecommendations = _analyzer.Analyze(_currentSoftwareList, SelectedProfile.Kind, _excludedIds);
        var viewModels = rawRecommendations.Select(r =>
        {
            var vm = new CleanupItemViewModel(r);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(CleanupItemViewModel.IsSelected))
                    UpdateSummary();
            };
            return vm;
        }).ToList();

        Recommendations = new ObservableCollection<CleanupItemViewModel>(viewModels);
        ApplyCategoryFilter();
        UpdateSummary();
    }

    partial void OnSelectedCategoryFilterChanged(string value) => ApplyCategoryFilter();

    private void ApplyCategoryFilter()
    {
        IEnumerable<CleanupItemViewModel> query = Recommendations;

        query = SelectedCategoryFilter switch
        {
            "Probablement inutile" => query.Where(r => r.Category == CleanupCategory.LikelyUnneeded),
            "À vérifier" => query.Where(r => r.Category == CleanupCategory.NeedsReview),
            "Potentiellement nécessaire" => query.Where(r => r.Category == CleanupCategory.PotentiallyRequired),
            "Composant système protégé" => query.Where(r => r.Category == CleanupCategory.ProtectedSystem),
            _ => query
        };

        FilteredRecommendations = new ObservableCollection<CleanupItemViewModel>(query.ToList());
    }

    private void UpdateSummary()
    {
        var selected = Recommendations.Where(r => r.IsSelected).Select(r => r.Recommendation).ToList();
        var summary = CleanupSummary.From(selected);

        SelectedCount = summary.SelectedCount;
        FreedSpaceFormatted = UninstallPlanner.FormatSize(summary.KnownBytes);
        UnknownSizeCount = summary.UnknownSizeCount;
    }

    [RelayCommand]
    public void SelectAllLikelyUnneeded()
    {
        foreach (var item in Recommendations)
        {
            if (item.Category == CleanupCategory.LikelyUnneeded && item.CanBeSelected)
            {
                item.IsSelected = true;
            }
        }
        UpdateSummary();
    }

    [RelayCommand]
    public void DeselectAll()
    {
        foreach (var item in Recommendations)
        {
            item.IsSelected = false;
        }
        UpdateSummary();
    }

    // --- Gestion des exclusions ---
    [RelayCommand]
    public void AddToExclusions(CleanupItemViewModel? item)
    {
        var target = item ?? SelectedItem;
        if (target == null) return;

        if (_excludedIds.Add(target.Item.Id))
        {
            SaveExclusions();
            RunAnalysis();
            _dialogService.ShowMessage("Exclusion ajoutée", $"'{target.Name}' a été ajouté à votre liste d'exclusions et ne sera plus proposé au nettoyage.");
        }
    }

    [RelayCommand]
    public void RemoveFromExclusions(CleanupExclusionItem? item)
    {
        if (item == null) return;

        if (_excludedIds.Remove(item.SoftwareId))
        {
            SaveExclusions();
            RunAnalysis();
        }
    }

    [RelayCommand]
    public void ResetExclusions()
    {
        if (!_dialogService.ShowConfirmation("Réinitialiser les exclusions", "Voulez-vous réinitialiser l'ensemble de votre liste d'exclusions ?"))
            return;

        _excludedIds.Clear();
        SaveExclusions();
        RunAnalysis();
    }

    private void LoadExclusions()
    {
        try
        {
            if (File.Exists(_exclusionsFilePath))
            {
                var json = File.ReadAllText(_exclusionsFilePath);
                var items = JsonSerializer.Deserialize<List<CleanupExclusionItem>>(json);
                if (items != null)
                {
                    _excludedIds.Clear();
                    foreach (var i in items) _excludedIds.Add(i.SoftwareId);
                    ExclusionsList = new ObservableCollection<CleanupExclusionItem>(items);
                }
            }
        }
        catch { }
    }

    private void SaveExclusions()
    {
        try
        {
            var list = _excludedIds.Select(id =>
            {
                var s = _currentSoftwareList.FirstOrDefault(x => x.Id == id);
                return new CleanupExclusionItem(id, s?.Name ?? id, DateTime.Now);
            }).ToList();

            ExclusionsList = new ObservableCollection<CleanupExclusionItem>(list);
            var json = JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_exclusionsFilePath, json);
        }
        catch { }
    }

    // --- Tableau de bord Disque ---
    public void RefreshDrives()
    {
        var drives = _diskAnalyzer.GetDrives();
        Drives = new ObservableCollection<DiskDriveInfo>(drives);
        if (SelectedDrive == null && Drives.Count > 0)
        {
            SelectedDrive = Drives[0];
        }
    }

    [RelayCommand]
    public async Task RefreshDiskDashboardAsync()
    {
        try
        {
            IsAnalyzingDisk = true;
            RefreshDrives();

            var drive = SelectedDrive?.DriveLetter ?? "C:";
            string drivePrefix = drive.TrimEnd('\\') + "\\";
            long totalAppsBytes = _currentSoftwareList
                .Where(s =>
                    (!string.IsNullOrWhiteSpace(s.InstallLocation) &&
                     s.InstallLocation.StartsWith(drivePrefix, StringComparison.OrdinalIgnoreCase)) ||
                    (string.IsNullOrWhiteSpace(s.InstallLocation) &&
                     drive.StartsWith("C", StringComparison.OrdinalIgnoreCase)))
                .Sum(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0L);

            var breakdown = await _diskAnalyzer.GetCategoryBreakdownAsync(drive, totalAppsBytes, cachesTotalBytes: 0);
            CategoryBreakdown = breakdown;
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur Disque", ex.Message, isError: true);
        }
        finally
        {
            IsAnalyzingDisk = false;
        }
    }

    partial void OnSelectedDriveChanged(DiskDriveInfo? value)
    {
        if (value != null)
        {
            _ = RefreshDiskDashboardAsync();
        }
    }

    // --- Scan des Gros Dossiers & Fichiers ---
    [RelayCommand]
    public async Task ScanLargeItemsAsync()
    {
        var drive = SelectedDrive?.DriveLetter ?? "C:";
        try
        {
            IsScanningLargeItems = true;
            StatusMessage = $"Scan approfondi des répertoires et fichiers sur {drive}...";
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var (folders, stats) = await _diskAnalyzer.ScanLargeFoldersAsync(drive + @"\", 300 * 1024 * 1024, maxDepth: 4, progress);
            LargeFolders = new ObservableCollection<LargeFolderItem>(folders);
            ScanStatistics = stats;

            var files = await _diskAnalyzer.ScanLargeFilesAsync(drive + @"\", 100 * 1024 * 1024, topCount: 50, progress);
            LargeFiles = new ObservableCollection<LargeFileItem>(files);

            StatusMessage = $"Scan terminé : {LargeFolders.Count} gros dossiers et {LargeFiles.Count} gros fichiers détectés en {stats.Duration.TotalSeconds:F1}s.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors du scan : {ex.Message}";
            _dialogService.ShowMessage("Erreur de scan", ex.Message, isError: true);
        }
        finally
        {
            IsScanningLargeItems = false;
        }
    }

    [RelayCommand]
    public void OpenInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    // --- Exécution du nettoyage ---
    [RelayCommand]
    public async Task UninstallSelectedAsync()
    {
        var selected = Recommendations.Where(r => r.IsSelected).Select(r => r.Recommendation).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessage("Aucune sélection", "Veuillez cocher au moins un élément à désinstaller.");
            return;
        }

        var plan = _planner.Plan(selected, dryRun: IsDryRun);

        if (plan.Operations.Count == 0 && plan.Skipped.Count > 0)
        {
            _dialogService.ShowMessage(
                "Opération impossible",
                $"Aucun des éléments sélectionnés ne peut être désinstallé automatiquement.\nExemple : {plan.Skipped[0].DisplayName} : {plan.Skipped[0].Reason}",
                isError: true);
            return;
        }

        var modeLabel = IsDryRun ? "MODE SIMULATION (aucune modification réelle)" : "DÉSINSTALLATION RÉELLE";
        var confirmMsg = $"Récapitulatif du nettoyage ({modeLabel}) :\n\n" +
                         $"• Profil actif : {SelectedProfile.Name}\n" +
                         $"• Nombre d'opérations planifiées : {plan.Operations.Count}\n" +
                         $"• Espace disque estimé à libérer : {FreedSpaceFormatted}\n" +
                         (plan.Skipped.Count > 0 ? $"• Éléments ignorés/protégés : {plan.Skipped.Count}\n" : "") +
                         $"\nSouhaitez-vous lancer la procédure ?";

        if (!_dialogService.ShowConfirmation("Confirmation de nettoyage", confirmMsg))
        {
            return;
        }

        var results = await _executor.ExecuteAsync(plan, CancellationToken.None);

        // Enregistrer les journaux
        foreach (var res in results)
        {
            await _storage.AddUninstallLogAsync(new UninstallLogRecord
            {
                SoftwareId = res.Operation.ItemId,
                SoftwareName = res.Operation.DisplayName,
                Publisher = res.Operation.Publisher,
                Status = res.Status.ToString(),
                ExitCode = res.ExitCode,
                Message = res.Message,
                FreedBytes = res.Operation.EstimatedSizeBytes
            });
        }

        int successCount = results.Count(r => r.Status is OperationStatus.Succeeded or OperationStatus.SucceededRebootRequired or OperationStatus.Simulated);
        _dialogService.ShowMessage(
            "Nettoyage terminé",
            $"Opération terminée.\n\n• Succès / Simulés : {successCount}/{results.Count}\n" +
            (IsDryRun ? "Rien n'a été modifié sur votre PC." : "Les éléments sélectionnés ont été traités."));

        if (!IsDryRun)
        {
            await _refreshParentCallback();
        }
    }
}
