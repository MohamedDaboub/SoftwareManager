using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Application.Security;
using Microsoft.Win32;

namespace Application.Analysis.Snapshots;

public sealed class SnapshotEngine
{
    private readonly PathGuard _pathGuard;
    private readonly string _snapshotsDir;
    private readonly string _diffsDir;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SnapshotEngine(PathGuard? pathGuard = null, string? baseDirectory = null)
    {
        _pathGuard = pathGuard ?? PathGuard.CreateDefault();
        var baseDir = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SoftwareManager");

        _snapshotsDir = Path.Combine(baseDir, "Snapshots");
        _diffsDir = Path.Combine(baseDir, "Diffs");

        Directory.CreateDirectory(_snapshotsDir);
        Directory.CreateDirectory(_diffsDir);
    }

    /// <summary>
    /// Répertoires scannés par défaut pour capturer les installations logicielles.
    /// </summary>
    public static IReadOnlyList<string> GetDefaultMonitoredDirectories()
    {
        var dirs = new List<string>();

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (Directory.Exists(pf)) dirs.Add(pf);

        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (Directory.Exists(pf86) && !string.Equals(pf, pf86, StringComparison.OrdinalIgnoreCase))
            dirs.Add(pf86);

        var localPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs");
        if (Directory.Exists(localPrograms)) dirs.Add(localPrograms);

        return dirs;
    }

    /// <summary>
    /// Crée un instantané système (fichiers dans les répertoires cibles et clés de registre de désinstallation).
    /// </summary>
    public async Task<SystemSnapshot> CreateSnapshotAsync(
        string name,
        IReadOnlyList<string>? customDirectories = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var id = Guid.NewGuid().ToString("N");
            progress?.Report($"[Instantané] Démarrage de l'analyse : {name}...");

            var monitoredDirs = customDirectories ?? GetDefaultMonitoredDirectories();
            var files = new List<SnapshotFileEntry>();
            long totalSize = 0;

            var enumOptions = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System
            };

            foreach (var dir in monitoredDirs)
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (!Directory.Exists(dir)) continue;

