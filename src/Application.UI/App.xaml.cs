using System.Windows;
using Application.Analysis.Cleanup;
using Application.Analysis.Compression;
using Application.Analysis.Dependencies;
using Application.Analysis.Duplicates;
using Application.Analysis.Packages;
using Application.Analysis.Recovery;
using Application.Analysis.Residuals;
using Application.Analysis.Size;
using Application.Analysis.Snapshots;
using Application.Core;
using Application.Core.Services;
using Application.Core.Updates;
using Application.Scanner;
using Application.Security;
using Application.Storage;
using Application.UI.Converters;
using Application.UI.Services;
using Application.UI.ViewModels;
using Application.UI.Views;
using Application.Uninstaller;
using Microsoft.Extensions.DependencyInjection;

namespace Application.UI;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (s, args) =>
        {
            var innerMsg = args.Exception.InnerException != null
                ? $"\n\nDétail sous-jacent : {args.Exception.InnerException.Message}"
                : "";

            MessageBox.Show(
                $"Une erreur inattendue est survenue :\n\n{args.Exception.Message}{innerMsg}\n\n{args.Exception.StackTrace}",
                "SoftwareManager — Erreur",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        var services = new ServiceCollection();
        ConfigureServices(services);

        _serviceProvider = services.BuildServiceProvider();

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        mainWindow.Show();
    }

    public static void ConfigureServices(IServiceCollection services)
    {
        // Sécurité
        services.AddSingleton(PathGuard.CreateDefault());

        // Stockage
        services.AddSingleton<ISoftwareStorage, JsonFileSoftwareStorage>();

        // Services UI, Confirmation & Extraction d'icônes
        services.AddSingleton<WpfDialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<WpfDialogService>());
        services.AddSingleton<IConfirmationService>(sp => sp.GetRequiredService<WpfDialogService>());

        var iconService = new IconExtractorService();
        services.AddSingleton<IIconExtractorService>(iconService);
        SoftwareToIconConverter.Initialize(iconService);

        // Process Runner & Désinstallation
        services.AddSingleton<IProcessRunner, WindowsProcessRunner>();
        services.AddSingleton(sp => new UninstallPlanner());
        services.AddSingleton(sp => new UninstallExecutor(
            sp.GetRequiredService<IProcessRunner>(),
            sp.GetRequiredService<IConfirmationService>(),
            sp.GetRequiredService<PathGuard>()));
        services.AddSingleton<IOrphanSoftwareCleaner, OrphanSoftwareCleaner>();

        // Analyse, Taille, Caches & Gestionnaires de paquets (Version 1.6)
        services.AddSingleton(sp => new DiskSizeCalculator(sp.GetRequiredService<PathGuard>()));
        services.AddSingleton(sp => new ResidualAnalyzer(sp.GetRequiredService<PathGuard>()));
        services.AddSingleton(sp => new CleanupAnalyzer());
        services.AddSingleton(sp => new Application.Analysis.Disk.DiskSpaceAnalyzer(sp.GetRequiredService<PathGuard>()));
        services.AddSingleton(sp => new Application.Analysis.Caches.DevCacheCleaner(sp.GetRequiredService<PathGuard>()));
        services.AddSingleton<IPackageManagerService, PackageManagerService>();

        // Instantanés & Moniteur d'Installation (Version 1.4)
        services.AddSingleton(sp => new SnapshotEngine(sp.GetRequiredService<PathGuard>()));
        services.AddSingleton(sp => new InstallationMonitorService(sp.GetRequiredService<SnapshotEngine>()));

        // Scanner composite instancié explicitement pour éviter toute dépendance circulaire avec IEnumerable<ISoftwareScanner>
        services.AddSingleton<ISoftwareScanner>(sp => new CompositeSoftwareScanner(new ISoftwareScanner[]
        {
            new RegistrySoftwareScanner(),
            new AppxSoftwareScanner(),
            new DevToolsScanner(),
            new PackageManagerScanner(),
            new PortableSoftwareScanner()
        }));

        // Dépendances et Récupération (Version 1.7)
        services.AddSingleton<IDependencyGraphService, DependencyGraphService>();
        services.AddSingleton<IRecoveryService, RecoveryService>();

        // Sécurité Authenticode, Empreintes & Réputation (Version 1.8)
        services.AddSingleton<Application.Security.Signatures.IAuthenticodeVerifier, Application.Security.Signatures.AuthenticodeVerifier>();
        services.AddSingleton<Application.Security.Reputation.IFileHashCalculator, Application.Security.Reputation.FileHashCalculator>();
        services.AddSingleton<Application.Security.Reputation.IVirusTotalClient, Application.Security.Reputation.VirusTotalClient>();
        services.AddSingleton<Application.Security.Pua.IPuaDetector, Application.Security.Pua.PuaDetector>();
        services.AddSingleton<Application.Analysis.Security.ISoftwareSecurityService, Application.Analysis.Security.SoftwareSecurityService>();

        // Optimisation Disque : Doublons & Compression NTFS / CompactOS (Version 1.9)
        services.AddSingleton<IDuplicateFinderService, DuplicateFinderService>();
        services.AddSingleton<IFolderCompressionService, FolderCompressionService>();
        services.AddSingleton<DiskOptimizationViewModel>();

        // Gestionnaire de démarrage, Services & Tâches (Version 1.10)
        services.AddSingleton<Application.Analysis.Startup.IStartupManagerService, Application.Analysis.Startup.StartupManagerService>();
        services.AddSingleton<StartupAndServicesViewModel>();

        // Santé des applications, Processus actifs & Diagnostic des verrous (Version 1.11)
        services.AddSingleton<Application.Analysis.Health.IRestartManagerService, Application.Analysis.Health.RestartManagerService>();
        services.AddSingleton<Application.Analysis.Health.IApplicationHealthService, Application.Analysis.Health.ApplicationHealthService>();
        services.AddSingleton<AppHealthViewModel>();

        // ViewModels
        services.AddSingleton<SoftwareListViewModel>(sp => new SoftwareListViewModel(
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<DiskSizeCalculator>(),
            sp.GetRequiredService<UninstallPlanner>(),
            sp.GetRequiredService<UninstallExecutor>(),
            sp.GetRequiredService<ResidualAnalyzer>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            () => sp.GetRequiredService<MainViewModel>().ScanAllCommand.ExecuteAsync(null),
            sp.GetRequiredService<IOrphanSoftwareCleaner>(),
            sp.GetRequiredService<Application.Analysis.Security.ISoftwareSecurityService>(),
            sp.GetRequiredService<ResidualsViewModel>(),
            sp.GetRequiredService<IRecoveryService>(),
            () => sp.GetRequiredService<MainViewModel>().CurrentTab = MainNavigationTab.Residuals));

        services.AddSingleton<SmartCleanupViewModel>(sp => new SmartCleanupViewModel(
            sp.GetRequiredService<CleanupAnalyzer>(),
            sp.GetRequiredService<UninstallPlanner>(),
            sp.GetRequiredService<UninstallExecutor>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            sp.GetRequiredService<Application.Analysis.Disk.DiskSpaceAnalyzer>(),
            () => sp.GetRequiredService<MainViewModel>().ScanAllCommand.ExecuteAsync(null)));

        // Assistant IA
        services.AddSingleton<IAiSoftwareAssistant, Application.Core.Services.AiSoftwareAssistant>();

        services.AddSingleton(sp => new DevToolsViewModel(
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<Application.Analysis.Caches.DevCacheCleaner>(),
            sp.GetRequiredService<IAiSoftwareAssistant>()));

        services.AddSingleton<AiAssistantViewModel>(sp => new AiAssistantViewModel(
            sp.GetRequiredService<IAiSoftwareAssistant>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<UninstallExecutor>()));

        services.AddSingleton<ResidualsViewModel>(sp => new ResidualsViewModel(
            sp.GetRequiredService<ResidualAnalyzer>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<IRecoveryService>()));
        services.AddSingleton<PackageStoreViewModel>(sp => new PackageStoreViewModel(
            sp.GetRequiredService<IPackageManagerService>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            sp.GetRequiredService<IDialogService>()));
        services.AddSingleton<InstallationMonitorViewModel>(sp => new InstallationMonitorViewModel(
            sp.GetRequiredService<SnapshotEngine>(),
            sp.GetRequiredService<InstallationMonitorService>(),
            sp.GetRequiredService<IDialogService>()));
        services.AddSingleton<DependencyGraphViewModel>(sp => new DependencyGraphViewModel(
            sp.GetRequiredService<IDependencyGraphService>(),
            sp.GetRequiredService<IDialogService>()));
        services.AddSingleton<SecurityAuditViewModel>(sp => new SecurityAuditViewModel(
            sp.GetRequiredService<Application.Analysis.Security.ISoftwareSecurityService>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            sp.GetRequiredService<IDialogService>()));
        services.AddSingleton<HistoryViewModel>(sp => new HistoryViewModel(
            sp.GetRequiredService<ISoftwareStorage>(),
            sp.GetRequiredService<IRecoveryService>(),
            sp.GetRequiredService<IDialogService>()));
        // Mises à jour applicatives GitHub (Stable / Nightly)
        services.AddSingleton<IAppUpdateService>(_ => new GitHubAppUpdateService());

        services.AddSingleton<SettingsViewModel>(sp => new SettingsViewModel(
            sp.GetRequiredService<ISoftwareStorage>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<IAiSoftwareAssistant>(),
            sp.GetRequiredService<IAppUpdateService>()));

        services.AddSingleton<MainViewModel>();

        // Fenêtre principale
        services.AddSingleton<MainWindow>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
