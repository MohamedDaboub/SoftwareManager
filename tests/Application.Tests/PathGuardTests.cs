using Application.Security;
using Xunit;

namespace Application.Tests;

public class PathGuardTests
{
    private static PathGuard Guard() => new(
        new[] { @"C:\Windows", @"C:\Program Files\WindowsApps", @"C:\Program Files\Common Files" },
        new[] { @"C:\Program Files", @"C:\Users\me", @"C:\Users\me\AppData\Local" });

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"C:\windows\system32\drivers")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\Program Files\WindowsApps\Foo")]
    [InlineData(@"C:\")]
    [InlineData(@"C:")]
    [InlineData(@"C:\Users\me")]
    [InlineData(@"\\server\share")]
    [InlineData(@"relative\path")]
    [InlineData(@"C:\Foo\..\Windows")]
    [InlineData("")]
    public void Protected_paths_are_protected(string path) => Assert.True(Guard().IsProtected(path));

    [Theory]
    [InlineData(@"C:\Program Files\MyApp")]
    [InlineData(@"C:\Users\me\AppData\Local\MyApp")]
    public void Ordinary_app_folders_are_not_protected(string path) => Assert.False(Guard().IsProtected(path));

    [Fact]
    public void Deletion_requires_strictly_inside_approved_root()
    {
        var g = Guard();
        Assert.True(g.IsAllowedForDeletion(@"C:\Program Files\MyApp\cache", @"C:\Program Files\MyApp"));
        Assert.False(g.IsAllowedForDeletion(@"C:\Program Files\MyApp", @"C:\Program Files\MyApp"));
        Assert.False(g.IsAllowedForDeletion(@"C:\Program Files\MyApp2\x", @"C:\Program Files\MyApp")); // préfixe de nom, pas de dossier
        Assert.False(g.IsAllowedForDeletion(@"C:\Program Files\MyApp\..\Other", @"C:\Program Files\MyApp"));
    }

    [Fact]
    public void Deletion_refused_when_root_itself_is_protected()
    {
        var g = Guard();
        Assert.False(g.IsAllowedForDeletion(@"C:\Windows\Temp\x", @"C:\Windows"));
        Assert.False(g.IsAllowedForDeletion(@"C:\Program Files\MyApp", @"C:\Program Files"));
    }
}
