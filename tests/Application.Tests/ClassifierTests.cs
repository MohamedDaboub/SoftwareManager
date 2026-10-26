using Application.Core.Models;
using Xunit;

namespace Application.Tests;

public class ClassifierTests
{
    [Theory]
    [InlineData("Microsoft .NET SDK 8.0.100 (x64)", DevToolKind.DotNetSdk)]
    [InlineData("Microsoft .NET Runtime - 8.0.1 (x64)", DevToolKind.DotNetRuntime)]
    [InlineData("Microsoft Windows Desktop Runtime - 8.0.1 (x64)", DevToolKind.DotNetRuntime)]
    [InlineData("Microsoft ASP.NET Core 8.0.1 - Shared Framework (x64)", DevToolKind.DotNetRuntime)]
    [InlineData("Microsoft .NET Framework 4.8 SDK", DevToolKind.DotNetFramework)]
    [InlineData("Visual Studio Build Tools 2022", DevToolKind.VisualStudioBuildTools)]
    [InlineData("Visual Studio Community 2022", DevToolKind.VisualStudio)]
    [InlineData("Microsoft Visual Studio Code", DevToolKind.None)]
    [InlineData("CMake", DevToolKind.CMake)]
    [InlineData("Python 3.12.1 (64-bit)", DevToolKind.Python)]
    [InlineData("Node.js", DevToolKind.NodeJs)]
    [InlineData("Eclipse Temurin JDK with Hotspot 17.0.9+9 (x64)", DevToolKind.Java)]
    [InlineData("Git", DevToolKind.Git)]
    [InlineData("JavaScript Toolkit", DevToolKind.None)]
    [InlineData("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.38.33135", DevToolKind.VcRedistributable)]
    public void Classifies(string name, DevToolKind expected) =>
        Assert.Equal(expected, DevToolClassifier.Classify(name, "x"));

    [Fact]
    public void Component_version_prefers_name_for_dotnet()
    {
        var s = T.Sw("Microsoft .NET Runtime - 8.0.1 (x64)", version: "64.12.5.33");
        Assert.Equal(new Version(8, 0, 1), s.GetComponentVersion());
    }

    [Fact]
    public void Deduplicator_merges_identical_entries_and_keeps_best_data()
    {
        var a = T.Sw("Foo", "1.0", "Bar", uninstall: null) with { DevTool = DevToolKind.None };
        var b = (T.Sw("Foo", "1.0", "Bar", uninstall: @"C:\foo\u.exe", size: 100)) with { DevTool = DevToolKind.None };
        var merged = SoftwareDeduplicator.Merge(new[] { a, b });
        var one = Assert.Single(merged);
        Assert.Equal(@"C:\foo\u.exe", one.UninstallString);
    }

    [Fact]
    public void Deduplicator_keeps_per_user_and_per_machine_separate()
    {
        var a = T.Sw("Foo", "1.0", "Bar");
        var b = a with { Id = "other", IsPerUser = true };
        Assert.Equal(2, SoftwareDeduplicator.Merge(new[] { a, b }).Count);
    }
}
