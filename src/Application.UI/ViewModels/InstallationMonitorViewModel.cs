using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Snapshots;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class InstallationMonitorViewModel : ObservableObject
{
    private readonly SnapshotEngine _snapshotEngine;
    private readonly InstallationMonitorService _monitorService;
    private readonly IDialogService _dialogService;

    [ObservableProperty]
    private ObservableCollection<SystemSnapshot> _snapshots = new();

    [ObservableProperty]
    private SystemSnapshot? _selectedSnapshot;

    [ObservableProperty]
    private SystemSnapshot? _compareSnapshot1;

    [ObservableProperty]
    private SystemSnapshot? _compareSnapshot2;

    [ObservableProperty]
    private ObservableCollection<SnapshotDiff> _installationTraces = new();

    [ObservableProperty]
    private SnapshotDiff? _selectedTrace;

    public bool HasTraceSelection => SelectedTrace != null || IsInGuidedCleanupMode;

    partial void OnSelectedTraceChanged(SnapshotDiff? value)
    {
        OnPropertyChanged(nameof(HasTraceSelection));
    }

    partial void OnIsInGuidedCleanupModeChanged(bool value)
    {
        OnPropertyChanged(nameof(HasTraceSelection));
    }

    [RelayCommand]
    public void ClearSelectedTrace()
    {
        SelectedTrace = null;
        IsInGuidedCleanupMode = false;
        OnPropertyChanged(nameof(HasTraceSelection));
    }

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string _newSnapshotName = $"Instantané_{DateTime.Now:yyyyMMdd_HHmm}";

    [ObservableProperty]
    private string _installerPath = "";

    [ObservableProperty]
    private string _installerAppName = "";

    [ObservableProperty]
    private string _installerArgs = "";

    // --- Mode Désinstallation & Nettoyage Guidé (Version 1.4) ---
    [ObservableProperty]
    private bool _isInGuidedCleanupMode;

    [ObservableProperty]
    private GuidedCleanupPlan? _currentCleanupPlan;

    [ObservableProperty]
    private ObservableCollection<GuidedResidualFileItem> _guidedRemainingFiles = new();

    [ObservableProperty]
    private ObservableCollection<GuidedResidualRegistryItem> _guidedRemainingRegistryKeys = new();

    public InstallationMonitorViewModel(
        SnapshotEngine snapshotEngine,
        InstallationMonitorService monitorService,
        IDialogService dialogService)
    {
        _snapshotEngine = snapshotEngine;
        _monitorService = monitorService;
        _dialogService = dialogService;
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        await LoadDataAsync();
    }

    [RelayCommand]
    public async Task LoadDataAsync()
    {
        try
        {
            IsBusy = true;
            StatusMessage = "Chargement des instantanés et des traces...";

            var snaps = await _snapshotEngine.GetSnapshotsAsync();
            Snapshots = new ObservableCollection<SystemSnapshot>(snaps);

            var diffs = await _snapshotEngine.GetDiffsAsync();
            InstallationTraces = new ObservableCollection<SnapshotDiff>(diffs);

            if (Snapshots.Count > 0 && SelectedSnapshot == null)
            {
                SelectedSnapshot = Snapshots[0];
            }

            if (InstallationTraces.Count > 0 && SelectedTrace == null)
            {
                SelectedTrace = InstallationTraces[0];
            }

            StatusMessage = $"{Snapshots.Count} instantané(s) et {InstallationTraces.Count} trace(s) chargés.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void BrowseInstaller()
    {
        var path = _dialogService.ShowOpenFileDialog(
            "Sélectionner un installeur ou package",
            "Fichiers exécutables (*.exe;*.msi)|*.exe;*.msi|Tous les fichiers (*.*)|*.*");

        if (!string.IsNullOrEmpty(path))
        {
            InstallerPath = path;
            var fileName = Path.GetFileNameWithoutExtension(path);
            InstallerAppName = fileName.Replace("_", " ").Replace("-", " ");
        }
    }

    [RelayCommand]
    public async Task StartMonitoringAsync()
    {
        if (string.IsNullOrWhiteSpace(InstallerPath) || !File.Exists(InstallerPath))
        {
            _dialogService.ShowMessage("Attention", "Veuillez sélectionner un fichier installeur valide.", isError: true);
            return;
        }

        var appName = string.IsNullOrWhiteSpace(InstallerAppName)
            ? Path.GetFileNameWithoutExtension(InstallerPath)
            : InstallerAppName.Trim();

        var confirm = _dialogService.ShowConfirmation(
            "Surveillance d'installation",
            $"Le moniteur va créer un instantané avant l'installation, exécuter '{Path.GetFileName(InstallerPath)}', " +
            $"puis enregistrer toutes les modifications (fichiers créés, clés de registre).\n\n" +
            $"Voulez-vous démarrer la surveillance pour '{appName}' ?");

        if (!confirm) return;

        try
        {
            IsBusy = true;
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var diff = await _monitorService.MonitorInstallationAsync(
                InstallerPath,
                appName,
                InstallerArgs,
                progress);

            await LoadDataAsync();
            SelectedTrace = diff;

            _dialogService.ShowMessage(
                "Surveillance terminée",
                $"L'installation de '{appName}' a été enregistrée avec succès !\n\n" +
                $"• Fichiers ajoutés : {diff.TotalAddedFilesCount}\n" +
                $"• Clés de registre : {diff.TotalAddedRegistryCount}\n" +
                $"• Taille disque ajoutée : {FormatSize(diff.TotalAddedSizeBytes)}\n\n" +
                $"Vous pouvez désinstaller ce logiciel proprement via la 'Désinstallation Guidée'.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de la surveillance : {ex.Message}";
            _dialogService.ShowMessage("Erreur de surveillance", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task CreateSnapshotAsync()
    {
        var name = string.IsNullOrWhiteSpace(NewSnapshotName)
            ? $"Instantané_{DateTime.Now:yyyyMMdd_HHmm}"
            : NewSnapshotName.Trim();

        try
        {
            IsBusy = true;
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var snap = await _snapshotEngine.CreateSnapshotAsync(name, null, progress);
            await _snapshotEngine.SaveSnapshotAsync(snap);

            await LoadDataAsync();
            SelectedSnapshot = snap;

            NewSnapshotName = $"Instantané_{DateTime.Now:yyyyMMdd_HHmm}";
            _dialogService.ShowMessage("Instantané créé", $"L'instantané '{name}' ({snap.TotalFilesCount} fichiers, {snap.TotalRegistryCount} clés) a été sauvegardé avec succès.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task DeleteSnapshotAsync(SystemSnapshot? snapshot)
    {
        var target = snapshot ?? SelectedSnapshot;
        if (target == null) return;

        if (!_dialogService.ShowConfirmation("Supprimer l'instantané", $"Voulez-vous vraiment supprimer l'instantané '{target.Name}' ?"))
            return;

        try
        {
            await _snapshotEngine.DeleteSnapshotAsync(target.Id);
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public async Task CompareSnapshotsAsync()
    {
        if (CompareSnapshot1 == null || CompareSnapshot2 == null)
        {
            _dialogService.ShowMessage("Sélection requise", "Veuillez sélectionner deux instantanés à comparer.", isError: true);
            return;
        }

        if (CompareSnapshot1.Id == CompareSnapshot2.Id)
        {
            _dialogService.ShowMessage("Attention", "Veuillez sélectionner deux instantanés différents.", isError: true);
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "Comparaison différentielle des deux instantanés en cours...";

            var diffName = $"Diff : {CompareSnapshot1.Name} ➔ {CompareSnapshot2.Name}";
            var diff = await _monitorService.CompareExistingSnapshotsAsync(CompareSnapshot1, CompareSnapshot2, diffName);

            await LoadDataAsync();
            SelectedTrace = diff;

            _dialogService.ShowMessage(
                "Comparaison terminée",
                $"Résultat du comparateur :\n\n" +
                $"• Fichiers ajoutés : {diff.TotalAddedFilesCount}\n" +
                $"• Fichiers modifiés : {diff.ModifiedFiles.Count}\n" +
                $"• Fichiers supprimés : {diff.DeletedFiles.Count}\n" +
                $"• Clés de registre ajoutées : {diff.TotalAddedRegistryCount}\n\n" +
                $"Le différentiel a été enregistré dans vos Traces.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    // =========================================================================
    // NOUVEAU SYSTÈME : DÉSINSTALLATION & NETTOYAGE GUIDÉ (Version 1.4)
    // =========================================================================

    [RelayCommand]
    public void PrepareGuidedCleanup(SnapshotDiff? trace)
    {
        var target = trace ?? SelectedTrace;
        if (target == null)
        {
            _dialogService.ShowMessage("Sélection requise", "Veuillez sélectionner une trace d'installation.", isError: true);
            return;
        }

        try
        {
            IsBusy = true;
            StatusMessage = "Analyse différentielle des éléments encore présents...";

            var plan = _snapshotEngine.AnalyzeRemainingResiduals(target);
            CurrentCleanupPlan = plan;
            GuidedRemainingFiles = new ObservableCollection<GuidedResidualFileItem>(plan.RemainingFiles);
            GuidedRemainingRegistryKeys = new ObservableCollection<GuidedResidualRegistryItem>(plan.RemainingRegistryKeys);
            IsInGuidedCleanupMode = true;

            StatusMessage = $"Analyse terminée : {plan.RemainingFiles.Count} fichier(s) et {plan.RemainingRegistryKeys.Count} clé(s) détectés.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
            _dialogService.ShowMessage("Erreur d'analyse", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task LaunchOfficialUninstallerAsync()
    {
        if (CurrentCleanupPlan == null || string.IsNullOrWhiteSpace(CurrentCleanupPlan.OfficialUninstallString))
        {
            _dialogService.ShowMessage("Information", "Aucun désinstalleur officiel n'a été enregistré pour cette application.", isError: true);
            return;
        }

        var cmd = CurrentCleanupPlan.OfficialUninstallString;
        var confirm = _dialogService.ShowConfirmation(
            "Exécution du désinstalleur officiel",
            $"Le désinstalleur officiel va être exécuté :\n\n{cmd}\n\n" +
            $"Suivez les instructions du désinstalleur. Une fois la désinstallation terminée, " +
            $"SoftwareManager ré-analysera automatiquement le système pour détecter les seuls résidus restants.\n\n" +
            $"Souhaitez-vous lancer le désinstalleur officiel maintenant ?");

        if (!confirm) return;

        try
        {
            IsBusy = true;
            StatusMessage = "Exécution du désinstalleur officiel en cours...";

            var (fileName, args) = ParseUninstallString(cmd);
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas"
            };

            using var process = Process.Start(psi);
            if (process != null)
            {
                await process.WaitForExitAsync();
                StatusMessage = "Désinstalleur officiel fermé. Stabilisation (2s)...";
                await Task.Delay(2000);
            }

            // Ré-analyse automatique post-désinstallation !
            RefreshGuidedAnalysis();

            _dialogService.ShowMessage(
                "Désinstallation officielle terminée",
                $"Le désinstalleur officiel s'est terminé.\n\n" +
                $"L'analyse différentielle a été automatiquement actualisée pour ne présenter que les éléments non supprimés.");
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de l'exécution : {ex.Message}";
            _dialogService.ShowMessage("Erreur de désinstallation", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void RefreshGuidedAnalysis()
    {
        if (SelectedTrace == null) return;

        var plan = _snapshotEngine.AnalyzeRemainingResiduals(SelectedTrace);
        CurrentCleanupPlan = plan;
        GuidedRemainingFiles = new ObservableCollection<GuidedResidualFileItem>(plan.RemainingFiles);
        GuidedRemainingRegistryKeys = new ObservableCollection<GuidedResidualRegistryItem>(plan.RemainingRegistryKeys);
        StatusMessage = $"Actualisé : {plan.RemainingFiles.Count} fichier(s) restant(s) ({FormatSize(plan.TotalRemainingSizeBytes)}).";
    }

    [RelayCommand]
    public void SelectResiduals(string? mode)
    {
        var onlySafe = string.Equals(mode, "safe", StringComparison.OrdinalIgnoreCase);
        var selectAll = string.Equals(mode, "all", StringComparison.OrdinalIgnoreCase);
        var unselectAll = string.Equals(mode, "none", StringComparison.OrdinalIgnoreCase);

        foreach (var f in GuidedRemainingFiles)
        {
            if (unselectAll) f.IsSelected = false;
            else if (selectAll) f.IsSelected = true;
            else if (onlySafe) f.IsSelected = (f.Confidence == ResidualConfidenceLevel.High);
        }

        foreach (var k in GuidedRemainingRegistryKeys)
        {
            if (unselectAll) k.IsSelected = false;
            else if (selectAll) k.IsSelected = true;
            else if (onlySafe) k.IsSelected = (k.Confidence == ResidualConfidenceLevel.High);
        }

        // Forcer le rafraîchissement de la vue
        GuidedRemainingFiles = new ObservableCollection<GuidedResidualFileItem>(GuidedRemainingFiles);
        GuidedRemainingRegistryKeys = new ObservableCollection<GuidedResidualRegistryItem>(GuidedRemainingRegistryKeys);
    }

    [RelayCommand]
    public async Task ExecuteGuidedCleanupAsync()
    {
        var selectedFiles = GuidedRemainingFiles.Where(f => f.IsSelected).ToList();
        var selectedKeys = GuidedRemainingRegistryKeys.Where(k => k.IsSelected).ToList();

        if (selectedFiles.Count == 0 && selectedKeys.Count == 0)
        {
            _dialogService.ShowMessage("Aucune sélection", "Veuillez cocher au moins un élément restant à nettoyer.", isError: true);
            return;
        }

        var hasRisky = selectedFiles.Any(f => f.Confidence == ResidualConfidenceLevel.LowRiskWarning) ||
                       selectedKeys.Any(k => k.Confidence == ResidualConfidenceLevel.LowRiskWarning);

        var warningMessage = hasRisky
            ? "⚠️ ATTENTION : Vous avez sélectionné des éléments classés à 'Risque élevé' (composants partagés ou système).\n\n"
            : "";

        long totalBytes = selectedFiles.Sum(f => f.File.SizeBytes);

        var confirm = _dialogService.ShowConfirmation(
            "Confirmer le nettoyage guidé",
            $"{warningMessage}Vous allez nettoyer :\n" +
            $"• {selectedFiles.Count} fichier(s) ({FormatSize(totalBytes)})\n" +
            $"• {selectedKeys.Count} clé(s) de registre\n\n" +
            $"Les fichiers protégés de Windows sont automatiquement préservés par le PathGuard.\n\n" +
            $"Souhaitez-vous exécuter ce nettoyage ?");

        if (!confirm) return;

        try
        {
            IsBusy = true;
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var result = await _snapshotEngine.ExecuteGuidedCleanupAsync(selectedFiles, selectedKeys, progress);

            // Ré-analyse post-nettoyage
            RefreshGuidedAnalysis();

            var summary = $"Nettoyage guidé réussi !\n\n" +
                          $"• Fichiers supprimés : {result.FilesDeletedCount}\n" +
                          $"• Clés nettoyées : {result.RegistryKeysDeletedCount}\n" +
                          $"• Espace libéré : {FormatSize(result.FreedBytes)}\n";

            if (result.Errors.Count > 0)
            {
                summary += $"\n{result.Errors.Count} avertissement(s) ou fichier(s) protégés non supprimés.";
            }

            _dialogService.ShowMessage("Nettoyage terminé", summary, isError: !result.Success && result.FilesDeletedCount == 0);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors du nettoyage : {ex.Message}";
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void ExitGuidedCleanup()
    {
        IsInGuidedCleanupMode = false;
        CurrentCleanupPlan = null;
        GuidedRemainingFiles.Clear();
        GuidedRemainingRegistryKeys.Clear();
    }

    [RelayCommand]
    public async Task DeleteTraceAsync(SnapshotDiff? trace)
    {
        var target = trace ?? SelectedTrace;
        if (target == null) return;

        if (!_dialogService.ShowConfirmation("Supprimer la trace", $"Voulez-vous supprimer la trace '{target.Name}' ?"))
            return;

        try
        {
            await _snapshotEngine.DeleteDiffAsync(target.DiffId);
            if (IsInGuidedCleanupMode && CurrentCleanupPlan?.DiffId == target.DiffId)
            {
                ExitGuidedCleanup();
            }
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    private static (string FileName, string Arguments) ParseUninstallString(string raw)
    {
        raw = raw.Trim();
        if (raw.StartsWith("MsiExec.exe /I", StringComparison.OrdinalIgnoreCase))
        {
            raw = "MsiExec.exe /X" + raw["MsiExec.exe /I".Length..];
        }

        if (raw.StartsWith('"'))
        {
            var nextQuote = raw.IndexOf('"', 1);
            if (nextQuote > 1)
            {
                var file = raw[1..nextQuote];
                var args = raw[(nextQuote + 1)..].Trim();
                return (file, args);
            }
        }

        var spaceIdx = raw.IndexOf(' ');
        if (spaceIdx > 0 && (!raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || File.Exists(raw[..spaceIdx])))
        {
            return (raw[..spaceIdx], raw[(spaceIdx + 1)..].Trim());
        }

        return (raw, string.Empty);
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 o";
        string[] suffixes = { "o", "Ko", "Mo", "Go", "To" };
        int i = 0;
        double d = bytes;
        while (d >= 1024 && i < suffixes.Length - 1)
        {
            d /= 1024;
            i++;
        }
        return $"{d:0.##} {suffixes[i]}";
    }
}
