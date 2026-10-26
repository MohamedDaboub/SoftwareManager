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
    /// Compare deux instantanés et génère le différentiel (fichiers ajoutés/modifiés/supprimés et clés de registre).
    /// </summary>
    public SnapshotDiff ComputeDiff(SystemSnapshot before, SystemSnapshot after, string diffName)
    {
        var beforeFiles = before.Files.ToDictionary(f => f.FullPath, StringComparer.OrdinalIgnoreCase);
        var afterFiles = after.Files.ToDictionary(f => f.FullPath, StringComparer.OrdinalIgnoreCase);

        var addedFiles = new List<SnapshotFileEntry>();
        var modifiedFiles = new List<SnapshotFileEntry>();
        var deletedFiles = new List<string>();

        foreach (var af in after.Files)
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

        foreach (var bf in before.Files)
        {
            if (!afterFiles.ContainsKey(bf.FullPath))
            {
                deletedFiles.Add(bf.FullPath);
            }
        }

        var beforeReg = before.RegistryKeys.ToDictionary(r => r.KeyPath, StringComparer.OrdinalIgnoreCase);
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

    // Gestion de la persistance des instantanés
    public async Task SaveSnapshotAsync(SystemSnapshot snapshot)
    {
        var filePath = Path.Combine(_snapshotsDir, $"{snapshot.Id}.json");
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
            var filePath = Path.Combine(_snapshotsDir, $"{snapshotId}.json");
            if (File.Exists(filePath)) File.Delete(filePath);
        });
    }

    // Gestion de la persistance des diffs (traces d'installation)
    public async Task SaveDiffAsync(SnapshotDiff diff)
    {
        var filePath = Path.Combine(_diffsDir, $"{diff.DiffId}.json");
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
            var filePath = Path.Combine(_diffsDir, $"{diffId}.json");
            if (File.Exists(filePath)) File.Delete(filePath);
        });
    }
}
