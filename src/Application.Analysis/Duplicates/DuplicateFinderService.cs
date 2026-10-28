using System.Collections.ObjectModel;
using System.IO;
using Application.Core.Models;
using Application.Security;
using Application.Security.Reputation;

namespace Application.Analysis.Duplicates;

public sealed class DuplicateFinderService : IDuplicateFinderService
{
    private readonly IFileHashCalculator _hashCalculator;
    private readonly PathGuard _pathGuard;

    public DuplicateFinderService(IFileHashCalculator hashCalculator, PathGuard pathGuard)
    {
        _hashCalculator = hashCalculator;
        _pathGuard = pathGuard;
    }

    public async Task<DuplicateScanResult> FindDuplicatesAsync(
        IEnumerable<string> targetFolders,
        IEnumerable<InstalledSoftware>? knownSoftware = null,
        IProgress<(int Scanned, int Found, string CurrentPath)>? progress = null,
        CancellationToken ct = default)
    {
        var softwareList = knownSoftware?.ToList() ?? new List<InstalledSoftware>();
        var candidateFiles = new List<FileInfo>();
        var nameToHashesMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        int scannedCount = 0;

        // 1. Découverte récursive et collecte des fichiers
        foreach (var folder in targetFolders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                continue;

            // Exclusion des arborescences système protégées par défaut
            if (_pathGuard.IsProtected(folder))
                continue;

            try
            {
                var dirInfo = new DirectoryInfo(folder);
                var files = EnumerateFilesSafe(dirInfo, ct);

                foreach (var file in files)
                {
                    ct.ThrowIfCancellationRequested();
                    scannedCount++;

                    // Ignorer les fichiers vides (0 octet)
                    if (file.Length > 0)
                    {
                        candidateFiles.Add(file);
                    }

                    if (scannedCount % 50 == 0)
                    {
                        progress?.Report((scannedCount, 0, file.FullName));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Dossier inaccessible : continuer
            }
        }

        // 2. Passe 1 : Regroupement par taille exacte en octets
        var sizeGroups = candidateFiles
            .GroupBy(f => f.Length)
            .Where(g => g.Count() > 1) // Seulement les tailles partagées par au moins 2 fichiers
            .ToList();

        var duplicateGroups = new List<DuplicateGroup>();
        int foundDuplicateFiles = 0;

        // 3. Passe 2 : Calcul de l'empreinte SHA-256 pour les fichiers de même taille
        foreach (var group in sizeGroups)
        {
            ct.ThrowIfCancellationRequested();

            var shaToFiles = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in group)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report((scannedCount, foundDuplicateFiles, file.FullName));

                var sha = await _hashCalculator.ComputeSha256Async(file.FullName, ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(sha)) continue;

                // Suivi des noms de fichiers vs hash pour identifier les fichiers de même nom avec contenu différent
                if (!nameToHashesMap.TryGetValue(file.Name, out var hashes))
                {
                    hashes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    nameToHashesMap[file.Name] = hashes;
                }
                hashes.Add(sha);

                if (!shaToFiles.TryGetValue(sha, out var list))
                {
                    list = new List<FileInfo>();
                    shaToFiles[sha] = list;
                }
                list.Add(file);
            }

            // Groupes ayant réellement au moins 2 fichiers avec le même SHA-256
            foreach (var (sha, files) in shaToFiles)
            {
                if (files.Count < 2) continue;

                var items = new ObservableCollection<DuplicateFileItem>();
                foreach (var f in files)
                {
                    var associatedSw = FindAssociatedSoftware(f.FullName, softwareList);
                    bool isProtected = _pathGuard.IsProtected(f.FullName) || IsSystemFolder(f.FullName);

                    items.Add(new DuplicateFileItem
                    {
                        FilePath = f.FullName,
                        SizeBytes = f.Length,
                        LastModified = f.LastWriteTime,
                        Sha256 = sha,
                        AssociatedSoftwareName = associatedSw?.Name,
                        IsSystemOrShared = isProtected
                    });
                }

                duplicateGroups.Add(new DuplicateGroup
                {
                    Sha256 = sha,
                    IndividualSizeBytes = group.Key,
                    Files = items
                });

                foundDuplicateFiles += files.Count;
            }
        }

        // Compter les fichiers portant le même nom mais ayant des empreintes SHA distinctes
        int diffSameName = nameToHashesMap.Count(kv => kv.Value.Count > 1);

        // Trier par volume gaspillé décroissant (priorité aux plus gros gains)
        duplicateGroups = duplicateGroups.OrderByDescending(g => g.WastedSizeBytes).ToList();

        return new DuplicateScanResult
        {
            Groups = duplicateGroups,
            ScannedFilesCount = scannedCount,
            DifferentFilesWithSameNameCount = diffSameName
        };
    }

