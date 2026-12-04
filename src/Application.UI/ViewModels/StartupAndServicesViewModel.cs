using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using Application.Analysis.Startup;
using Application.Core.Models;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class StartupAndServicesViewModel : ObservableObject
{
    private readonly IStartupManagerService _startupService;
    private readonly IDialogService? _dialogService;
    private IReadOnlyList<InstalledSoftware>? _cachedSoftwareList;
    private CancellationTokenSource? _scanCts;

    [ObservableProperty]
    private int _selectedTabIndex = 0; // 0 = Démarrage, 1 = Services, 2 = Tâches planifiées

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    [ObservableProperty]
    private string _searchText = string.Empty;

    // ──────────────────────── 1. Éléments de Démarrage ────────────────────────
    [ObservableProperty]
    private ObservableCollection<StartupItem> _startupItems = new();

    public ICollectionView FilteredStartupItems { get; private set; }

    [ObservableProperty]
    private StartupItem? _selectedStartupItem;

    [ObservableProperty]
    private string _selectedImpactFilter = "Tous"; // "Tous", "Élevé", "Moyen", "Faible"

    [ObservableProperty]
    private int _totalStartupCount;

    [ObservableProperty]
    private int _enabledStartupCount;

    [ObservableProperty]
    private int _highImpactStartupCount;

    // ──────────────────────── 2. Services Windows ────────────────────────
    [ObservableProperty]
    private ObservableCollection<BackgroundServiceItem> _services = new();

    public ICollectionView FilteredServices { get; private set; }

    [ObservableProperty]
    private BackgroundServiceItem? _selectedService;

    [ObservableProperty]
    private bool _onlyThirdPartyServices = true;

    [ObservableProperty]
    private int _totalServicesCount;

    [ObservableProperty]
    private int _runningServicesCount;

    [ObservableProperty]
    private int _thirdPartyServicesCount;

    // ──────────────────────── 3. Tâches Planifiées ────────────────────────
    [ObservableProperty]
    private ObservableCollection<ScheduledTaskItem> _scheduledTasks = new();

    public ICollectionView FilteredScheduledTasks { get; private set; }

    [ObservableProperty]
    private ScheduledTaskItem? _selectedTask;

    [ObservableProperty]
    private bool _onlyThirdPartyTasks = true;

    [ObservableProperty]
    private int _totalTasksCount;

    [ObservableProperty]
    private int _enabledTasksCount;

    public StartupAndServicesViewModel(
        IStartupManagerService startupService,
        IDialogService? dialogService = null)
    {
        _startupService = startupService;
        _dialogService = dialogService;

        FilteredStartupItems = CollectionViewSource.GetDefaultView(_startupItems);
        FilteredStartupItems.Filter = FilterStartupItem;

        FilteredServices = CollectionViewSource.GetDefaultView(_services);
        FilteredServices.Filter = FilterService;

        FilteredScheduledTasks = CollectionViewSource.GetDefaultView(_scheduledTasks);
        FilteredScheduledTasks.Filter = FilterScheduledTask;
    }

    partial void OnSearchTextChanged(string value)
    {
        FilteredStartupItems.Refresh();
        FilteredServices.Refresh();
        FilteredScheduledTasks.Refresh();
    }

    partial void OnSelectedImpactFilterChanged(string value)
    {
        FilteredStartupItems.Refresh();
    }

    partial void OnOnlyThirdPartyServicesChanged(bool value)
    {
        FilteredServices.Refresh();
    }

    partial void OnOnlyThirdPartyTasksChanged(bool value)
    {
        FilteredScheduledTasks.Refresh();
    }

    private bool FilterStartupItem(object obj)
    {
        if (obj is not StartupItem item) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            bool matches = item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.CommandLine.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           (item.LinkedSoftwareName != null && item.LinkedSoftwareName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!matches) return false;
        }

        if (SelectedImpactFilter == "Élevé" && item.Impact != StartupImpact.High) return false;
        if (SelectedImpactFilter == "Moyen" && item.Impact != StartupImpact.Medium) return false;
        if (SelectedImpactFilter == "Faible" && item.Impact != StartupImpact.Low) return false;

        return true;
    }

    private bool FilterService(object obj)
    {
        if (obj is not BackgroundServiceItem item) return false;

        if (OnlyThirdPartyServices && !item.IsThirdParty) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            bool matches = item.ServiceName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.Publisher.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           (item.LinkedSoftwareName != null && item.LinkedSoftwareName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!matches) return false;
        }

        return true;
    }

    private bool FilterScheduledTask(object obj)
    {
        if (obj is not ScheduledTaskItem item) return false;

        if (OnlyThirdPartyTasks && !item.IsThirdParty) return false;

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string q = SearchText.Trim();
            bool matches = item.TaskName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.Author.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           item.Action.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                           (item.LinkedSoftwareName != null && item.LinkedSoftwareName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (!matches) return false;
        }

        return true;
    }

    public void LoadFromSoftware(IReadOnlyList<InstalledSoftware>? software)
    {
        _cachedSoftwareList = software;
    }

    [RelayCommand]
    public async Task LoadAllAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        StatusMessage = "Analyse des programmes au démarrage, services et tâches...";

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;

        try
        {
            var software = _cachedSoftwareList;

            // 1. Startup Items
            var startupList = await _startupService.GetStartupItemsAsync(software, ct);
            StartupItems.Clear();
            foreach (var item in startupList)
                StartupItems.Add(item);

            TotalStartupCount = StartupItems.Count;
            EnabledStartupCount = StartupItems.Count(i => i.IsEnabled);
            HighImpactStartupCount = StartupItems.Count(i => i.Impact == StartupImpact.High);

            // 2. Services
            var servicesList = await _startupService.GetBackgroundServicesAsync(software, ct);
            Services.Clear();
            foreach (var s in servicesList)
                Services.Add(s);

            TotalServicesCount = Services.Count;
            RunningServicesCount = Services.Count(s => s.Status == ServiceStatus.Running);
            ThirdPartyServicesCount = Services.Count(s => s.IsThirdParty);

            // 3. Scheduled Tasks
            var tasksList = await _startupService.GetScheduledTasksAsync(software, ct);
            ScheduledTasks.Clear();
            foreach (var t in tasksList)
                ScheduledTasks.Add(t);

            TotalTasksCount = ScheduledTasks.Count;
            EnabledTasksCount = ScheduledTasks.Count(t => t.IsEnabled);

            StatusMessage = $"Analyse terminée : {TotalStartupCount} entrées démarrage, {ThirdPartyServicesCount} services tiers, {ScheduledTasks.Count(t => t.IsThirdParty)} tâches.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Analyse interrompue.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur d'analyse : {ex.Message}";
        }
        finally
        {
            IsLoading = false;
            FilteredStartupItems.Refresh();
            FilteredServices.Refresh();
            FilteredScheduledTasks.Refresh();
        }
    }

    [RelayCommand]
    public async Task ToggleStartupItemAsync(StartupItem? item)
    {
        if (item == null) return;

        try
        {
            bool targetState = !item.IsEnabled;
            bool ok = await _startupService.ToggleStartupItemAsync(item, targetState);
            if (ok)
            {
                EnabledStartupCount = StartupItems.Count(i => i.IsEnabled);
                FilteredStartupItems.Refresh();
                StatusMessage = $"{item.Name} est maintenant {(targetState ? "activé" : "désactivé")} au démarrage.";
            }
            else
            {
                FilteredStartupItems.Refresh();
                _dialogService?.ShowMessage("Erreur", $"Impossible de modifier l'état de démarrage pour {item.Name}. Des droits administrateur peuvent être requis.", isError: true);
            }
        }
        catch (Exception ex)
        {
            FilteredStartupItems.Refresh();
            _dialogService?.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public Task SetServiceAutomaticAsync(BackgroundServiceItem? service) =>
        ChangeServiceStartupTypeCoreAsync(service, ServiceStartupType.Automatic);

    [RelayCommand]
    public Task SetServiceManualAsync(BackgroundServiceItem? service) =>
        ChangeServiceStartupTypeCoreAsync(service, ServiceStartupType.Manual);

    [RelayCommand]
    public Task SetServiceDisabledAsync(BackgroundServiceItem? service) =>
        ChangeServiceStartupTypeCoreAsync(service, ServiceStartupType.Disabled);

    [RelayCommand]
    public async Task ChangeServiceStartupTypeAsync(object? parameter)
    {
        if (parameter is not object[] args || args.Length < 2) return;
        if (args[0] is not BackgroundServiceItem service || args[1] is not ServiceStartupType newType) return;
        await ChangeServiceStartupTypeCoreAsync(service, newType);
    }

    private async Task ChangeServiceStartupTypeCoreAsync(BackgroundServiceItem? service, ServiceStartupType newType)
    {
        if (service == null) return;

        if (service.IsProtected)
        {
            _dialogService?.ShowMessage("Protection Système", $"Le service {service.ServiceName} est sanctuarisé par le système et ne peut pas être modifié.", isError: true);
            return;
        }

        try
        {
            bool ok = await _startupService.ChangeServiceStartupTypeAsync(service, newType);
            if (ok)
            {
                FilteredServices.Refresh();
                StatusMessage = $"Type de démarrage pour {service.DisplayName} mis à jour : {newType}.";
            }
            else
            {
                _dialogService?.ShowMessage("Erreur d'administration", $"Impossible de modifier le type de démarrage de {service.ServiceName}. Des droits administrateur peuvent être requis.", isError: true);
            }
        }
        catch (Exception ex)
        {
            _dialogService?.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public async Task ToggleServiceStateAsync(BackgroundServiceItem? service)
    {
        if (service == null) return;

        if (service.IsProtected)
        {
            _dialogService?.ShowMessage("Protection Système", $"Le service {service.ServiceName} est essentiel au bon fonctionnement de Windows et ne peut pas être arrêté.", isError: true);
            return;
        }

        try
        {
            if (service.Status == ServiceStatus.Running)
            {
                bool stopped = await _startupService.StopServiceAsync(service);
                if (stopped)
                {
                    RunningServicesCount = Services.Count(s => s.Status == ServiceStatus.Running);
                    FilteredServices.Refresh();
                    StatusMessage = $"Service {service.DisplayName} arrêté avec succès.";
                }
                else
                {
                    _dialogService?.ShowMessage("Arrêt impossible", $"Impossible d'arrêter le service {service.ServiceName}.", isError: true);
                }
            }
            else
            {
                bool started = await _startupService.StartServiceAsync(service);
                if (started)
                {
                    RunningServicesCount = Services.Count(s => s.Status == ServiceStatus.Running);
                    FilteredServices.Refresh();
                    StatusMessage = $"Service {service.DisplayName} démarré avec succès.";
                }
                else
                {
                    _dialogService?.ShowMessage("Démarrage impossible", $"Impossible de démarrer le service {service.ServiceName}.", isError: true);
                }
            }
        }
        catch (Exception ex)
        {
            _dialogService?.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }

    [RelayCommand]
    public async Task ToggleScheduledTaskAsync(ScheduledTaskItem? task)
    {
        if (task == null) return;

        if (task.IsProtected)
        {
            _dialogService?.ShowMessage("Protection Système", $"La tâche {task.TaskName} est une tâche système Windows sanctuarisée et ne peut pas être modifiée.", isError: true);
            return;
        }

        try
        {
            bool targetState = !task.IsEnabled;
            bool ok = await _startupService.ToggleScheduledTaskAsync(task, targetState);
            if (ok)
            {
                EnabledTasksCount = ScheduledTasks.Count(t => t.IsEnabled);
                FilteredScheduledTasks.Refresh();
                StatusMessage = $"Tâche {task.TaskName} {(targetState ? "activée" : "suspendue")} avec succès.";
            }
            else
            {
                FilteredScheduledTasks.Refresh();
                _dialogService?.ShowMessage("Erreur", $"Impossible de modifier la tâche planifiée {task.TaskName}. Des privilèges élevés peuvent être requis.", isError: true);
            }
        }
        catch (Exception ex)
        {
            FilteredScheduledTasks.Refresh();
            _dialogService?.ShowMessage("Erreur", ex.Message, isError: true);
        }
    }
}
