using System.ComponentModel;
using Application.Core.Models;
using Application.Storage;
using Xunit;

namespace Application.Tests;

public class BatchAndAuditReportTests
{
    [Fact]
    public void InstalledSoftware_IsSelected_RaisesPropertyChanged()
    {
        var s = new InstalledSoftware
        {
            Id = "test:1",
            Name = "VLC media player",
            Publisher = "VideoLAN",
            InstallationKind = InstallationKind.Win32
        };

        string? changedProperty = null;
        s.PropertyChanged += (sender, args) => changedProperty = args.PropertyName;

        s.IsSelected = true;

        Assert.True(s.IsSelected);
        Assert.Equal(nameof(InstalledSoftware.IsSelected), changedProperty);
    }

    [Fact]
    public async Task ExportService_GenerateHtmlAuditReport_GeneratesCompleteDashboard()
    {
        var items = new List<InstalledSoftware>
        {
            new()
            {
                Id = "app:1",
                Name = "Node.js v20",
                Publisher = "OpenJS Foundation",
                DisplayVersion = "20.11.0",
                InstallationKind = InstallationKind.DevTool,
                DevTool = DevToolKind.NodeJs,
                DeclaredSizeBytes = 150 * 1024 * 1024,
                MeasuredSizeBytes = 180 * 1024 * 1024
            },
            new()
            {
                Id = "app:2",
                Name = "7-Zip 24.08",
                Publisher = "Igor Pavlov",
                DisplayVersion = "24.08",
                InstallationKind = InstallationKind.Win32,
                DeclaredSizeBytes = 5 * 1024 * 1024
            }
        };

        var logs = new List<UninstallLogRecord>
        {
            new()
            {
                SoftwareId = "app:old",
                SoftwareName = "Old Tool",
                Status = "Succeeded",
                ExitCode = 0,
                Message = "Supprimé avec succès",
                FreedBytes = 50 * 1024 * 1024
            }
        };

        string tempFile = Path.Combine(Path.GetTempPath(), $"test_audit_{Guid.NewGuid():N}.html");
        try
        {
            await ExportService.GenerateHtmlAuditReportAsync(
                items,
                logs,
                "TEST-PC-DESKTOP",
                "Microsoft Windows 11 Professionnel",
                tempFile);

            Assert.True(File.Exists(tempFile));
            string html = await File.ReadAllTextAsync(tempFile);

            // Assertions sur le contenu du rapport
            Assert.Contains("<!DOCTYPE html>", html);
            Assert.Contains("TEST-PC-DESKTOP", html);
            Assert.Contains("Node.js v20", html);
            Assert.Contains("7-Zip 24.08", html);
            Assert.Contains("Old Tool", html);
            Assert.Contains("LOGICIELS DÉTECTÉS", html);
            Assert.Contains("ESPACE TOTAL OCCUPÉ", html);
            Assert.Contains("window.print()", html);
            Assert.Contains("filterTable()", html);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void ExportService_FormatSize_FormatsCorrectUnits()
    {
        Assert.Equal("500 o", ExportService.FormatSize(500));
        Assert.Equal("1.5 Ko", ExportService.FormatSize(1536));
        Assert.Equal("10 Mo", ExportService.FormatSize(10 * 1024 * 1024));
        Assert.Equal("2.5 Go", ExportService.FormatSize((long)(2.5 * 1024 * 1024 * 1024)));
    }
}
