using System.Collections.ObjectModel;
using System.IO;
using Application.Core.Models;
using Application.Core.Services;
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
        var candidateFiles = new List<(FileInfo File, long LogicalBytes, long PhysicalBytes)>();
        var seenInodes = new HashSet<NtfsFileId>();
        var nameToHashesMap = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        int scannedCount = 0;

        // 1. Découverte récursive et collecte des fichiers (en ignorant les liens durs NTFS et fichiers cloud non matérialisés)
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

                    var inspected = NtfsDiskMetrics.InspectFile(file);
                    if (inspected.IsCloudPlaceholder || inspected.PhysicalBytes <= 0)
                        continue;

                    // Deux liens durs vers le même FileId partagent les mêmes blocs physiques sur le disque : pas un doublon
                    if (inspected.HasIdentity && !seenInodes.Add(inspected.FileId))
                        continue;

                    candidateFiles.Add((file, inspected.LogicalBytes, inspected.PhysicalBytes));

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

        // 2. Passe 1 : Regroupement par taille logique exacte en octets (gère aussi les fichiers compressés NTFS)
        var sizeGroups = candidateFiles
            .GroupBy(f => f.LogicalBytes)
            .Where(g => g.Count() > 1)
            .ToList();

        var duplicateGroups = new List<DuplicateGroup>();
        int foundDuplicateFiles = 0;

        // 3. Passe 2 : Calcul de l'empreinte SHA-256 pour les fichiers de même taille
        foreach (var group in sizeGroups)
        {
            ct.ThrowIfCancellationRequested();

            var shaToFiles = new Dictionary<string, List<(FileInfo File, long PhysicalBytes)>>(StringComparer.OrdinalIgnoreCase);

            foreach (var entry in group)
            {
                var file = entry.File;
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
                    list = new List<(FileInfo File, long PhysicalBytes)>();
                    shaToFiles[sha] = list;
                }
                list.Add((entry.File, entry.PhysicalBytes));
            }

            // Groupes ayant réellement au moins 2 fichiers avec le même SHA-256
            foreach (var (sha, files) in shaToFiles)
            {
                if (files.Count < 2) continue;

                var items = new ObservableCollection<DuplicateFileItem>();
                foreach (var entry in files)
                {
                    var f = entry.File;
                    var associatedSw = FindAssociatedSoftware(f.FullName, softwareList);
                    bool isProtected = _pathGuard.IsProtected(f.FullName) || IsSystemFolder(f.FullName);

                    items.Add(new DuplicateFileItem
                    {
                        FilePath = f.FullName,
                        SizeBytes = entry.PhysicalBytes,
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
        var allItems = itemsToDelete.ToList();
        var toDelete = allItems.Where(i => i.IsSelectedForDeletion).ToList();

        // Garde-fou : ne jamais supprimer la totalité des copies d'un même groupe SHA-256
        var totalByHash = allItems
            .Where(i => !string.IsNullOrWhiteSpace(i.Sha256))
            .GroupBy(i => i.Sha256, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var protectedLastCopies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in totalByHash)
        {
            if (kv.Value.Count > 1 && kv.Value.All(x => x.IsSelectedForDeletion))
            {
                // Conserver automatiquement le premier exemplaire (original)
                protectedLastCopies.Add(kv.Value[0].FilePath);
            }
        }

        int deleted = 0;
        long freed = 0;
        int skippedProtected = 0;
        var failed = new List<string>();

        foreach (var item in toDelete)
        {
            ct.ThrowIfCancellationRequested();

            // Règle de sécurité absolue : ne jamais supprimer des DLL, exécutables, fichiers protégés ou la dernière copie
            if (!item.IsSafeToDelete || _pathGuard.IsProtected(item.FilePath) || protectedLastCopies.Contains(item.FilePath))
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
        var win = PathGuard.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var sys = PathGuard.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.System));
        return norm.Equals(win, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) ||
               norm.Equals(sys, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(sys + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
