using System.Collections.ObjectModel;
using System.IO;
using Application.Core;
using Application.Core.Localization;
using Application.Core.Models;
using Application.Core.Services;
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
    Packages,
    Snapshot,
    Residuals,
    Dependencies,
    SecurityAudit,
    DiskOptimization,
    StartupAndServices,
    AppHealth,
    History,
    AiAssistant,
    Settings
}

public partial class MainViewModel : ObservableObject
{
    private readonly ISoftwareScanner _scanner;
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;
    private readonly Application.Analysis.Size.DiskSizeCalculator _sizeCalculator;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _sizeMeasureCts;

    [ObservableProperty]
    private MainNavigationTab _currentTab = MainNavigationTab.SoftwareList;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = Loc.Get("Vm_Ready");

    // Statistiques principales exigées
    [ObservableProperty]
    private int _totalDetectedCount;

    [ObservableProperty]
    private string _totalDiskSpaceFormatted = Loc.Get("Vm_Calculating");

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
    public PackageStoreViewModel PackageStoreVm { get; }
    public InstallationMonitorViewModel InstallationMonitorVm { get; }
    public ResidualsViewModel ResidualsVm { get; }
    public DependencyGraphViewModel DependencyGraphVm { get; }
    public SecurityAuditViewModel SecurityAuditVm { get; }
    public DiskOptimizationViewModel DiskOptimizationVm { get; }
    public StartupAndServicesViewModel StartupVm { get; }
    public AppHealthViewModel AppHealthVm { get; }
    public HistoryViewModel HistoryVm { get; }
    public AiAssistantViewModel AiAssistantVm { get; }
    public SettingsViewModel SettingsVm { get; }

    public MainViewModel(
        ISoftwareScanner scanner,
        ISoftwareStorage storage,
        IDialogService dialogService,
        Application.Analysis.Size.DiskSizeCalculator sizeCalculator,
        SoftwareListViewModel softwareListVm,
        SmartCleanupViewModel smartCleanupVm,
        DevToolsViewModel devToolsVm,
        PackageStoreViewModel packageStoreVm,
        InstallationMonitorViewModel installationMonitorVm,
        ResidualsViewModel residualsVm,
        DependencyGraphViewModel dependencyGraphVm,
        SecurityAuditViewModel securityAuditVm,
        DiskOptimizationViewModel diskOptimizationVm,
        StartupAndServicesViewModel startupVm,
        AppHealthViewModel appHealthVm,
        HistoryViewModel historyVm,
        AiAssistantViewModel aiAssistantVm,
        SettingsViewModel settingsVm)
    {
        _scanner = scanner;
        _storage = storage;
        _dialogService = dialogService;
        _sizeCalculator = sizeCalculator;

        SoftwareListVm = softwareListVm;
        SmartCleanupVm = smartCleanupVm;
        DevToolsVm = devToolsVm;
        PackageStoreVm = packageStoreVm;
        InstallationMonitorVm = installationMonitorVm;
        ResidualsVm = residualsVm;
        DependencyGraphVm = dependencyGraphVm;
        SecurityAuditVm = securityAuditVm;
        DiskOptimizationVm = diskOptimizationVm;
        StartupVm = startupVm;
        AppHealthVm = appHealthVm;
        HistoryVm = historyVm;
        AiAssistantVm = aiAssistantVm;
        SettingsVm = settingsVm;

        // Le voyant IA suit la configuration ; un clic dessus ouvre les paramètres.
        AiAssistantVm.OpenSettingsRequested += () => CurrentTab = MainNavigationTab.Settings;
        SettingsVm.AiSettingsApplied += AiAssistantVm.RefreshProviderBadge;

        // Lorsque l'utilisateur clique sur "Demander à l'Agent IA" dans la liste
        SoftwareListVm.RequestAiConsultation += software =>
        {
            CurrentTab = MainNavigationTab.AiAssistant;
            _ = AiAssistantVm.SelectSoftware(software);
        };

        // Synchroniser les mises à jour détectées depuis PackageStoreVm vers la liste principale et les KPIs
        PackageStoreVm.UpdatesChecked += ApplyPackageUpdates;
    }

