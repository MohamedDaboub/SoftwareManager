namespace Application.Analysis.Caches;

public sealed record DevCacheItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ToolName { get; init; }
    public required string Path { get; init; }
    public required string Description { get; init; }
    public long? SizeBytes { get; init; }
    public long? LogicalSizeBytes { get; init; }
    public long? SharedHardlinkBytes { get; init; }
    public bool Exists { get; init; }
    public bool SafeToClean { get; init; } = true;
    public string Category { get; init; } = "Développement";
}

public sealed record DevCacheScanResult(
    IReadOnlyList<DevCacheItem> Items,
    long TotalSizeBytes);
