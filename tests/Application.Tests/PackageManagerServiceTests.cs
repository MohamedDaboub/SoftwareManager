using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Packages;
using Application.Core.Models;
using Xunit;

namespace Application.Tests;

public class PackageManagerServiceTests
{
    private const string SampleWingetSources = @"
Nom         Argument                                      Explicite
-------------------------------------------------------------------
msstore     https://storeedgefd.dsx.mp.microsoft.com/v9.0 false
winget      https://cdn.winget.microsoft.com/cache        false
custom-repo https://myrepo.local/cache                    true
";

    private const string SampleWingetUpgrade = @"
Nom                                     ID                              Version              Disponible           Source
-------------------------------------------------------------------------------------------------------------------------
Audacity 3.1.2                          Audacity.Audacity               3.1.2                4.0.1.262721353      winget
VLC media player                        VideoLAN.VLC                    3.0.20               3.0.24               winget
WinRAR 6.11 (64-bit)                    RARLab.WinRAR                   6.11.0               7.23.0               winget
3 mises à niveau disponibles.
";

    private const string SampleWingetSearch = @"
Nom                        ID                         Version                 Correspondance Source
---------------------------------------------------------------------------------------------------
VLC media player           VideoLAN.VLC               3.0.24                  Moniker: vlc   winget
Jellyfin VLC Bridge        CrySer66.JellyfinVlcBridge 1.18.0                  Tag: vlc       winget
";

    private const string SampleWingetShow = @"
Trouvé VLC media player [VideoLAN.VLC]
Version : 3.0.24
Publisher : VideoLAN
ID de l’Editeur : https://www.videolan.org/
Page d’accueil : https://www.videolan.org/vlc/
Licence : GPL-2.0
URL de la licence : https://code.videolan.org/videolan/vlc/-/blob/HEAD/COPYING
Description :
  VLC is a free and open source cross-platform multimedia player and framework
  that plays most multimedia files as well as DVDs.
Programme d'installation :
  Type du programme d’installation : wix
  URL du programme d’installation : https://download.videolan.org/pub/videolan/vlc/3.0.24/win64/vlc-3.0.24-win64.msi
  SHA256 du programme d’installation : 22172095ce4c2d5f5b600bb4c142d78105db29a77fa59a931941876f3b20f6d0
";

    [Fact]
    public void ParseWingetSources_ExtractsSourcesWithTrustStatus()
    {
        var sources = PackageManagerService.ParseWingetSources(SampleWingetSources);

        Assert.Equal(3, sources.Count);

        var msstore = sources.Single(s => s.Name == "msstore");
        Assert.True(msstore.IsOfficial);
        Assert.Contains("Microsoft", msstore.TrustDescription);

        var winget = sources.Single(s => s.Name == "winget");
        Assert.True(winget.IsOfficial);

        var custom = sources.Single(s => s.Name == "custom-repo");
        Assert.False(custom.IsOfficial);
    }

    [Fact]
    public void ParseWingetUpgrades_ExtractsUpdatesAndFlagsConflicts()
    {
        var installed = new List<InstalledSoftware>
        {
            // Logiciel classique non géré par Winget
            new()
            {
                Id = "win32-vlc",
                Name = "VLC media player",
                DisplayVersion = "3.0.20",
                InstallLocation = @"C:\Program Files\VideoLAN\VLC",
                InstallationKind = InstallationKind.Win32
            }
        };

        var updates = PackageManagerService.ParseWingetUpgrades(SampleWingetUpgrade, installed);

        Assert.Equal(3, updates.Count);

        var audacity = updates.Single(u => u.PackageId == "Audacity.Audacity");
        Assert.Equal("3.1.2", audacity.InstalledVersion);
        Assert.Equal("4.0.1.262721353", audacity.AvailableVersion);
        Assert.False(audacity.HasConflictRisk);

        var vlc = updates.Single(u => u.PackageId == "VideoLAN.VLC");
        Assert.True(vlc.HasConflictRisk);
        Assert.NotNull(vlc.ConflictWarning);
        Assert.Contains("classique", vlc.ConflictWarning);
    }

