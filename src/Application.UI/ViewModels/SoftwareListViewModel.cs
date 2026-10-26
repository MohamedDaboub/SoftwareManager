using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using Application.Analysis.Residuals;
using Application.Analysis.Size;
using Application.Core.Models;
using Application.Storage;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class SoftwareListViewModel : ObservableObject
{
    private readonly IDialogService _dialogService;
    private readonly DiskSizeCalculator _sizeCalculator;
    private readonly UninstallPlanner _uninstallerPlanner;
    private readonly UninstallExecutor _uninstallerExecutor;
    private readonly ResidualAnalyzer _residualAnalyzer;
    private readonly ISoftwareStorage _storage;
    private readonly IOrphanSoftwareCleaner _orphanCleaner;
    private readonly Func<Task> _refreshParentCallback;

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _allSoftware = new();

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _filteredSoftware = new();

    [ObservableProperty]
    private InstalledSoftware? _selectedSoftware;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _selectedFilter = "Tous";

    [ObservableProperty]
    private string _selectedSort = "Nom (A-Z)";

    [ObservableProperty]
    private bool _isCalculatingSize;

    [ObservableProperty]
    private string _calculationStatus = "";

    public IReadOnlyList<string> FilterOptions { get; } = new[]
    {
        "Tous",
        "Outils de développement",
        "Applications classiques (Win32/MSI)",
        "Microsoft Store (AppX/MSIX)",
        "Gestionnaires de paquets (Winget/Choco/Scoop)",
        "Applications portables",
        "Désinstallation disponible",
        "Entrées orphelines (Désinstalleur absent)",
        "Mise à jour disponible",
        "Taille inconnue"
    };

    public IReadOnlyList<string> SortOptions { get; } = new[]
    {
        "Nom (A-Z)",
        "Nom (Z-A)",
        "Taille (Décroissante)",
        "Date d'installation (Plus récente)",
        "Éditeur"
    };

    public SoftwareListViewModel(
        IDialogService dialogService,
        DiskSizeCalculator sizeCalculator,
        UninstallPlanner uninstallerPlanner,
        UninstallExecutor uninstallerExecutor,
        ResidualAnalyzer residualAnalyzer,
        ISoftwareStorage storage,
        Func<Task> refreshParentCallback,
        IOrphanSoftwareCleaner? orphanCleaner = null)
    {
        _dialogService = dialogService;
        _sizeCalculator = sizeCalculator;
        _uninstallerPlanner = uninstallerPlanner;
        _uninstallerExecutor = uninstallerExecutor;
        _residualAnalyzer = residualAnalyzer;
        _storage = storage;
        _refreshParentCallback = refreshParentCallback;
        _orphanCleaner = orphanCleaner ?? new OrphanSoftwareCleaner();
    }

    public void LoadSoftware(IEnumerable<InstalledSoftware> software)
    {
        AllSoftware = new ObservableCollection<InstalledSoftware>(software);
        ApplyFiltersAndSort();
    }

    partial void OnSearchTextChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedFilterChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedSortChanged(string value) => ApplyFiltersAndSort();

    private void ApplyFiltersAndSort()
    {
        IEnumerable<InstalledSoftware> query = AllSoftware;

        // 1. Recherche textuelle
        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var search = SearchText.Trim().ToLowerInvariant();
            query = query.Where(s =>
                s.Name.ToLowerInvariant().Contains(search) ||
                (s.Publisher?.ToLowerInvariant().Contains(search) ?? false) ||
                (s.InstallLocation?.ToLowerInvariant().Contains(search) ?? false));
        }

        // 2. Filtre par catégorie
        query = SelectedFilter switch
        {
            "Outils de développement" => query.Where(s => s.DevTool != DevToolKind.None || s.InstallationKind == InstallationKind.DevTool),
            "Applications classiques (Win32/MSI)" => query.Where(s => s.InstallationKind is InstallationKind.Win32 or InstallationKind.Msi),
            "Microsoft Store (AppX/MSIX)" => query.Where(s => s.InstallationKind == InstallationKind.Appx || s.PackageFullName != null),
            "Gestionnaires de paquets (Winget/Choco/Scoop)" => query.Where(s => s.InstallationKind is InstallationKind.Winget or InstallationKind.Chocolatey or InstallationKind.Scoop),
            "Applications portables" => query.Where(s => s.InstallationKind == InstallationKind.Portable),
            "Désinstallation disponible" => query.Where(s => s.HasUninstaller),
            "Entrées orphelines (Désinstalleur absent)" => query.Where(s => s.IsOrphanEntry),
            "Mise à jour disponible" => query.Where(s => s.HasUpdate == true),
            "Taille inconnue" => query.Where(s => s.EstimatedSizeBytes == null),
            _ => query
        };

        // 3. Tri
        query = SelectedSort switch
        {
            "Nom (Z-A)" => query.OrderByDescending(s => s.Name),
            "Taille (Décroissante)" => query.OrderByDescending(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? -1),
            "Date d'installation (Plus récente)" => query.OrderByDescending(s => s.InstallDate ?? DateOnly.MinValue),
            "Éditeur" => query.OrderBy(s => s.Publisher ?? "zzz"),
            _ => query.OrderBy(s => s.Name)
        };

        FilteredSoftware = new ObservableCollection<InstalledSoftware>(query.ToList());
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    [RelayCommand]
    private void ClearSelection() => SelectedSoftware = null;

    [RelayCommand]
    private async Task CalculateSelectedSizeAsync()
    {
        if (SelectedSoftware == null) return;

        IsCalculatingSize = true;
        CalculationStatus = $"Calcul de la taille pour {SelectedSoftware.Name}…";

        try
        {
            var progress = new Progress<string>(msg => CalculationStatus = msg);
            var breakdown = await _sizeCalculator.CalculateAsync(SelectedSoftware, progress);

            var updated = SelectedSoftware with
            {
                MeasuredSizeBytes = breakdown.MeasuredSizeBytes,
                CacheSizeBytes = breakdown.CacheSizeBytes,
                UserDataSizeBytes = breakdown.UserDataSizeBytes,
                LastMeasuredDate = breakdown.CalculatedAt
            };

            // Remplacer dans la collection
            int idxAll = AllSoftware.IndexOf(SelectedSoftware);
            if (idxAll >= 0) AllSoftware[idxAll] = updated;

            int idxFiltered = FilteredSoftware.IndexOf(SelectedSoftware);
            if (idxFiltered >= 0) FilteredSoftware[idxFiltered] = updated;

            SelectedSoftware = updated;

            // Sauvegarder dans le cache
            if (breakdown.MeasuredSizeBytes.HasValue)
            {
                var cache = await _storage.LoadMeasuredSizesCacheAsync();
                cache[updated.Id] = (breakdown.MeasuredSizeBytes.Value, breakdown.CalculatedAt);
                await _storage.CacheMeasuredSizesAsync(cache);
            }

            _dialogService.ShowMessage(
                "Calcul de taille terminé",
                $"Taille calculée pour {updated.Name} :\n\n" +
                $"• Répertoire principal : {(breakdown.MeasuredSizeBytes.HasValue ? FormatSize(breakdown.MeasuredSizeBytes.Value) : "inconnu")}\n" +
                $"• Cache & fichiers temporaires : {(breakdown.CacheSizeBytes.HasValue ? FormatSize(breakdown.CacheSizeBytes.Value) : "aucun")}\n" +
                $"• Données utilisateur : {(breakdown.UserDataSizeBytes.HasValue ? FormatSize(breakdown.UserDataSizeBytes.Value) : "aucun")}\n" +
                $"• Espace total estimé : {(updated.TotalEstimatedSpaceBytes.HasValue ? FormatSize(updated.TotalEstimatedSpaceBytes.Value) : "inconnu")}");
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur de calcul", $"Impossible de calculer la taille : {ex.Message}", isError: true);
        }
        finally
        {
            IsCalculatingSize = false;
            CalculationStatus = "";
        }
    }

    [RelayCommand]
    private async Task UninstallSelectedAsync()
    {
        if (SelectedSoftware == null) return;

        // Si le désinstalleur ou le lecteur est absent (ex: Hogwarts Legacy sur lecteur D:)
        if (SelectedSoftware.IsOrphanEntry)
        {
            await CleanOrphanEntryAsync();
            return;
        }

        var plan = _uninstallerPlanner.PlanSoftware(new[] { SelectedSoftware }, dryRun: false);
        if (plan.Operations.Count == 0 && plan.Skipped.Count > 0)
        {
            _dialogService.ShowMessage(
                "Désinstallation impossible",
                $"Le logiciel « {SelectedSoftware.Name} » ne peut pas être désinstallé automatiquement.\nRaison : {plan.Skipped[0].Reason}",
                isError: true);
            return;
        }

        var results = await _uninstallerExecutor.ExecuteAsync(plan, CancellationToken.None);
        if (results.Count > 0)
        {
            var res = results[0];

            // Enregistrer dans le journal
            await _storage.AddUninstallLogAsync(new UninstallLogRecord
            {
                SoftwareId = SelectedSoftware.Id,
                SoftwareName = SelectedSoftware.Name,
                Publisher = SelectedSoftware.Publisher,
                Version = SelectedSoftware.DisplayVersion,
                Status = res.Status.ToString(),
                ExitCode = res.ExitCode,
                Message = res.Message,
                FreedBytes = SelectedSoftware.EstimatedSizeBytes
            });

            if (res.Status == OperationStatus.Succeeded || res.Status == OperationStatus.SucceededRebootRequired)
            {
                _dialogService.ShowMessage(
                    "Désinstallation terminée",
                    $"La désinstallation de « {SelectedSoftware.Name} » est terminée.\nMessage : {res.Message}");

                // Proposer l'analyse des résidus
                if (_dialogService.ShowConfirmation(
                    "Analyse des résidus",
                    "Souhaitez-vous rechercher immédiatement d'éventuels dossiers, fichiers de cache ou clés de registre résiduels pour ce logiciel ?"))
                {
                    var residualResult = await _residualAnalyzer.AnalyzePostUninstallAsync(SelectedSoftware);
                    if (residualResult.Items.Count > 0)
                    {
                        _dialogService.ShowMessage(
                            "Résidus détectés",
                            $"{residualResult.Items.Count} résidu(s) détecté(s). Rendez-vous dans l'onglet « Résidus & Traces » pour les inspecter et les supprimer en toute sécurité.");
                    }
                    else
                    {
                        _dialogService.ShowMessage("Aucun résidu", "Aucun résidu identifiable n'a été trouvé. Le système est propre.");
                    }
                }

                // Rafraîchir la liste complète
                await _refreshParentCallback();
            }
            else if (res.Status != OperationStatus.DeclinedByUser)
            {
                _dialogService.ShowMessage("Résultat de désinstallation", $"{res.Message} (Statut : {res.Status})", isError: true);
            }
        }
    }

    [RelayCommand]
    public async Task CleanOrphanEntryAsync()
    {
        if (SelectedSoftware == null) return;
        var s = SelectedSoftware;

        string reason = s.OrphanReason ?? "Désinstalleur introuvable ou lecteur absent";
        if (!_dialogService.ShowConfirmation(
            "Suppression forcée de l'entrée orpheline",
            $"Le logiciel « {s.Name} » est une entrée orpheline :\n{reason}\n\n" +
            "Voulez-vous supprimer définitivement cette entrée du registre Windows ainsi que ses raccourcis du menu Démarrer ?\n\n" +
            "Cette action nécessite l'élévation administrateur (UAC)."))
        {
            return;
        }

        bool success = await _orphanCleaner.CleanOrphanSoftwareAsync(s);
        if (success)
        {
            AllSoftware.Remove(s);
            FilteredSoftware.Remove(s);
            SelectedSoftware = null;
            _dialogService.ShowMessage(
                "Entrée supprimée",
                $"L'entrée orpheline « {s.Name} » a été supprimée avec succès du registre Windows.");
        }
        else
        {
            _dialogService.ShowMessage(
                "Échec de la suppression",
                "Impossible de supprimer l'entrée de registre. Vérifiez que vous avez validé la demande d'élévation Administrateur (UAC).",
                isError: true);
        }
    }

    [RelayCommand]
    private void AskAiAssistant()
    {
        if (SelectedSoftware != null)
        {
            RequestAiConsultation?.Invoke(SelectedSoftware);
        }
    }

    public event Action<InstalledSoftware>? RequestAiConsultation;

    [RelayCommand]
    private void OpenLocation()
    {
        if (SelectedSoftware == null || string.IsNullOrWhiteSpace(SelectedSoftware.InstallLocation)) return;
        try
        {
            if (Directory.Exists(SelectedSoftware.InstallLocation))
            {
                Process.Start("explorer.exe", SelectedSoftware.InstallLocation);
            }
        }
        catch { }
    }

    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        var filePath = _dialogService.ShowSaveFileDialog("Exporter la liste des logiciels en CSV", "logiciels_installes.csv", "Fichiers CSV (*.csv)|*.csv");
        if (string.IsNullOrWhiteSpace(filePath)) return;

        try
        {
            await ExportService.ExportCsvAsync(FilteredSoftware, filePath);
            _dialogService.ShowMessage("Exportation réussie", $"La liste des logiciels ({FilteredSoftware.Count} éléments) a été exportée vers {filePath}.");
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur d'exportation", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        var filePath = _dialogService.ShowSaveFileDialog("Exporter la liste des logiciels en JSON", "logiciels_installes.json", "Fichiers JSON (*.json)|*.json");
        if (string.IsNullOrWhiteSpace(filePath)) return;

        try
        {
            await ExportService.ExportJsonAsync(FilteredSoftware, filePath);
            _dialogService.ShowMessage("Exportation réussie", $"La liste des logiciels ({FilteredSoftware.Count} éléments) a été exportée vers {filePath}.");
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur d'exportation", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    private async Task UpdateSelectedSoftwareAsync()
    {
        if (SelectedSoftware == null) return;
        var pkgId = SelectedSoftware.PackageId ?? SelectedSoftware.Name;

        if (!_dialogService.ShowConfirmation(
            "Mise à jour 1-clic",
            $"Voulez-vous mettre à jour « {SelectedSoftware.Name} » vers la version {SelectedSoftware.AvailableVersion ?? "la plus récente"} via Winget ?"))
        {
            return;
        }

        IsCalculatingSize = true;
        CalculationStatus = $"Mise à jour de {SelectedSoftware.Name}…";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "winget.exe",
                Arguments = $"upgrade --id \"{pkgId}\" --accept-source-agreements --accept-package-agreements",
                UseShellExecute = true
            };

            using var p = Process.Start(psi);
            if (p != null)
            {
                await p.WaitForExitAsync();
                if (p.ExitCode == 0)
                {
                    _dialogService.ShowMessage("Mise à jour réussie", $"« {SelectedSoftware.Name} » a été mis à jour.");
                    await _refreshParentCallback();
                }
                else
                {
                    _dialogService.ShowMessage("Résultat de mise à jour", $"Code de sortie : {p.ExitCode}");
                }
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur de mise à jour", ex.Message, isError: true);
        }
        finally
        {
            IsCalculatingSize = false;
            CalculationStatus = "";
        }
    }

    [RelayCommand]
    private async Task CreateSystemRestorePointAsync()
    {
        if (SelectedSoftware == null) return;

        IsCalculatingSize = true;
        CalculationStatus = "Création du point de restauration système Windows…";

        try
        {
            var res = await Application.Security.SystemRestoreService.CreateRestorePointAsync(
                $"SoftwareManager avant désinstallation de {SelectedSoftware.Name}");

            _dialogService.ShowMessage(
                res.Success ? "Point de restauration créé" : "Information Restauration",
                res.Message,
                isError: !res.Success);
        }
        finally
        {
            IsCalculatingSize = false;
            CalculationStatus = "";
        }
    }

    private static string FormatSize(long bytes) => UninstallPlanner.FormatSize(bytes);
}
