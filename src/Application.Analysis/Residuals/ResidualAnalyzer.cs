using Application.Core.Models;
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
        if (fileName.Contains(s.Name, StringComparison.OrdinalIgnoreCase))
        {
            var fi = new FileInfo(sc);
            result.Add(new ResidualItem
            {
                Id = $"lnk:{sc}",
                SoftwareName = s.Name,
                Path = sc,
                Type = ResidualType.BrokenShortcut,
                Explanation = "Raccourci résiduel du logiciel dans le menu Démarrer ou sur le Bureau.",
                SizeBytes = fi.Exists ? fi.Length : 0,
                IsSafeToDelete = true
            });
        }
    }

    private static List<ResidualItem> FindResidualRegistryKeys(InstalledSoftware s)
    {
        var result = new List<ResidualItem>();
        if (string.IsNullOrWhiteSpace(s.Name)) return result;

        var hives = new[]
        {
            (Registry.CurrentUser, "HKEY_CURRENT_USER"),
            (Registry.LocalMachine, "HKEY_LOCAL_MACHINE")
        };

        foreach (var (root, hiveName) in hives)
        {
            try
            {
                using var softKey = root.OpenSubKey("Software");
                if (softKey == null) continue;

                // 1. Clé directe Software\<AppName>
                var directMatch = softKey.GetSubKeyNames()
                    .FirstOrDefault(k => k.Equals(s.Name, StringComparison.OrdinalIgnoreCase));

                if (directMatch != null)
                {
                    var fullSubPath = $@"Software\{directMatch}";
                    if (RegistryGuard.IsSafeForResidualRemoval(fullSubPath, s.Name, s.Publisher))
                    {
                        result.Add(new ResidualItem
                        {
                            Id = $"reg:{hiveName}\\{fullSubPath}",
                            SoftwareName = s.Name,
                            Path = $@"{hiveName}\{fullSubPath}",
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
                            var fullSubPath = $@"Software\{s.Publisher}\{prodMatch}";
                            if (RegistryGuard.IsSafeForResidualRemoval(fullSubPath, s.Name, s.Publisher))
                            {
                                result.Add(new ResidualItem
                                {
                                    Id = $"reg:{hiveName}\\{fullSubPath}",
                                    SoftwareName = s.Name,
                                    Path = $@"{hiveName}\{fullSubPath}",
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
        // Format: HKEY_CURRENT_USER\Software\Vendor\App
        var firstSlash = fullPath.IndexOf('\\');
        if (firstSlash < 0) return false;

        var hive = fullPath[..firstSlash];
        var subKey = fullPath[(firstSlash + 1)..];

        if (!RegistryGuard.IsSafeForResidualRemoval(subKey, appName)) return false;

        RegistryKey? root = hive switch
        {
            "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            _ => null
        };

        if (root == null) return false;

        try
        {
            root.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static long SafeDirectorySize(string path)
    {
        long sz = 0;
        try
        {
            var di = new DirectoryInfo(path);
            foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { sz += f.Length; } catch { }
            }
        }
        catch { }
        return sz;
    }
}
