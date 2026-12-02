using Application.Core.Models;
using Application.Uninstaller;
using Xunit;

namespace Application.Tests;

public class PlannerAndExecutorTests
{
    [Fact]
    public void Planner_PlansAppxUninstallation()
    {
        var planner = new UninstallPlanner();
        var software = new InstalledSoftware
        {
            Id = "Appx:Package_1.0",
            Name = "Calculator Test",
            PackageFullName = "Microsoft.WindowsCalculator_10.0_x64__8wekyb3d8bbwe",
            InstallationKind = InstallationKind.Appx
        };

        var plan = planner.PlanSoftware(new[] { software }, dryRun: false);

        Assert.Single(plan.Operations);
        var op = plan.Operations[0];
        Assert.Equal(OperationKind.RemoveAppxPackage, op.Kind);
        Assert.Equal("powershell.exe", op.FileName);
        Assert.Contains("Remove-AppxPackage -Package 'Microsoft.WindowsCalculator_10.0_x64__8wekyb3d8bbwe'", op.Arguments);
    }

    [Fact]
    public void Planner_PlansWingetUninstallation()
    {
        var planner = new UninstallPlanner();
        var software = new InstalledSoftware
        {
            Id = "Winget:Git.Git",
            Name = "Git",
            PackageId = "Git.Git",
            InstallationKind = InstallationKind.Winget
        };

        var plan = planner.PlanSoftware(new[] { software }, dryRun: false);

        Assert.Single(plan.Operations);
        var op = plan.Operations[0];
        Assert.Equal(OperationKind.RunPackageManager, op.Kind);
        Assert.EndsWith("winget.exe", op.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("uninstall --id", op.Arguments);
        Assert.Contains("Git.Git", op.Arguments);
    }

    [Fact]
    public void Planner_PlansPortableAppDeletion()
    {
        var planner = new UninstallPlanner();
        var software = new InstalledSoftware
        {
            Id = "Portable:C:\\Tools\\App",
            Name = "Portable App",
            InstallLocation = @"C:\Tools\App",
            InstallationKind = InstallationKind.Portable
        };

        var plan = planner.PlanSoftware(new[] { software }, dryRun: false);

        Assert.Single(plan.Operations);
        var op = plan.Operations[0];
        Assert.Equal(OperationKind.DeletePortableFolder, op.Kind);
        Assert.Equal(@"C:\Tools\App", op.TargetFolderPath);
    }

    [Fact]
    public void Planner_ProtectsSystemComponentsFromDirectUninstall()
    {
        var planner = new UninstallPlanner();
        var software = new InstalledSoftware
        {
            Id = "Sys:Edge",
            Name = "Microsoft Edge Core",
            IsSystemComponent = true,
            UninstallString = "unins.exe"
        };

        var plan = planner.PlanSoftware(new[] { software }, dryRun: false);

        Assert.Empty(plan.Operations);
        Assert.Single(plan.Skipped);
        Assert.Contains("protégé", plan.Skipped[0].Reason);
    }
}
