using Application.Analysis.Residuals;
using Application.Analysis.Size;
using Application.Core.Models;
using Application.Security;
using Xunit;

namespace Application.Tests;

public class DiskSizeAndResidualTests
{
    [Fact]
    public async Task DiskSizeCalculator_CalculatesRealFolderSize()
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "SizeCalcTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempFolder);

        try
        {
            var testFile = Path.Combine(tempFolder, "sample.bin");
            var dummyData = new byte[1024 * 50]; // 50 KB
            await File.WriteAllBytesAsync(testFile, dummyData);

            var calc = new DiskSizeCalculator();
            var software = new InstalledSoftware
            {
                Id = "Test:Calc",
                Name = "TestSoftware",
                InstallLocation = tempFolder
            };

            var result = await calc.CalculateAsync(software);

            Assert.NotNull(result.MeasuredSizeBytes);
            Assert.True(result.MeasuredSizeBytes >= 1024 * 50);
        }
        finally
        {
            if (Directory.Exists(tempFolder))
            {
                try { Directory.Delete(tempFolder, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task DiskSizeCalculator_IgnoresProtectedFolders()
    {
        var calc = new DiskSizeCalculator();
        var software = new InstalledSoftware
        {
            Id = "Test:Windows",
            Name = "Critical Windows",
            InstallLocation = @"C:\Windows"
        };

        var result = await calc.CalculateAsync(software);

        // C:\Windows est protégé par PathGuard, ne doit pas être mesuré comme dossier applicatif
        Assert.Null(result.MeasuredSizeBytes);
    }

    [Fact]
    public async Task ResidualAnalyzer_DetectsLeftoverInstallDirectory()
    {
        var tempFolder = Path.Combine(Path.GetTempPath(), "LeftoverTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempFolder);

        try
        {
            var dummyFile = Path.Combine(tempFolder, "leftover_cache.tmp");
            await File.WriteAllTextAsync(dummyFile, "residual data");

            var analyzer = new ResidualAnalyzer();
            var software = new InstalledSoftware
            {
                Id = "Test:Residual",
                Name = "ResidualApp",
                InstallLocation = tempFolder
            };

            var scan = await analyzer.AnalyzePostUninstallAsync(software);

            Assert.NotEmpty(scan.Items);
            Assert.Contains(scan.Items, i => i.Type == ResidualType.InstallationFolder && i.Path == tempFolder);

            // Tester la suppression sécurisée
            var itemToDelete = scan.Items.First(i => i.Path == tempFolder);
            bool deleted = await analyzer.DeleteResidualAsync(itemToDelete);
            Assert.True(deleted);
            Assert.False(Directory.Exists(tempFolder));
        }
        finally
        {
            if (Directory.Exists(tempFolder))
            {
                try { Directory.Delete(tempFolder, true); } catch { }
            }
        }
    }
}