    private void ApplyPackageUpdates(IReadOnlyList<Application.Analysis.Packages.PackageUpdateItem> updates)
    {
        var byPackageId = updates
            .Where(u => !string.IsNullOrWhiteSpace(u.PackageId))
            .GroupBy(u => u.PackageId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().AvailableVersion, StringComparer.OrdinalIgnoreCase);

        var byName = updates
            .Where(u => !string.IsNullOrWhiteSpace(u.SoftwareName))
            .GroupBy(u => u.SoftwareName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().AvailableVersion, StringComparer.OrdinalIgnoreCase);

        foreach (var sw in SoftwareListVm.AllSoftware)
        {
            string? newVersion = null;
            if (!string.IsNullOrWhiteSpace(sw.PackageId) && byPackageId.TryGetValue(sw.PackageId, out var vById))
                newVersion = vById;
            else if (byName.TryGetValue(sw.Name, out var vByName))
                newVersion = vByName;

            sw.AvailableVersion = newVersion;
        }

        SoftwareListVm.ApplyFiltersAndSort();
        UpdateGlobalStats(SoftwareListVm.AllSoftware.ToList());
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
            else if (tab == MainNavigationTab.Snapshot)
            {
                _ = InstallationMonitorVm.LoadDataAsync();
            }
            else if (tab == MainNavigationTab.Packages)
            {
                _ = PackageStoreVm.InitializeAsync();
            }
            else if (tab == MainNavigationTab.Dependencies)
            {
                DependencyGraphVm.RefreshGraph();
            }
            else if (tab == MainNavigationTab.SecurityAudit)
            {
                SecurityAuditVm.LoadInitialSoftware(SoftwareListVm.AllSoftware);
            }
            else if (tab == MainNavigationTab.DiskOptimization)
            {
                DiskOptimizationVm.LoadFromSoftware(SoftwareListVm.AllSoftware);
            }
            else if (tab == MainNavigationTab.StartupAndServices)
            {
                StartupVm.LoadFromSoftware(SoftwareListVm.AllSoftware);
                _ = StartupVm.LoadAllAsync();
            }
            else if (tab == MainNavigationTab.AppHealth)
            {
                AppHealthVm.LoadFromSoftware(SoftwareListVm.AllSoftware);
                _ = AppHealthVm.LoadAllAsync();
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
            PackageStoreVm.LoadFromSoftware(enriched);
            DependencyGraphVm.LoadFromSoftware(enriched);
            SecurityAuditVm.LoadInitialSoftware(enriched);
            DiskOptimizationVm.LoadFromSoftware(enriched);
            StartupVm.LoadFromSoftware(enriched);
            AppHealthVm.LoadFromSoftware(enriched);

            // Calculer les statistiques globales
            UpdateGlobalStats(enriched);

            // Démarrer la détection automatique de la taille mesurée pour les logiciels avec dossier identifié
            _sizeMeasureCts?.Cancel();
            _sizeMeasureCts?.Dispose();
            _sizeMeasureCts = new CancellationTokenSource();
            _ = AutoMeasureSizesAsync(enriched, _sizeMeasureCts.Token);

            // Enregistrer dans l'historique (espace consolidé sans double comptage)
            long totalBytes = NtfsDiskMetrics.ConsolidateSoftwareTotalBytes(enriched);
            await _storage.AddScanHistoryAsync(new ScanHistoryRecord
            {
                SoftwareCount = enriched.Count,
                TotalEstimatedBytes = totalBytes,
                DevToolCount = DevToolsCount
            }, _scanCts.Token);

            StatusMessage = Loc.Format("Vm_ScanCompleted", enriched.Count);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = Loc.Get("Vm_ScanCancelled");
        }
        catch (Exception ex)
        {
            StatusMessage = Loc.Format("Vm_ScanError", ex.Message);
            _dialogService.ShowMessage(Loc.Get("Vm_ScanErrorTitle"), ex.Message, isError: true);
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
            StatusMessage = Loc.Get("Vm_ScanCancelled");
        }
        _sizeMeasureCts?.Cancel();
    }

