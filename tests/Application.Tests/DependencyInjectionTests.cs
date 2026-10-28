using Application.Core;
using Application.UI;
using Application.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Application.Tests;

public class DependencyInjectionTests
{
    [Fact]
    public void ServiceProvider_ResolvesMainViewModelAndScannerWithoutCircularDependency()
    {
        var services = new ServiceCollection();
        App.ConfigureServices(services);

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        // Vérifier que ISoftwareScanner est résolu sans circularité
        var scanner = provider.GetService<ISoftwareScanner>();
        Assert.NotNull(scanner);

        // Vérifier que MainViewModel est résolu avec tous ses enfants
        var mainVm = provider.GetService<MainViewModel>();
        Assert.NotNull(mainVm);
        Assert.NotNull(mainVm.SoftwareListVm);
        Assert.NotNull(mainVm.SmartCleanupVm);
        Assert.NotNull(mainVm.DevToolsVm);
        Assert.NotNull(mainVm.InstallationMonitorVm);
        Assert.NotNull(mainVm.ResidualsVm);
        Assert.NotNull(mainVm.HistoryVm);
        Assert.NotNull(mainVm.AiAssistantVm);
        Assert.NotNull(mainVm.DiskOptimizationVm);
        Assert.NotNull(mainVm.SettingsVm);

        // Services d'optimisation disque
        Assert.NotNull(provider.GetService<Application.Analysis.Duplicates.IDuplicateFinderService>());
        Assert.NotNull(provider.GetService<Application.Analysis.Compression.IFolderCompressionService>());
    }
}
