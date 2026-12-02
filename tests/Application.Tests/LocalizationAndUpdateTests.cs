using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Application.Core.Localization;
using Application.Core.Updates;
using Application.Scanner;
using Xunit;

namespace Application.Tests;

public class LocalizationAndUpdateTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SoftwareManager.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Fact]
    public void AllXamlLocKeys_ResolveInBothFrenchAndEnglish()
    {
        string repoRoot = FindRepoRoot();
        string viewsDir = Path.Combine(repoRoot, "src", "Application.UI", "Views");
        var xamlFiles = Directory.GetFiles(viewsDir, "*.xaml");
        Assert.NotEmpty(xamlFiles);

        var referencedKeys = new HashSet<string>(StringComparer.Ordinal);
        var keyRegex = new Regex(@"\{loc:Tr\s+([A-Za-z0-9_]+)\}");

        foreach (var file in xamlFiles)
        {
            string content = File.ReadAllText(file);
            foreach (Match m in keyRegex.Matches(content))
            {
                referencedKeys.Add(m.Groups[1].Value);
            }
        }

        Assert.NotEmpty(referencedKeys);

        var mgr = LocalizationManager.Instance;
        string originalLang = mgr.CurrentLanguage;
        try
        {
            mgr.SetLanguage("fr");
            var missingFr = referencedKeys.Where(k => mgr.Get(k) == k).ToList();
            Assert.Empty(missingFr);

            mgr.SetLanguage("en");
            var missingEn = referencedKeys.Where(k => mgr.Get(k) == k).ToList();
            Assert.Empty(missingEn);
        }
        finally
        {
            mgr.SetLanguage(originalLang);
        }
    }

    [Fact]
    public void LocalizationManager_SetLanguage_NotifiesIndexerAndSwitchesTranslations()
    {
        var mgr = LocalizationManager.Instance;
        string originalLang = mgr.CurrentLanguage;
        try
        {
            var changedProps = new List<string>();
            void Handler(object? _, System.ComponentModel.PropertyChangedEventArgs e)
            {
                if (e.PropertyName != null) changedProps.Add(e.PropertyName);
            }

            mgr.SetLanguage("fr");
            mgr.PropertyChanged += Handler;
            mgr.SetLanguage("en");
            mgr.PropertyChanged -= Handler;

            Assert.Contains("Item[]", changedProps);
            Assert.Equal("Settings", mgr["Ui_Settings"]);

            mgr.SetLanguage("fr");
            Assert.Equal("Paramètres", mgr["Ui_Settings"]);
        }
        finally
        {
            mgr.SetLanguage(originalLang);
        }
    }

    [Theory]
    [InlineData("0.0.3", "0.0.2", 1)]
    [InlineData("0.0.2", "0.0.2", 0)]
    [InlineData("0.0.3-nightly.20261202", "0.0.2", 1)]
    [InlineData("0.0.3", "0.0.3-nightly.20261202", 1)]
    [InlineData("0.0.3-nightly.20261203.1", "0.0.3-nightly.20261202.5", 1)]
    public void SemVerComparison_HandlesStableAndNightlyTagsCorrectly(string left, string right, int expectedSign)
    {
        int actual = Math.Sign(GitHubAppUpdateService.CompareSemanticVersions(left, right));
        Assert.Equal(expectedSign, actual);
    }

    [Fact]
    public void EvaluateReleases_RespectsStableAndNightlyChannels()
    {
        string json = """
        [
          {
            "tag_name": "v0.0.3-nightly.20261202",
            "name": "SoftwareManager Nightly 2026-12-02",
            "prerelease": true,
            "draft": false,
            "published_at": "2026-12-02T02:00:00Z",
            "body": "Nightly build with i18n and improved scanners",
            "html_url": "https://github.com/MohamedDaboub/SoftwareManager/releases/tag/v0.0.3-nightly.20261202",
            "assets": [
              {
                "name": "SoftwareManager-v0.0.3-nightly.20261202-win-x64.zip",
                "size": 25000000,
                "browser_download_url": "https://example.invalid/nightly.zip"
              },
              {
                "name": "SoftwareManager-v0.0.3-nightly.20261202-win-x64.zip.sha256",
                "size": 100,
                "browser_download_url": "https://example.invalid/nightly.zip.sha256"
              }
            ]
          },
          {
            "tag_name": "v0.0.2",
            "name": "SoftwareManager v0.0.2",
            "prerelease": false,
            "draft": false,
            "published_at": "2026-12-01T12:00:00Z",
            "body": "Stable v0.0.2",
            "html_url": "https://github.com/MohamedDaboub/SoftwareManager/releases/tag/v0.0.2",
            "assets": []
          }
        ]
        """;

        var stableResult = GitHubAppUpdateService.EvaluateReleasesFromJson(json, UpdateChannel.Stable, "0.0.2");
        Assert.False(stableResult.UpdateAvailable);
        Assert.Equal("v0.0.2", stableResult.LatestRelease?.TagName);

        var nightlyResult = GitHubAppUpdateService.EvaluateReleasesFromJson(json, UpdateChannel.Nightly, "0.0.2");
        Assert.True(nightlyResult.UpdateAvailable);
        Assert.Equal("v0.0.3-nightly.20261202", nightlyResult.LatestRelease?.TagName);
        Assert.True(nightlyResult.LatestRelease?.IsNightly);
        Assert.Equal("https://example.invalid/nightly.zip", nightlyResult.LatestRelease?.DownloadUrl);
        Assert.Equal("https://example.invalid/nightly.zip.sha256", nightlyResult.LatestRelease?.Sha256DownloadUrl);
    }

    [Fact]
    public void ParseWingetListOutput_ExtractsColumnsAndAvailableUpdates()
    {
        string output = """
        Nom                             ID                       Version  Disponible Source
        -----------------------------------------------------------------------------------
        Mozilla Firefox (x64 fr)        Mozilla.Firefox          132.0    133.0      winget
        Visual Studio Code              Microsoft.VisualStudioCo 1.95.0              winget
        Git                             Git.Git                  2.47.0   2.47.1     winget
        """;

        var parsed = PackageManagerScanner.ParseWingetListOutput(output);
        Assert.Equal(3, parsed.Count);

        Assert.Equal("Mozilla.Firefox", parsed[0].PackageId);
        Assert.Equal("132.0", parsed[0].DisplayVersion);
        Assert.Equal("133.0", parsed[0].AvailableVersion);
        Assert.True(parsed[0].HasUpdate);

        Assert.Null(parsed[1].AvailableVersion);
        Assert.False(parsed[1].HasUpdate);

        Assert.Equal("Git.Git", parsed[2].PackageId);
        Assert.Equal("2.47.1", parsed[2].AvailableVersion);
    }
}
