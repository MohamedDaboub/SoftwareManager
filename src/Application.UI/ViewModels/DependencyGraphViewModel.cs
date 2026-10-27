using System.Collections.ObjectModel;
using Application.Analysis.Dependencies;
using Application.Core.Models;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class DependencyGraphViewModel : ObservableObject
{
    private readonly IDependencyGraphService _dependencyService;
    private readonly IDialogService _dialogService;
    private IReadOnlyList<InstalledSoftware> _currentSoftware = Array.Empty<InstalledSoftware>();

    [ObservableProperty]
    private ObservableCollection<SoftwareDependencyProfile> _dependencyProfiles = new();

    [ObservableProperty]
    private ObservableCollection<SoftwareDependencyProfile> _filteredProfiles = new();

    [ObservableProperty]
    private SoftwareDependencyProfile? _selectedProfile;

    [ObservableProperty]
    private ObservableCollection<DevRuntimeEntry> _devRuntimes = new();

    [ObservableProperty]
    private ObservableCollection<SoftwareDependencyProfile> _sharedComponents = new();

    [ObservableProperty]
    private SoftwareDependencyProfile? _selectedSharedComponent;

    [ObservableProperty]
    private string _searchFilter = string.Empty;

    [ObservableProperty]
    private string _selectedCategoryFilter = "Tous";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    public bool HasSelection => SelectedProfile != null;
    public bool HasSharedSelection => SelectedSharedComponent != null;

    public IReadOnlyList<string> CategoryFilters { get; } = new[]
    {
        "Tous",
        "Composants Partagés Critiques",
        "Outils & Runtimes de Dev",
        "Applications Utilisateur"
    };

    public DependencyGraphViewModel(
        IDependencyGraphService dependencyService,
        IDialogService dialogService)
    {
        _dependencyService = dependencyService;
        _dialogService = dialogService;
    }

    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware> software)
    {
        _currentSoftware = software ?? Array.Empty<InstalledSoftware>();
        RefreshGraph();
    }

    partial void OnSelectedProfileChanged(SoftwareDependencyProfile? value)
    {
        OnPropertyChanged(nameof(HasSelection));
    }

    partial void OnSelectedSharedComponentChanged(SoftwareDependencyProfile? value)
    {
        OnPropertyChanged(nameof(HasSharedSelection));
    }

    partial void OnSearchFilterChanged(string value)
    {
        ApplyFilters();
    }

    partial void OnSelectedCategoryFilterChanged(string value)
    {
        ApplyFilters();
    }

    [RelayCommand]
    public void ClearSelectedProfile()
    {
        SelectedProfile = null;
    }

    [RelayCommand]
    public void ClearSelectedSharedComponent()
    {
        SelectedSharedComponent = null;
    }

    [RelayCommand]
    public void RefreshGraph()
    {
        IsLoading = true;
        StatusMessage = "Construction du graphe de dépendances et analyse des runtimes...";

        try
        {
            var graph = _dependencyService.BuildDependencyGraph(_currentSoftware);
            var runtimes = _dependencyService.GetDevRuntimesSideBySide(_currentSoftware);
            var shared = _dependencyService.GetSharedComponents(graph);

            DependencyProfiles = new ObservableCollection<SoftwareDependencyProfile>(graph);
            DevRuntimes = new ObservableCollection<DevRuntimeEntry>(runtimes);
            SharedComponents = new ObservableCollection<SoftwareDependencyProfile>(shared);

            ApplyFilters();

            StatusMessage = $"{graph.Count} composants analysés, {shared.Count} runtimes partagés critiques sanctuarisés.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de la construction du graphe : {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void ApplyFilters()
    {
        var query = DependencyProfiles.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(SearchFilter))
        {
            string s = SearchFilter.Trim();
            query = query.Where(p => p.Software.Name.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                                     p.Dependencies.Any(d => d.TargetComponentName.Contains(s, StringComparison.OrdinalIgnoreCase)) ||
                                     p.Dependents.Any(dep => dep.Contains(s, StringComparison.OrdinalIgnoreCase)));
        }

        if (SelectedCategoryFilter == "Composants Partagés Critiques")
        {
            query = query.Where(p => p.IsSharedComponent);
        }
        else if (SelectedCategoryFilter == "Outils & Runtimes de Dev")
        {
            query = query.Where(p => p.Software.DevTool != DevToolKind.None);
        }
        else if (SelectedCategoryFilter == "Applications Utilisateur")
        {
            query = query.Where(p => !p.IsSharedComponent && p.Software.DevTool == DevToolKind.None);
        }

        FilteredProfiles = new ObservableCollection<SoftwareDependencyProfile>(query);
    }

    [RelayCommand]
    public void ShowProtectionAdvice()
    {
        _dialogService.ShowMessage(
            "Règle d'or : Préservation des composants partagés",
            "🛡️ RÈGLE D'OR DE SÉCURITÉ SOFTWAREMANAGER :\n\n" +
            "1. Ne jamais désinstaller un redistribuable Visual C++ ou un runtime .NET sur la seule base de son ancienneté.\n\n" +
            "2. Windows permet l'exécution côte à côte (Side-by-Side) de plusieurs versions de runtimes. Un jeu ou une application portable peut dépendre spécifiquement de Visual C++ 2010 ou 2013 sans déclarer formellement cette dépendance dans la base de registre.\n\n" +
            "3. La suppression d'un runtime partagé peut entraîner l'erreur 'MSVCR100.dll / VCRUNTIME140.dll introuvable' et empêcher le lancement de multiples applications tierces.");
    }
}
