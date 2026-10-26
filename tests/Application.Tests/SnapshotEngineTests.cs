using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Application.Analysis.Snapshots;
using Application.Security;
using Xunit;

namespace Application.Tests;

public class SnapshotEngineTests
{
    [Fact]
    public void ComputeDiff_DetectsAddedModifiedDeletedFilesAndRegistry()
    {
        var engine = new SnapshotEngine();

        var before = new SystemSnapshot
        {
            Id = "snap-1",
            Name = "Avant",
            Files = new[]
            {
                new SnapshotFileEntry("app.exe", @"C:\App\app.exe", 1000, new DateTime(2026, 1, 1)),
                new SnapshotFileEntry("to-delete.txt", @"C:\App\to-delete.txt", 200, new DateTime(2026, 1, 1))
            },
            RegistryKeys = new[]
            {
                new SnapshotRegistryEntry(@"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\OldApp", "OldApp", "1.0", "OldPub", "uninstall.exe")
            }
        };

        var after = new SystemSnapshot
        {
            Id = "snap-2",
            Name = "Après",
            Files = new[]
            {
                // app.exe modified (size + date changed)
                new SnapshotFileEntry("app.exe", @"C:\App\app.exe", 1500, new DateTime(2026, 2, 1)),
                // newly added file
                new SnapshotFileEntry("plugin.dll", @"C:\App\plugin.dll", 500, new DateTime(2026, 2, 1))
                // to-delete.txt is missing -> deleted
            },
            RegistryKeys = new[]
            {
                new SnapshotRegistryEntry(@"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\OldApp", "OldApp", "1.0", "OldPub", "uninstall.exe"),
                new SnapshotRegistryEntry(@"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\NewApp", "NewApp", "2.0", "NewPub", "uninstall2.exe")
            }
        };

        var diff = engine.ComputeDiff(before, after, "Diff Test");

        Assert.NotNull(diff);
        Assert.Equal("Diff Test", diff.Name);

        // Files
        Assert.Single(diff.AddedFiles);
        Assert.Equal(@"C:\App\plugin.dll", diff.AddedFiles[0].FullPath);
        Assert.Equal(500, diff.TotalAddedSizeBytes);

        Assert.Single(diff.ModifiedFiles);
        Assert.Equal(@"C:\App\app.exe", diff.ModifiedFiles[0].FullPath);

        Assert.Single(diff.DeletedFiles);
        Assert.Equal(@"C:\App\to-delete.txt", diff.DeletedFiles[0]);

        // Registry
        Assert.Single(diff.AddedRegistryKeys);
        Assert.Equal(@"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\NewApp", diff.AddedRegistryKeys[0].KeyPath);
    }

    [Fact]
    public async Task SaveAndRetrieveSnapshots_WorksCorrectly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_Test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var engine = new SnapshotEngine(baseDirectory: tempDir);

            var snapshot = new SystemSnapshot
            {
                Id = "test-snap-100",
                Name = "Test Snapshot",
                Files = new[]
                {
                    new SnapshotFileEntry("f1.txt", @"C:\Fake\f1.txt", 1234, DateTime.UtcNow)
                },
                RegistryKeys = new[]
                {
                    new SnapshotRegistryEntry(@"HKCU\Test", "Test App", "1.0", "Pub", "cmd")
                },
                TotalSizeBytes = 1234
            };

            await engine.SaveSnapshotAsync(snapshot);

            var list = await engine.GetSnapshotsAsync();
            Assert.Single(list);
            Assert.Equal("test-snap-100", list[0].Id);
            Assert.Equal("Test Snapshot", list[0].Name);
            Assert.Equal(1, list[0].TotalFilesCount);
            Assert.Equal(1, list[0].TotalRegistryCount);

            // Suppression
            await engine.DeleteSnapshotAsync(snapshot.Id);
            var emptyList = await engine.GetSnapshotsAsync();
            Assert.Empty(emptyList);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PerformRollbackUninstall_DeletesAddedFilesSafely()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_RollbackTest_" + Guid.NewGuid().ToString("N"));
        var appSubDir = Path.Combine(tempDir, "InstalledApp");
        Directory.CreateDirectory(appSubDir);

        var testFile1 = Path.Combine(appSubDir, "module.dll");
        var testFile2 = Path.Combine(appSubDir, "config.json");
        await File.WriteAllTextAsync(testFile1, "dummy binary content");
        await File.WriteAllTextAsync(testFile2, "{ \"setting\": true }");

        try
        {
            // PathGuard autorisant tempDir
            var pathGuard = new PathGuard(
                protectedTrees: new[] { @"C:\Windows" },
                protectedExact: new[] { @"C:\Program Files" });

            var engine = new SnapshotEngine(pathGuard: pathGuard, baseDirectory: tempDir);

            var diff = new SnapshotDiff
            {
                DiffId = "diff-1",
                Name = "Test Rollback",
                BeforeSnapshotId = "before",
                AfterSnapshotId = "after",
                AddedFiles = new[]
                {
                    new SnapshotFileEntry("module.dll", testFile1, new FileInfo(testFile1).Length, DateTime.UtcNow),
                    new SnapshotFileEntry("config.json", testFile2, new FileInfo(testFile2).Length, DateTime.UtcNow)
                }
            };

            var result = await engine.PerformRollbackUninstallAsync(diff);

            Assert.True(result.Success);
            Assert.Equal(2, result.FilesDeletedCount);
            Assert.False(File.Exists(testFile1));
            Assert.False(File.Exists(testFile2));
            // Le sous-dossier vidé a dû être supprimé
            Assert.False(Directory.Exists(appSubDir));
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
