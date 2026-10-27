using Application.Analysis.Cleanup;
using Application.Core.Models;
using Xunit;

namespace Application.Tests;

public class CleanupAnalyzerTests
{
    private static CleanupRecommendation Of(IReadOnlyList<CleanupRecommendation> r, InstalledSoftware s) => r.Single(x => x.Item.Id == s.Id);

    [Fact]
    public void Superseded_runtime_patch_is_likely_unneeded_and_latest_is_required()
    {
        var old = T.Sw("Microsoft .NET Runtime - 8.0.1 (x64)");
        var cur = T.Sw("Microsoft .NET Runtime - 8.0.10 (x64)");
        var r = new CleanupAnalyzer().Analyze(new[] { old, cur });
        Assert.Equal(CleanupCategory.LikelyUnneeded, Of(r, old).Category);
        Assert.Equal(CleanupCategory.PotentiallyRequired, Of(r, cur).Category);
    }

    [Fact]
    public void Older_runtime_branch_is_never_flagged_unneeded()
    {
        var six = T.Sw("Microsoft .NET Runtime - 6.0.25 (x64)");
        var eight = T.Sw("Microsoft .NET Runtime - 8.0.10 (x64)");
        var r = new CleanupAnalyzer().Analyze(new[] { six, eight });
        Assert.Equal(CleanupCategory.PotentiallyRequired, Of(r, six).Category);
    }

    [Fact]
    public void Runtime_flavors_are_not_compared_with_each_other()
    {
        var core = T.Sw("Microsoft .NET Runtime - 8.0.1 (x64)");
        var desktop = T.Sw("Microsoft Windows Desktop Runtime - 8.0.10 (x64)");
        var r = new CleanupAnalyzer().Analyze(new[] { core, desktop });
        Assert.Equal(CleanupCategory.PotentiallyRequired, Of(r, core).Category);
    }

    [Fact]
    public void Older_sdk_branch_needs_review_not_unneeded()
    {
        var six = T.Sw("Microsoft .NET SDK 6.0.400 (x64)");
        var eight = T.Sw("Microsoft .NET SDK 8.0.100 (x64)");
        var r = new CleanupAnalyzer().Analyze(new[] { six, eight });
        Assert.Equal(CleanupCategory.NeedsReview, Of(r, six).Category);
        Assert.Equal(CleanupCategory.PotentiallyRequired, Of(r, eight).Category);
    }

    [Fact]
    public void Same_band_older_sdk_is_likely_unneeded()
    {
        var a = T.Sw("Microsoft .NET SDK 8.0.100 (x64)");
        var b = T.Sw("Microsoft .NET SDK 8.0.101 (x64)");
        var r = new CleanupAnalyzer().Analyze(new[] { a, b });
        Assert.Equal(CleanupCategory.LikelyUnneeded, Of(r, a).Category);
    }

    [Fact]
    public void Old_install_date_alone_never_makes_something_unneeded()
    {
        var old = T.Sw("Python 3.8.10 (64-bit)", date: new DateOnly(2015, 1, 1));
        var cur = T.Sw("Python 3.12.1 (64-bit)", date: new DateOnly(2024, 1, 1));
        var r = new CleanupAnalyzer().Analyze(new[] { old, cur });
        Assert.Equal(CleanupCategory.NeedsReview, Of(r, old).Category);
        Assert.DoesNotContain(r, x => x.Category == CleanupCategory.LikelyUnneeded);
    }

    [Fact]
    public void Dotnet_framework_and_system_components_are_protected_and_unselectable()
    {
        var fw = T.Sw("Microsoft .NET Framework 4.8 SDK");
        var hidden = T.Sw("Python 3.12.1 Core Interpreter (64-bit)", system: true);
        var r = new CleanupAnalyzer().Analyze(new[] { fw, hidden });
        Assert.All(r, x => { Assert.Equal(CleanupCategory.ProtectedSystem, x.Category); Assert.False(x.CanBeSelected); });
    }

    [Fact]
    public void Known_consumer_makes_java_potentially_required_and_is_listed()
    {
        var jdk = T.Sw("Eclipse Temurin JDK with Hotspot 17.0.9+9 (x64)", publisher: "Eclipse Adoptium");
        var ide = T.Sw("Android Studio", publisher: "Google") with { DevTool = DevToolKind.None };
        var r = new CleanupAnalyzer().Analyze(new[] { jdk, ide });
        var rec = Of(r, jdk);
        Assert.Equal(CleanupCategory.PotentiallyRequired, rec.Category);
        Assert.Contains("Android Studio", rec.Dependents);
    }

    [Fact]
    public void Visual_studio_managed_component_advises_installer()
    {
        var sdk = T.Sw("Microsoft .NET SDK 8.0.100 (x64)", location: @"C:\Program Files\Microsoft Visual Studio\2022\Community\dotnet");
        var rec = new CleanupAnalyzer().Analyze(new[] { sdk }).Single();
        Assert.True(rec.ManagedByVisualStudio);
        Assert.Contains("Visual Studio Installer", rec.Advice);
    }

    [Fact]
    public void Unknown_size_is_reported_not_invented()
    {
        var rec = new CleanupAnalyzer().Analyze(new[] { T.Sw("CMake") }).Single();
        Assert.Null(rec.EstimatedSizeBytes);
        var summary = CleanupSummary.From(new[] { rec });
        Assert.Equal(0, summary.KnownBytes);
        Assert.Equal(1, summary.UnknownSizeCount);
    }

    [Fact]
    public void Persona_Gamer_ProtectsGamePlatform()
    {
        var steam = T.Sw("Steam", publisher: "Valve Corporation", uninstall: @"C:\Windows\regedit.exe") with { DevTool = DevToolKind.None };
        var analyzer = new CleanupAnalyzer();

        var standardRec = analyzer.Analyze(new[] { steam }, UserProfileKind.StandardUser).Single();
        Assert.Equal(CleanupCategory.NeedsReview, standardRec.Category);

        var gamerRec = analyzer.Analyze(new[] { steam }, UserProfileKind.Gamer).Single();
        Assert.Equal(CleanupCategory.PotentiallyRequired, gamerRec.Category);
        Assert.Contains(gamerRec.Reasons, r => r.Contains("Joueur PC"));
    }

    [Fact]
    public void ExclusionList_ProtectsSoftwareFromRecommendation()
    {
        var app = T.Sw("VLC Media Player", publisher: "VideoLAN") with { DevTool = DevToolKind.None };
        var exclusions = new HashSet<string> { app.Id };

        var rec = new CleanupAnalyzer().Analyze(new[] { app }, UserProfileKind.StandardUser, exclusions).Single();

        Assert.Equal(CleanupCategory.ProtectedSystem, rec.Category);
        Assert.False(rec.CanBeSelected);
        Assert.Contains(rec.Reasons, r => r.Contains("exclusions personnalisée"));
    }

    [Fact]
    public void OrphanApp_IsMarkedLikelyUnneeded()
    {
        var orphan = T.Sw("Old Removed Game", publisher: "Old Studio", uninstall: @"Z:\unconnected_drive\uninstall.exe") with
        {
            DevTool = DevToolKind.None
        };

        var rec = new CleanupAnalyzer().Analyze(new[] { orphan }, UserProfileKind.StandardUser).Single();

        Assert.Equal(CleanupCategory.LikelyUnneeded, rec.Category);
        Assert.Contains(rec.Reasons, r => r.Contains("orpheline"));
    }
}
