using System.Windows;
using Application.Analysis.Cleanup;
using Application.Analysis.Residuals;
using Application.Analysis.Size;
using Application.Core;
using Application.Scanner;
using Application.Security;
using Application.Storage;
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
            MessageBox.Show(
                $"Une erreur inattendue est survenue :\n\n{args.Exception.Message}\n\n{args.Exception.StackTrace}",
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

    private static void ConfigureServices(IServiceCollection services)
    {
        // Sécurité
        services.AddSingleton(PathGuard.CreateDefault());

        // Stockage
        services.AddSingleton<ISoftwareStorage, JsonFileSoftwareStorage>();

        // Services UI & Confirmation
        services.AddSingleton<WpfDialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<WpfDialogService>());
        services.AddSingleton<IConfirmationService>(sp => sp.GetRequiredService<WpfDialogService>());

        // Process Runner & Désinstallation
        services.AddSingleton<IProcessRunner, WindowsProcessRunner>();
        services.AddSingleton<UninstallPlanner>();
        services.AddSingleton<UninstallExecutor>();

        // Analyse & Taille
        services.AddSingleton<DiskSizeCalculator>();
        services.AddSingleton<ResidualAnalyzer>();
        services.AddSingleton<CleanupAnalyzer>();

        // Scanner composite
        services.AddSingleton<ISoftwareScanner, CompositeSoftwareScanner>();

        // ViewModels
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<SoftwareListViewModel>(sp => new SoftwareListViewModel(
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<DiskSizeCalculator>(),
            sp.GetRequiredService<UninstallPlanner>(),
            sp.GetRequiredService<UninstallExecutor>(),
            sp.GetRequiredService<ResidualAnalyzer>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            () => sp.GetRequiredService<MainViewModel>().ScanAllCommand.ExecuteAsync(null)));

        services.AddSingleton<SmartCleanupViewModel>(sp => new SmartCleanupViewModel(
            sp.GetRequiredService<CleanupAnalyzer>(),
            sp.GetRequiredService<UninstallPlanner>(),
            sp.GetRequiredService<UninstallExecutor>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<ISoftwareStorage>(),
            () => sp.GetRequiredService<MainViewModel>().ScanAllCommand.ExecuteAsync(null)));

        services.AddSingleton<DevToolsViewModel>();
        services.AddSingleton<ResidualsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<SettingsViewModel>();

        // Vues
        services.AddSingleton<MainWindow>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
