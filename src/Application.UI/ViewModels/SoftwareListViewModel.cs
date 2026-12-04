using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using Application.Analysis.Recovery;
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
    private readonly Application.Analysis.Security.ISoftwareSecurityService? _securityService;
    private readonly ResidualsViewModel? _residualsVm;
    private readonly IRecoveryService? _recoveryService;
    private readonly Action? _navigateToResidualsCallback;

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _allSoftware = new();

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _filteredSoftware = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    private InstalledSoftware? _selectedSoftware;

    public bool HasSelection => SelectedSoftware != null;

    [ObservableProperty]
    private Application.Analysis.Security.SoftwareSecurityReport? _selectedSoftwareSecurity;

    [ObservableProperty]
    private bool _isAuditingSelectedSecurity;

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

    [ObservableProperty]
    private int _selectedBatchCount;

    [ObservableProperty]
    private string _selectedBatchSpaceFormatted = "0 o";

    [ObservableProperty]
    private bool _hasBatchSelection;

    [ObservableProperty]
    private bool? _isAllSelected = false;

    [ObservableProperty]
    private bool _isBatchExecuting;

    [ObservableProperty]
    private int _batchTotalCount;

    [ObservableProperty]
    private int _batchCurrentIndex;

    [ObservableProperty]
    private string _batchCurrentSoftwareName = "";

    [ObservableProperty]
    private string _batchProgressStatus = "";

    [ObservableProperty]
    private ObservableCollection<string> _batchExecutionLogs = new();

    private CancellationTokenSource? _batchCts;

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
        IOrphanSoftwareCleaner? orphanCleaner = null,
        Application.Analysis.Security.ISoftwareSecurityService? securityService = null,
        ResidualsViewModel? residualsVm = null,
        IRecoveryService? recoveryService = null,
        Action? navigateToResidualsCallback = null)
    {
        _dialogService = dialogService;
        _sizeCalculator = sizeCalculator;
        _uninstallerPlanner = uninstallerPlanner;
        _uninstallerExecutor = uninstallerExecutor;
        _residualAnalyzer = residualAnalyzer;
        _storage = storage;
        _refreshParentCallback = refreshParentCallback;
        _orphanCleaner = orphanCleaner ?? new OrphanSoftwareCleaner();
        _securityService = securityService;
        _residualsVm = residualsVm;
        _recoveryService = recoveryService;
        _navigateToResidualsCallback = navigateToResidualsCallback;
    }

    private string? _lastSelectedSoftwareId;

    partial void OnSelectedSoftwareChanged(InstalledSoftware? value)
    {
        if (string.Equals(value?.Id, _lastSelectedSoftwareId, StringComparison.OrdinalIgnoreCase))
            return;

        _lastSelectedSoftwareId = value?.Id;
        SelectedSoftwareSecurity = null;
        IsAuditingSelectedSecurity = false;
    }

    [RelayCommand]
    public async Task AuditSelectedSecurityAsync()
    {
        if (SelectedSoftware == null || _securityService == null) return;
        IsAuditingSelectedSecurity = true;
        try
        {
            SelectedSoftwareSecurity = await _securityService.AuditSoftwareAsync(SelectedSoftware);
        }
        catch { }
        finally
        {
            IsAuditingSelectedSecurity = false;
        }
    }

    public void LoadSoftware(IEnumerable<InstalledSoftware> software)
    {
        foreach (var s in AllSoftware)
        {
            s.PropertyChanged -= OnSoftwarePropertyChanged;
        }

        AllSoftware = new ObservableCollection<InstalledSoftware>(software);
        foreach (var s in AllSoftware)
        {
            s.PropertyChanged += OnSoftwarePropertyChanged;
        }

        ApplyFiltersAndSort();
        UpdateBatchSelectionStats();
    }

    private void OnSoftwarePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstalledSoftware.IsSelected))
        {
            UpdateBatchSelectionStats();
        }
    }

    public void UpdateBatchSelectionStats()
    {
        var selected = AllSoftware.Where(s => s.IsSelected).ToList();
        SelectedBatchCount = selected.Count;
        HasBatchSelection = selected.Count > 0;
        long totalBytes = selected.Sum(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0);
        SelectedBatchSpaceFormatted = totalBytes > 0 ? UninstallPlanner.FormatSize(totalBytes) : "0 o";

        int filteredCount = FilteredSoftware.Count;
        int selectedFilteredCount = FilteredSoftware.Count(s => s.IsSelected);
        if (filteredCount == 0 || selectedFilteredCount == 0)
            IsAllSelected = false;
        else if (selectedFilteredCount == filteredCount)
            IsAllSelected = true;
        else
            IsAllSelected = null;
    }

    [RelayCommand]
    public void ToggleSelectAll()
    {
        bool targetState = IsAllSelected != true;
        foreach (var s in FilteredSoftware)
        {
            s.IsSelected = targetState;
        }
        UpdateBatchSelectionStats();
    }

    [RelayCommand]
    public void ClearBatchSelection()
    {
        foreach (var s in AllSoftware)
        {
            s.IsSelected = false;
        }
        UpdateBatchSelectionStats();
    }

    partial void OnSearchTextChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedFilterChanged(string value) => ApplyFiltersAndSort();
    partial void OnSelectedSortChanged(string value) => ApplyFiltersAndSort();

    public void ApplyFiltersAndSort()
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

        var target = SelectedSoftware;
        if (target == null || IsCalculatingSize) return;

        IsCalculatingSize = true;
        CalculationStatus = $"Calcul de la taille pour {target.Name}…";

        try
        {
            var progress = new Progress<string>(msg => CalculationStatus = msg);
            var breakdown = await _sizeCalculator.CalculateAsync(target, progress);

            var updated = target with
            {
                MeasuredSizeBytes = breakdown.MeasuredSizeBytes,
                CacheSizeBytes = breakdown.CacheSizeBytes,
                UserDataSizeBytes = breakdown.UserDataSizeBytes,
                LastMeasuredDate = breakdown.CalculatedAt
            };

            // Remplacer dans la collection sans dépendre d'une sélection inchangée pendant await
            int idxAll = AllSoftware.ToList().FindIndex(s => s.Id == target.Id);
            if (idxAll >= 0) AllSoftware[idxAll] = updated;

            int idxFiltered = FilteredSoftware.ToList().FindIndex(s => s.Id == target.Id);
            if (idxFiltered >= 0) FilteredSoftware[idxFiltered] = updated;

            if (SelectedSoftware?.Id == target.Id)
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
        var target = SelectedSoftware;
        if (target == null || IsBatchExecuting) return;

        // Si le désinstalleur ou le lecteur est absent (ex: Hogwarts Legacy sur lecteur D:)
        if (target.IsOrphanEntry)
        {
            await CleanOrphanEntryAsync();
            return;
        }

        var plan = _uninstallerPlanner.PlanSoftware(new[] { target }, dryRun: false);
        if (plan.Operations.Count == 0 && plan.Skipped.Count > 0)
        {
            _dialogService.ShowMessage(
                "Désinstallation impossible",
                $"Le logiciel « {target.Name} » ne peut pas être désinstallé automatiquement.\nRaison : {plan.Skipped[0].Reason}",
                isError: true);
            return;
        }

        try
        {
            var results = await _uninstallerExecutor.ExecuteAsync(plan, CancellationToken.None);
            if (results.Count > 0)
            {
                var res = results[0];

                // Enregistrer dans le journal
                await _storage.AddUninstallLogAsync(new UninstallLogRecord
                {
                    SoftwareId = target.Id,
                    SoftwareName = target.Name,
                    Publisher = target.Publisher,
                    Version = target.DisplayVersion,
                    Status = res.Status.ToString(),
                    ExitCode = res.ExitCode,
                    Message = res.Message,
                    FreedBytes = target.EstimatedSizeBytes
                });

                if (res.Status == OperationStatus.Succeeded || res.Status == OperationStatus.SucceededRebootRequired)
                {
                    if (_recoveryService != null)
                    {
                        string? reinstallCmd = !string.IsNullOrWhiteSpace(target.PackageId)
                            ? $"winget install --id \"{target.PackageId}\" --exact"
                            : null;

                        await _recoveryService.RecordOperationAsync(new RecoveryOperationRecord(
                            Id: Guid.NewGuid().ToString("N"),
                            Timestamp: DateTime.Now,
                            OperationKind: RecoveryOperationKind.Uninstall,
                            TargetName: target.Name,
                            TargetDetails: $"Version {target.DisplayVersion ?? "inconnue"} — {target.Publisher ?? "Éditeur inconnu"}",
                            BackupFilePath: null,
                            IsReversible: reinstallCmd != null,
                            ReinstallCommand: reinstallCmd,
                            OfficialWebsiteUrl: null,
                            RecoveryInstructions: reinstallCmd != null
                                ? $"Vous pouvez réinstaller ce logiciel via WinGet avec : {reinstallCmd}"
                                : "Réinstallez ce logiciel depuis le site officiel de son éditeur.",
                            SafetyNotice: "Journalisation post-désinstallation."));
                    }

                    _dialogService.ShowMessage(
                        "Désinstallation terminée",
                        $"La désinstallation de « {target.Name} » est terminée.\nMessage : {res.Message}");

                    // Proposer l'analyse des résidus
                    if (_dialogService.ShowConfirmation(
                        "Analyse des résidus",
                        "Souhaitez-vous rechercher immédiatement d'éventuels dossiers, fichiers de cache ou clés de registre résiduels pour ce logiciel ?"))
                    {
                        var residualResult = await _residualAnalyzer.AnalyzePostUninstallAsync(target);
                        if (residualResult.Items.Count > 0)
                        {
                            _residualsVm?.AddResiduals(residualResult.Items);
                            if (_navigateToResidualsCallback != null && _dialogService.ShowConfirmation(
                                "Résidus détectés",
                                $"{residualResult.Items.Count} résidu(s) détecté(s). Voulez-vous ouvrir directement l'onglet « Résidus & Traces » pour les inspecter et les nettoyer ?"))
                            {
                                _navigateToResidualsCallback();
                            }
                            else if (_navigateToResidualsCallback == null)
                            {
                                _dialogService.ShowMessage(
                                    "Résidus détectés",
                                    $"{residualResult.Items.Count} résidu(s) détecté(s). Rendez-vous dans l'onglet « Résidus & Traces » pour les inspecter et les supprimer en toute sécurité.");
                            }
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
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur de désinstallation", ex.Message, isError: true);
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

        string? regKeyPath = TryResolveUninstallRegistryPath(s);
        string? backupPath = null;
        if (_recoveryService != null && !string.IsNullOrWhiteSpace(regKeyPath))
        {
            var backupResult = await _recoveryService.BackupRegistryKeyAsync(regKeyPath);
            if (backupResult.Success)
                backupPath = backupResult.BackupFilePath;
        }

        bool success = await _orphanCleaner.CleanOrphanSoftwareAsync(s);
        if (success)
        {
            if (_recoveryService != null)
            {
                await _recoveryService.RecordOperationAsync(new RecoveryOperationRecord(
                    Id: Guid.NewGuid().ToString("N"),
                    Timestamp: DateTime.Now,
                    OperationKind: RecoveryOperationKind.OrphanRegistryClean,
                    TargetName: s.Name,
                    TargetDetails: $"Entrée orpheline nettoyée ({reason})",
                    BackupFilePath: backupPath,
                    IsReversible: !string.IsNullOrEmpty(backupPath),
                    ReinstallCommand: !string.IsNullOrWhiteSpace(s.PackageId)
                        ? $"winget install --id \"{s.PackageId}\" --exact"
                        : null,
                    OfficialWebsiteUrl: null,
                    RecoveryInstructions: !string.IsNullOrEmpty(backupPath)
                        ? "Cliquez sur « Restaurer le registre » pour réimporter la clé sauvegardée avant suppression."
                        : "Aucune sauvegarde .reg n'a pu être créée pour cette entrée.",
                    SafetyNotice: "Nettoyage d'entrée orpheline du registre."));
            }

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

    private static string? TryResolveUninstallRegistryPath(InstalledSoftware s)
    {
        if (s.Id.StartsWith("HKLM-64:", StringComparison.OrdinalIgnoreCase))
            return @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + s.Id["HKLM-64:".Length..];
        if (s.Id.StartsWith("HKLM-32:", StringComparison.OrdinalIgnoreCase))
            return @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\" + s.Id["HKLM-32:".Length..];
        if (s.Id.StartsWith("HKCU-64:", StringComparison.OrdinalIgnoreCase))
            return @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + s.Id["HKCU-64:".Length..];
        if (s.Id.StartsWith("HKCU-32:", StringComparison.OrdinalIgnoreCase))
            return @"HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + s.Id["HKCU-32:".Length..];
        return null;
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
        var target = SelectedSoftware;
        if (target == null || IsCalculatingSize) return;
        var pkgId = target.PackageId ?? target.Name;
        bool hasExactId = !string.IsNullOrWhiteSpace(target.PackageId);

        var (mgrLabel, exePath, args) = target.InstallationKind switch
        {
            InstallationKind.Chocolatey => (
                "Chocolatey",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey", "bin", "choco.exe") is var c && File.Exists(c) ? c : "choco.exe",
                $"upgrade {pkgId} -y"),
            InstallationKind.Scoop => (
                "Scoop",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", "scoop.cmd") is var sc && File.Exists(sc) ? sc : "scoop.cmd",
                $"update {pkgId}"),
            _ => (
                "WinGet",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe") is var w && File.Exists(w) ? w : "winget.exe",
                hasExactId
                    ? $"upgrade --id \"{pkgId}\" --exact --accept-source-agreements --accept-package-agreements"
                    : $"upgrade --name \"{pkgId}\" --accept-source-agreements --accept-package-agreements")
        };

        if (!_dialogService.ShowConfirmation(
            "Mise à jour 1-clic",
            $"Voulez-vous mettre à jour « {target.Name} » vers la version {target.AvailableVersion ?? "la plus récente"} via {mgrLabel} ?"))
        {
            return;
        }

        IsCalculatingSize = true;
        CalculationStatus = $"Mise à jour de {target.Name}…";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                UseShellExecute = true
            };

            using var p = Process.Start(psi);
            if (p != null)
            {
                await p.WaitForExitAsync();
                if (p.ExitCode == 0)
                {
                    if (_recoveryService != null)
                    {
                        await _recoveryService.RecordOperationAsync(new RecoveryOperationRecord(
                            Id: Guid.NewGuid().ToString("N"),
                            Timestamp: DateTime.Now,
                            OperationKind: RecoveryOperationKind.PackageUpgrade,
                            TargetName: target.Name,
                            TargetDetails: $"{target.DisplayVersion ?? "?"} ➔ {target.AvailableVersion ?? "Dernière"} ({mgrLabel})",
                            BackupFilePath: null,
                            IsReversible: false,
                            ReinstallCommand: hasExactId ? $"{mgrLabel.ToLowerInvariant()} upgrade {pkgId}" : null,
                            OfficialWebsiteUrl: null,
                            RecoveryInstructions: $"Mise à jour effectuée via {mgrLabel}.",
                            SafetyNotice: "Mise à jour logicielle officielle."));
                    }

                    _dialogService.ShowMessage("Mise à jour réussie", $"« {target.Name} » a été mis à jour.");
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
        var target = SelectedSoftware;
        if (target == null || IsCalculatingSize) return;

        IsCalculatingSize = true;
        CalculationStatus = "Création du point de restauration système Windows…";

        try
        {
            var res = await Application.Security.SystemRestoreService.CreateRestorePointAsync(
                $"SoftwareManager avant désinstallation de {target.Name}");

            _dialogService.ShowMessage(
                res.Success ? "Point de restauration créé" : "Information Restauration",
                res.Message,
                isError: !res.Success);
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur Restauration", ex.Message, isError: true);
        }
        finally
        {
            IsCalculatingSize = false;
            CalculationStatus = "";
        }
    }

    [RelayCommand]
    private async Task CalculateBatchSizesAsync()
    {
        var selected = AllSoftware.Where(s => s.IsSelected).ToList();
        if (selected.Count == 0) return;

        IsCalculatingSize = true;
        int done = 0;
        try
        {
            foreach (var s in selected)
            {
                CalculationStatus = $"Calcul de la taille ({++done}/{selected.Count}) : {s.Name}…";
                var breakdown = await _sizeCalculator.CalculateAsync(s);
                var updated = s with
                {
                    MeasuredSizeBytes = breakdown.MeasuredSizeBytes,
                    CacheSizeBytes = breakdown.CacheSizeBytes,
                    UserDataSizeBytes = breakdown.UserDataSizeBytes,
                    LastMeasuredDate = breakdown.CalculatedAt
                };

                int idxAll = AllSoftware.IndexOf(s);
                if (idxAll >= 0) AllSoftware[idxAll] = updated;

                int idxFiltered = FilteredSoftware.IndexOf(s);
                if (idxFiltered >= 0) FilteredSoftware[idxFiltered] = updated;

                if (SelectedSoftware?.Id == s.Id) SelectedSoftware = updated;
            }
            UpdateBatchSelectionStats();
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur de calcul", ex.Message, isError: true);
        }
        finally
        {
            IsCalculatingSize = false;
            CalculationStatus = "";
        }
    }

    [RelayCommand]
    public void CancelBatchQueue()
    {
        _batchCts?.Cancel();
    }

    [RelayCommand]
    public void CloseBatchReport()
    {
        IsBatchExecuting = false;
        BatchExecutionLogs.Clear();
    }

    [RelayCommand]
    private async Task UninstallBatchAsync()
    {
        var selected = AllSoftware.Where(s => s.IsSelected).ToList();
        if (selected.Count == 0) return;

        if (!_dialogService.ShowConfirmation(
            "Désinstallation par lot (Queue Manager)",
            $"Vous avez sélectionné {selected.Count} logiciel(s) pour un espace estimé à {SelectedBatchSpaceFormatted}.\n\n" +
            "La désinstallation s'exécutera de façon ordonnée et séquentielle pour éviter les conflits d'installation sous Windows (erreur MSI 1618).\n\n" +
            "Voulez-vous lancer la file d'attente maintenant ?"))
        {
            return;
        }

        IsBatchExecuting = true;
        BatchTotalCount = selected.Count;
        BatchCurrentIndex = 0;
        BatchExecutionLogs.Clear();
        _batchCts = new CancellationTokenSource();
        var ct = _batchCts.Token;

        int succeeded = 0;
        long totalFreed = 0;

        try
        {
            BatchExecutionLogs.Add($"🚀 Démarrage de la file d'attente ({selected.Count} logiciels à traiter)...");

            for (int i = 0; i < selected.Count; i++)
            {
                if (ct.IsCancellationRequested)
                {
                    BatchExecutionLogs.Add("🛑 File d'attente interrompue par l'utilisateur.");
                    break;
                }

                var s = selected[i];
                BatchCurrentIndex = i + 1;
                BatchCurrentSoftwareName = s.Name;
                BatchProgressStatus = $"Traitement de {s.Name} ({i + 1}/{selected.Count})…";

                // Cas 1 : Entrée orpheline
                if (s.IsOrphanEntry)
                {
                    BatchExecutionLogs.Add($"⏳ [{i + 1}/{selected.Count}] Nettoyage de l'entrée orpheline : {s.Name}…");
                    bool ok = await _orphanCleaner.CleanOrphanSoftwareAsync(s);
                    if (ok)
                    {
                        succeeded++;
                        BatchExecutionLogs.Add($"✔️ [{i + 1}/{selected.Count}] {s.Name} — Entrée orpheline supprimée avec succès.");
                    }
                    else
                    {
                        BatchExecutionLogs.Add($"❌ [{i + 1}/{selected.Count}] {s.Name} — Échec du nettoyage de l'entrée orpheline.");
                    }
                    continue;
                }

                // Cas 2 : Désinstallation standard planifiée
                var plan = _uninstallerPlanner.PlanSoftware(new[] { s }, dryRun: false);
                if (plan.Operations.Count == 0)
                {
                    string reason = plan.Skipped.Count > 0 ? plan.Skipped[0].Reason : "Aucun désinstalleur disponible";
                    BatchExecutionLogs.Add($"⚠️ [{i + 1}/{selected.Count}] {s.Name} — Ignoré : {reason}");
                    continue;
                }

                BatchExecutionLogs.Add($"⏳ [{i + 1}/{selected.Count}] Lancement du désinstalleur pour {s.Name}…");

                // Gestion du verrou MSI 1618 (attente si une autre installation est en cours)
                int retries = 0;
                OperationResult? opResult = null;

                while (retries < 3)
                {
                    var results = await _uninstallerExecutor.ExecuteAsync(plan, ct);
                    if (results.Count > 0)
                    {
                        opResult = results[0];
                        if (opResult.ExitCode == 1618)
                        {
                            retries++;
                            BatchExecutionLogs.Add($"⏳ [{i + 1}/{selected.Count}] Service Windows Installer occupé (1618). Attente de 3s avant nouvel essai ({retries}/3)…");
                            await Task.Delay(3000, ct);
                            continue;
                        }
                    }
                    break;
                }

                if (opResult != null)
                {
                    await _storage.AddUninstallLogAsync(new UninstallLogRecord
                    {
                        SoftwareId = s.Id,
                        SoftwareName = s.Name,
                        Publisher = s.Publisher,
                        Version = s.DisplayVersion,
                        Status = opResult.Status.ToString(),
                        ExitCode = opResult.ExitCode,
                        Message = opResult.Message,
                        FreedBytes = s.EstimatedSizeBytes
                    }, CancellationToken.None);

                    if (opResult.Status == OperationStatus.Succeeded || opResult.Status == OperationStatus.SucceededRebootRequired)
                    {
                        succeeded++;
                        totalFreed += s.EstimatedSizeBytes ?? 0;
                        BatchExecutionLogs.Add($"✔️ [{i + 1}/{selected.Count}] {s.Name} — Terminé avec succès (Code {opResult.ExitCode ?? 0}).");
                    }
                    else
                    {
                        BatchExecutionLogs.Add($"❌ [{i + 1}/{selected.Count}] {s.Name} — {opResult.Message} (Statut : {opResult.Status})");
                    }
                }
            }

            BatchExecutionLogs.Add($"\n🏁 Bilan : {succeeded}/{selected.Count} logiciel(s) traités avec succès. Espace libéré : {UninstallPlanner.FormatSize(totalFreed)}.");
            BatchProgressStatus = "File d'attente terminée !";

            if (succeeded > 0)
            {
                await _refreshParentCallback();
            }
        }
        catch (OperationCanceledException)
        {
            BatchExecutionLogs.Add("🛑 Annulation confirmée.");
            BatchProgressStatus = "Annulé.";
        }
        catch (Exception ex)
        {
            BatchExecutionLogs.Add($"💥 Erreur inattendue : {ex.Message}");
            BatchProgressStatus = "Erreur.";
        }
        finally
        {
            _batchCts = null;
            ClearBatchSelection();
        }
    }

    [RelayCommand]
    private async Task GenerateAuditReportAsync()
    {
        try
        {
            var logs = await _storage.GetUninstallLogsAsync();
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string fileName = $"Audit_Logiciels_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmmss}.html";
            string filePath = Path.Combine(docs, fileName);

            await ExportService.GenerateHtmlAuditReportAsync(
                AllSoftware,
                logs,
                Environment.MachineName,
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                filePath);

            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });

            _dialogService.ShowMessage(
                "Rapport d'audit généré",
                $"Le rapport d'audit exécutif a été généré avec succès et ouvert dans votre navigateur :\n{filePath}\n\n" +
                "Vous pouvez l'imprimer ou l'enregistrer en PDF via le bouton dédié ou avec Ctrl+P.");
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur lors de la génération du rapport", ex.Message, isError: true);
        }
    }

    private static string FormatSize(long bytes) => UninstallPlanner.FormatSize(bytes);
}