    public async Task<DuplicateDeletionResult> DeleteSelectedDuplicatesAsync(
        IEnumerable<DuplicateFileItem> itemsToDelete,
        CancellationToken ct = default)
    {
        var toDelete = itemsToDelete.Where(i => i.IsSelectedForDeletion).ToList();
        int deleted = 0;
        long freed = 0;
        int skippedProtected = 0;
        var failed = new List<string>();

        foreach (var item in toDelete)
        {
            ct.ThrowIfCancellationRequested();

            // Règle de sécurité absolue : ne jamais supprimer des DLL, exécutables ou fichiers protégés
            if (!item.IsSafeToDelete || _pathGuard.IsProtected(item.FilePath))
            {
                skippedProtected++;
                continue;
            }

            try
            {
                if (File.Exists(item.FilePath))
                {
                    var len = item.SizeBytes;
                    File.Delete(item.FilePath);
                    deleted++;
                    freed += len;
                }
            }
            catch (Exception)
            {
                failed.Add(item.FilePath);
            }

            await Task.Yield();
        }

        return new DuplicateDeletionResult
        {
            DeletedCount = deleted,
            FreedBytes = freed,
            FailedPaths = failed,
            SkippedProtectedCount = skippedProtected
        };
    }

    private static IEnumerable<FileInfo> EnumerateFilesSafe(DirectoryInfo dir, CancellationToken ct)
    {
        var stack = new Stack<DirectoryInfo>();
        stack.Push(dir);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var current = stack.Pop();

            FileInfo[] files;
            try
            {
                files = current.GetFiles();
            }
            catch
            {
                continue; // Permission refusée
            }

            foreach (var f in files)
            {
                yield return f;
            }

            DirectoryInfo[] subDirs;
            try
            {
                subDirs = current.GetDirectories();
            }
            catch
            {
                continue;
            }

            foreach (var d in subDirs)
            {
                // Ignorer les dossiers système cachés/jonctions sensibles
                if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (d.Name.StartsWith("$") || string.Equals(d.Name, "System Volume Information", StringComparison.OrdinalIgnoreCase)) continue;

                stack.Push(d);
            }
        }
    }

    private static InstalledSoftware? FindAssociatedSoftware(string filePath, List<InstalledSoftware> softwareList)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return null;

        var normalized = PathGuard.Normalize(filePath);

        // Correspondance par InstallLocation
        foreach (var sw in softwareList)
        {
            if (!string.IsNullOrWhiteSpace(sw.InstallLocation))
            {
                var normLoc = PathGuard.Normalize(sw.InstallLocation);
                if (normalized.StartsWith(normLoc + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return sw;
                }
            }
        }

        // Correspondance par nom dans le chemin AppData
        if (normalized.Contains("\\AppData\\", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var sw in softwareList)
            {
                if (!string.IsNullOrWhiteSpace(sw.Name) && normalized.Contains("\\" + sw.Name + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return sw;
                }
            }
        }

        return null;
    }

    private static bool IsSystemFolder(string path)
    {
        var norm = PathGuard.Normalize(path);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return norm.StartsWith(win, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(sys, StringComparison.OrdinalIgnoreCase);
    }
}
