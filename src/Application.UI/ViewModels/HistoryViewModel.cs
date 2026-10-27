using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using Application.Analysis.Recovery;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class HistoryViewModel : ObservableObject
{
    private readonly ISoftwareStorage _storage;
    private readonly IRecoveryService _recoveryService;
    private readonly IDialogService _dialogService;

    [ObservableProperty]
    private ObservableCollection<ScanHistoryRecord> _scanHistory = new();

    [ObservableProperty]
    private ObservableCollection<UninstallLogRecord> _uninstallLogs = new();

    [ObservableProperty]
    private ObservableCollection<RecoveryOperationRecord> _recoveryOperations = new();

    [ObservableProperty]
    private RecoveryOperationRecord? _selectedRecoveryRecord;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    public bool HasSelectedRecovery => SelectedRecoveryRecord != null;

    public HistoryViewModel(
        ISoftwareStorage storage,
        IRecoveryService recoveryService,
        IDialogService dialogService)
    {
        _storage = storage;
        _recoveryService = recoveryService;
        _dialogService = dialogService;
    }

    partial void OnSelectedRecoveryRecordChanged(RecoveryOperationRecord? value)
    {
        OnPropertyChanged(nameof(HasSelectedRecovery));
    }

    [RelayCommand]
    public void ClearSelectedRecoveryRecord()
    {
        SelectedRecoveryRecord = null;
    }

    [RelayCommand]
    public async Task RefreshLogsAsync()
    {
        IsLoading = true;
        StatusMessage = "Chargement des journaux et points de récupération...";

        try
        {
            var scans = await _storage.GetScanHistoryAsync();
            var logs = await _storage.GetUninstallLogsAsync();
            var recovery = await _recoveryService.GetRecoveryHistoryAsync();

            ScanHistory = new ObservableCollection<ScanHistoryRecord>(scans.OrderByDescending(s => s.Timestamp));
            UninstallLogs = new ObservableCollection<UninstallLogRecord>(logs.OrderByDescending(l => l.Timestamp));
            RecoveryOperations = new ObservableCollection<RecoveryOperationRecord>(recovery.OrderByDescending(r => r.Timestamp));

            StatusMessage = $"{UninstallLogs.Count} désinstallation(s), {RecoveryOperations.Count} opération(s) de récupération répertoriée(s).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur : {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task RestoreRegistryBackupAsync(RecoveryOperationRecord? record)
    {
        var target = record ?? SelectedRecoveryRecord;
        if (target == null || string.IsNullOrWhiteSpace(target.BackupFilePath))
        {
            _dialogService.ShowMessage("Aucun fichier de sauvegarde", "Aucun fichier de sauvegarde .reg n'est associé à cette opération.", isError: true);
            return;
        }

        if (!File.Exists(target.BackupFilePath))
        {
            _dialogService.ShowMessage("Fichier introuvable", $"Le fichier de sauvegarde n'a pas été trouvé à l'emplacement :\n{target.BackupFilePath}", isError: true);
            return;
        }

        bool confirm = _dialogService.ShowConfirmation(
            "Restaurer la clé de registre ?",
            $"Voulez-vous réimporter la sauvegarde de registre pour « {target.TargetName} » ?\n\nFichier source :\n{target.BackupFilePath}\n\nUne invite d'élévation Windows UAC apparaîtra pour autoriser la fusion dans le Registre.");

        if (!confirm) return;

        StatusMessage = "Restauration du Registre Windows en cours...";
        bool success = await _recoveryService.RestoreRegistryBackupAsync(target.BackupFilePath);

        if (success)
        {
            _dialogService.ShowMessage("Restauration réussie", $"La clé de registre pour « {target.TargetName} » a été restaurée avec succès.");
            StatusMessage = "Clé de registre restaurée avec succès.";
        }
        else
        {
            _dialogService.ShowMessage("Échec de la restauration", "La fusion du fichier de registre a échoué ou a été refusée par l'UAC.", isError: true);
            StatusMessage = "Échec de la restauration de la clé de registre.";
        }
    }

    [RelayCommand]
    public void CopyReinstallCommand(RecoveryOperationRecord? record)
    {
        var target = record ?? SelectedRecoveryRecord;
        if (target == null || string.IsNullOrWhiteSpace(target.ReinstallCommand))
        {
            _dialogService.ShowMessage("Aucune commande", "Aucune commande de réinstallation n'est disponible pour cette opération.");
            return;
        }

        try
        {
            Clipboard.SetText(target.ReinstallCommand);
            _dialogService.ShowMessage("Commande copiée", $"La commande suivante a été copiée dans votre presse-papiers :\n\n{target.ReinstallCommand}");
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", $"Impossible de copier dans le presse-papiers : {ex.Message}", isError: true);
        }
    }

    [RelayCommand]
    public void OpenBackupFolder(RecoveryOperationRecord? record)
    {
        var target = record ?? SelectedRecoveryRecord;
        if (target == null || string.IsNullOrWhiteSpace(target.BackupFilePath)) return;

        try
        {
            var dir = Path.GetDirectoryName(target.BackupFilePath);
            if (Directory.Exists(dir))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            _dialogService.ShowMessage("Erreur", $"Impossible d'ouvrir le dossier : {ex.Message}", isError: true);
        }
    }
}
