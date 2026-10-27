using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Application.Analysis.Dependencies;
using Application.Analysis.Recovery;
using Application.Core.Models;
using Xunit;

namespace Application.Tests;

public class DependencyAndRecoveryTests
{
    private static InstalledSoftware CreateSoftware(
        string id,
        string name,
        string? version = "1.0",
        DevToolKind devTool = DevToolKind.None,
        bool isSystem = false,
        string? installLoc = @"C:\Program Files\App")
    {
        var sw = T.Sw(
            name: name,
            version: version,
            location: installLoc,
            system: isSystem);

        return sw with
        {
            Id = id,
            DevTool = devTool != DevToolKind.None ? devTool : sw.DevTool
        };
    }

    [Fact]
    public void DependencyGraph_IdentifiesSharedVisualCRuntime_AndProtectsEvenWithoutExplicitConsumer()
    {
        var service = new DependencyGraphService();

        var vcRedist = CreateSoftware(
            "vc2015_x64",
            "Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.38.33130",
            "14.38.33130",
            installLoc: @"C:\Windows\System32");

        var graph = service.BuildDependencyGraph(new[] { vcRedist });

        Assert.Single(graph);
        var profile = graph[0];

        Assert.True(profile.IsSharedComponent);
        Assert.Contains("Composant partagé critique", profile.ComponentRole);

        // Règle d'or : Ne jamais conclure qu'un composant n'est pas utilisé simplement parce qu'aucune relation n'a été détectée
        Assert.Contains(profile.Dependencies, d => d.IsCriticalShared && d.Certainty == DependencyCertainty.Possible);
    }

    [Fact]
    public void DependencyGraph_ConnectsConsumersToVisualCAndDotNet()
    {
        var service = new DependencyGraphService();

        var vcRedist = CreateSoftware(
            "vc2015",
            "Microsoft Visual C++ 2015-2022 Redistributable (x64)",
            "14.38.33130");

        var dotNetDesktop = CreateSoftware(
            "dotnetdesktop",
            "Microsoft Windows Desktop Runtime - 10.0.0 (x64)",
            "10.0.0");

        var vlc = CreateSoftware("vlc", "VLC media player", "3.0.21");
        var powertoys = CreateSoftware("powertoys", "PowerToys (Preview)", "0.85.0");

        var graph = service.BuildDependencyGraph(new[] { vcRedist, dotNetDesktop, vlc, powertoys });

        var vlcProfile = graph.First(p => p.Software.Id == "vlc");
        var ptProfile = graph.First(p => p.Software.Id == "powertoys");

        // VLC dépend de Visual C++
        Assert.Contains(vlcProfile.Dependencies, d => d.TargetKind == "Visual C++ Runtime");

        // PowerToys dépend de .NET Desktop Runtime
        Assert.Contains(ptProfile.Dependencies, d => d.TargetKind == ".NET Runtime");

        // Le profil de Visual C++ liste VLC comme dépendant
        var vcProfile = graph.First(p => p.Software.Id == "vc2015");
        Assert.Contains("VLC media player", vcProfile.Dependents);
    }

    [Fact]
    public void DevRuntimes_DifferentiatesDotNetSdk_Framework_AndCore()
    {
        var service = new DependencyGraphService();

        var sdk8 = CreateSoftware("sdk8", "Microsoft .NET SDK 8.0.404 (x64)", "8.0.404", DevToolKind.DotNetSdk, installLoc: @"C:\Program Files\dotnet\sdk\8.0.404");
        var sdk10 = CreateSoftware("sdk10", "Microsoft .NET SDK 10.0.103 (x64)", "10.0.103", DevToolKind.DotNetSdk, installLoc: @"C:\Program Files\dotnet\sdk\10.0.103");
        var runtime10 = CreateSoftware("rt10", "Microsoft .NET Runtime - 10.0.0 (x64)", "10.0.0", DevToolKind.DotNetRuntime);

        var runtimes = service.GetDevRuntimesSideBySide(new[] { sdk8, sdk10, runtime10 });

        Assert.Equal(3, runtimes.Count);

        var sdkEntries = runtimes.Where(r => r.Category.Contains("SDK")).ToList();
        Assert.Equal(2, sdkEntries.Count);

        // Emplacements séparés
        Assert.NotEqual(sdkEntries[0].InstallPath, sdkEntries[1].InstallPath);

        // Une version est active / récente, l'autre side-by-side
        Assert.Contains(sdkEntries, e => e.IsActiveVersion);
    }

    [Fact]
    public async Task RecoveryService_RecordsAndLoadsOperations()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SmRecoveryTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var recovery = new RecoveryService(tempDir);

            var record = new RecoveryOperationRecord(
                Id: Guid.NewGuid().ToString(),
                Timestamp: DateTime.UtcNow,
                OperationKind: RecoveryOperationKind.OrphanRegistryClean,
                TargetName: "Clé orpheline Winamp",
                TargetDetails: @"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\Winamp",
                BackupFilePath: Path.Combine(tempDir, "backup.reg"),
                IsReversible: true,
                ReinstallCommand: "winget install Nullsoft.Winamp",
                OfficialWebsiteUrl: "https://www.winamp.com",
                RecoveryInstructions: "Double-cliquez sur le fichier .reg ou utilisez le bouton Restaurer pour réimporter la clé dans le Registre Windows.",
                SafetyNotice: "La restauration de la clé rétablit l'inscription système sans altérer les autres logiciels.");

            await recovery.RecordOperationAsync(record);

            var history = await recovery.GetRecoveryHistoryAsync();
            Assert.Single(history);
            Assert.Equal("Clé orpheline Winamp", history[0].TargetName);
            Assert.True(history[0].IsReversible);
            Assert.True(history[0].HasReinstallCommand);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
