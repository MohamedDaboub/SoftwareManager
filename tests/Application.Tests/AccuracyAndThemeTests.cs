using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Application.Analysis.Caches;
using Application.Analysis.Duplicates;
using Application.Analysis.Health;
using Application.Core.Models;
using Application.Core.Services;
using Application.Scanner;
using Application.Security;
using Application.Security.Reputation;
using Application.Storage;
using Application.UI.Services;
using Application.UI.ViewModels;
using Xunit;

namespace Application.Tests;

public sealed class AccuracyAndThemeTests : IDisposable
{
    private readonly string _tempRoot;

    public AccuracyAndThemeTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "SmAccThemeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempRoot, recursive: true); } catch { }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [Fact]
    public void NtfsDiskMetrics_DeduplicatesInternalHardlinks_AndExcludesExternalHardlinksFromReclaimable()
    {
        string storeDir = Path.Combine(_tempRoot, "pnpm-store");
        string projectNodeModules = Path.Combine(_tempRoot, "project-node-modules");
        Directory.CreateDirectory(storeDir);
        Directory.CreateDirectory(projectNodeModules);

        // Fichier orphelin (nNumberOfLinks == 1) : 4096 octets réellement libérables
        string orphanFile = Path.Combine(storeDir, "orphan.bin");
        File.WriteAllBytes(orphanFile, new byte[4096]);

        // Fichier lié en interne dans le store + lié dans node_modules : 8192 octets non libérables tant que le projet existe
        string linkedPrimary = Path.Combine(storeDir, "shared_a.bin");
        File.WriteAllBytes(linkedPrimary, new byte[8192]);
        string linkedInternalCopy = Path.Combine(storeDir, "shared_a_internal.bin");
        bool h1 = CreateHardLink(linkedInternalCopy, linkedPrimary, IntPtr.Zero);
        string linkedExternalCopy = Path.Combine(projectNodeModules, "shared_a_proj.bin");
        bool h2 = CreateHardLink(linkedExternalCopy, linkedPrimary, IntPtr.Zero);

        Assert.True(h1 && h2);

        var metrics = NtfsDiskMetrics.MeasureDirectory(storeDir);

        // Taille physique totale unique = 4096 + 8192 = 12288 (pas 4096 + 8192 + 8192!)
        Assert.Equal(4096 + 8192, metrics.PhysicalBytes);
        // Espace réellement libérable en supprimant pnpm-store = uniquement l'orphelin (4096)
        Assert.Equal(4096, metrics.ReclaimableBytes);
        Assert.Equal(8192, metrics.SharedHardlinkBytes);
        Assert.Equal(2, metrics.UniqueFileCount);
    }

    [Fact]
    public async Task DevCacheCleaner_PnpmHardlinkedStore_ReportsOnlyReclaimableBytes()
    {
        string storeDir = Path.Combine(_tempRoot, "store");
        string projectDir = Path.Combine(_tempRoot, "app_nm");
        Directory.CreateDirectory(storeDir);
        Directory.CreateDirectory(projectDir);

        string cachedPkg = Path.Combine(storeDir, "pkg.tgz");
        File.WriteAllBytes(cachedPkg, new byte[10_000]);
        Assert.True(CreateHardLink(Path.Combine(projectDir, "pkg.tgz"), cachedPkg, IntPtr.Zero));

        string orphanPkg = Path.Combine(storeDir, "unused.tgz");
        File.WriteAllBytes(orphanPkg, new byte[2_500]);

        var cleaner = new DevCacheCleaner(
            PathGuard.CreateDefault(),
            new[] { ("pnpm", "Magasin pnpm", "Node.js / pnpm", storeDir, "Test pnpm") });

        var res = await cleaner.ScanCachesAsync();
        var item = Assert.Single(res.Items);

        Assert.Equal(2_500, item.SizeBytes);
        Assert.Equal(10_000, item.SharedHardlinkBytes);
        Assert.Equal(2_500, res.TotalSizeBytes);
    }