    private void UpdateGlobalStats(IReadOnlyList<InstalledSoftware> software)
    {
        TotalDetectedCount = software.Count;
        AvailableUpdatesCount = software.Count(s => s.HasUpdate == true);
        SystemAppsCount = software.Count(s => s.IsSystemComponent);
        DevToolsCount = software.Count(s => s.DevTool != DevToolKind.None || s.InstallationKind == InstallationKind.DevTool);
        UnknownSizeCount = software.Count(s => s.EstimatedSizeBytes == null);
        NormalUninstallsCount = software.Count(s => s.HasUninstaller && !s.IsSystemComponent);

        long totalBytes = NtfsDiskMetrics.ConsolidateSoftwareTotalBytes(software);
        TotalDiskSpaceFormatted = totalBytes > 0 ? UninstallPlanner.FormatSize(totalBytes) : "0 o";
    }

    private async Task AutoMeasureSizesAsync(IReadOnlyList<InstalledSoftware> software, CancellationToken ct)
    {
        var toMeasure = software.Where(s =>
            s.MeasuredSizeBytes == null &&
            !string.IsNullOrWhiteSpace(_sizeCalculator.InferInstallLocation(s))).ToList();

        if (toMeasure.Count == 0) return;

        var cacheMap = await _storage.LoadMeasuredSizesCacheAsync(ct);

        foreach (var s in toMeasure)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                var inferredLoc = _sizeCalculator.InferInstallLocation(s);
                var softwareToMeasure = s.InstallLocation == null && inferredLoc != null 
                    ? s with { InstallLocation = inferredLoc } 
                    : s;

                var breakdown = await _sizeCalculator.CalculateAsync(softwareToMeasure, null, ct);
                if (breakdown.MeasuredSizeBytes.HasValue)
                {
                    cacheMap[s.Id] = (breakdown.MeasuredSizeBytes.Value, breakdown.CalculatedAt);

                    int idxAll = -1;
                    for (int idx = 0; idx < SoftwareListVm.AllSoftware.Count; idx++)
                    {
                        if (SoftwareListVm.AllSoftware[idx].Id == s.Id)
                        {
                            idxAll = idx;
                            break;
                        }
                    }

                    var liveSource = idxAll >= 0 ? SoftwareListVm.AllSoftware[idxAll] : s;
                    var updated = liveSource with
                    {
                        InstallLocation = liveSource.InstallLocation ?? inferredLoc,
                        MeasuredSizeBytes = breakdown.MeasuredSizeBytes,
                        CacheSizeBytes = breakdown.CacheSizeBytes,
                        UserDataSizeBytes = breakdown.UserDataSizeBytes,
                        LastMeasuredDate = breakdown.CalculatedAt,
                        AvailableVersion = liveSource.AvailableVersion
                    };

                    if (idxAll >= 0) SoftwareListVm.AllSoftware[idxAll] = updated;

                    int idxFiltered = -1;
                    for (int idx = 0; idx < SoftwareListVm.FilteredSoftware.Count; idx++)
                    {
                        if (SoftwareListVm.FilteredSoftware[idx].Id == s.Id)
                        {
                            idxFiltered = idx;
                            break;
                        }
                    }
                    if (idxFiltered >= 0) SoftwareListVm.FilteredSoftware[idxFiltered] = updated;

                    if (SoftwareListVm.SelectedSoftware?.Id == s.Id)
                    {
                        SoftwareListVm.SelectedSoftware = updated;
                    }

                    UpdateGlobalStats(SoftwareListVm.AllSoftware.ToList());
                }

                await Task.Delay(35, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Ignorer et continuer
            }
        }

        try
        {
            await _storage.CacheMeasuredSizesAsync(cacheMap, CancellationToken.None);
        }
        catch { }
    }

    private static bool IsGenericSystemRoot(string path)
    {
        string p = path.TrimEnd('\\', '/').ToLowerInvariant();
        if (p.Length <= 3) return true;
        return p.EndsWith(@"program files") ||
               p.EndsWith(@"program files (x86)") ||
               p.EndsWith(@"windows") ||
               p.EndsWith(@"system32") ||
               p.EndsWith(@"users");
    }
}
