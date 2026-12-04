using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Services;
using Application.Security;

namespace Application.Analysis.Disk;

public sealed class DiskSpaceAnalyzer
{
    private readonly PathGuard _pathGuard;

    public DiskSpaceAnalyzer(PathGuard? pathGuard = null)
    {
        _pathGuard = pathGuard ?? PathGuard.CreateDefault();
    }

    /// <summary>
    /// Récupère la liste des lecteurs physiques et logiques disponibles avec leur taux d'occupation.
    /// </summary>
    public IReadOnlyList<DiskDriveInfo> GetDrives()
    {
        var result = new List<DiskDriveInfo>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (!d.IsReady) continue;

                try
                {
                    result.Add(new DiskDriveInfo(
                        DriveLetter: d.Name.TrimEnd('\\'),
                        VolumeLabel: string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.DriveType.ToString() : d.VolumeLabel,
                        TotalSizeBytes: d.TotalSize,
                        FreeSpaceBytes: d.AvailableFreeSpace,
                        UsedSpaceBytes: d.TotalSize - d.AvailableFreeSpace,
                        DriveFormat: d.DriveFormat,
                        DriveType: d.DriveType));
                }
                catch
                {
                    // Ignorer les lecteurs amovibles qui se déconnectent
                }
            }
        }
        catch
        {
            // Erreur globale d'énumération de lecteurs
        }

        return result.OrderBy(d => d.DriveLetter).ToList();
    }

    /// <summary>
    /// Calcule la ventilation de l'espace occupé par catégorie (Applications, Caches, Données utilisateur, Fichiers temp, Système).
    /// </summary>
    public Task<DiskCategoryBreakdown> GetCategoryBreakdownAsync(
        string driveLetter,
        long appsTotalBytes,
        long cachesTotalBytes,
        CancellationToken ct = default) =>
        GetCategoryBreakdownAsync(driveLetter, appsTotalBytes, cachesTotalBytes, null, ct);

    public async Task<DiskCategoryBreakdown> GetCategoryBreakdownAsync(
        string driveLetter,
        long appsTotalBytes,
        long cachesTotalBytes,
        IReadOnlySet<string>? excludedAppDirectories,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var normalizedInput = string.IsNullOrWhiteSpace(driveLetter)
                ? @"C:\"
                : (driveLetter.Trim().Length == 1 && char.IsLetter(driveLetter.Trim()[0])
                    ? $"{driveLetter.Trim()}:\\"
                    : driveLetter.Trim());
            var driveRoot = Path.GetPathRoot(normalizedInput);
            if (string.IsNullOrWhiteSpace(driveRoot)) driveRoot = @"C:\";
            var driveInfo = new DriveInfo(driveRoot);

            long totalDisk = driveInfo.IsReady ? driveInfo.TotalSize : 100_000_000_000;
            long freeDisk = driveInfo.IsReady ? driveInfo.AvailableFreeSpace : 20_000_000_000;
            long usedDisk = Math.Max(0, totalDisk - freeDisk);

            var seenFiles = new HashSet<NtfsFileId>();

            // Mesure physique sécurisée (lecture seule) des fichiers temporaires
            long tempBytes = 0;
            var userTemp = Path.GetTempPath();
            if (Directory.Exists(userTemp) && userTemp.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                tempBytes += NtfsDiskMetrics.MeasureDirectory(userTemp, ct, seenFiles, maxDepth: 2).PhysicalBytes;
            }

            var winTemp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp");
            if (Directory.Exists(winTemp) && winTemp.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                tempBytes += NtfsDiskMetrics.MeasureDirectory(winTemp, ct, seenFiles, maxDepth: 1).PhysicalBytes;
            }

            // Mesure des données utilisateur AppData (Local + Roaming) sans recouper les applications ou Temp déjà mesurés
            long userDataBytes = 0;
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (Directory.Exists(localAppData) && localAppData.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                userDataBytes += NtfsDiskMetrics.MeasureDirectory(localAppData, ct, seenFiles, excludedAppDirectories, maxDepth: 2).PhysicalBytes;
            }

            var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (Directory.Exists(roamingAppData) && roamingAppData.StartsWith(driveRoot, StringComparison.OrdinalIgnoreCase))
            {
                userDataBytes += NtfsDiskMetrics.MeasureDirectory(roamingAppData, ct, seenFiles, excludedAppDirectories, maxDepth: 2).PhysicalBytes;
            }

            // Ne soustraire que l'intersection raisonnable avec AppData sans annuler les données utilisateur
            long maxOverlapCaches = userDataBytes > 0 ? Math.Min(cachesTotalBytes / 2, userDataBytes / 2) : 0;
            userDataBytes = Math.Max(0, userDataBytes - maxOverlapCaches);
            long accountedApps = Math.Min(appsTotalBytes, usedDisk);
            long accountedCaches = Math.Min(cachesTotalBytes, Math.Max(0, usedDisk - accountedApps));
            long accountedUser = Math.Min(userDataBytes, Math.Max(0, usedDisk - accountedApps - accountedCaches));
            long accountedTemp = Math.Min(tempBytes, Math.Max(0, usedDisk - accountedApps - accountedCaches - accountedUser));
            long systemAndOther = Math.Max(0, usedDisk - accountedApps - accountedCaches - accountedUser - accountedTemp);

            return new DiskCategoryBreakdown(
                TotalDiskSizeBytes: totalDisk,
                FreeSpaceBytes: freeDisk,
                ApplicationsSizeBytes: accountedApps,
                CachesSizeBytes: accountedCaches,
                UserDataSizeBytes: accountedUser,
                TempFilesSizeBytes: accountedTemp,
                SystemAndOtherSizeBytes: systemAndOther);
        }, ct);
    }

    /// <summary>
    /// Recherche les plus gros répertoires sur le disque (node_modules, caches, dossiers de jeux, téléchargements volumineux).
    /// </summary>
    public async Task<(IReadOnlyList<LargeFolderItem> Folders, DiskScanStatistics Stats)> ScanLargeFoldersAsync(
        string rootPath,
        long minSizeBytes = 300 * 1024 * 1024, // 300 Mo par défaut
        int maxDepth = 4,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var results = new List<LargeFolderItem>();
            int dirsCount = 0;
            int filesCount = 0;
            int errorsCount = 0;

            if (!Directory.Exists(rootPath))
            {
                return (results, new DiskScanStatistics(DateTime.Now, TimeSpan.Zero, 0, 0, 0));
            }

            progress?.Report($"[Scan Disque] Recherche des gros dossiers dans {rootPath}...");

            void Traverse(string dir, int currentDepth)
            {
                if (ct.IsCancellationRequested || currentDepth > maxDepth) return;

                dirsCount++;

                // Ignorer les points de jonction et dossiers système critiques
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0) return;

                    var dirName = dirInfo.Name;
                    var lowerName = dirName.ToLowerInvariant();

                    // Détection ciblée de gros dossiers connus
                    var isNodeModules = lowerName == "node_modules";
                    var isCacheOrBuild = lowerName is ".cache" or ".gradle" or ".nuget" or "target" or "deriveddatacache" or "bin" or "obj";

                    if (isNodeModules || isCacheOrBuild || currentDepth >= 2)
                    {
                        var size = MeasureDirectory(dir, ref filesCount, ref errorsCount, ct);
                        if (size >= minSizeBytes)
                        {
                            var kind = ClassifyFolderKind(dirName, dir);
                            var desc = DescribeFolder(kind, dirName);

                            results.Add(new LargeFolderItem(
                                FullPath: dir,
                                Name: dirName,
                                SizeBytes: size,
                                LastModified: dirInfo.LastWriteTime,
                                Kind: kind,
                                Description: desc,
                                IsProtected: _pathGuard.IsProtected(dir)));

                            // Si c'est un node_modules ou un cache, ne pas descendre plus bas
                            if (isNodeModules || isCacheOrBuild) return;
                        }
                    }

                    // Poursuite de la traversée des sous-dossiers
                    foreach (var subDir in dirInfo.EnumerateDirectories())
                    {
                        if (ct.IsCancellationRequested) break;
                        try
                        {
                            if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                            if ((subDir.Attributes & FileAttributes.System) != 0) continue;

                            Traverse(subDir.FullName, currentDepth + 1);
                        }
                        catch
                        {
                            errorsCount++;
                        }
                    }
                }
                catch
                {
                    errorsCount++;
                }
            }

            Traverse(rootPath, 1);
            sw.Stop();

            var sorted = results.OrderByDescending(f => f.SizeBytes).Take(100).ToList();
            var stats = new DiskScanStatistics(DateTime.Now, sw.Elapsed, dirsCount, filesCount, errorsCount);
            return (sorted, stats);
        }, ct);
    }

    /// <summary>
    /// Recherche rapide des plus gros fichiers individuels sur le disque (fichiers ISO, vidéos, archives, machines virtuelles).
    /// </summary>
    public async Task<IReadOnlyList<LargeFileItem>> ScanLargeFilesAsync(
        string rootPath,
        long minFileSizeBytes = 100 * 1024 * 1024, // 100 Mo par défaut
        int topCount = 50,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<LargeFileItem>();
            if (!Directory.Exists(rootPath)) return results;

            progress?.Report($"[Scan Fichiers] Énumération des fichiers volumineux dans {rootPath}...");

            var enumOptions = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
            };

            try
            {
                var dirInfo = new DirectoryInfo(rootPath);
                foreach (var file in dirInfo.EnumerateFiles("*", enumOptions))
                {
                    if (ct.IsCancellationRequested) break;

                    try
                    {
                        var inspected = NtfsDiskMetrics.InspectFile(file);
                        if (inspected.IsCloudPlaceholder) continue;

                        if (inspected.PhysicalBytes >= minFileSizeBytes)
                        {
                            var ext = file.Extension.ToLowerInvariant();
                            var cat = DescribeFileCategory(ext);

                            results.Add(new LargeFileItem(
                                FullPath: file.FullName,
                                FileName: file.Name,
                                Extension: ext,
                                SizeBytes: inspected.PhysicalBytes,
                                LastModified: file.LastWriteTime,
                                CategoryDescription: cat,
                                IsProtected: _pathGuard.IsProtected(file.FullName)));
                        }
                    }
                    catch
                    {
                        // Fichier verrouillé
                    }
                }
            }
            catch
            {
                // Erreur d'accès racine
            }

            return results.OrderByDescending(f => f.SizeBytes).Take(topCount).ToList();
        }, ct);
    }

    private static LargeItemKind ClassifyFolderKind(string name, string fullPath)
    {
        var lowerName = name.ToLowerInvariant();
        var lowerPath = fullPath.ToLowerInvariant();

        if (lowerName == "node_modules") return LargeItemKind.NodeModules;
        if (lowerName is ".gradle" or ".nuget" or ".cache" or "target" or "deriveddatacache") return LargeItemKind.BuildCache;
        if (lowerPath.Contains(@"\steamapps\") || lowerPath.Contains(@"\epic games\") || lowerPath.Contains(@"\riot games\")) return LargeItemKind.GameFolder;
        if (lowerPath.Contains(@"\temp\") || lowerPath.Contains(@"\local\temp")) return LargeItemKind.TemporaryFolder;
        if (lowerPath.Contains(@"\appdata\")) return LargeItemKind.AppData;

        return LargeItemKind.GenericFolder;
    }

    private static string DescribeFolder(LargeItemKind kind, string name) => kind switch
    {
        LargeItemKind.NodeModules => "Dépendances de projet JavaScript / Node.js (souvent nettoyables par npm prune / delete)",
        LargeItemKind.BuildCache => "Cache de compilation ou de paquets (reconstituable à la demande)",
        LargeItemKind.GameFolder => "Répertoire de données ou installation de jeu vidéo",
        LargeItemKind.TemporaryFolder => "Dossier de fichiers temporaires système ou utilisateur",
        LargeItemKind.AppData => "Données locales d'application Windows",
        _ => $"Dossier volumineux ({name})"
    };

    private static string DescribeFileCategory(string ext) => ext switch
    {
        ".iso" or ".img" => "Image disque (ISO / IMG)",
        ".vhd" or ".vhdx" or ".vdi" or ".vmdk" => "Disque dur virtuel (Machine Virtuelle / WSL2)",
        ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Archive compressée volumineuse",
        ".mp4" or ".mkv" or ".avi" or ".mov" => "Fichier vidéo multimédia",
        ".exe" or ".msi" => "Exécutable ou installeur volumineux",
        ".bak" or ".old" or ".backup" => "Fichier de sauvegarde ou backup obsolète",
        _ => $"Fichier volumineux ({ext})"
    };

    private static long MeasureDirectory(string path, ref int filesCount, ref int errorsCount, CancellationToken ct)
    {
        try
        {
            var metrics = NtfsDiskMetrics.MeasureDirectory(path, ct);
            filesCount += metrics.UniqueFileCount;
            return metrics.ReclaimableBytes;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            errorsCount++;
            return 0;
        }
    }
}