    [Fact]
    public async Task DuplicateFinder_IgnoresNtfsHardlinksToSameInode()
    {
        string folderA = Path.Combine(_tempRoot, "A");
        string folderB = Path.Combine(_tempRoot, "B");
        Directory.CreateDirectory(folderA);
        Directory.CreateDirectory(folderB);

        string fileA = Path.Combine(folderA, "asset.dat");
        File.WriteAllBytes(fileA, Enumerable.Repeat((byte)0x42, 4096).ToArray());
        Assert.True(CreateHardLink(Path.Combine(folderB, "asset.dat"), fileA, IntPtr.Zero));

        var finder = new DuplicateFinderService(new FileHashCalculator(), PathGuard.CreateDefault());
        var scan = await finder.FindDuplicatesAsync(new[] { folderA, folderB });

        Assert.Empty(scan.Groups);
    }

    [Fact]
    public void ConsolidateSoftwareTotalBytes_DoesNotDoubleCountSameOrNestedMeasuredInstallLocations()
    {
        var items = new[]
        {
            T.Sw("App A", "1.0", location: @"C:\Program Files\Suite", size: 500_000_000) with { MeasuredSizeBytes = 1_000_000_000 },
            T.Sw("App A Component", "1.0", location: @"C:\Program Files\Suite", size: 1_000_000_000) with { MeasuredSizeBytes = 1_000_000_000 },
            T.Sw("Sub Tool", "1.0", location: @"C:\Program Files\Suite\Tools", size: 300_000_000) with { MeasuredSizeBytes = 300_000_000 },
            T.Sw("Independent App", "2.0", location: @"C:\Program Files\Other", size: 200_000_000)
        };

        long consolidated = NtfsDiskMetrics.ConsolidateSoftwareTotalBytes(items);
        Assert.Equal(1_200_000_000, consolidated);
    }

    [Theory]
    [InlineData("3.14-64", "3.14.2", "Python 3.14.2", "3.14.2")]
    [InlineData("11.0.8.0", "11.0.8.299", "NVIDIA ShadowPlay", "11.0.8.299")]
    [InlineData("120.0.6099.130", "131.0.6778.86", "Google Chrome", "131.0.6778.86")]
    [InlineData("11.0.16.9843", "1.0.0", "Unity DevOps Version Control", "11.0.16.9843")]
    [InlineData("10.64", "1.0.0.0", "Playnite", "10.64")]
    [InlineData("1.0.0", "2.4.1", "Custom App", "2.4.1")]
    public void VersionParser_ChooseBestDisplayVersion_PicksTrueCurrentVersion(
        string? reg, string? exe, string name, string expected)
    {
        var chosen = VersionParser.ChooseBestDisplayVersion(reg, exe, name);
        Assert.Equal(expected, chosen);
    }

    [Fact]
    public void SoftwareDeduplicator_MergesStaleRegistryWithWingetAndPicksHigherSemver()
    {
        var regChrome = new InstalledSoftware
        {
            Id = "HKLM-64:Chrome",
            Name = "Google Chrome",
            Publisher = "Google LLC",
            DisplayVersion = "120.0.6099.130", // Chaîne plus longue mais obsolète !
            Architecture = CpuArchitecture.X64,
            InstallationKind = InstallationKind.Win32,
            InstallLocation = @"C:\Program Files\Google\Chrome\Application",
            UninstallString = "\"C:\\setup.exe\" --uninstall"
        };

        var wingetChrome = new InstalledSoftware
        {
            Id = "Winget:Google.Chrome",
            Name = "Google Chrome",
            Publisher = "Google LLC",
            DisplayVersion = "131.0.6778.86",
            PackageId = "Google.Chrome",
            Architecture = CpuArchitecture.Unknown,
            InstallationKind = InstallationKind.Winget,
            InstallLocation = @"C:\Program Files\Google\Chrome"
        };

        var merged = SoftwareDeduplicator.Merge(new[] { regChrome, wingetChrome });
        var single = Assert.Single(merged);
        Assert.Equal("131.0.6778.86", single.DisplayVersion);
        Assert.Equal(CpuArchitecture.X64, single.Architecture);
        Assert.Equal("Google.Chrome", single.PackageId);
    }

