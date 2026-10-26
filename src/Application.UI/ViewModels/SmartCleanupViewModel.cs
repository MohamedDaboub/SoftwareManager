using System.Collections.ObjectModel;
using Application.Analysis.Cleanup;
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
    private readonly Func<Task> _refreshParentCallback;

    private IReadOnlyList<InstalledSoftware> _currentSoftwareList = Array.Empty<InstalledSoftware>();

    [ObservableProperty]
    private ObservableCollection<CleanupItemViewModel> _recommendations = new();

    [ObservableProperty]
    private ObservableCollection<CleanupItemViewModel> _filteredRecommendations = new();

    [ObservableProperty]
    private CleanupItemViewModel? _selectedItem;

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
        Func<Task> refreshParentCallback)
    {
        _analyzer = analyzer;
        _planner = planner;
        _executor = executor;
        _dialogService = dialogService;
        _storage = storage;
        _refreshParentCallback = refreshParentCallback;
    }

    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware> allSoftware)
    {
        _currentSoftwareList = allSoftware;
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
        var rawRecommendations = _analyzer.Analyze(_currentSoftwareList);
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
    private void SelectAllLikelyUnneeded()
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
    private void DeselectAll()
    {
        foreach (var item in Recommendations)
        {
            item.IsSelected = false;
        }
        UpdateSummary();
    }

    [RelayCommand]
    private async Task UninstallSelectedAsync()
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
