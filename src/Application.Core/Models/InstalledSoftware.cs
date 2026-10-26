namespace Application.Core.Models;

public enum CpuArchitecture { Unknown, X86, X64, Arm64 }

public enum DetectionConfidence { Low, Medium, High }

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
    public long? DeclaredSizeBytes { get; init; }
    public long? MeasuredSizeBytes { get; init; }
    public string? InstallLocation { get; init; }
    public string Source { get; init; } = "";
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string? WindowsInstallerProductCode { get; init; }
    public bool IsSystemComponent { get; init; }
    public bool IsPerUser { get; init; }
    public DetectionConfidence Confidence { get; init; } = DetectionConfidence.Low;
    public DevToolKind DevTool { get; init; } = DevToolKind.None;

    public bool HasUninstaller =>
        !string.IsNullOrWhiteSpace(UninstallString) ||
        !string.IsNullOrWhiteSpace(QuietUninstallString) ||
        !string.IsNullOrWhiteSpace(WindowsInstallerProductCode);

    /// <summary>Taille mesurée si disponible, sinon déclarée, sinon null (« Taille inconnue »).</summary>
    public long? EstimatedSizeBytes => MeasuredSizeBytes ?? DeclaredSizeBytes;
}