    [Fact]
    public void ParseWingetSearchResults_IdentifiesInstalledPackages()
    {
        var installed = new List<InstalledSoftware>
        {
            new()
            {
                Id = "vlc-pkg",
                PackageId = "VideoLAN.VLC",
                Name = "VLC media player",
                DisplayVersion = "3.0.20"
            }
        };

        var results = PackageManagerService.ParseWingetSearchResults(SampleWingetSearch, installed);

        Assert.Equal(2, results.Count);

        var vlc = results.Single(r => r.PackageId == "VideoLAN.VLC");
        Assert.True(vlc.IsInstalled);
        Assert.Equal("3.0.20", vlc.InstalledVersion);

        var jellyfin = results.Single(r => r.PackageId == "CrySer66.JellyfinVlcBridge");
        Assert.False(jellyfin.IsInstalled);
    }

    [Fact]
    public void ParseWingetDetails_ExtractsCompleteMetadataAndSha256()
    {
        var details = PackageManagerService.ParseWingetDetails("VideoLAN.VLC", SampleWingetShow);

        Assert.NotNull(details);
        Assert.Equal("VLC media player", details.Name);
        Assert.Equal("3.0.24", details.Version);
        Assert.Equal("VideoLAN", details.Publisher);
        Assert.Equal("GPL-2.0", details.License);
        Assert.Equal("https://www.videolan.org/vlc/", details.HomepageUrl);
        Assert.Equal("22172095ce4c2d5f5b600bb4c142d78105db29a77fa59a931941876f3b20f6d0", details.InstallerSha256);
        Assert.True(details.IsOfficialSource);
        Assert.Equal("wix", details.InstallerType);
        Assert.Contains("multimedia player", details.Description);
    }

    [Fact]
    public void PlanInstall_GeneratesTransparentCommandAndNotes()
    {
        var service = new PackageManagerService();
        var plan = service.PlanInstall("Git.Git", PackageManagerKind.WinGet, hasConflict: true);

        Assert.Equal(PackageOperationType.Install, plan.Type);
        Assert.Contains("install", plan.Arguments);
        Assert.Contains("Git.Git", plan.Arguments);
        Assert.True(plan.RequiresElevation);
        Assert.Contains(plan.SafetyNotes, n => n.Contains("conflit"));
    }

    [Fact]
    public void PlanUpgrade_IncludesVersionTransitionAndSafetyNotes()
    {
        var service = new PackageManagerService();
        var update = new PackageUpdateItem
        {
            SoftwareName = "Node.js",
            PackageId = "OpenJS.NodeJS",
            ManagerKind = PackageManagerKind.WinGet,
            InstalledVersion = "20.10.0",
            AvailableVersion = "22.2.0",
            Source = "winget"
        };

        var plan = service.PlanUpgrade(update);

        Assert.Equal(PackageOperationType.Upgrade, plan.Type);
        Assert.Contains("upgrade", plan.Arguments);
        Assert.Contains("OpenJS.NodeJS", plan.Arguments);
        Assert.Contains("20.10.0 ➔ 22.2.0", plan.Title);
        Assert.NotEmpty(plan.PlannedSteps);
    }

    [Fact]
    public async Task GetManagersStatusAsync_WithMock_DetectsManagers()
    {
        var mockRunner = new Func<string, string, CancellationToken, Task<string?>>((file, args, _) =>
        {
            if (args == "--version")
            {
                if (file.Contains("winget")) return Task.FromResult<string?>("v1.29.380");
                if (file.Contains("choco")) return Task.FromResult<string?>("2.2.2");
                if (file.Contains("scoop")) return Task.FromResult<string?>("version 0.5.3");
            }
            return Task.FromResult<string?>(null);
        });

        var service = new PackageManagerService(mockRunner);
        var statuses = await service.GetManagersStatusAsync();

        Assert.Equal(3, statuses.Count);
        var winget = statuses.Single(s => s.Kind == PackageManagerKind.WinGet);
        Assert.True(winget.IsInstalled);
        Assert.Equal("v1.29.380", winget.Version);

        var choco = statuses.Single(s => s.Kind == PackageManagerKind.Chocolatey);
        Assert.True(choco.IsInstalled);
        Assert.Equal("2.2.2", choco.Version);

        var scoop = statuses.Single(s => s.Kind == PackageManagerKind.Scoop);
        Assert.True(scoop.IsInstalled);
        Assert.Equal("0.5.3", scoop.Version);
    }
}