                progress?.Report($"[Fichiers] Analyse du dossier : {dir}...");
                try
                {
                    var dirInfo = new DirectoryInfo(dir);
                    var enumeratedFiles = dirInfo.EnumerateFiles("*", enumOptions);

                    foreach (var fi in enumeratedFiles)
                    {
                        if (cancellationToken.IsCancellationRequested) break;

                        try
                        {
                            var rel = Path.GetRelativePath(dir, fi.FullName);
                            files.Add(new SnapshotFileEntry(
                                RelativePath: rel,
                                FullPath: fi.FullName,
                                SizeBytes: fi.Length,
                                LastModified: fi.LastWriteTimeUtc));
                            totalSize += fi.Length;
                        }
                        catch
                        {
                            // Ignorer les fichiers temporairement verrouillés
                        }
                    }
                }
                catch (Exception ex)
                {
                    progress?.Report($"Avertissement sur {dir} : {ex.Message}");
                }
            }

            var registryEntries = new List<SnapshotRegistryEntry>();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                progress?.Report("[Registre] Capture des entrées de désinstallation...");
                CaptureRegistryUninstallEntries(registryEntries);
            }

            progress?.Report($"[Instantané] Terminé : {files.Count} fichiers et {registryEntries.Count} clés détectés.");

            return new SystemSnapshot
            {
                Id = id,
                Name = name,
                CreatedAt = DateTime.UtcNow,
                Files = files,
                RegistryKeys = registryEntries,
                TotalSizeBytes = totalSize
            };
        }, cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private static void CaptureRegistryUninstallEntries(List<SnapshotRegistryEntry> entries)
    {
        const string uninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        // 1. HKLM 64-bit
        ReadUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry64, uninstallKey, entries);
        // 2. HKLM 32-bit
        ReadUninstallKey(RegistryHive.LocalMachine, RegistryView.Registry32, uninstallKey, entries);
        // 3. HKCU
        ReadUninstallKey(RegistryHive.CurrentUser, RegistryView.Default, uninstallKey, entries);
    }

    [SupportedOSPlatform("windows")]
    private static void ReadUninstallKey(RegistryHive hive, RegistryView view, string subKey, List<SnapshotRegistryEntry> entries)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey);
            if (key == null) return;

            var hiveName = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
            var viewSuffix = view == RegistryView.Registry32 ? " (x86)" : "";

            foreach (var subKeyName in key.GetSubKeyNames())
            {
                try
                {
                    using var appKey = key.OpenSubKey(subKeyName);
                    if (appKey == null) continue;

                    var displayName = appKey.GetValue("DisplayName")?.ToString();
                    var displayVersion = appKey.GetValue("DisplayVersion")?.ToString();
                    var publisher = appKey.GetValue("Publisher")?.ToString();
                    var uninstallString = appKey.GetValue("UninstallString")?.ToString();

                    var fullKeyPath = $@"{hiveName}{viewSuffix}\{subKey}\{subKeyName}";

                    entries.Add(new SnapshotRegistryEntry(
                        KeyPath: fullKeyPath,
                        DisplayName: displayName,
                        DisplayVersion: displayVersion,
                        Publisher: publisher,
                        UninstallString: uninstallString));
                }
                catch
                {
                    // Ignorer les clés inaccessibles
                }
            }
        }
        catch
        {
            // Ignorer les ruches non accessibles
        }
    }

    /// <summary>
    /// Analyse différentielle guidée : vérifie quels éléments de la trace sont encore présents sur la machine
    /// (notamment après l'exécution du désinstalleur officiel) et leur assigne un niveau de confiance et de risque.
    /// </summary>
    public GuidedCleanupPlan AnalyzeRemainingResiduals(SnapshotDiff diff, string? appName = null)
    {
        var targetAppName = !string.IsNullOrWhiteSpace(appName)
            ? appName
            : diff.Name.Replace("Installation :", "").Trim();

        // 1. Recherche du désinstalleur officiel dans les clés de registre enregistrées
        string? officialUninstallString = null;
        foreach (var reg in diff.AddedRegistryKeys)
        {
            if (!string.IsNullOrWhiteSpace(reg.UninstallString))
            {
                officialUninstallString = reg.UninstallString;
                break;
            }
        }

        var remainingFiles = new List<GuidedResidualFileItem>();
        long totalRemainingSize = 0;
        int safeCount = 0;
        int reviewCount = 0;
        int riskyCount = 0;

        foreach (var file in diff.AddedFiles)
        {
            if (!File.Exists(file.FullPath))
            {
                // Déjà nettoyé par le désinstalleur officiel ou l'utilisateur
                continue;
            }

            var (confidence, reason) = ClassifyFileConfidence(file.FullPath, targetAppName);

            bool isSelected = confidence switch
            {
                ResidualConfidenceLevel.High => true,
                ResidualConfidenceLevel.Medium => true,
                _ => false // Risque élevé (partagé) : JAMAIS sélectionné par défaut
            };

            switch (confidence)
            {
                case ResidualConfidenceLevel.High: safeCount++; break;
                case ResidualConfidenceLevel.Medium: reviewCount++; break;
                case ResidualConfidenceLevel.LowRiskWarning: riskyCount++; break;
            }

            var len = SafeFileLength(file.FullPath, file.SizeBytes);
            totalRemainingSize += len;

            remainingFiles.Add(new GuidedResidualFileItem
            {
                File = file with { SizeBytes = len },
                Confidence = confidence,
                Reason = reason,
                IsSelected = isSelected,
                StillExistsOnDisk = true
            });
        }

        var remainingRegistry = new List<GuidedResidualRegistryItem>();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            foreach (var reg in diff.AddedRegistryKeys)
            {
                if (!CheckRegistryKeyExists(reg.KeyPath))
                {
                    // Déjà nettoyée par le désinstalleur officiel
                    continue;
                }

                var (confidence, reason) = ClassifyRegistryConfidence(reg.KeyPath, targetAppName);
                bool isSelected = confidence == ResidualConfidenceLevel.High;

                switch (confidence)
                {
                    case ResidualConfidenceLevel.High: safeCount++; break;
                    case ResidualConfidenceLevel.Medium: reviewCount++; break;
                    case ResidualConfidenceLevel.LowRiskWarning: riskyCount++; break;
                }

                remainingRegistry.Add(new GuidedResidualRegistryItem
                {
                    Entry = reg,
                    Confidence = confidence,
                    Reason = reason,
                    IsSelected = isSelected,
                    StillExistsInRegistry = true
                });
            }
        }

        return new GuidedCleanupPlan
        {
            DiffId = diff.DiffId,
            AppName = targetAppName,
            OfficialUninstallString = officialUninstallString,
            RemainingFiles = remainingFiles,
            RemainingRegistryKeys = remainingRegistry,
            TotalRemainingSizeBytes = totalRemainingSize,
            SafeItemsCount = safeCount,
            ReviewItemsCount = reviewCount,
            RiskyItemsCount = riskyCount
        };
    }

    /// <summary>
    /// Exécute le nettoyage guidé sur les seuls éléments expressément sélectionnés par l'utilisateur.
    /// </summary>
    public async Task<RollbackResult> ExecuteGuidedCleanupAsync(
        IReadOnlyList<GuidedResidualFileItem> filesToDelete,
        IReadOnlyList<GuidedResidualRegistryItem> keysToDelete,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var errors = new List<string>();
            int deletedFiles = 0;
            int deletedKeys = 0;
            long freedBytes = 0;

            var affectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in filesToDelete.Where(f => f.IsSelected))
            {
                if (cancellationToken.IsCancellationRequested) break;

                if (_pathGuard.IsProtected(item.File.FullPath))
                {
                    errors.Add($"Fichier protégé par sécurité ignoré : {item.File.FullPath}");
                    continue;
                }

                try
                {
                    if (File.Exists(item.File.FullPath))
                    {
                        var fi = new FileInfo(item.File.FullPath);
                        var len = fi.Length;
                        File.Delete(item.File.FullPath);
                        deletedFiles++;
                        freedBytes += len;
                        progress?.Report($"[Fichier supprimé] {Path.GetFileName(item.File.FullPath)}");

                        var dir = Path.GetDirectoryName(item.File.FullPath);
                        if (!string.IsNullOrEmpty(dir)) affectedDirs.Add(dir);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Échec de suppression ({item.File.FullPath}) : {ex.Message}");
                }
            }

            // Nettoyage des dossiers orphelins vidés
            foreach (var dir in affectedDirs.OrderByDescending(d => d.Length))
            {
                if (cancellationToken.IsCancellationRequested) break;
                if (_pathGuard.IsProtected(dir)) continue;

                try
                {
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        Directory.Delete(dir);
                        progress?.Report($"[Dossier vidé nettoyé] {dir}");
                    }
                }
                catch
                {
                    // Ignorer les dossiers temporairement verrouillés
                }
            }

            // Nettoyage des clés de registre sélectionnées
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                foreach (var item in keysToDelete.Where(k => k.IsSelected))
                {
                    if (cancellationToken.IsCancellationRequested) break;

                    try
                    {
                        if (DeleteRegistryKey(item.Entry.KeyPath))
                        {
                            deletedKeys++;
                            progress?.Report($"[Clé registre nettoyée] {item.Entry.DisplayName ?? item.Entry.KeyPath}");
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Échec suppression registre ({item.Entry.KeyPath}) : {ex.Message}");
                    }
                }
            }

            progress?.Report($"Nettoyage guidé terminé : {deletedFiles} fichier(s) et {deletedKeys} clé(s) supprimés.");

            return new RollbackResult(
                Success: errors.Count == 0,
                FilesDeletedCount: deletedFiles,
                RegistryKeysDeletedCount: deletedKeys,
                FreedBytes: freedBytes,
                Errors: errors);
        }, cancellationToken);
    }

    private static (ResidualConfidenceLevel Confidence, string Reason) ClassifyFileConfidence(string fullPath, string appName)
    {
        var lower = fullPath.ToLowerInvariant();
        var appLower = appName.ToLowerInvariant();

        // 1. Composants partagés / système critiques
        if (lower.Contains(@"\common files\") ||
            lower.Contains(@"\microsoft shared\") ||
            lower.Contains(@"\windows\") ||
            lower.Contains(@"\assembly\") ||
            lower.Contains(@"\microsoft.net\"))
        {
            return (ResidualConfidenceLevel.LowRiskWarning, "Composant partagé ou runtime système susceptible d'être requis par d'autres logiciels.");
        }

        var ext = Path.GetExtension(fullPath).ToLowerInvariant();
        if (ext is ".sys" or ".inf" or ".cat" or ".drv" or ".ocx")
        {
            return (ResidualConfidenceLevel.LowRiskWarning, "Pilote ou composant noyau partagé.");
        }

        // 2. Fichier dans le répertoire dédié du logiciel (ex: Program Files\MyApp, Local\Programs\MyApp, ou sous-dossier nommé d'après l'application)
        if (!string.IsNullOrWhiteSpace(appLower) &&
            (lower.Contains(@"\" + appLower + @"\") || lower.EndsWith(@"\" + appLower)))
        {
            return (ResidualConfidenceLevel.High, "Fichier isolé dans le répertoire exclusif de l'application.");
        }

        // 3. Fichiers temporaires ou raccourcis
        if (lower.Contains(@"\temp\") || lower.Contains(@"\appdata\local\temp"))
        {
            return (ResidualConfidenceLevel.Medium, "Fichier temporaire généré lors de l'installation ou de l'exécution.");
        }

        if (ext == ".lnk")
        {
            return (ResidualConfidenceLevel.Medium, "Raccourci utilisateur (Menu Démarrer ou Bureau).");
        }

        return (ResidualConfidenceLevel.High, "Fichier spécifique créé dans l'arborescence de l'application.");
    }

    private static (ResidualConfidenceLevel Confidence, string Reason) ClassifyRegistryConfidence(string keyPath, string appName)
    {
        var lower = keyPath.ToLowerInvariant();
        var appLower = appName.ToLowerInvariant();

        if (lower.Contains(@"\uninstall\"))
        {
            return (ResidualConfidenceLevel.High, "Clé d'enregistrement de désinstallation de l'application.");
        }

        if (lower.Contains(@"\clsid\") ||
            lower.Contains(@"\classes\") ||
            lower.Contains(@"\services\") ||
            lower.Contains(@"\system\currentcontrolset"))
        {
            return (ResidualConfidenceLevel.LowRiskWarning, "Clé de service, extension shell ou COM partagée.");
        }

        if (!string.IsNullOrWhiteSpace(appLower) && lower.Contains(appLower))
        {
            return (ResidualConfidenceLevel.High, "Clé de configuration spécifique à l'application.");
        }

        return (ResidualConfidenceLevel.Medium, "Clé de configuration secondaire.");
    }

    private static long SafeFileLength(string path, long fallback)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch
        {
            return fallback;
        }
    }

    [SupportedOSPlatform("windows")]
    public static bool CheckRegistryKeyExists(string fullKeyPath)
    {
        try
        {
            var parts = fullKeyPath.Split('\\', 2);
            if (parts.Length < 2) return false;

            var rootPart = parts[0];
            var restPart = parts[1];

            RegistryHive hive;
            RegistryView view = RegistryView.Default;

            if (rootPart.StartsWith("HKLM (x86)", StringComparison.OrdinalIgnoreCase))
            {
                hive = RegistryHive.LocalMachine;
                view = RegistryView.Registry32;
            }
            else if (rootPart.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase))
            {
                hive = RegistryHive.LocalMachine;
                view = RegistryView.Registry64;
            }
            else if (rootPart.StartsWith("HKCU", StringComparison.OrdinalIgnoreCase))
            {
                hive = RegistryHive.CurrentUser;
            }
            else
            {
                return false;
            }

            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var subKey = baseKey.OpenSubKey(restPart);
            return subKey != null;
        }
        catch
        {
            return false;
        }
    }
    public SnapshotDiff ComputeDiff(SystemSnapshot before, SystemSnapshot after, string diffName)
    {
        var beforeFiles = before.Files
            .GroupBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var afterFiles = after.Files
            .GroupBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var addedFiles = new List<SnapshotFileEntry>();
        var modifiedFiles = new List<SnapshotFileEntry>();
        var deletedFiles = new List<string>();

        foreach (var af in afterFiles.Values)
        {
            if (beforeFiles.TryGetValue(af.FullPath, out var bf))
            {
                if (bf.SizeBytes != af.SizeBytes || bf.LastModified != af.LastModified)
                {
                    modifiedFiles.Add(af);
                }
            }
            else
            {
                addedFiles.Add(af);
            }
        }

        foreach (var bf in beforeFiles.Values)
        {
            if (!afterFiles.ContainsKey(bf.FullPath))
            {
                deletedFiles.Add(bf.FullPath);
            }
        }

        var beforeReg = before.RegistryKeys
            .GroupBy(r => r.KeyPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var addedReg = new List<SnapshotRegistryEntry>();

        foreach (var ar in after.RegistryKeys)
        {
            if (!beforeReg.ContainsKey(ar.KeyPath))
            {
                addedReg.Add(ar);
            }
        }

        long totalAddedSize = addedFiles.Sum(f => f.SizeBytes);

        return new SnapshotDiff
        {
            DiffId = Guid.NewGuid().ToString("N"),
            Name = diffName,
            BeforeSnapshotId = before.Id,
            AfterSnapshotId = after.Id,
            CreatedAt = DateTime.UtcNow,
            AddedFiles = addedFiles,
            ModifiedFiles = modifiedFiles,
            DeletedFiles = deletedFiles,
            AddedRegistryKeys = addedReg,
            TotalAddedSizeBytes = totalAddedSize
        };
    }

    /// <summary>
    /// Effectue une désinstallation chirurgicale inverse en supprimant les fichiers et clés créés lors de l'installation.
    /// </summary>
    public async Task<RollbackResult> PerformRollbackUninstallAsync(
        SnapshotDiff diff,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var errors = new List<string>();
            int deletedFilesCount = 0;
            int deletedRegCount = 0;
            long freedBytes = 0;

            progress?.Report($"Démarrage du rollback pour '{diff.Name}'...");

            // 1. Suppression des fichiers ajoutés
            var affectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var file in diff.AddedFiles)
            {
                if (cancellationToken.IsCancellationRequested) break;

                if (_pathGuard.IsProtected(file.FullPath))
                {
                    errors.Add($"Fichier protégé ignoré par sécurité : {file.FullPath}");
                    continue;
                }

                try
                {
                    if (File.Exists(file.FullPath))
                    {
                        var len = new FileInfo(file.FullPath).Length;
                        File.Delete(file.FullPath);
                        deletedFilesCount++;
                        freedBytes += len;
                        progress?.Report($"Supprimé : {Path.GetFileName(file.FullPath)}");

                        var dir = Path.GetDirectoryName(file.FullPath);
                        if (!string.IsNullOrEmpty(dir)) affectedDirs.Add(dir);
                    }
                }
                catch (Exception ex)
                {
                    errors.Add($"Échec de suppression de {file.FullPath} : {ex.Message}");
                }
            }

            // 2. Nettoyage des dossiers vides devenus orphelins (du plus profond au moins profond)
            foreach (var dir in affectedDirs.OrderByDescending(d => d.Length))
            {
                if (cancellationToken.IsCancellationRequested) break;

                if (_pathGuard.IsProtected(dir)) continue;

                try
                {
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        Directory.Delete(dir);
                        progress?.Report($"Dossier vide nettoyé : {dir}");
                    }
                }
                catch
                {
                    // Ignorer les dossiers encore verrouillés
                }
            }

            // 3. Suppression des clés de registre ajoutées
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                foreach (var reg in diff.AddedRegistryKeys)
                {
                    if (cancellationToken.IsCancellationRequested) break;

                    try
                    {
                        if (DeleteRegistryKey(reg.KeyPath))
                        {
                            deletedRegCount++;
                            progress?.Report($"Clé registre nettoyée : {reg.DisplayName ?? reg.KeyPath}");
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Échec de nettoyage registre pour {reg.KeyPath} : {ex.Message}");
                    }
                }
            }

            progress?.Report($"Rollback terminé : {deletedFilesCount} fichiers et {deletedRegCount} clés supprimés.");

            return new RollbackResult(
                Success: errors.Count == 0,
                FilesDeletedCount: deletedFilesCount,
                RegistryKeysDeletedCount: deletedRegCount,
                FreedBytes: freedBytes,
                Errors: errors);
        }, cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private static bool DeleteRegistryKey(string fullKeyPath)
    {
        // Format typique : HKLM\Software\Microsoft\Windows\CurrentVersion\Uninstall\AppKey
        // ou HKLM (x86)\...
        // ou HKCU\...
        var parts = fullKeyPath.Split('\\', 2);
        if (parts.Length < 2) return false;

        var rootPart = parts[0];
        var restPart = parts[1];

        RegistryHive hive;
        RegistryView view = RegistryView.Default;

        if (rootPart.StartsWith("HKLM (x86)", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.LocalMachine;
            view = RegistryView.Registry32;
        }
        else if (rootPart.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.LocalMachine;
            view = RegistryView.Registry64;
        }
        else if (rootPart.StartsWith("HKCU", StringComparison.OrdinalIgnoreCase))
        {
            hive = RegistryHive.CurrentUser;
        }
        else
        {
            return false;
        }

        var guardPath = view == RegistryView.Registry32 && !restPart.Contains("Wow6432Node", StringComparison.OrdinalIgnoreCase)
            ? restPart.Replace("Software\\", @"Software\Wow6432Node\", StringComparison.OrdinalIgnoreCase)
            : restPart;
        if (RegistryGuard.IsProtectedKey(guardPath))
            return false;

        // Le sous-dossier à supprimer est la dernière partie
        var lastSlash = restPart.LastIndexOf('\\');
        if (lastSlash < 0) return false;

        var parentKeyPath = restPart[..lastSlash];
        var subKeyToDelete = restPart[(lastSlash + 1)..];

        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
        using var parentKey = baseKey.OpenSubKey(parentKeyPath, writable: true);
        if (parentKey != null)
        {
            parentKey.DeleteSubKeyTree(subKeyToDelete, throwOnMissingSubKey: false);
            return true;
        }

        return false;
    }

    private static string SafeStorageFilePath(string folder, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains("..") || id.Contains('/') || id.Contains('\\'))
            throw new ArgumentException("Identifiant de stockage invalide.", nameof(id));
        return Path.Combine(folder, $"{Path.GetFileName(id)}.json");
    }

    // Gestion de la persistance des instantanés
    public async Task SaveSnapshotAsync(SystemSnapshot snapshot)
    {
        var filePath = SafeStorageFilePath(_snapshotsDir, snapshot.Id);
        await using var stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, snapshot, _jsonOptions);
    }

    public async Task<IReadOnlyList<SystemSnapshot>> GetSnapshotsAsync()
    {
        return await Task.Run(() =>
        {
            var list = new List<SystemSnapshot>();
            if (!Directory.Exists(_snapshotsDir)) return list;

            foreach (var file in Directory.EnumerateFiles(_snapshotsDir, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var snap = JsonSerializer.Deserialize<SystemSnapshot>(json, _jsonOptions);
                    if (snap != null) list.Add(snap);
                }
                catch
                {
                    // Ignorer les fichiers corrompus
                }
            }

            return list.OrderByDescending(s => s.CreatedAt).ToList();
        });
    }

    public async Task DeleteSnapshotAsync(string snapshotId)
    {
        await Task.Run(() =>
        {
            var filePath = SafeStorageFilePath(_snapshotsDir, snapshotId);
            if (File.Exists(filePath)) File.Delete(filePath);
        });
    }

    // Gestion de la persistance des diffs (traces d'installation)
    public async Task SaveDiffAsync(SnapshotDiff diff)
    {
        var filePath = SafeStorageFilePath(_diffsDir, diff.DiffId);
        await using var stream = File.Create(filePath);
        await JsonSerializer.SerializeAsync(stream, diff, _jsonOptions);
    }

    public async Task<IReadOnlyList<SnapshotDiff>> GetDiffsAsync()
    {
        return await Task.Run(() =>
        {
            var list = new List<SnapshotDiff>();
            if (!Directory.Exists(_diffsDir)) return list;

            foreach (var file in Directory.EnumerateFiles(_diffsDir, "*.json"))
            {
                try
                {
                    var json = File.ReadAllText(file);
                    var diff = JsonSerializer.Deserialize<SnapshotDiff>(json, _jsonOptions);
                    if (diff != null) list.Add(diff);
                }
                catch
                {
                    // Ignorer les fichiers corrompus
                }
            }

            return list.OrderByDescending(d => d.CreatedAt).ToList();
        });
    }

    public async Task DeleteDiffAsync(string diffId)
    {
        await Task.Run(() =>
        {
            var filePath = SafeStorageFilePath(_diffsDir, diffId);
            if (File.Exists(filePath)) File.Delete(filePath);
        });
    }
}
