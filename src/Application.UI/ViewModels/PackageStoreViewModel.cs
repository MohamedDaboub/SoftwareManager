using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Packages;
using Application.Core.Models;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class PackageStoreViewModel : ObservableObject
{
    private readonly IPackageManagerService _packageService;
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _activeCts;
    private IReadOnlyList<InstalledSoftware> _installedSoftware = Array.Empty<InstalledSoftware>();

    [ObservableProperty]
    private int _selectedSubTabIndex = 0; // 0: Updates, 1: Store/Search, 2: Managers & Sources

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    // ═════════ Onglet 1: Mises à jour ═════════
    [ObservableProperty]
    private bool _isCheckingUpdates;

    [ObservableProperty]
    private bool _selectAllUpdates = true;

    public ObservableCollection<PackageUpdateItem> AvailableUpdates { get; } = new();

    public bool HasUpdates => AvailableUpdates.Count > 0;

    public event Action<IReadOnlyList<Application.Analysis.Packages.PackageUpdateItem>>? UpdatesChecked;

    [ObservableProperty]
    private int _availableUpdatesCount;

    // ═════════ Onglet 2: Magasin & Recherche ═════════
    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _selectedManagerFilter = "Tous"; // "Tous", "WinGet", "Scoop", "Chocolatey"

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private bool _isLoadingDetails;

    public ObservableCollection<PackageSearchResult> SearchResults { get; } = new();

    public bool HasSearchResults => SearchResults.Count > 0;

    [ObservableProperty]
    private PackageSearchResult? _selectedPackage;

    [ObservableProperty]
    private PackageDetails? _currentPackageDetails;

    // ═════════ Onglet 3: Gestionnaires & Sources ═════════
    [ObservableProperty]
    private bool _isLoadingManagers;

    public ObservableCollection<PackageManagerStatus> Managers { get; } = new();
    public ObservableCollection<PackageSourceItem> ConfiguredSources { get; } = new();

    // ═════════ Modal de prévisualisation du plan d'action ═════════
    [ObservableProperty]
    private bool _isPlanPreviewOpen;

    [ObservableProperty]
    private PackageOperationPlan? _currentPlan;

    // ═════════ Modal d'exécution en direct ═════════
    [ObservableProperty]
    private bool _isExecuting;

    [ObservableProperty]
    private string _executionTitle = string.Empty;

    [ObservableProperty]
    private string _executionCommandLine = string.Empty;

    [ObservableProperty]
    private bool _executionFinished;

    [ObservableProperty]
    private bool _executionSuccess;

    [ObservableProperty]
    private string? _executionSummary;

    public ObservableCollection<string> ExecutionLogs { get; } = new();

    public PackageStoreViewModel(
        IPackageManagerService packageService,
        ISoftwareStorage storage,
        IDialogService dialogService)
    {
        _packageService = packageService;
        _storage = storage;
        _dialogService = dialogService;
    }

    /// <summary>
    /// Charge la liste des logiciels actuellement détectés sur le système pour la détection des conflits.
    /// </summary>
    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware> software)
    {
        _installedSoftware = software ?? Array.Empty<InstalledSoftware>();
    }

    /// <summary>
    /// Initialisation à l'ouverture de l'onglet.
    /// </summary>
    public async Task InitializeAsync()
    {
        if (Managers.Count == 0)
        {
            await RefreshManagersAndSourcesAsync();
        }

        if (AvailableUpdates.Count == 0 && !IsCheckingUpdates)
        {
            await CheckForUpdatesAsync();
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // Commandes Onglet 1 : Mises à jour
    // ═══════════════════════════════════════════════════════════════

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates) return;

        IsCheckingUpdates = true;
        StatusMessage = "Recherche des mises à jour auprès des gestionnaires officiels...";

        try
        {
            var progress = new Progress<string>(msg => StatusMessage = msg);

            var updates = await _packageService.CheckForUpdatesAsync(_installedSoftware, progress);

            AvailableUpdates.Clear();
            foreach (var item in updates)
            {
                AvailableUpdates.Add(item);
            }

            AvailableUpdatesCount = AvailableUpdates.Count;
            OnPropertyChanged(nameof(HasUpdates));
            UpdatesChecked?.Invoke(AvailableUpdates.ToList());
            StatusMessage = AvailableUpdatesCount > 0
                ? $"{AvailableUpdatesCount} mise(s) à jour officielle(s) disponible(s)."
                : "Tous vos logiciels gérés sont à jour.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de la recherche de mises à jour : {ex.Message}";
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    partial void OnSelectAllUpdatesChanged(bool value)
    {
        foreach (var u in AvailableUpdates)
        {
            u.IsSelected = value;
        }
    }

    [RelayCommand]
    public void PrepareUpdateSingle(PackageUpdateItem item)
    {
        if (item == null) return;
        var plan = _packageService.PlanUpgrade(item);
        CurrentPlan = plan;
        IsPlanPreviewOpen = true;
    }

    [RelayCommand]
    public void PrepareUpdateSelected()
    {
        var selected = AvailableUpdates.Where(u => u.IsSelected).ToList();
        if (selected.Count == 0)
        {
            _dialogService.ShowMessage("Aucune sélection", "Veuillez cocher au moins une application à mettre à jour.");
            return;
        }

        // Pour la mise à jour groupée, on prépare un plan d'ensemble
        var steps = selected.Select(u => $"Mettre à jour « {u.SoftwareName} » vers {u.AvailableVersion} via {u.ManagerLabel}").ToList();
        var safety = new List<string>
        {
            "Les mises à jour sont exécutées séquentiellement par les installeurs officiels.",
            "Toutes les applications ne partagent pas le même gestionnaire ; les opérations sont segmentées par source."
        };

        if (selected.Any(u => u.HasConflictRisk))
        {
            safety.Insert(0, "⚠️ Certaines applications ont des versions classiques non gérées détectées (risque potentiel de doublon de chemin).");
        }

        CurrentPlan = new PackageOperationPlan(
            Title: $"Mise à jour groupée ({selected.Count} applications)",
            ManagerKind: PackageManagerKind.WinGet,
            Type: PackageOperationType.Upgrade,
            FileName: "Mises à jour groupées",
            Arguments: $"{selected.Count} packages sélectionnés",
            PackageId: string.Join(", ", selected.Select(s => s.PackageId)),
            RequiresElevation: true,
            PlannedSteps: steps,
            SafetyNotes: safety);

        IsPlanPreviewOpen = true;
    }

    // ═══════════════════════════════════════════════════════════════
    // Commandes Onglet 2 : Magasin & Recherche
    // ═══════════════════════════════════════════════════════════════

    [RelayCommand]
    public async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchQuery)) return;

        IsSearching = true;
        StatusMessage = $"Recherche de « {SearchQuery.Trim()} »...";
        SelectedPackage = null;
        CurrentPackageDetails = null;

        try
        {
            PackageManagerKind? kind = SelectedManagerFilter switch
            {
                "WinGet" => PackageManagerKind.WinGet,
                "Scoop" => PackageManagerKind.Scoop,
                "Chocolatey" => PackageManagerKind.Chocolatey,
                _ => null
            };

            var progress = new Progress<string>(msg => StatusMessage = msg);

            var results = await _packageService.SearchPackagesAsync(SearchQuery, kind, _installedSoftware, progress);

            SearchResults.Clear();
            foreach (var r in results)
            {
                SearchResults.Add(r);
            }
            OnPropertyChanged(nameof(HasSearchResults));

            StatusMessage = SearchResults.Count > 0
                ? $"{SearchResults.Count} résultat(s) trouvé(s) pour « {SearchQuery.Trim()} »."
                : $"Aucun résultat trouvé pour « {SearchQuery.Trim()} ».";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de la recherche : {ex.Message}";
        }
        finally
        {
            IsSearching = false;
        }
    }

    partial void OnSelectedPackageChanged(PackageSearchResult? value)
    {
        if (value != null)
        {
            _ = LoadPackageDetailsAsync(value);
        }
        else
        {
            CurrentPackageDetails = null;
        }
    }

    [RelayCommand]
    public void ClearSelectedPackage()
    {
        SelectedPackage = null;
    }

    private async Task LoadPackageDetailsAsync(PackageSearchResult result)
    {
        IsLoadingDetails = true;
        try
        {
            CurrentPackageDetails = await _packageService.GetPackageDetailsAsync(result.PackageId, result.ManagerKind);
        }
        catch
        {
            CurrentPackageDetails = null;
        }
        finally
        {
            IsLoadingDetails = false;
        }
    }

    [RelayCommand]
    public void PrepareInstall(PackageSearchResult item)
    {
        if (item == null) return;
        var plan = _packageService.PlanInstall(item.PackageId, item.ManagerKind, hasConflict: item.IsInstalled);
        CurrentPlan = plan;
        IsPlanPreviewOpen = true;
    }

    // ═══════════════════════════════════════════════════════════════
    // Commandes Onglet 3 : Gestionnaires & Sources
    // ═══════════════════════════════════════════════════════════════

    [RelayCommand]
    public async Task RefreshManagersAndSourcesAsync()
    {
        IsLoadingManagers = true;
        StatusMessage = "Inspection des gestionnaires de paquets et sources configurées...";

        try
        {
            var managers = await _packageService.GetManagersStatusAsync();
            Managers.Clear();
            foreach (var m in managers)
            {
                Managers.Add(m);
            }

            var sources = await _packageService.GetConfiguredSourcesAsync();
            ConfiguredSources.Clear();
            foreach (var s in sources)
            {
                ConfiguredSources.Add(s);
            }

            StatusMessage = "Gestionnaires et sources synchronisés.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de l'inspection : {ex.Message}";
        }
        finally
        {
            IsLoadingManagers = false;
        }
    }

    // ═══════════════════════════════════════════════════════════════
    // Exécution du Plan (Confirmation & Journal en Direct)
    // ═══════════════════════════════════════════════════════════════

    [RelayCommand]
    public void ClosePlanPreview()
    {
        IsPlanPreviewOpen = false;
        CurrentPlan = null;
    }

    [RelayCommand]
    public async Task ConfirmAndExecutePlanAsync()
    {
        if (CurrentPlan == null) return;
        var plan = CurrentPlan;
        IsPlanPreviewOpen = false;

        IsExecuting = true;
        ExecutionFinished = false;
        ExecutionSuccess = false;
        ExecutionSummary = null;
        ExecutionTitle = plan.Title;
        ExecutionCommandLine = plan.FullCommandLine;
        ExecutionLogs.Clear();

        ExecutionLogs.Add($"[Démarrage] {DateTime.Now:HH:mm:ss} - {plan.Title}");
        ExecutionLogs.Add($"[Commande] {plan.FullCommandLine}");
        ExecutionLogs.Add("------------------------------------------------------------");

        var progress = new Progress<string>(line =>
        {
            ExecutionLogs.Add(line);
        });

        _activeCts = new CancellationTokenSource();

        try
        {
            // Cas spécial mise à jour groupée
            if (plan.Title.StartsWith("Mise à jour groupée"))
            {
                var selected = AvailableUpdates.Where(u => u.IsSelected).ToList();
                int successCount = 0;

                for (int i = 0; i < selected.Count; i++)
                {
                    var update = selected[i];
                    ExecutionLogs.Add($"\n[{i + 1}/{selected.Count}] Mise à jour de {update.SoftwareName} ({update.PackageId})...");
                    var singlePlan = _packageService.PlanUpgrade(update);
                    var singleResult = await _packageService.ExecutePlanAsync(singlePlan, progress, _activeCts.Token);

                    if (singleResult.Success)
                    {
                        successCount++;
                        update.StatusText = "Mis à jour avec succès";
                        update.StatusColor = "#10B981";
                    }
                    else
                    {
                        update.StatusText = $"Échec ({singleResult.ExitCode})";
                        update.StatusColor = "#EF4444";
                    }
                }

                ExecutionSuccess = successCount > 0;
                ExecutionFinished = true;
                ExecutionSummary = $"{successCount}/{selected.Count} logiciel(s) mis à jour avec succès.";
            }
            else
            {
                var result = await _packageService.ExecutePlanAsync(plan, progress, _activeCts.Token);
                ExecutionSuccess = result.Success;
                ExecutionFinished = true;

                if (result.Success)
                {
                    ExecutionSummary = result.RebootRequired
                        ? "Opération réussie. Un redémarrage système est recommandé par l'installeur (code 3010)."
                        : "Opération terminée avec succès !";

                    // Retirer de la liste des mises à jour si c'était une mise à jour
                    var finishedUpdate = AvailableUpdates.FirstOrDefault(u => u.PackageId == plan.PackageId);
                    if (finishedUpdate != null)
                    {
                        finishedUpdate.StatusText = "Mis à jour avec succès";
                        finishedUpdate.StatusColor = "#10B981";
                    }
                }
                else
                {
                    ExecutionSummary = result.ElevationDenied
                        ? "L'opération a été interrompue car l'élévation UAC a été refusée."
                        : (result.ErrorMessage ?? $"Échec de l'opération (code {result.ExitCode}).");
                }
            }
        }
        catch (OperationCanceledException)
        {
            ExecutionLogs.Add("\n[Annulation] L'opération a été interrompue par l'utilisateur.");
            ExecutionSummary = "Opération annulée.";
            ExecutionFinished = true;
        }
        catch (Exception ex)
        {
            ExecutionLogs.Add($"\n[Erreur critique] {ex.Message}");
            ExecutionSummary = $"Erreur critique : {ex.Message}";
            ExecutionFinished = true;
        }
        finally
        {
            _activeCts = null;
        }
    }

    [RelayCommand]
    public void CancelExecution()
    {
        _activeCts?.Cancel();
    }

    [RelayCommand]
    public void CloseExecutionModal()
    {
        IsExecuting = false;
        ExecutionFinished = false;
        CurrentPlan = null;
    }
}
