using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Startup;
using Application.Core.Models;
using Application.UI.ViewModels;
using Xunit;

namespace Application.Tests;

public class StartupManagerTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --autostart", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\agent.exe -silent", "C:\\Tools\\agent.exe")]
    [InlineData("\"C:\\Users\\User\\AppData\\Local\\Discord\\Update.exe\" --processStart Discord.exe", "C:\\Users\\User\\AppData\\Local\\Discord\\Update.exe")]
    [InlineData("C:\\Windows\\system32\\cmd.exe", "C:\\Windows\\system32\\cmd.exe")]
    public void ExtractExecutablePath_ExtractsCorrectPath(string commandLine, string expected)
    {
        string actual = StartupManagerService.ExtractExecutablePath(commandLine);
        Assert.Equal(expected, actual, ignoreCase: true);
    }

    [Fact]
    public async Task ProtectedService_ThrowsWhenAttemptingToChangeStartupType()
    {
        var service = new StartupManagerService();
        var protectedService = new BackgroundServiceItem
        {
            ServiceName = "WinDefend",
            DisplayName = "Service antivirus Microsoft Defender",
            IsProtected = true,
            StartupType = ServiceStartupType.Automatic
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ChangeServiceStartupTypeAsync(protectedService, ServiceStartupType.Disabled));
    }

    [Fact]
    public async Task ProtectedService_ThrowsWhenAttemptingToStop()
    {
        var service = new StartupManagerService();
        var protectedService = new BackgroundServiceItem
        {
            ServiceName = "RpcSs",
            DisplayName = "Mappeur de point de terminaison RPC",
            IsProtected = true,
            Status = ServiceStatus.Running
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.StopServiceAsync(protectedService));
    }

    [Fact]
    public async Task ProtectedTask_ThrowsWhenAttemptingToToggle()
    {
        var service = new StartupManagerService();
        var protectedTask = new ScheduledTaskItem
        {
            TaskName = @"\Microsoft\Windows\Defrag\ScheduledDefrag",
            IsProtected = true,
            IsEnabled = true
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ToggleScheduledTaskAsync(protectedTask, false));
    }

    [Fact]
    public async Task ViewModel_FiltersStartupItemsCorrectly()
    {
        var mockService = new FakeStartupManagerService();
        var vm = new StartupAndServicesViewModel(mockService);

        await vm.LoadAllAsync();

        Assert.Equal(3, vm.TotalStartupCount);
        Assert.Equal(2, vm.EnabledStartupCount);
        Assert.Equal(1, vm.HighImpactStartupCount);

        // Filter by impact High
        vm.SelectedImpactFilter = "Élevé";
        int countHigh = 0;
        foreach (var item in vm.FilteredStartupItems) countHigh++;
        Assert.Equal(1, countHigh);

        // Filter by search text
        vm.SelectedImpactFilter = "Tous";
        vm.SearchText = "Discord";
        int countDiscord = 0;
        foreach (var item in vm.FilteredStartupItems) countDiscord++;
        Assert.Equal(1, countDiscord);
    }

    [Fact]
    public async Task ViewModel_FiltersServicesCorrectly()
    {
        var mockService = new FakeStartupManagerService();
        var vm = new StartupAndServicesViewModel(mockService);

        await vm.LoadAllAsync();

        Assert.Equal(3, vm.TotalServicesCount);
        Assert.Equal(2, vm.ThirdPartyServicesCount);

        // Default only third party is true
        int countThirdParty = 0;
        foreach (var s in vm.FilteredServices) countThirdParty++;
        Assert.Equal(2, countThirdParty);

        // Uncheck only third party
        vm.OnlyThirdPartyServices = false;
        int countAll = 0;
        foreach (var s in vm.FilteredServices) countAll++;
        Assert.Equal(3, countAll);
    }

    [Fact]
    public void PathStartsWith_EnforcesBoundariesAndSkipsGenericRoots()
    {
        Assert.True(StartupManagerService.PathStartsWith(@"C:\Program Files\Vendor\App\sub\run.exe", @"C:\Program Files\Vendor\App\"));
        Assert.False(StartupManagerService.PathStartsWith(@"C:\Program Files\Vendor\App2\run.exe", @"C:\Program Files\Vendor\App"));
        Assert.False(StartupManagerService.PathStartsWith(@"C:\Program Files\Vendor\App\run.exe", @"C:\Program Files"));
        Assert.False(StartupManagerService.PathStartsWith(@"C:\Windows\System32\svchost.exe", @"C:\"));
    }

    [Theory]
    [InlineData(@"\SystemRoot\System32\svchost.exe -k netsvcs", true)]
    [InlineData(@"System32\spoolsv.exe", true)]
    [InlineData(@"C:\Windows\System32\SecurityHealthService.exe", true)]
    [InlineData(@"C:\Program Files\Discord\Discord.exe", false)]
    public void IsWindowsSystemBinary_DetectsWindowsPathsAccurately(string rawCommand, bool expectedSystem)
    {
        string exe = StartupManagerService.ExtractExecutablePath(rawCommand);
        Assert.Equal(expectedSystem, StartupManagerService.IsWindowsSystemBinary(exe));
    }

    [Fact]
    public void StartupItem_RaisesPropertyChanged_WhenIsEnabledChanges()
    {
        var item = new StartupItem { Name = "Discord", IsEnabled = true };
        var changed = new List<string>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null) changed.Add(e.PropertyName);
        };

        item.IsEnabled = false;
        Assert.Contains(nameof(StartupItem.IsEnabled), changed);
    }

    private class FakeStartupManagerService : IStartupManagerService
    {
        public Task<List<StartupItem>> GetStartupItemsAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<StartupItem>
            {
                new() { Name = "Discord", Impact = StartupImpact.High, IsEnabled = true, Publisher = "Discord Inc." },
                new() { Name = "Spotify", Impact = StartupImpact.Medium, IsEnabled = true, Publisher = "Spotify AB" },
                new() { Name = "CalculatorHelper", Impact = StartupImpact.Low, IsEnabled = false, Publisher = "Helper" }
            });
        }

        public Task<bool> ToggleStartupItemAsync(StartupItem item, bool enable, CancellationToken cancellationToken = default)
        {
            item.IsEnabled = enable;
            return Task.FromResult(true);
        }

        public Task<List<BackgroundServiceItem>> GetBackgroundServicesAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<BackgroundServiceItem>
            {
                new() { ServiceName = "WinDefend", DisplayName = "Windows Defender", IsThirdParty = false, IsProtected = true, Status = ServiceStatus.Running },
                new() { ServiceName = "GoogleUpdater", DisplayName = "Google Update Service", IsThirdParty = true, IsProtected = false, Status = ServiceStatus.Running },
                new() { ServiceName = "SteamService", DisplayName = "Steam Client Service", IsThirdParty = true, IsProtected = false, Status = ServiceStatus.Stopped }
            });
        }

        public Task<bool> ChangeServiceStartupTypeAsync(BackgroundServiceItem service, ServiceStartupType newType, CancellationToken cancellationToken = default)
        {
            service.StartupType = newType;
            return Task.FromResult(true);
        }

        public Task<bool> StartServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default)
        {
            service.Status = ServiceStatus.Running;
            return Task.FromResult(true);
        }

        public Task<bool> StopServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default)
        {
            service.Status = ServiceStatus.Stopped;
            return Task.FromResult(true);
        }

        public Task<List<ScheduledTaskItem>> GetScheduledTasksAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<ScheduledTaskItem>
            {
                new() { TaskName = @"\Microsoft\Windows\Defrag", IsThirdParty = false, IsProtected = true },
                new() { TaskName = @"\GoogleUpdateTaskMachineUA", IsThirdParty = true, IsProtected = false, IsEnabled = true }
            });
        }

        public Task<bool> ToggleScheduledTaskAsync(ScheduledTaskItem task, bool enable, CancellationToken cancellationToken = default)
        {
            task.IsEnabled = enable;
            return Task.FromResult(true);
        }
    }
}
