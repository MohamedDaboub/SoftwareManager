using System.IO;
using Application.Core.Models;
using Application.Core.Services;
using Application.UI.Services;
using Application.Uninstaller;
using Xunit;

namespace Application.Tests;

public class OrphanAndIconTests
{
    [Fact]
    public void IsOrphanEntry_DetectsMissingDrive()
    {
        // Supposons un lecteur Z:\ inexistant sur la machine
        var s = new InstalledSoftware
        {
            Id = "HKLM-32:Hogwarts Legacy_is1",
            Name = "Hogwarts Legacy",
            InstallationKind = InstallationKind.Win32,
            InstallLocation = @"Z:\ALL GAME\Game\Hogwarts Legacy\",
            UninstallString = @"""Z:\ALL GAME\Game\Hogwarts Legacy\unins000.exe"""
        };

        // Si le lecteur Z: n'existe pas, IsOrphanEntry doit être true
        if (!Directory.Exists(@"Z:\"))
        {
            Assert.True(s.IsOrphanEntry);
            Assert.Contains("Z:", s.OrphanReason ?? "");
        }
    }

    [Fact]
    public void IsOrphanEntry_DetectsNonExistentExe()
    {
        var s = new InstalledSoftware
        {
            Id = "HKLM-64:NonExistentApp",
            Name = "Dead App",
            InstallationKind = InstallationKind.Win32,
            UninstallString = @"C:\Program Files\Fictif\uninst_never_existed_9999.exe"
        };

        Assert.True(s.IsOrphanEntry);
        Assert.Contains("introuvable", s.OrphanReason ?? "");
    }

    [Fact]
    public async Task AiSoftwareAssistant_AnalyzesCacheRisksOffline()
    {
        var assistant = new AiSoftwareAssistant();
        assistant.UpdateSettings(new AiSettings { Provider = "Offline" });

        var npmAdvice = await assistant.AnalyzeCacheRisksAsync("Cache npm", "Node.js / npm", 10_000_000_000, @"C:\Users\User\AppData\Local\npm-cache");
        Assert.Contains("npm", npmAdvice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("100% sûr", npmAdvice);
        Assert.Contains("node_modules", npmAdvice);

        var gradleAdvice = await assistant.AnalyzeCacheRisksAsync("Cache Gradle", "Java / Gradle", 12_000_000_000, @"C:\Users\User\.gradle\caches");
        Assert.Contains("Gradle", gradleAdvice);
        Assert.Contains("100% sûr", gradleAdvice);
    }

    [Fact]
    public void IconExtractor_GeneratesFallbackAvatar_NeverNull()
    {
        // Un logiciel sans aucun fichier physique sur le disque
        var s = new InstalledSoftware
        {
            Id = "HKLM:TestApp",
            Name = "DaVinci Resolve",
            InstallationKind = InstallationKind.Msi
        };

        var avatar = IconExtractorService.CreateFallbackAvatar(s.Name, s.InstallationKind);
        Assert.NotNull(avatar);
    }
}
