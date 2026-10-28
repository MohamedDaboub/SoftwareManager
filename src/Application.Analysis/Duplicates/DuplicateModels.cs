using System.Collections.ObjectModel;
using System.ComponentModel;
using Application.Core.Models;

namespace Application.Analysis.Duplicates;

/// <summary>
/// Fichier identifié comme composant d'un groupe de doublons.
/// </summary>
public sealed class DuplicateFileItem : INotifyPropertyChanged
{
    public required string FilePath { get; init; }
    public string FileName => System.IO.Path.GetFileName(FilePath);
    public string DirectoryPath => System.IO.Path.GetDirectoryName(FilePath) ?? "";
    public string Extension => System.IO.Path.GetExtension(FilePath).ToLowerInvariant();
    public long SizeBytes { get; init; }
    public string SizeFormatted => FormatBytes(SizeBytes);
    public DateTime LastModified { get; init; }
    public required string Sha256 { get; init; }

    /// <summary>Application installée associée si le fichier réside dans son dossier d'installation ou AppData.</summary>
    public string? AssociatedSoftwareName { get; init; }

    /// <summary>Indique si le fichier est une bibliothèque partagée (.dll, .sys, etc.) ou dans un emplacement système.</summary>
    public bool IsSystemOrShared { get; init; }

    /// <summary>
    /// Règle déontologique : Ne jamais supprimer ou remplacer automatiquement des DLL, pilotes ou exécutables.
    /// Seuls les fichiers de données ou caches peuvent être marqués comme sûrs à supprimer manuellement.
    /// </summary>
    public bool IsSafeToDelete => !IsSystemOrShared && !IsExecutableOrLibrary(Extension);

    public string SafetyReason => IsSystemOrShared
        ? "Bibliothèque partagée ou composant système protégé. La suppression est strictement interdite pour éviter d'endommager Windows."
        : (IsExecutableOrLibrary(Extension)
            ? "Exécutable ou binaire d'application. Ne doit pas être supprimé sans désinstallation officielle."
            : "Fichier de données ou document dupliqué. Peut être nettoyé si vous conservez l'original.");

    private bool _isSelectedForDeletion;
    public bool IsSelectedForDeletion
    {
        get => _isSelectedForDeletion;
        set
        {
            if (_isSelectedForDeletion != value)
            {
                _isSelectedForDeletion = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelectedForDeletion)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private static bool IsExecutableOrLibrary(string ext) => ext is ".dll" or ".sys" or ".drv" or ".ocx" or ".exe" or ".cpl";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} o";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} Ko";
        if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} Mo";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} Go";
    }
}

/// <summary>
/// Groupe de fichiers partageant un contenu cryptographique rigoureusement identique (même SHA-256).
/// </summary>
public sealed class DuplicateGroup
{
    public required string Sha256 { get; init; }
    public long IndividualSizeBytes { get; init; }
    public string IndividualSizeFormatted => DuplicateFileItem.FormatBytes(IndividualSizeBytes);

    public ObservableCollection<DuplicateFileItem> Files { get; init; } = new();

    public string FirstFileName => Files.FirstOrDefault()?.FileName ?? "Fichier";
    public string FirstFilePath => Files.FirstOrDefault()?.FilePath ?? "";

    public int FileCount => Files.Count;
    public long TotalSizeBytes => IndividualSizeBytes * FileCount;

    /// <summary>Espace gaspillé en double (somme des exemplaires superflus = Total - 1 exemplaire conservé).</summary>
    public long WastedSizeBytes => FileCount > 1 ? IndividualSizeBytes * (FileCount - 1) : 0L;
    public string WastedSizeFormatted => DuplicateFileItem.FormatBytes(WastedSizeBytes);

    public bool HasSafeDeletions => Files.Any(f => f.IsSafeToDelete);

    public void KeepNewest()
    {
        var sorted = Files.OrderByDescending(f => f.LastModified).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            // Conserver le premier (plus récent), cocher les suivants s'ils sont sûrs
            sorted[i].IsSelectedForDeletion = (i > 0) && sorted[i].IsSafeToDelete;
        }
    }

    public void KeepOldest()
    {
        var sorted = Files.OrderBy(f => f.LastModified).ToList();
        for (int i = 0; i < sorted.Count; i++)
        {
            // Conserver le premier (plus ancien), cocher les suivants s'ils sont sûrs
            sorted[i].IsSelectedForDeletion = (i > 0) && sorted[i].IsSafeToDelete;
        }
    }

    public void ClearSelections()
    {
        foreach (var f in Files) f.IsSelectedForDeletion = false;
    }
}

/// <summary>
/// Bilan global d'un scan de recherche de doublons.
/// </summary>
public sealed record DuplicateScanResult
{
    public required IReadOnlyList<DuplicateGroup> Groups { get; init; }
    public int ScannedFilesCount { get; init; }
    public int DuplicateGroupsCount => Groups.Count;
    public int TotalDuplicateFilesCount => Groups.Sum(g => g.FileCount);
    public long TotalWastedBytes => Groups.Sum(g => g.WastedSizeBytes);
    public string TotalWastedFormatted => DuplicateFileItem.FormatBytes(TotalWastedBytes);

    /// <summary>Nombre de fichiers portant le même nom mais ayant un contenu différent (distincts des vrais doublons).</summary>
    public int DifferentFilesWithSameNameCount { get; init; }
}

public sealed record DuplicateDeletionResult
{
    public int DeletedCount { get; init; }
    public long FreedBytes { get; init; }
    public string FreedFormatted => DuplicateFileItem.FormatBytes(FreedBytes);
    public IReadOnlyList<string> FailedPaths { get; init; } = Array.Empty<string>();
    public int SkippedProtectedCount { get; init; }
}
