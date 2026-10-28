using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Application.Analysis.Compression;
using Application.Analysis.Duplicates;
using Application.Core.Models;
using Application.Security;
using Application.Security.Reputation;
using Xunit;

namespace Application.Tests;

public class DiskOptimizationTests
{
    private readonly PathGuard _pathGuard = PathGuard.CreateDefault();
    private readonly IFileHashCalculator _hashCalculator = new FileHashCalculator();

    [Fact]
    public async Task DuplicateFinder_GroupsIdenticalFilesBySha256_AndExcludesDistinctContent()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SM_DupTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            // Fichier 1 & 2 : même contenu ("Hello World 123456789")
            string file1 = Path.Combine(tempDir, "document1.txt");
            string file2 = Path.Combine(tempDir, "document2_copy.txt");
            byte[] contentA = System.Text.Encoding.UTF8.GetBytes("Hello World 123456789 - Same Content");
            await File.WriteAllBytesAsync(file1, contentA);
            await File.WriteAllBytesAsync(file2, contentA);

            // Fichier 3 : Même taille et même nom "document1.txt" dans un sous-dossier, mais contenu DIFFÉRENT
            string subDir = Path.Combine(tempDir, "sub");
            Directory.CreateDirectory(subDir);
            string file3 = Path.Combine(subDir, "document1.txt");
            byte[] contentB = System.Text.Encoding.UTF8.GetBytes("Different Content but identical size");
            await File.WriteAllBytesAsync(file3, contentB);

            // Fichier 4 : Fichier unique
            string file4 = Path.Combine(tempDir, "unique.txt");
            await File.WriteAllBytesAsync(file4, System.Text.Encoding.UTF8.GetBytes("Sole file here"));

            var service = new DuplicateFinderService(_hashCalculator, _pathGuard);
            var result = await service.FindDuplicatesAsync(new[] { tempDir }, ct: CancellationToken.None);

            // Un seul groupe de doublons réels doit être identifié (file1 et file2)
            Assert.Equal(1, result.DuplicateGroupsCount);
            var group = result.Groups.First();
            Assert.Equal(2, group.FileCount);
            Assert.Contains(group.Files, f => f.FilePath.Equals(file1, StringComparison.OrdinalIgnoreCase));
            Assert.Contains(group.Files, f => f.FilePath.Equals(file2, StringComparison.OrdinalIgnoreCase));

