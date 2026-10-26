using Application.Analysis.Cleanup;
using Application.Uninstaller;
using Xunit;

namespace Application.Tests;

public class UninstallerTests
{
    private sealed class FakeRunner : IProcessRunner
    {
        public List<(string File, string Args)> Calls { get; } = new();
        public ProcessRunResult Result { get; set; } = new(true, 0, null);
        public Task<ProcessRunResult> RunAsync(string f, string a, bool w, CancellationToken ct) { Calls.Add((f, a)); return Task.FromResult(Result); }
    }
    private sealed class FakeConfirm : IConfirmationService
    {
        public bool Answer { get; set; }
        public int Asked { get; private set; }
        public Task<bool> ConfirmAsync(UninstallOperation op, CancellationToken ct) { Asked++; return Task.FromResult(Answer); }
    }

    private static CleanupRecommendation Rec(Application.Core.Models.InstalledSoftware s) =>
        new CleanupAnalyzer().Analyze(new[] { s }).Single();

    [Theory]
    [InlineData(@"""C:\Program Files\App\unins000.exe"" /SILENT", @"C:\Program Files\App\unins000.exe", "/SILENT")]
    [InlineData(@"C:\Program Files\App\unins000.exe /SILENT", @"C:\Program Files\App\unins000.exe", "/SILENT")]
    [InlineData(@"MsiExec.exe /I{ABC}", "MsiExec.exe", "/I{ABC}")]
    [InlineData(@"msiexec /x foo.exe", "msiexec", "/x foo.exe")]
    [InlineData(@"C:\x\u.exe", @"C:\x\u.exe", "")]
    public void Parses_commands_without_altering_arguments(string cmd, string file, string args)
    {
        Assert.True(CommandLineParser.TryParse(cmd, out var f, out var a));
        Assert.Equal(file, f);
        Assert.Equal(args, a);
    }

    [Fact]
    public void Protected_items_are_skipped_by_planner()
    {
        var rec = Rec(T.Sw("Microsoft .NET Framework 4.8 SDK"));
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { rec }, dryRun: false);
        Assert.Empty(plan.Operations);
        Assert.Single(plan.Skipped);
    }

    [Fact]
    public void Item_without_uninstaller_is_skipped()
    {
        var rec = Rec(T.Sw("CMake", uninstall: null));
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { rec }, false);
        Assert.Empty(plan.Operations);
    }

    [Fact]
    public void Msi_products_use_msiexec_with_product_code()
    {
        var rec = Rec(T.Sw("CMake", uninstall: "MsiExec.exe /I{11111111-1111-1111-1111-111111111111}", msi: "{11111111-1111-1111-1111-111111111111}"));
        var op = new UninstallPlanner("vs.exe").Plan(new[] { rec }, false).Operations.Single();
        Assert.Equal("msiexec.exe", op.FileName);
        Assert.Equal("/x {11111111-1111-1111-1111-111111111111}", op.Arguments);
    }

    [Fact]
    public void Visual_studio_managed_items_open_the_installer()
    {
        var rec = Rec(T.Sw("Visual Studio Build Tools 2022"));
        var op = new UninstallPlanner(@"C:\vs\vs_installer.exe").Plan(new[] { rec }, false).Operations.Single();
        Assert.Equal(OperationKind.OpenVisualStudioInstaller, op.Kind);
        Assert.Equal(@"C:\vs\vs_installer.exe", op.FileName);
    }

    [Fact]
    public async Task Dry_run_never_starts_a_process_nor_asks_confirmation()
    {
        var rec = Rec(T.Sw("CMake"));
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { rec }, dryRun: true);
        var runner = new FakeRunner(); var confirm = new FakeConfirm { Answer = true };
        var res = await new UninstallExecutor(runner, confirm).ExecuteAsync(plan, CancellationToken.None);
        Assert.Empty(runner.Calls);
        Assert.Equal(0, confirm.Asked);
        Assert.Equal(OperationStatus.Simulated, res.Single().Status);
    }

    [Fact]
    public async Task Declined_confirmation_prevents_execution()
    {
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { Rec(T.Sw("CMake")) }, false);
        var runner = new FakeRunner(); var confirm = new FakeConfirm { Answer = false };
        var res = await new UninstallExecutor(runner, confirm).ExecuteAsync(plan, CancellationToken.None);
        Assert.Empty(runner.Calls);
        Assert.Equal(OperationStatus.DeclinedByUser, res.Single().Status);
    }

    [Theory]
    [InlineData(0, OperationStatus.Succeeded)]
    [InlineData(3010, OperationStatus.SucceededRebootRequired)]
    [InlineData(1603, OperationStatus.Failed)]
    public async Task Maps_exit_codes(int code, OperationStatus expected)
    {
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { Rec(T.Sw("CMake")) }, false);
        var runner = new FakeRunner { Result = new(true, code, null) };
        var res = await new UninstallExecutor(runner, new FakeConfirm { Answer = true }).ExecuteAsync(plan, CancellationToken.None);
        Assert.Single(runner.Calls);
        Assert.Equal(expected, res.Single().Status);
    }

    [Fact]
    public async Task Elevation_refusal_is_reported()
    {
        var plan = new UninstallPlanner("vs.exe").Plan(new[] { Rec(T.Sw("CMake")) }, false);
        var runner = new FakeRunner { Result = new(false, null, "x", ElevationDenied: true) };
        var res = await new UninstallExecutor(runner, new FakeConfirm { Answer = true }).ExecuteAsync(plan, CancellationToken.None);
        Assert.Equal(OperationStatus.ElevationDenied, res.Single().Status);
    }
}
