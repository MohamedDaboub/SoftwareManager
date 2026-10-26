using Application.Security;
using Xunit;

namespace Application.Tests;

public class RegistryGuardTests
{
    [Theory]
    [InlineData("SOFTWARE\\Microsoft\\Windows\\CurrentVersion")]
    [InlineData("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion")]
    [InlineData("SYSTEM\\CurrentControlSet\\Services")]
    [InlineData("SOFTWARE\\Classes\\CLSID")]
    [InlineData("SECURITY")]
    [InlineData("SAM")]
    [InlineData("SOFTWARE\\Google")] // Trop haut dans l'arborescence
    public void IsProtectedKey_ProtectsSystemAndRootKeys(string path)
    {
        Assert.True(RegistryGuard.IsProtectedKey(path));
    }

    [Theory]
    [InlineData("Software\\MyCompany\\MyProduct")]
    [InlineData("Software\\VideoLAN\\VLC")]
    [InlineData("Software\\Audacity\\Audacity")]
    public void IsProtectedKey_AllowsDeepCustomApplicationKeys(string path)
    {
        Assert.False(RegistryGuard.IsProtectedKey(path));
    }

    [Fact]
    public void IsSafeForResidualRemoval_AllowsValidProductSubkey()
    {
        bool safe = RegistryGuard.IsSafeForResidualRemoval(@"Software\VideoLAN\VLC", "VLC", "VideoLAN");
        Assert.True(safe);
    }

    [Fact]
    public void IsSafeForResidualRemoval_RefusesProtectedPublishers()
    {
        bool safe = RegistryGuard.IsSafeForResidualRemoval(@"Software\Microsoft\Windows\AppX", "Windows", "Microsoft Corporation");
        Assert.False(safe);
    }

    [Fact]
    public void IsSafeForResidualRemoval_RefusesMismatchedAppName()
    {
        bool safe = RegistryGuard.IsSafeForResidualRemoval(@"Software\Vendor\Photoshop", "Notepad", "Vendor");
        Assert.False(safe);
    }
}
