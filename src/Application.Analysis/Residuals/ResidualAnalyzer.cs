using Application.Core.Models;
using Application.Core.Services;
using Application.Security;
using Microsoft.Win32;

namespace Application.Analysis.Residuals;

/// <summary>
/// Détecte les résidus après une désinstallation : répertoires résiduels, caches, raccourcis invalides et clés de registre.
/// Aucune suppression n'est jamais effectuée automatiquement.
/// </summary>
public sealed class ResidualAnalyzer
{
    private readonly PathGuard _pathGuard;

    public ResidualAnalyzer(PathGuard? pathGuard = null)
    {
        _pathGuard = pathGuard ?? PathGuard.CreateDefault();
    }

    public async Task<ResidualScanResult> AnalyzePostUninstallAsync(InstalledSoftware software, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return await Task.Run(() => Analyze(software, progress, ct), ct);
    }

    private ResidualScanResult Analyze(InstalledSoftware software, IProgress<string>? progress, CancellationToken ct)
    {
        var items = new List<ResidualItem>();
        long totalBytes = 0;

        // 1. Dossier d'installation restant
        var installLoc = software.InstallLocation;
        if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
        {
            if (!_pathGuard.IsProtected(installLoc))
            {
                progress?.Report($"Examen du dossier d'installation restant : {installLoc}…");
                var size = SafeDirectorySize(installLoc);
                totalBytes += size;
                items.Add(new ResidualItem
                {
                    Id = $"dir:{installLoc}",
                    SoftwareName = software.Name,
                    Path = installLoc,
                    Type = ResidualType.InstallationFolder,
                    Explanation = "Dossier d'installation principal non nettoyé par le désinstalleur.",
                    SizeBytes = size,
                    IsSafeToDelete = true
                });
            }
        }

        // 2. Dossiers AppData et ProgramData restants
        var appDataFolders = FindResidualAppDataFolders(software);
        foreach (var (folder, type, desc) in appDataFolders)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(folder) && !_pathGuard.IsProtected(folder))
            {
                progress?.Report($"Résidu de données détecté : {folder}…");
                var size = SafeDirectorySize(folder);
                totalBytes += size;
                items.Add(new ResidualItem
                {
                    Id = $"data:{folder}",
                    SoftwareName = software.Name,
                    Path = folder,
                    Type = type,
                    Explanation = desc,
                    SizeBytes = size,
                    IsSafeToDelete = true
                });
            }
        }

        // 3. Raccourcis orphelins (Bureau et Menu Démarrer)
        progress?.Report("Recherche des raccourcis orphelins…");
        var brokenShortcuts = FindBrokenShortcuts(software, ct);
        items.AddRange(brokenShortcuts);
        totalBytes += brokenShortcuts.Sum(b => b.SizeBytes ?? 0);

        // 4. Clés de registre résiduelles
        progress?.Report("Recherche des clés de registre résiduelles…");
        var registryKeys = FindResidualRegistryKeys(software);
        items.AddRange(registryKeys);

        return new ResidualScanResult(software.Name, items, totalBytes);
    }

    private static List<(string Path, ResidualType Type, string Desc)> FindResidualAppDataFolders(InstalledSoftware s)
    {
        var result = new List<(string, ResidualType, string)>();
        if (string.IsNullOrWhiteSpace(s.Name)) return result;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        var names = new List<string> { s.Name };
        if (!string.IsNullOrWhiteSpace(s.Publisher) && !s.Publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
        {
            names.Add(Path.Combine(s.Publisher, s.Name));
        }

        foreach (var sub in names)
        {
            var pLocal = Path.Combine(localAppData, sub);
            if (Directory.Exists(pLocal))
                result.Add((pLocal, ResidualType.CacheFolder, "Cache local restant dans AppData\\Local"));

            var pRoaming = Path.Combine(roamingAppData, sub);
            if (Directory.Exists(pRoaming))
                result.Add((pRoaming, ResidualType.UserDataFolder, "Données de configuration restantes dans AppData\\Roaming"));

            var pProg = Path.Combine(programData, sub);
            if (Directory.Exists(pProg))
                result.Add((pProg, ResidualType.ProgramDataFolder, "Données partagées restantes dans ProgramData"));
        }

        return result;
    }

    private List<ResidualItem> FindBrokenShortcuts(InstalledSoftware s, CancellationToken ct)
    {
        var result = new List<ResidualItem>();
        if (string.IsNullOrWhiteSpace(s.Name)) return result;

        var shortcutDirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs")
        };

        foreach (var dir in shortcutDirs)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;

            try
            {
                foreach (var sc in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.TopDirectoryOnly))
                {
                    CheckShortcut(sc, s, result);
                }

                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    ct.ThrowIfCancellationRequested();
                    var di = new DirectoryInfo(sub);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;

                    foreach (var sc in Directory.EnumerateFiles(sub, "*.lnk", SearchOption.TopDirectoryOnly))
                    {
                        CheckShortcut(sc, s, result);
                    }
                }
            }
            catch { }
        }

        return result;
    }

    private static void CheckShortcut(string sc, InstalledSoftware s, List<ResidualItem> result)
    {
        var fileName = Path.GetFileNameWithoutExtension(sc);
        if (s.Name.Length < 4 || !fileName.Contains(s.Name, StringComparison.OrdinalIgnoreCase))
            return;

        // Vérifier que la cible du raccourci est réellement cassée ou appartenait à l'application désinstallée
        string? target = ResolveShortcutTarget(sc);
        if (!string.IsNullOrWhiteSpace(target))
        {
            bool targetExists = File.Exists(target) || Directory.Exists(target);
            bool insideUninstalledDir = !string.IsNullOrWhiteSpace(s.InstallLocation) &&
                target.StartsWith(s.InstallLocation.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

            if (targetExists && !insideUninstalledDir)
                return;
        }
        else if (!fileName.Equals(s.Name, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var fi = new FileInfo(sc);
        result.Add(new ResidualItem
        {
            Id = $"lnk:{sc}",
            SoftwareName = s.Name,
            Path = sc,
            Type = ResidualType.BrokenShortcut,
            Explanation = "Raccourci orphelin pointant vers une application désinstallée ou introuvable.",
            SizeBytes = fi.Exists ? fi.Length : 0,
            IsSafeToDelete = true
        });
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return null;
            dynamic shortcut = shell.CreateShortcut(lnkPath);
            string? target = shortcut.TargetPath as string;
            return string.IsNullOrWhiteSpace(target) ? null : Environment.ExpandEnvironmentVariables(target);
        }
        catch
        {
            return null;
        }
    }

    private static List<ResidualItem> FindResidualRegistryKeys(InstalledSoftware s)
    {
        var result = new List<ResidualItem>();
        if (string.IsNullOrWhiteSpace(s.Name)) return result;

        var scopes = new[]
        {
            (RegistryHive.CurrentUser, RegistryView.Registry64, "HKEY_CURRENT_USER"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, "HKEY_LOCAL_MACHINE"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "HKEY_LOCAL_MACHINE (x86)")
        };

        foreach (var (hive, view, hiveName) in scopes)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var softKey = baseKey.OpenSubKey("Software");
                if (softKey == null) continue;

                // 1. Clé directe Software\<AppName>
                var directMatch = softKey.GetSubKeyNames()
                    .FirstOrDefault(k => k.Equals(s.Name, StringComparison.OrdinalIgnoreCase));

                if (directMatch != null)
                {
                    var guardSubPath = view == RegistryView.Registry32 ? $@"Software\Wow6432Node\{directMatch}" : $@"Software\{directMatch}";
                    if (RegistryGuard.IsSafeForResidualRemoval(guardSubPath, s.Name, s.Publisher))
                    {
                        result.Add(new ResidualItem
                        {
                            Id = $"reg:{hiveName}\\Software\\{directMatch}",
                            SoftwareName = s.Name,
                            Path = $@"{hiveName}\Software\{directMatch}",
                            Type = ResidualType.RegistryKey,
                            Explanation = "Clé de registre résiduelle du logiciel.",
                            SizeBytes = null,
                            IsSafeToDelete = true
                        });
                    }
                }

                // 2. Clé sous éditeur Software\<Publisher>\<AppName>
                if (!string.IsNullOrWhiteSpace(s.Publisher) && !s.Publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
                {
                    using var pubKey = softKey.OpenSubKey(s.Publisher);
                    if (pubKey != null)
                    {
                        var prodMatch = pubKey.GetSubKeyNames()
                            .FirstOrDefault(k => k.Equals(s.Name, StringComparison.OrdinalIgnoreCase));

                        if (prodMatch != null)
                        {
                            var guardSubPath = view == RegistryView.Registry32
                                ? $@"Software\Wow6432Node\{s.Publisher}\{prodMatch}"
                                : $@"Software\{s.Publisher}\{prodMatch}";
                            if (RegistryGuard.IsSafeForResidualRemoval(guardSubPath, s.Name, s.Publisher))
                            {
                                result.Add(new ResidualItem
                                {
                                    Id = $"reg:{hiveName}\\Software\\{s.Publisher}\\{prodMatch}",
                                    SoftwareName = s.Name,
                                    Path = $@"{hiveName}\Software\{s.Publisher}\{prodMatch}",
                                    Type = ResidualType.RegistryKey,
                                    Explanation = $"Clé de registre résiduelle sous l'éditeur {s.Publisher}.",
                                    SizeBytes = null,
                                    IsSafeToDelete = true
                                });
                            }
                        }
                    }
                }
            }
            catch { }
        }

        return result;
    }

    public async Task<bool> DeleteResidualAsync(ResidualItem item, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            if (!item.IsSafeToDelete) return false;

            switch (item.Type)
            {
                case ResidualType.InstallationFolder:
                case ResidualType.UserDataFolder:
                case ResidualType.CacheFolder:
                case ResidualType.ProgramDataFolder:
                    if (_pathGuard.IsProtected(item.Path)) return false;
                    if (Directory.Exists(item.Path))
                    {
                        foreach (var filePath in Directory.EnumerateFiles(item.Path, "*", SearchOption.AllDirectories))
                        {
                            try
                            {
                                var attrs = File.GetAttributes(filePath);
                                if ((attrs & FileAttributes.ReadOnly) != 0)
                                    File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
                            }
                            catch { }
                        }
                        Directory.Delete(item.Path, recursive: true);
                        return true;
                    }
                    return false;

                case ResidualType.BrokenShortcut:
                    if (_pathGuard.IsProtected(item.Path)) return false;
                    if (File.Exists(item.Path))
                    {
                        File.Delete(item.Path);
                        return true;
                    }
                    return false;

                case ResidualType.RegistryKey:
                    return SafeDeleteRegistryKey(item.Path, item.SoftwareName);

                default:
                    return false;
            }
        }, ct);
    }

    private static bool SafeDeleteRegistryKey(string fullPath, string appName)
    {
        // Format: HKEY_CURRENT_USER\Software\Vendor\App ou HKEY_LOCAL_MACHINE (x86)\Software\...
        var firstSlash = fullPath.IndexOf('\\');
        if (firstSlash < 0) return false;

        var hiveLabel = fullPath[..firstSlash];
        var subKey = fullPath[(firstSlash + 1)..];

        var guardKey = hiveLabel.Contains("(x86)", StringComparison.OrdinalIgnoreCase) && !subKey.Contains("Wow6432Node", StringComparison.OrdinalIgnoreCase)
            ? subKey.Replace("Software\\", @"Software\Wow6432Node\", StringComparison.OrdinalIgnoreCase)
            : subKey;

        if (!RegistryGuard.IsSafeForResidualRemoval(guardKey, appName)) return false;

        if (hiveLabel is not ("HKEY_CURRENT_USER" or "HKEY_LOCAL_MACHINE" or "HKEY_LOCAL_MACHINE (x86)"))
            return false;

        var (hive, view) = hiveLabel switch
        {
            "HKEY_CURRENT_USER" => (RegistryHive.CurrentUser, RegistryView.Registry64),
            "HKEY_LOCAL_MACHINE" => (RegistryHive.LocalMachine, RegistryView.Registry64),
            _ => (RegistryHive.LocalMachine, RegistryView.Registry32)
        };

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            baseKey.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long SafeDirectorySize(string path) =>
        NtfsDiskMetrics.MeasureDirectory(path).ReclaimableBytes;
}
