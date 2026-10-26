using System;
using System.Collections.ObjectModel;
using System.IO;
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
                $"Vous pouvez désinstaller proprement ce logiciel à tout moment via l'onglet Traces.");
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

    [RelayCommand]
    public async Task RollbackTraceAsync(SnapshotDiff? trace)
    {
        var target = trace ?? SelectedTrace;
        if (target == null)
        {
            _dialogService.ShowMessage("Sélection requise", "Veuillez sélectionner une trace d'installation à désinstaller.", isError: true);
            return;
        }

        var confirm = _dialogService.ShowConfirmation(
            "Désinstallation chirurgicale (Rollback)",
            $"⚠️ ATTENTION : Vous allez procéder à la désinstallation chirurgicale inversée de '{target.Name}'.\n\n" +
            $"Cette opération va supprimer exactement :\n" +
            $"• {target.TotalAddedFilesCount} fichiers installés ({FormatSize(target.TotalAddedSizeBytes)})\n" +
            $"• {target.TotalAddedRegistryCount} clés de registre ajoutées\n\n" +
            $"Tous les fichiers système protégés sont automatiquement épargnés par le PathGuard.\n\n" +
            $"Voulez-vous continuer ?");

        if (!confirm) return;

        try
        {
            IsBusy = true;
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var result = await _snapshotEngine.PerformRollbackUninstallAsync(target, progress);

            var summary = $"Résultat du Rollback :\n\n" +
                          $"• Fichiers supprimés : {result.FilesDeletedCount}\n" +
                          $"• Clés de registre nettoyées : {result.RegistryKeysDeletedCount}\n" +
                          $"• Espace libéré : {FormatSize(result.FreedBytes)}\n";

            if (result.Errors.Count > 0)
            {
                summary += $"\n{result.Errors.Count} avertissement(s) ou fichier(s) protégés non supprimés.";
            }

            _dialogService.ShowMessage("Rollback terminé", summary, isError: !result.Success && result.FilesDeletedCount == 0);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors du rollback : {ex.Message}";
            _dialogService.ShowMessage("Erreur de Rollback", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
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
            await LoadDataAsync();
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", ex.Message, isError: true);
        }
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
