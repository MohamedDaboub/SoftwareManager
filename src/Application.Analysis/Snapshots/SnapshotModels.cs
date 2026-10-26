using System;
using System.Collections.Generic;

namespace Application.Analysis.Snapshots;

public sealed record SnapshotFileEntry(
    string RelativePath,
    string FullPath,
    long SizeBytes,
    DateTime LastModified);

public sealed record SnapshotRegistryEntry(
    string KeyPath,
    string? DisplayName,
    string? DisplayVersion,
    string? Publisher,
    string? UninstallString);

public sealed record SystemSnapshot
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public IReadOnlyList<SnapshotFileEntry> Files { get; init; } = Array.Empty<SnapshotFileEntry>();
    public IReadOnlyList<SnapshotRegistryEntry> RegistryKeys { get; init; } = Array.Empty<SnapshotRegistryEntry>();
    public long TotalSizeBytes { get; init; }
    public int TotalFilesCount => Files.Count;
    public int TotalRegistryCount => RegistryKeys.Count;
}

public sealed record SnapshotDiff
{
    public required string DiffId { get; init; }
    public required string Name { get; init; }
    public required string BeforeSnapshotId { get; init; }
    public required string AfterSnapshotId { get; init; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public IReadOnlyList<SnapshotFileEntry> AddedFiles { get; init; } = Array.Empty<SnapshotFileEntry>();
    public IReadOnlyList<SnapshotFileEntry> ModifiedFiles { get; init; } = Array.Empty<SnapshotFileEntry>();
    public IReadOnlyList<string> DeletedFiles { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SnapshotRegistryEntry> AddedRegistryKeys { get; init; } = Array.Empty<SnapshotRegistryEntry>();
    public long TotalAddedSizeBytes { get; init; }

    public int TotalAddedFilesCount => AddedFiles.Count;
    public int TotalAddedRegistryCount => AddedRegistryKeys.Count;
}

public sealed record RollbackResult(
    bool Success,
    int FilesDeletedCount,
    int RegistryKeysDeletedCount,
    long FreedBytes,
    IReadOnlyList<string> Errors);
