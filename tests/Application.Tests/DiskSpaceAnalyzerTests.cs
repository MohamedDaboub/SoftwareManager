using System;
using System.IO;
using System.Threading.Tasks;
using Application.Analysis.Disk;
using Application.Security;
using Xunit;

namespace Application.Tests;

public class DiskSpaceAnalyzerTests
{
    [Fact]
    public void GetDrives_ReturnsValidDrives()
    {
        var analyzer = new DiskSpaceAnalyzer();
        var drives = analyzer.GetDrives();

        Assert.NotEmpty(drives);
        var primary = drives[0];
        Assert.False(string.IsNullOrWhiteSpace(primary.DriveLetter));
        Assert.True(primary.TotalSizeBytes > 0);
        Assert.True(primary.PercentUsed >= 0.0 && primary.PercentUsed <= 100.0);
        Assert.True(primary.PercentFree >= 0.0 && primary.PercentFree <= 100.0);
        Assert.False(string.IsNullOrWhiteSpace(primary.StatusColor));
    }

    [Fact]
    public async Task GetCategoryBreakdown_ComputesCoherentBreakdown()
    {
        var analyzer = new DiskSpaceAnalyzer();
        var breakdown = await analyzer.GetCategoryBreakdownAsync(
            "C:",
            appsTotalBytes: 20_000_000_000,
            cachesTotalBytes: 5_000_000_000);

        Assert.NotNull(breakdown);
        Assert.True(breakdown.TotalDiskSizeBytes > 0);
        Assert.Equal(20_000_000_000, breakdown.ApplicationsSizeBytes);
        Assert.Equal(5_000_000_000, breakdown.CachesSizeBytes);
        Assert.True(breakdown.FreeSpaceBytes >= 0);
        Assert.True(breakdown.FreePercent >= 0.0 && breakdown.FreePercent <= 100.0);
    }

    [Fact]
    public async Task ScanLargeFoldersAndFiles_DetectsItemsAccurately()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_DiskTest_" + Guid.NewGuid().ToString("N"));
        var nodeModulesDir = Path.Combine(tempDir, "my-project", "node_modules");
        Directory.CreateDirectory(nodeModulesDir);

        var largeFile = Path.Combine(tempDir, "virtual_disk.iso");
        // Écrire un fichier test
        var dummyBytes = new byte[1024 * 50]; // 50 Ko
        await File.WriteAllBytesAsync(largeFile, dummyBytes);

        var subFile = Path.Combine(nodeModulesDir, "bundle.js");
        await File.WriteAllBytesAsync(subFile, new byte[5000]);

        try
        {
            var analyzer = new DiskSpaceAnalyzer(PathGuard.CreateDefault());

            // Scan avec un seuil abaissé pour le test (ex: 10 Ko)
            var (folders, stats) = await analyzer.ScanLargeFoldersAsync(tempDir, minSizeBytes: 1024, maxDepth: 4);
            Assert.NotEmpty(folders);
            Assert.Contains(folders, f => f.Kind == LargeItemKind.NodeModules || f.Name == "node_modules");
            Assert.True(stats.ScannedDirectoriesCount > 0);

            var files = await analyzer.ScanLargeFilesAsync(tempDir, minFileSizeBytes: 1024, topCount: 10);
            Assert.NotEmpty(files);
            Assert.Contains(files, f => f.FileName == "virtual_disk.iso" && f.Extension == ".iso");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
