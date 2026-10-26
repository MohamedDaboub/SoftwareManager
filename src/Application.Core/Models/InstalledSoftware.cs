namespace Application.Core.Models;

public enum CpuArchitecture { Unknown, X86, X64, Arm64 }

public enum DetectionConfidence { Low, Medium, High }

public enum InstallationKind
{
    Win32,
    Msi,
    Appx,
    DevTool,
    Winget,
    Chocolatey,
    Scoop,
    Portable,
    Unknown
}

public enum DevToolKind
{
    None, DotNetFramework, DotNetSdk, DotNetRuntime, VisualStudio, VisualStudioBuildTools,
    MSBuild, CMake, Ninja, Gcc, Clang, Python, NodeJs, Java, Git, Rust, Go,
    WindowsSdk, VcRedistributable
}

/// <summary>Logiciel détecté. Les tailles « déclarée » et « mesurée » sont volontairement distinctes ; null = inconnue.</summary>
public sealed record InstalledSoftware
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? DisplayVersion { get; init; }
    public DateOnly? InstallDate { get; init; }
    public CpuArchitecture Architecture { get; init; } = CpuArchitecture.Unknown;
    public InstallationKind InstallationKind { get; init; } = InstallationKind.Win32;
    public long? DeclaredSizeBytes { get; init; }
    public long? MeasuredSizeBytes { get; init; }
    public long? CacheSizeBytes { get; init; }
    public long? UserDataSizeBytes { get; init; }
    public DateTime? LastMeasuredDate { get; init; }
    public string? InstallLocation { get; init; }
    public string Source { get; init; } = "";
    public string? DisplayIcon { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string? WindowsInstallerProductCode { get; init; }
    public string? PackageFullName { get; init; }
    public string? PackageId { get; init; }
    public bool IsSystemComponent { get; init; }
    public bool IsPerUser { get; init; }
    public DetectionConfidence Confidence { get; init; } = DetectionConfidence.Low;
    public DevToolKind DevTool { get; init; } = DevToolKind.None;
    public string? AvailableVersion { get; init; }
    public bool? HasUpdate => !string.IsNullOrWhiteSpace(AvailableVersion);

    public bool HasUninstaller =>
        !string.IsNullOrWhiteSpace(UninstallString) ||
        !string.IsNullOrWhiteSpace(QuietUninstallString) ||
        !string.IsNullOrWhiteSpace(WindowsInstallerProductCode) ||
        !string.IsNullOrWhiteSpace(PackageFullName) ||
        InstallationKind == InstallationKind.Portable;

    /// <summary>Taille mesurée si disponible, sinon déclarée, sinon null (« Taille inconnue »).</summary>
    public long? EstimatedSizeBytes => MeasuredSizeBytes ?? DeclaredSizeBytes;

    /// <summary>Total de l'espace associé (mesuré + cache + données locales).</summary>
    public long? TotalEstimatedSpaceBytes
    {
        get
        {
            if (EstimatedSizeBytes is null && CacheSizeBytes is null && UserDataSizeBytes is null)
                return null;
            return (EstimatedSizeBytes ?? 0) + (CacheSizeBytes ?? 0) + (UserDataSizeBytes ?? 0);
        }
    }
}