    [Fact]
    public void PackageManagerScanner_HandlesUnknownLessThanAndTruncatedVersionsCleanly()
    {
        string output = """
            Nom              ID                 Version     Disponible Source
            -------------------------------------------------------------------
            Python Launcher  Python.Launcher    < 3.14.7    3.15.2     winget
            Legacy App       Vendor.Legacy      Unknown     1.2.0      winget
            VeryLongTool     Vendor.Long        131.0.677…  132.0      winget
            """;

        var items = PackageManagerScanner.ParseWingetListOutput(output);
        Assert.Equal(3, items.Count);
        Assert.Equal("3.14.7", items[0].DisplayVersion);
        Assert.Null(items[1].DisplayVersion);
        Assert.Null(items[2].DisplayVersion);
    }

    [Fact]
    public void ApplicationHealthService_FiltersWerNonCrashTelemetryAndDeduplicatesPairs()
    {
        string xml = """
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <System>
                <EventID>1001</EventID>
                <TimeCreated SystemTime="2026-12-03T12:00:00.000Z" />
              </System>
              <EventData>
                <Data Name="EventName">StoreAgentDownloadFailure</Data>
                <Data Name="P1">Microsoft.WindowsStore</Data>
              </EventData>
            </Event>
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <System>
                <EventID>1000</EventID>
                <TimeCreated SystemTime="2026-12-03T12:05:00.000Z" />
              </System>
              <EventData>
                <Data Name="AppName">Code.exe</Data>
                <Data Name="ModuleName">ntdll.dll</Data>
                <Data Name="ExceptionCode">0xc0000005</Data>
                <Data Name="AppPath">C:\Program Files\Microsoft VS Code\Code.exe</Data>
              </EventData>
            </Event>
            <Event xmlns="http://schemas.microsoft.com/win/2004/08/events/event">
              <System>
                <EventID>1001</EventID>
                <TimeCreated SystemTime="2026-12-03T12:05:02.000Z" />
              </System>
              <EventData>
                <Data Name="EventName">APPCRASH</Data>
                <Data Name="P1">Code.exe</Data>
                <Data Name="AppPath">C:\Program Files\Microsoft VS Code\Code.exe</Data>
              </EventData>
            </Event>
            """;

        var parsed = ApplicationHealthService.ParseCrashEventsXml(xml, DateTime.Now.AddDays(-7));
        var crash = Assert.Single(parsed);
        Assert.Equal("Code.exe", crash.ApplicationName);
        Assert.Equal(1000, crash.EventId);
    }

