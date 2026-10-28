using Application.Core.Models;

namespace Application.Analysis.Compression;

/// <summary>
/// Algorithmes de compression transparents pris en charge nativement par Windows NTFS et CompactOS (WOF).
/// </summary>
public enum CompressionAlgorithm
{
    /// <summary>NTFS Standard LZNT1 : Universel, très rapide, compatible avec tous les volumes NTFS.</summary>
    NtfsStandard,

    /// <summary>CompactOS XPRESS4K : Compression très rapide, impact processeur quasi-nul à la lecture.</summary>
    Xpress4K,

    /// <summary>CompactOS XPRESS8K : Compromis optimal entre gain d'espace et rapidité (recommandé).</summary>
    Xpress8K,

    /// <summary>CompactOS XPRESS16K : Taux de compression supérieur, idéal pour les outils rarement mis à jour.</summary>
    Xpress16K,

    /// <summary>CompactOS LZX : Compression maximale (identique au format WIM/CAB). Gain fort sur jeux et SDKs.</summary>
    Lzx
}

/// <summary>
/// Description pédagogique des compromis d'un algorithme de compression.
/// </summary>
public sealed record CompressionAlgorithmInfo(
    CompressionAlgorithm Algorithm,
    string DisplayName,
    string CompactFlag,
    string Description,
    string SpeedRating,
    string CompressionRatioRating,
    string RecommendedFor,
    string TradeoffNotice);

/// <summary>
/// Dossier candidat à la compression ou décompression.
/// </summary>
public sealed record CompressibleFolderTarget
{
    public required string FolderPath { get; init; }
    public string FolderName => System.IO.Path.GetFileName(FolderPath);
    public long OriginalSizeBytes { get; init; }
    public string OriginalSizeFormatted => FormatBytes(OriginalSizeBytes);

    public long CompressedSizeBytes { get; init; }
    public string CompressedSizeFormatted => FormatBytes(CompressedSizeBytes);

    public long SavedBytes => Math.Max(0L, OriginalSizeBytes - CompressedSizeBytes);
    public string SavedBytesFormatted => FormatBytes(SavedBytes);

    public double SavingsPercent => OriginalSizeBytes > 0
        ? Math.Max(0.0, (double)SavedBytes / OriginalSizeBytes * 100.0)
        : 0.0;

    public bool IsCompressed => SavedBytes > 0 && SavingsPercent >= 5.0;

    public InstalledSoftware? AssociatedSoftware { get; init; }
    public bool IsProtected { get; init; }
    public string? ProtectionReason { get; init; }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} o";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} Ko";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} Mo";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} Go";
    }
}

/// <summary>
/// Résultat d'une opération de compression ou décompression.
/// </summary>
public sealed record CompressionExecutionResult
{
    public bool Success { get; init; }
    public required string TargetPath { get; init; }
    public long BeforeSizeBytes { get; init; }
    public long AfterSizeBytes { get; init; }
    public long FreedBytes => Math.Max(0L, BeforeSizeBytes - AfterSizeBytes);
    public string FreedFormatted => CompressibleFolderTarget.FormatBytes(FreedBytes);
    public double SavingsPercent => BeforeSizeBytes > 0 ? (double)FreedBytes / BeforeSizeBytes * 100.0 : 0.0;
    public string? Message { get; init; }
    public CompressionAlgorithm? AlgorithmUsed { get; init; }
}
