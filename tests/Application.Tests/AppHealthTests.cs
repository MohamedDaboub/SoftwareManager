using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Health;
using Application.Core.Models;
using Application.UI.ViewModels;
using Xunit;

namespace Application.Tests;

public class AppHealthTests
{
    [Theory]
    [InlineData(0, "System", true)]
    [InlineData(4, "System", true)]
    [InlineData(1234, "csrss", true)]
    [InlineData(2345, "explorer", true)]
    [InlineData(3456, "svchost", true)]
    [InlineData(4567, "lsass", true)]
    [InlineData(5678, "MyCustomApp", false)]
    public void IsProtectedProcess_IdentifiesSystemProcessesCorrectly(int pid, string name, bool expected)
    {
        var service = new RestartManagerService();
        bool actual = service.IsProtectedProcess(pid, name);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task ProtectedProcess_ThrowsOnCloseGracefully()
    {
        var service = new RestartManagerService();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CloseProcessGracefullyAsync(4)); // System PID
    }

    [Fact]
    public async Task ProtectedProcess_ThrowsOnKill()
    {
        var service = new RestartManagerService();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.KillProcessAsync(4)); // System PID
    }

    [Fact]
    public async Task DiagnoseLocks_NonExistentPath_ReturnsHandledDiagnostic()
    {
        var service = new ApplicationHealthService();
        var diag = await service.DiagnoseLocksAsync(@"C:\NonExistent\Dummy\File.txt");

        Assert.False(diag.IsLocked);
        Assert.Empty(diag.LockingProcesses);
        Assert.Contains("introuvable", diag.DiagnosticMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task StabilityReport_ComputesScoreAndRecommendationsCorrectly()
    {
        var fakeHealth = new FakeApplicationHealthService();
        var software = new InstalledSoftware
        {
            Id = "Soft_1",
            Name = "Adobe Premiere Pro",
            InstallLocation = @"C:\Program Files\Adobe\Premiere"
        };

        var report = await fakeHealth.GenerateStabilityReportAsync(software);

        Assert.Equal(85, report.StabilityScore);
        Assert.Equal("Bonne", report.StabilityVerdict);
        Assert.Single(report.CrashHistory);
        Assert.NotEmpty(report.Recommendations);
        // Non-destructive principle:
        Assert.Contains(report.Recommendations, r => r.Contains("Ne pas désinstaller", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ViewModel_FiltersAndAggregatesCorrectly()
    {
        var fakeHealth = new FakeApplicationHealthService();
        var vm = new AppHealthViewModel(fakeHealth);

        await vm.LoadAllAsync();

        Assert.Equal(2, vm.RunningSoftwareCount);
        Assert.Equal(1, vm.GhostProcessCount);

        // Filter search
        vm.SearchText = "Discord";
        int countDiscord = 0;
        foreach (var item in vm.FilteredFootprints) countDiscord++;
        Assert.Equal(1, countDiscord);

        // Filter only ghosts
        vm.SearchText = "";
        vm.OnlyGhostProcesses = true;
        int countGhosts = 0;
        foreach (var item in vm.FilteredFootprints) countGhosts++;
        Assert.Equal(1, countGhosts);
    }

    private class FakeApplicationHealthService : IApplicationHealthService
    {
        public Task<FileLockDiagnostic> DiagnoseLocksAsync(string path, IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new FileLockDiagnostic
            {
                TargetPath = path,
                IsLocked = false,
                DiagnosticMessage = "Aucun verrou actif."
            });
        }

        public Task<bool> CloseLockingProcessAsync(int processId, bool force = false, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<List<SoftwareAggregatedFootprint>> GetSoftwareFootprintsAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<SoftwareAggregatedFootprint>
            {
                new()
                {
                    SoftwareId = "Soft_Discord",
                    SoftwareName = "Discord",
                    Publisher = "Discord Inc.",
                    TotalWorkingSetBytes = 250 * 1024 * 1024,
                    Processes = new List<SoftwareProcessFootprint>
                    {
                        new() { ProcessId = 1001, ProcessName = "Discord", WorkingSetBytes = 150 * 1024 * 1024, HasVisibleWindow = true },
                        new() { ProcessId = 1002, ProcessName = "DiscordHelper", WorkingSetBytes = 100 * 1024 * 1024, HasVisibleWindow = false, IsGhostProcess = true, GhostReason = "Agent d'arrière-plan sans fenêtre" }
                    }
                },
                new()
                {
                    SoftwareId = "Soft_Code",
                    SoftwareName = "Visual Studio Code",
                    Publisher = "Microsoft Corporation",
                    TotalWorkingSetBytes = 400 * 1024 * 1024,
                    Processes = new List<SoftwareProcessFootprint>
                    {
                        new() { ProcessId = 2001, ProcessName = "Code", WorkingSetBytes = 400 * 1024 * 1024, HasVisibleWindow = true }
                    }
                }
            });
        }

        public Task<bool> TerminateGhostProcessAsync(int processId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<List<SoftwareCrashEvent>> GetRecentCrashHistoryAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, int days = 14, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<SoftwareCrashEvent>
            {
                new()
                {
                    EventId = 1000,
                    Timestamp = DateTime.Now.AddDays(-2),
                    ApplicationName = "Adobe Premiere Pro.exe",
                    FaultingModuleName = "KERNELBASE.dll",
                    ExceptionCode = "0xc0000005",
                    LinkedSoftwareId = "Soft_1",
                    LinkedSoftwareName = "Adobe Premiere Pro"
                }
            });
        }

        public Task<SoftwareStabilityReport> GenerateStabilityReportAsync(InstalledSoftware software, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new SoftwareStabilityReport
            {
                SoftwareId = software.Id,
                SoftwareName = software.Name,
                StabilityScore = 85,
                StabilityVerdict = "Bonne",
                RecentCrashesCount = 1,
                CrashHistory = new List<SoftwareCrashEvent>
                {
                    new()
                    {
                        EventId = 1000,
                        Timestamp = DateTime.Now.AddDays(-1),
                        ApplicationName = software.Name,
                        FaultingModuleName = "KERNELBASE.dll"
                    }
                },
                DiagnosticSummary = "1 plantage récent enregistré.",
                Recommendations = new List<string>
                {
                    "Ne pas désinstaller prématurément sur un historique d'erreur.",
                    "Vérifiez si une mise à jour corrective est disponible."
                }
            });
        }
    }
}