    [Fact]
    public void ThemeDictionaries_HaveIdenticalKeysInDarkAndLight()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Application.UI", "Themes")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        string darkXaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Application.UI", "Themes", "ThemeDark.xaml"));
        string lightXaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "Application.UI", "Themes", "ThemeLight.xaml"));

        var darkKeys = Regex.Matches(darkXaml, @"x:Key=""([^""]+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var lightKeys = Regex.Matches(lightXaml, @"x:Key=""([^""]+)""").Select(m => m.Groups[1].Value).ToHashSet();

        Assert.Equal(darkKeys, lightKeys);
        Assert.Contains("BgDarkBrush", darkKeys);
        Assert.Contains("CardSurfaceBrush", darkKeys);
        Assert.Contains("TextPrimaryBrush", darkKeys);
    }

    [Fact]
    public void CleanupAnalyzer_DoesNotCollideDifferentMicrosoftOrHpProducts()
    {
        var analyzer = new Application.Analysis.Cleanup.CleanupAnalyzer();
        var items = new[]
        {
            T.Sw("Microsoft Visual Studio Code (User)", version: "1.149.0", publisher: "Microsoft Corporation", uninstall: null, location: @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code"),
            T.Sw("Microsoft 365 Apps for enterprise - fr-fr", version: "16.0.19822.20266", publisher: "Microsoft Corporation", uninstall: null, location: @"C:\Program Files\Microsoft Office"),
            T.Sw("Microsoft Edge", version: "136.0.3240.76", publisher: "Microsoft Corporation", uninstall: null, location: @"C:\Program Files (x86)\Microsoft\Edge\Application"),
            T.Sw("Microsoft Photos", version: "2025.11030.20006.0", publisher: "Microsoft Corporation", uninstall: null),
            T.Sw("HP One Agent", version: "1.2.12.14", publisher: "HP Inc.", uninstall: null),
            T.Sw("HP System Event Utility", version: "1.4.2", publisher: "HP Inc.", uninstall: null)
        };

        var recs = analyzer.Analyze(items);
        Assert.DoesNotContain(recs, r => r.Category == Application.Analysis.Cleanup.CleanupCategory.LikelyUnneeded);
    }

    [Fact]
    public void PackageManagerService_ParseWingetUpgrades_DoesNotFlagConflictWhenPackageIdAlreadyLinked()
    {
        var sampleOutput = """
            Name                               Id                              Version        Available      Source
            -------------------------------------------------------------------------------------------------------
            Git                                Git.Git                         2.49.0         2.50.0         winget
            """;

        var installed = new[]
        {
            new Application.Core.Models.InstalledSoftware
            {
                Id = "reg-git",
                Name = "Git",
                DisplayVersion = "2.49.0",
                PackageId = "Git.Git",
                InstallationKind = Application.Core.Models.InstallationKind.Win32,
                InstallLocation = @"C:\Program Files\Git"
            }
        };

        var upgrades = Application.Analysis.Packages.PackageManagerService.ParseWingetUpgrades(sampleOutput, installed);
        var gitUpgrade = Assert.Single(upgrades);
        Assert.Null(gitUpgrade.ConflictWarning);
        Assert.False(gitUpgrade.HasConflictRisk);
    }

    [Fact]
    public void AppSettings_DarkModeRoundTripsThroughJson()
    {
        var light = new Application.Storage.AppSettings
        {
            Language = "fr",
            DarkMode = false,
            UpdateChannel = "Nightly"
        };

        var json = System.Text.Json.JsonSerializer.Serialize(light);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Application.Storage.AppSettings>(json);

        Assert.NotNull(restored);
        Assert.False(restored!.DarkMode);
        Assert.Equal("fr", restored.Language);
        Assert.Equal("Nightly", restored.UpdateChannel);
    }

    [Fact]
    public void StartupManagerService_FindMatchingSoftware_PrefersOneDriveOverPhotosSharingOneDriveFolder()
    {
        var items = new[]
        {
            T.Sw("Photos", publisher: "Microsoft Corporation", uninstall: null, location: @"C:\Users\u\AppData\Local\Microsoft\OneDrive"),
            T.Sw("Microsoft OneDrive", publisher: "Microsoft Corporation", uninstall: null, location: null)
        };

        var matched = Application.Analysis.Startup.StartupManagerService.FindMatchingSoftware(
            "OneDrive",
            @"C:\Users\u\AppData\Local\Microsoft\OneDrive\OneDrive.exe",
            items);

        Assert.NotNull(matched);
        Assert.Equal("Microsoft OneDrive", matched!.Name);
    }

    [Fact]
    public async Task OrphanSoftwareCleaner_RefusesMalformedIdAndSystemComponents()
    {
        var cleaner = new Application.Uninstaller.OrphanSoftwareCleaner();

        var emptyKey = new Application.Core.Models.InstalledSoftware
        {
            Id = "HKLM-64:",
            Name = "Malformed"
        };
        Assert.False(await cleaner.CleanOrphanSoftwareAsync(emptyKey));

        var multiSegmentKey = new Application.Core.Models.InstalledSoftware
        {
            Id = @"HKLM-64:Foo\Bar",
            Name = "Traversal"
        };
        Assert.False(await cleaner.CleanOrphanSoftwareAsync(multiSegmentKey));

        var systemItem = T.Sw("System Helper", system: true, uninstall: null);
        Assert.False(await cleaner.CleanOrphanSoftwareAsync(systemItem));
    }

    [Theory]
    [InlineData(@"C:Windows\System32")]
    [InlineData(@"\\?\C:\Windows\System32")]
    [InlineData(@"\\.\PhysicalDrive0")]
    public void PathGuard_BlocksExtendedDeviceAndDriveRelativePaths(string dangerousPath)
    {
        var guard = Application.Security.PathGuard.CreateDefault();
        Assert.True(guard.IsProtected(dangerousPath));
    }

    [Fact]
    public void RegistryGuard_BlocksWow6432SystemAndShortSubkeyCollisions()
    {
        Assert.True(Application.Security.RegistryGuard.IsProtectedKey(@"SOFTWARE\WOW6432NODE\Microsoft\Windows\CurrentVersion\Uninstall"));
        Assert.True(Application.Security.RegistryGuard.IsProtectedKey(@"SOFTWARE\WOW6432NODE\Google"));
        Assert.False(Application.Security.RegistryGuard.IsSafeForResidualRemoval(@"Software\Vendor\Code", "Visual Studio Code", "Vendor"));
    }

    [Fact]
    public void CleanupAnalyzer_PreservesProtectedSystemUnderDeveloperPersonas()
    {
        var sysPython = new Application.Core.Models.InstalledSoftware
        {
            Id = "sys-py",
            Name = "System Python Component",
            DisplayVersion = "3.12.0",
            IsSystemComponent = true,
            DevTool = Application.Core.Models.DevToolKind.Python,
            UninstallString = null
        };

        var analyzer = new Application.Analysis.Cleanup.CleanupAnalyzer();
        var recs = analyzer.Analyze(new[] { sysPython }, Application.Analysis.Cleanup.UserProfileKind.WebDeveloper);
        var rec = Assert.Single(recs);
        Assert.Equal(Application.Analysis.Cleanup.CleanupCategory.ProtectedSystem, rec.Category);
        Assert.False(rec.CanBeSelected);
    }

    [Fact]
    public void DependencyGraphService_PrefersSemVerNet10OverNet9()
    {
        var net9 = T.Sw("Microsoft .NET SDK 9.0.100", version: "9.0.100", uninstall: null);
        var net10 = T.Sw("Microsoft .NET SDK 10.0.103", version: "10.0.103", uninstall: null);

        var svc = new Application.Analysis.Dependencies.DependencyGraphService();
        var runtimes = svc.GetDevRuntimesSideBySide(new[] { net9, net10 });

        var r10 = Assert.Single(runtimes, r => r.Version == "10.0.103");
        var r9 = Assert.Single(runtimes, r => r.Version == "9.0.100");
        Assert.True(r10.IsActiveVersion);
        Assert.False(r9.IsActiveVersion);
    }

    [Fact]
    public async Task ExportService_HtmlReportUsesInvariantDecimalForCssWidthInFrenchCulture()
    {
        var origCulture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            var tempHtml = Path.Combine(Path.GetTempPath(), $"sm_report_{Guid.NewGuid():N}.html");
            try
            {
                var items = new[]
                {
                    T.Sw("BigApp", version: "1.0", size: 100_000_000, uninstall: null),
                    T.Sw("SmallApp", version: "1.0", size: 45_300_000, uninstall: null)
                };
                await Application.Storage.ExportService.GenerateHtmlAuditReportAsync(items, null, "PC", "Windows 11", tempHtml);
                var html = await File.ReadAllTextAsync(tempHtml);
                Assert.Contains("width: 45.3%", html);
                Assert.DoesNotContain("width: 45,3%", html);
            }
            finally
            {
                if (File.Exists(tempHtml)) File.Delete(tempHtml);
            }
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = origCulture;
        }
    }
}