            // file3 a le même nom que file1 mais un contenu différent -> compté dans DifferentFilesWithSameNameCount
            Assert.True(result.DifferentFilesWithSameNameCount >= 1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void DuplicateFileItem_ProtectsLibrariesAndExecutables_NeverSafeToDelete()
    {
        var dllItem = new DuplicateFileItem
        {
            FilePath = @"C:\Program Files\SomeApp\core.dll",
            Sha256 = "dummy_sha_123",
            SizeBytes = 4096,
            LastModified = DateTime.UtcNow,
            IsSystemOrShared = false
        };

        var exeItem = new DuplicateFileItem
        {
            FilePath = @"C:\Apps\tool.exe",
            Sha256 = "dummy_sha_456",
            SizeBytes = 8192,
            LastModified = DateTime.UtcNow,
            IsSystemOrShared = false
        };

        var docItem = new DuplicateFileItem
        {
            FilePath = @"C:\Users\User\Downloads\report.pdf",
            Sha256 = "dummy_sha_789",
            SizeBytes = 1048576,
            LastModified = DateTime.UtcNow,
            IsSystemOrShared = false
        };

        // Règle déontologique : Aucune DLL ou EXE n'est marquée IsSafeToDelete
        Assert.False(dllItem.IsSafeToDelete);
        Assert.False(exeItem.IsSafeToDelete);
        Assert.True(docItem.IsSafeToDelete);
    }

    [Fact]
    public void DuplicateGroup_SelectionHelpers_KeepNewestAndKeepOldest()
    {
        var fileOld = new DuplicateFileItem
        {
            FilePath = @"C:\Users\User\Documents\photo_old.jpg",
            Sha256 = "hash123",
            SizeBytes = 2000,
            LastModified = DateTime.UtcNow.AddDays(-10),
            IsSystemOrShared = false
        };

        var fileNew = new DuplicateFileItem
        {
            FilePath = @"C:\Users\User\Downloads\photo_new.jpg",
            Sha256 = "hash123",
            SizeBytes = 2000,
            LastModified = DateTime.UtcNow.AddDays(-1),
            IsSystemOrShared = false
        };

        var group = new DuplicateGroup
        {
            Sha256 = "hash123",
            IndividualSizeBytes = 2000,
            Files = { fileOld, fileNew }
        };

        // 1. KeepNewest : conserve le plus récent (fileNew), coche le plus ancien (fileOld)
        group.KeepNewest();
        Assert.False(fileNew.IsSelectedForDeletion);
        Assert.True(fileOld.IsSelectedForDeletion);

        // 2. KeepOldest : conserve le plus ancien (fileOld), coche le plus récent (fileNew)
        group.KeepOldest();
        Assert.True(fileNew.IsSelectedForDeletion);
        Assert.False(fileOld.IsSelectedForDeletion);

        // 3. ClearSelections
        group.ClearSelections();
        Assert.False(fileNew.IsSelectedForDeletion);
        Assert.False(fileOld.IsSelectedForDeletion);
    }

    [Fact]
    public async Task DuplicateFinder_SafeDeletion_SkipsProtectedFilesAndDeletesSafeFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SM_DelTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string safeFile = Path.Combine(tempDir, "safe_copy.log");
            await File.WriteAllTextAsync(safeFile, "Some log content that can be deleted");

            var safeItem = new DuplicateFileItem
            {
                FilePath = safeFile,
                Sha256 = "sha_log",
                SizeBytes = 100,
                LastModified = DateTime.UtcNow,
                IsSelectedForDeletion = true,
                IsSystemOrShared = false
            };

            var protectedItem = new DuplicateFileItem
            {
                FilePath = @"C:\Windows\System32\kernel32.dll",
                Sha256 = "sha_win",
                SizeBytes = 100000,
                LastModified = DateTime.UtcNow,
                IsSelectedForDeletion = true,
                IsSystemOrShared = true // Fichier système
            };

            var service = new DuplicateFinderService(_hashCalculator, _pathGuard);
            var result = await service.DeleteSelectedDuplicatesAsync(new[] { safeItem, protectedItem });

            // Le fichier sûr a été supprimé
            Assert.Equal(1, result.DeletedCount);
            Assert.False(File.Exists(safeFile));

            // Le fichier protégé a été ignoré en toute sécurité
            Assert.Equal(1, result.SkippedProtectedCount);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void FolderCompression_GetSupportedAlgorithms_ProvidesHonestTradeoffs()
    {
        var service = new FolderCompressionService(_pathGuard);
        var algorithms = service.GetSupportedAlgorithms();

        Assert.Contains(algorithms, a => a.Algorithm == CompressionAlgorithm.Xpress8K);
        Assert.Contains(algorithms, a => a.Algorithm == CompressionAlgorithm.Xpress4K);
        Assert.Contains(algorithms, a => a.Algorithm == CompressionAlgorithm.Lzx);
        Assert.Contains(algorithms, a => a.Algorithm == CompressionAlgorithm.NtfsStandard);

        foreach (var algo in algorithms)
        {
            Assert.False(string.IsNullOrWhiteSpace(algo.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(algo.SpeedRating));
            Assert.False(string.IsNullOrWhiteSpace(algo.CompressionRatioRating));
            Assert.False(string.IsNullOrWhiteSpace(algo.TradeoffNotice));
            Assert.False(string.IsNullOrWhiteSpace(algo.RecommendedFor));
        }
    }

    [Fact]
    public async Task FolderCompression_AnalyzeFolder_MeasuresSizeAccurately()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "SM_CompTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string f1 = Path.Combine(tempDir, "test1.dat");
            string f2 = Path.Combine(tempDir, "test2.dat");
            await File.WriteAllBytesAsync(f1, new byte[10000]);
            await File.WriteAllBytesAsync(f2, new byte[15000]);

            var service = new FolderCompressionService(_pathGuard);
            var result = await service.AnalyzeFolderAsync(tempDir);

            Assert.Equal(tempDir, result.FolderPath);
            Assert.Equal(25000, result.OriginalSizeBytes);
            Assert.True(result.CompressedSizeBytes >= 0);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, true);
        }
    }
}
