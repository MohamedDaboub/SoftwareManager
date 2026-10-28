using Application.Core.Models;

namespace Application.Analysis.Compression;

public interface IFolderCompressionService
{
    /// <summary>
    /// Retourne les algorithmes supportés avec leurs compromis explicites (gain vs rapidité vs compatibilité).
    /// </summary>
    IReadOnlyList<CompressionAlgorithmInfo> GetSupportedAlgorithms();

    /// <summary>
    /// Analyse un dossier pour mesurer sa taille réelle, sa taille compressée actuelle et son potentiel de gain.
    /// </summary>
    Task<CompressibleFolderTarget> AnalyzeFolderAsync(
        string folderPath,
        InstalledSoftware? associatedSoftware = null,
        CancellationToken ct = default);

    /// <summary>
    /// Compresse de manière transparente un dossier selon l'algorithme choisi (via l'utilitaire natif compact.exe).
    /// </summary>
    Task<CompressionExecutionResult> CompressFolderAsync(
        string folderPath,
        CompressionAlgorithm algorithm,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Décompresse intégralement un dossier pour lui restituer son état non compressé d'origine.
    /// </summary>
    Task<CompressionExecutionResult> DecompressFolderAsync(
        string folderPath,
        IProgress<string>? progress = null,
        CancellationToken ct = default);
}
