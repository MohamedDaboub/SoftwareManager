namespace Application.Analysis.Residuals;

public enum ResidualType
{
    InstallationFolder,
    UserDataFolder,
    CacheFolder,
    ProgramDataFolder,
    BrokenShortcut,
    RegistryKey
}

public sealed record ResidualItem
{
    public required string Id { get; init; }
    public required string SoftwareName { get; init; }
    public required string Path { get; init; }
    public ResidualType Type { get; init; }
    public required string Explanation { get; init; }
    public long? SizeBytes { get; init; }
    public bool IsSafeToDelete { get; init; }
}

public sealed record ResidualScanResult(
    string SoftwareName,
    IReadOnlyList<ResidualItem> Items,
    long TotalFreedBytes);
