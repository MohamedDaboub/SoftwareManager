using Application.Core.Models;

namespace Application.Analysis.Duplicates;

public interface IDuplicateFinderService
{
    /// <summary>
    /// Recherche les fichiers en doublon dans les dossiers cibles à l'aide d'une approche en 2 passes (taille puis SHA-256).
    /// </summary>
    Task<DuplicateScanResult> FindDuplicatesAsync(
        IEnumerable<string> targetFolders,
        IEnumerable<InstalledSoftware>? knownSoftware = null,
        IProgress<(int Scanned, int Found, string CurrentPath)>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Supprime de manière sécurisée les fichiers sélectionnés par l'utilisateur (avec vérification PathGuard et interdiction DLL/système).
    /// </summary>
    Task<DuplicateDeletionResult> DeleteSelectedDuplicatesAsync(
        IEnumerable<DuplicateFileItem> itemsToDelete,
        CancellationToken ct = default);
}
