using Application.Core.Models;

namespace Application.Tests;

internal static class T
{
    public static InstalledSoftware Sw(string name, string? version = null, string? publisher = "Microsoft Corporation",
        string? uninstall = @"""C:\Setup\u.exe"" /uninstall", string? location = null, bool system = false,
        DateOnly? date = null, long? size = null, string? msi = null) => new()
    {
        Id = Guid.NewGuid().ToString(),
        Name = name,
        DisplayVersion = version,
        Publisher = publisher,
        Architecture = CpuArchitecture.X64,
        UninstallString = uninstall,
        InstallLocation = location,
        IsSystemComponent = system,
        InstallDate = date,
        DeclaredSizeBytes = size,
        WindowsInstallerProductCode = msi,
        DevTool = DevToolClassifier.Classify(name, publisher),
    };
}
