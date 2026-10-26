using Application.Core.Models;
using Application.Storage;
using Xunit;

namespace Application.Tests;

public class StorageAndExportTests
{
    [Fact]
    public async Task Storage_SavesAndLoadsSettings()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_Test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonFileSoftwareStorage(tempDir);
            var initial = await storage.LoadSettingsAsync();
            Assert.True(initial.ConfirmSensitiveActions);

            var custom = new AppSettings
            {
                AutoCalculateSizeOnSelection = true,
                ConfirmSensitiveActions = false,
                DefaultExportDirectory = @"C:\Exports"
            };

            await storage.SaveSettingsAsync(custom);

            var loaded = await storage.LoadSettingsAsync();
            Assert.True(loaded.AutoCalculateSizeOnSelection);
            Assert.False(loaded.ConfirmSensitiveActions);
            Assert.Equal(@"C:\Exports", loaded.DefaultExportDirectory);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task Storage_AppendsAndRetrievesUninstallLogs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_Test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new JsonFileSoftwareStorage(tempDir);
            await storage.AddUninstallLogAsync(new UninstallLogRecord
            {
                SoftwareId = "test:1",
                SoftwareName = "DemoApp",
                Status = "Succeeded",
                ExitCode = 0,
                Message = "Test log",
                FreedBytes = 1048576
            });

            var logs = await storage.GetUninstallLogsAsync();
            Assert.Single(logs);
            Assert.Equal("DemoApp", logs[0].SoftwareName);
            Assert.Equal(0, logs[0].ExitCode);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }

    [Fact]
    public async Task ExportService_ExportsCsvAndJson()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "SoftwareManager_ExportTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var items = new List<InstalledSoftware>
            {
                new()
                {
                    Id = "item:1",
                    Name = "Sample App",
                    Publisher = "Sample Corp",
                    DisplayVersion = "1.0.0",
                    InstallationKind = InstallationKind.Win32,
                    DeclaredSizeBytes = 52428800,
                    UninstallString = "C:\\app\\unins.exe"
                }
            };

            var csvPath = Path.Combine(tempDir, "test.csv");
            var jsonPath = Path.Combine(tempDir, "test.json");

            await ExportService.ExportCsvAsync(items, csvPath);
            await ExportService.ExportJsonAsync(items, jsonPath);

            Assert.True(File.Exists(csvPath));
            Assert.True(File.Exists(jsonPath));

            var csvContent = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("Sample App", csvContent);
            Assert.Contains("Sample Corp", csvContent);

            var jsonContent = await File.ReadAllTextAsync(jsonPath);
            Assert.Contains("Sample App", jsonContent);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
