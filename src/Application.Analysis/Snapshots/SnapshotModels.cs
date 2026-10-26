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

public enum ResidualConfidenceLevel
{
    /// <summary>Élément strictement spécifique à l'application dans son dossier dédié (Suppression très sûre).</summary>
    High,
    /// <summary>Fichier dans un répertoire temporaire ou raccourci utilisateur (À vérifier).</summary>
    Medium,
    /// <summary>Composant partagé, runtime ou bibliothèque système (Risque élevé de partage, exclu par défaut).</summary>
    LowRiskWarning
}

public sealed class GuidedResidualFileItem
{
    public required SnapshotFileEntry File { get; init; }
    public required ResidualConfidenceLevel Confidence { get; init; }
    public required string Reason { get; init; }
    public bool IsSelected { get; set; }
    public bool StillExistsOnDisk { get; init; } = true;

    public string ConfidenceLabel => Confidence switch
    {
        ResidualConfidenceLevel.High => "🟢 Sûr (Dédié)",
        ResidualConfidenceLevel.Medium => "🟡 À vérifier",
        ResidualConfidenceLevel.LowRiskWarning => "🔴 Risque élevé (Partagé)",
        _ => "Inconnu"
    };

    public string ConfidenceColor => Confidence switch
    {
        ResidualConfidenceLevel.High => "#10B981",
        ResidualConfidenceLevel.Medium => "#F59E0B",
        ResidualConfidenceLevel.LowRiskWarning => "#EF4444",
        _ => "#94A3B8"
    };
}

public sealed class GuidedResidualRegistryItem
{
    public required SnapshotRegistryEntry Entry { get; init; }
    public required ResidualConfidenceLevel Confidence { get; init; }
    public required string Reason { get; init; }
    public bool IsSelected { get; set; }
    public bool StillExistsInRegistry { get; init; } = true;

    public string ConfidenceLabel => Confidence switch
    {
        ResidualConfidenceLevel.High => "🟢 Sûr (Clé App)",
        ResidualConfidenceLevel.Medium => "🟡 À vérifier",
        ResidualConfidenceLevel.LowRiskWarning => "🔴 Risque élevé (Partagé)",
        _ => "Inconnu"
    };

    public string ConfidenceColor => Confidence switch
    {
        ResidualConfidenceLevel.High => "#10B981",
        ResidualConfidenceLevel.Medium => "#F59E0B",
        ResidualConfidenceLevel.LowRiskWarning => "#EF4444",
        _ => "#94A3B8"
    };
}

public sealed record GuidedCleanupPlan
{
    public required string DiffId { get; init; }
    public required string AppName { get; init; }
    public string? OfficialUninstallString { get; init; }
    public bool HasOfficialUninstaller => !string.IsNullOrWhiteSpace(OfficialUninstallString);
    public IReadOnlyList<GuidedResidualFileItem> RemainingFiles { get; init; } = Array.Empty<GuidedResidualFileItem>();
    public IReadOnlyList<GuidedResidualRegistryItem> RemainingRegistryKeys { get; init; } = Array.Empty<GuidedResidualRegistryItem>();
    public long TotalRemainingSizeBytes { get; init; }
    public int SafeItemsCount { get; init; }
    public int ReviewItemsCount { get; init; }
    public int RiskyItemsCount { get; init; }
}

public sealed record RollbackResult(
    bool Success,
    int FilesDeletedCount,
    int RegistryKeysDeletedCount,
    long FreedBytes,
    IReadOnlyList<string> Errors);
