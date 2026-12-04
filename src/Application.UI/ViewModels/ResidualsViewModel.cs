using System.Collections.ObjectModel;
using Application.Analysis.Recovery;
using Application.Analysis.Residuals;
using Application.Core.Models;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class ResidualItemViewModel : ObservableObject
{
    public ResidualItem Item { get; }

    [ObservableProperty]
    private bool _isSelected;

    public string SoftwareName => Item.SoftwareName;
    public string Path => Item.Path;
    public ResidualType Type => Item.Type;
    public string Explanation => Item.Explanation;
    public long? SizeBytes => Item.SizeBytes;
    public bool IsSafeToDelete => Item.IsSafeToDelete;

    public ResidualItemViewModel(ResidualItem item)
    {
        Item = item;
        _isSelected = item.IsSafeToDelete;
    }
}

public partial class ResidualsViewModel : ObservableObject
{
    private readonly ResidualAnalyzer _analyzer;
    private readonly IDialogService _dialogService;
    private readonly IRecoveryService? _recoveryService;

    [ObservableProperty]
    private ObservableCollection<ResidualItemViewModel> _residuals = new();

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private string _statusText = "Aucune analyse en cours.";

    [ObservableProperty]
    private int _selectedResidualCount;

    [ObservableProperty]
    private string _totalFreedSpaceFormatted = "0 o";

    public ResidualsViewModel(
        ResidualAnalyzer analyzer,
        IDialogService dialogService,
        IRecoveryService? recoveryService = null)
    {
        _analyzer = analyzer;
        _dialogService = dialogService;
        _recoveryService = recoveryService;
    }

    public void AddResiduals(IEnumerable<ResidualItem> items)
    {
        var existingPaths = Residuals
            .Select(r => r.Path)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (existingPaths.Contains(item.Path)) continue;
            existingPaths.Add(item.Path);

            var vm = new ResidualItemViewModel(item);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ResidualItemViewModel.IsSelected))
                    UpdateSummary();
            };
            Residuals.Add(vm);
        }
        StatusText = $"{Residuals.Count} élément(s) résiduel(s) détecté(s) prêt(s) pour nettoyage.";
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var selected = Residuals.Where(r => r.IsSelected).ToList();
        SelectedResidualCount = selected.Count;
        long bytes = selected.Sum(r => r.SizeBytes ?? 0);
        TotalFreedSpaceFormatted = UninstallPlanner.FormatSize(bytes);
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var r in Residuals) r.IsSelected = true;
        UpdateSummary();
    }

    [RelayCommand]
    private void DeselectAll()
    {
        foreach (var r in Residuals) r.IsSelected = false;
        UpdateSummary();
    }

    [RelayCommand]
    private async Task CleanSelectedResidualsAsync()
    {
        var selected = Residuals.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessage("Aucune sélection", "Veuillez cocher au moins un résidu à supprimer.");
            return;
        }

        var confirmMsg = $"ATTENTION : Vous êtes sur le point de supprimer {selected.Count} élément(s) résiduel(s) :\n\n" +
                         $"• Espace récupérable : {TotalFreedSpaceFormatted}\n" +
                         $"• Les dossiers, fichiers de cache et clés de registre sélectionnés seront définitivement supprimés.\n\n" +
                         $"Confirmez-vous la suppression sécurisée de ces éléments ?";

        if (!_dialogService.ShowConfirmation("Confirmation de suppression des résidus", confirmMsg))
        {
            return;
        }

        int deletedCount = 0;
        var toRemove = new List<ResidualItemViewModel>();

        foreach (var itemVm in selected)
        {
            try
            {
                bool deleted = await _analyzer.DeleteResidualAsync(itemVm.Item);
                if (deleted)
                {
                    deletedCount++;
                    toRemove.Add(itemVm);
                }
            }
            catch (Exception ex)
            {
                _dialogService.ShowMessage("Erreur de suppression", $"Impossible de supprimer {itemVm.Path} : {ex.Message}", isError: true);
            }
        }

        foreach (var r in toRemove)
        {
            Residuals.Remove(r);
        }

        if (deletedCount > 0 && _recoveryService != null)
        {
            try
            {
                long freedBytes = toRemove.Sum(r => r.SizeBytes ?? 0L);
                string targetNames = string.Join(", ", toRemove.Select(r => r.SoftwareName).Distinct().Take(3));
                await _recoveryService.RecordOperationAsync(new RecoveryOperationRecord(
                    Id: Guid.NewGuid().ToString("N"),
                    Timestamp: DateTime.Now,
                    OperationKind: RecoveryOperationKind.ResidualsClean,
                    TargetName: string.IsNullOrWhiteSpace(targetNames) ? "Résidus applicatifs" : targetNames,
                    TargetDetails: $"{deletedCount} trace(s) supprimée(s) ({UninstallPlanner.FormatSize(freedBytes)})",
                    BackupFilePath: null,
                    IsReversible: false,
                    ReinstallCommand: null,
                    OfficialWebsiteUrl: null,
                    RecoveryInstructions: "Les fichiers et clés résiduels sélectionnés ont été purgés définitivement.",
                    SafetyNotice: "Nettoyage post-désinstallation."));
            }
            catch { }
        }

        StatusText = deletedCount > 0
            ? $"{deletedCount} résidu(s) nettoyé(s) avec succès."
            : "Aucun résidu n'a pu être supprimé.";
        UpdateSummary();

        if (deletedCount > 0)
            _dialogService.ShowMessage("Nettoyage des résidus terminé", $"{deletedCount} résidu(s) nettoyé(s) avec succès.");
        else
            _dialogService.ShowMessage("Nettoyage incomplet", "Aucun élément sélectionné n'a pu être supprimé (accès refusé ou verrouillé).", isError: true);
    }
}
