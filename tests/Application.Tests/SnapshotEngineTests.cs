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

    [Fact]
    public void AnalyzeRemainingResiduals_ClassifiesConfidenceLevelsAndDetectsUninstallString()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_ResidualsTest_" + Guid.NewGuid().ToString("N"));
        var safeDir = Path.Combine(tempDir, "MyApp", "bin");
        var tempSubDir = Path.Combine(tempDir, "Temp");
        var sharedDir = Path.Combine(tempDir, "Common Files", "SharedLib");

        Directory.CreateDirectory(safeDir);
        Directory.CreateDirectory(tempSubDir);
        Directory.CreateDirectory(sharedDir);

        var safeFile = Path.Combine(safeDir, "myapp.exe");
        var tempFile = Path.Combine(tempSubDir, "install.log");
        var sharedFile = Path.Combine(sharedDir, "shared.dll");

        File.WriteAllText(safeFile, "exe content");
        File.WriteAllText(tempFile, "log content");
        File.WriteAllText(sharedFile, "shared dll");

        try
        {
            var engine = new SnapshotEngine();

            var diff = new SnapshotDiff
            {
                DiffId = "diff-confidence-test",
                Name = "Installation : MyApp",
                BeforeSnapshotId = "before",
                AfterSnapshotId = "after",
                AddedFiles = new[]
                {
                    new SnapshotFileEntry("myapp.exe", safeFile, 100, DateTime.UtcNow),
                    new SnapshotFileEntry("install.log", tempFile, 50, DateTime.UtcNow),
                    new SnapshotFileEntry("shared.dll", sharedFile, 200, DateTime.UtcNow)
                },
                AddedRegistryKeys = new[]
                {
                    new SnapshotRegistryEntry(
                        @"HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\MyApp",
                        "MyApp Pro", "1.0", "MyPublisher", "C:\\MyApp\\uninstall.exe")
                }
            };

            var plan = engine.AnalyzeRemainingResiduals(diff, "MyApp");

            Assert.NotNull(plan);
            Assert.Equal("MyApp", plan.AppName);
            Assert.True(plan.HasOfficialUninstaller);
            Assert.Equal("C:\\MyApp\\uninstall.exe", plan.OfficialUninstallString);
            Assert.Equal(3, plan.RemainingFiles.Count);

            // Safe file
            var safeItem = plan.RemainingFiles[0];
            Assert.Equal(ResidualConfidenceLevel.High, safeItem.Confidence);
            Assert.True(safeItem.IsSelected); // Cochée par défaut

            // Temp file
            var tempItem = plan.RemainingFiles[1];
            Assert.Equal(ResidualConfidenceLevel.Medium, tempItem.Confidence);
            Assert.True(tempItem.IsSelected); // Cochée par défaut

            // Shared file
            var sharedItem = plan.RemainingFiles[2];
            Assert.Equal(ResidualConfidenceLevel.LowRiskWarning, sharedItem.Confidence);
            Assert.False(sharedItem.IsSelected); // DÉCOCHÉE PAR DÉFAUT pour éviter tout risque de suppression !

            Assert.Equal(1, plan.SafeItemsCount);
            Assert.Equal(1, plan.ReviewItemsCount);
            Assert.Equal(1, plan.RiskyItemsCount);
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
    public async Task ExecuteGuidedCleanup_OnlyDeletesSelectedElements()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_GuidedCleanupTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var fileToDelete = Path.Combine(tempDir, "to_delete.txt");
        var fileToKeep = Path.Combine(tempDir, "keep_me.dll");

        await File.WriteAllTextAsync(fileToDelete, "delete me");
        await File.WriteAllTextAsync(fileToKeep, "keep me");

        try
        {
            var pathGuard = new PathGuard(
                protectedTrees: new[] { @"C:\Windows" },
                protectedExact: new[] { @"C:\Program Files" });

            var engine = new SnapshotEngine(pathGuard: pathGuard, baseDirectory: tempDir);

            var fileItems = new List<GuidedResidualFileItem>
            {
                new()
                {
                    File = new SnapshotFileEntry("to_delete.txt", fileToDelete, 10, DateTime.UtcNow),
                    Confidence = ResidualConfidenceLevel.High,
                    Reason = "Dédié",
                    IsSelected = true // sélectionné pour suppression
                },
                new()
                {
                    File = new SnapshotFileEntry("keep_me.dll", fileToKeep, 20, DateTime.UtcNow),
                    Confidence = ResidualConfidenceLevel.LowRiskWarning,
                    Reason = "Partagé",
                    IsSelected = false // NON sélectionné
                }
            };

            var result = await engine.ExecuteGuidedCleanupAsync(fileItems, Array.Empty<GuidedResidualRegistryItem>());

            Assert.True(result.Success);
            Assert.Equal(1, result.FilesDeletedCount);
            Assert.False(File.Exists(fileToDelete)); // Supprimé !
            Assert.True(File.Exists(fileToKeep));    // Préservé intact !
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
