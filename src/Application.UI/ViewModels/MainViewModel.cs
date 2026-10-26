using System.Collections.ObjectModel;
using Application.Core;
using Application.Core.Models;
using Application.Scanner;
using Application.Storage;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public enum MainNavigationTab
{
    SoftwareList,
    SmartCleanup,
    DevTools,
    Residuals,
    History,
    AiAssistant,
    Settings
}

public partial class MainViewModel : ObservableObject
{
    private readonly ISoftwareScanner _scanner;
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;
    private CancellationTokenSource? _scanCts;

    [ObservableProperty]
    private MainNavigationTab _currentTab = MainNavigationTab.SoftwareList;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Prêt.";

    // Statistiques principales exigées
    [ObservableProperty]
    private int _totalDetectedCount;

    [ObservableProperty]
    private string _totalDiskSpaceFormatted = "Calcul en cours…";

    [ObservableProperty]
    private int _availableUpdatesCount;

    [ObservableProperty]
    private int _systemAppsCount;

    [ObservableProperty]
    private int _devToolsCount;

    [ObservableProperty]
    private int _unknownSizeCount;

    [ObservableProperty]
    private int _normalUninstallsCount;

    // ViewModels enfants
    public SoftwareListViewModel SoftwareListVm { get; }
    public SmartCleanupViewModel SmartCleanupVm { get; }
    public DevToolsViewModel DevToolsVm { get; }
    public ResidualsViewModel ResidualsVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public AiAssistantViewModel AiAssistantVm { get; }
    public SettingsViewModel SettingsVm { get; }

    public MainViewModel(
        ISoftwareScanner scanner,
        ISoftwareStorage storage,
        IDialogService dialogService,
        SoftwareListViewModel softwareListVm,
        SmartCleanupViewModel smartCleanupVm,
        DevToolsViewModel devToolsVm,
        ResidualsViewModel residualsVm,
        HistoryViewModel historyVm,
        AiAssistantViewModel aiAssistantVm,
        SettingsViewModel settingsVm)
    {
        _scanner = scanner;
        _storage = storage;
        _dialogService = dialogService;

        SoftwareListVm = softwareListVm;
        SmartCleanupVm = smartCleanupVm;
        DevToolsVm = devToolsVm;
        ResidualsVm = residualsVm;
        HistoryVm = historyVm;
        AiAssistantVm = aiAssistantVm;
        SettingsVm = settingsVm;

        // Lorsque l'utilisateur clique sur "Demander à l'Agent IA" dans la liste
        SoftwareListVm.RequestAiConsultation += software =>
        {
            CurrentTab = MainNavigationTab.AiAssistant;
            _ = AiAssistantVm.SelectSoftware(software);
        };
    }

    [RelayCommand]
    public void Navigate(string tabName)
    {
        if (Enum.TryParse<MainNavigationTab>(tabName, out var tab))
        {
            CurrentTab = tab;
            if (tab == MainNavigationTab.History)
            {
                _ = HistoryVm.RefreshLogsAsync();
            }
        }
    }

    [RelayCommand]
    public async Task ScanAllAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        StatusMessage = "Démarrage de l'analyse complète du système…";
        _scanCts = new CancellationTokenSource();

        try
        {
            var progress = new Progress<string>(msg => StatusMessage = msg);
            var software = await _scanner.ScanAsync(progress, _scanCts.Token);

            // Charger le cache des tailles mesurées
            var sizeCache = await _storage.LoadMeasuredSizesCacheAsync(_scanCts.Token);
            var enriched = new List<InstalledSoftware>();

            foreach (var s in software)
            {
                if (sizeCache.TryGetValue(s.Id, out var cached))
                {
                    enriched.Add(s with
                    {
                        MeasuredSizeBytes = cached.SizeBytes,
                        LastMeasuredDate = cached.MeasuredAt
                    });
                }
                else
                {
                    enriched.Add(s);
                }
            }

            // Mettre à jour les ViewModels
            SoftwareListVm.LoadSoftware(enriched);
            SmartCleanupVm.LoadFromSoftware(enriched);
            DevToolsVm.LoadFromSoftware(enriched);
            AiAssistantVm.LoadSoftware(enriched);

            // Calculer les statistiques globales
            UpdateGlobalStats(enriched);

            // Enregistrer dans l'historique
            long totalBytes = enriched.Sum(x => x.TotalEstimatedSpaceBytes ?? x.EstimatedSizeBytes ?? 0);
            await _storage.AddScanHistoryAsync(new ScanHistoryRecord
            {
                SoftwareCount = enriched.Count,
                TotalEstimatedBytes = totalBytes,
                DevToolCount = DevToolsCount
            }, _scanCts.Token);

            StatusMessage = $"Analyse terminée : {enriched.Count} logiciels détectés.";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Analyse annulée par l'utilisateur.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Erreur lors de l'analyse : {ex.Message}";
            _dialogService.ShowMessage("Erreur d'analyse", ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
            _scanCts = null;
        }
    }

    [RelayCommand]
    public void CancelScan()
    {
        if (_scanCts != null && !_scanCts.IsCancellationRequested)
        {
            _scanCts.Cancel();
            StatusMessage = "Annulation demandée…";
        }
    }

    private void UpdateGlobalStats(IReadOnlyList<InstalledSoftware> software)
    {
        TotalDetectedCount = software.Count;
        AvailableUpdatesCount = software.Count(s => s.HasUpdate == true);
        SystemAppsCount = software.Count(s => s.IsSystemComponent);
        DevToolsCount = software.Count(s => s.DevTool != DevToolKind.None || s.InstallationKind == InstallationKind.DevTool);
        UnknownSizeCount = software.Count(s => s.EstimatedSizeBytes == null);
        NormalUninstallsCount = software.Count(s => s.HasUninstaller && !s.IsSystemComponent);

        long totalBytes = software.Sum(s => s.TotalEstimatedSpaceBytes ?? s.EstimatedSizeBytes ?? 0);
        TotalDiskSpaceFormatted = totalBytes > 0 ? UninstallPlanner.FormatSize(totalBytes) : "0 o";
    }
}
