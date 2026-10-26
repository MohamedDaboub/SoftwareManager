using Application.Security;

namespace Application.Analysis.Caches;

/// <summary>
/// Analyse et nettoie les volumineux caches d'environnements de développement (NuGet, npm, pip, Cargo, Gradle, Yarn, Visual Studio).
/// Ces répertoires peuvent occuper des dizaines de gigaoctets et peuvent être purgés en toute sécurité (ils se régénèrent au besoin).
/// </summary>
public sealed class DevCacheCleaner
{
    private readonly PathGuard _pathGuard;
    private readonly (string Id, string Name, string Tool, string Path, string Desc)[]? _customDefinitions;

    public DevCacheCleaner(PathGuard? pathGuard = null, IEnumerable<(string Id, string Name, string Tool, string Path, string Desc)>? customDefinitions = null)
    {
        _pathGuard = pathGuard ?? PathGuard.CreateDefault();
        _customDefinitions = customDefinitions?.ToArray();
    }

    public async Task<DevCacheScanResult> ScanCachesAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return await Task.Run(() => Scan(progress, ct), ct);
    }

    private DevCacheScanResult Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var items = new List<DevCacheItem>();
        long totalBytes = 0;

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var cacheDefinitions = _customDefinitions ?? new (string Id, string Name, string Tool, string Path, string Desc)[]
        {
            ("nuget", "Cache des paquets NuGet", ".NET / NuGet", Path.Combine(userProfile, ".nuget", "packages"), "Cache local des dépendances et packages NuGet téléchargés."),
            ("npm", "Cache npm", "Node.js / npm", Path.Combine(localAppData, "npm-cache"), "Archives tarball et métadonnées temporaires de npm."),
            ("pip", "Cache pip", "Python / pip", Path.Combine(localAppData, "pip", "cache"), "Fichiers .whl et roues téléchargées par l'installateur pip."),
            ("cargo", "Cache des paquets Cargo", "Rust / Cargo", Path.Combine(userProfile, ".cargo", "registry", "cache"), "Caches compressés des crates Rust téléchargées via crates.io."),
            ("gradle", "Cache Gradle", "Java / Gradle", Path.Combine(userProfile, ".gradle", "caches"), "Dépendances JAR, artefacts et métadonnées de compilation Gradle."),
            ("yarn", "Cache Yarn", "Node.js / Yarn", Path.Combine(localAppData, "Yarn", "Cache"), "Cache global des packages JavaScript installés par Yarn."),
            ("pnpm", "Magasin pnpm", "Node.js / pnpm", Path.Combine(localAppData, "pnpm", "store"), "Magasin de paquets pnpm sur le disque."),
        };

        foreach (var def in cacheDefinitions)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Examen de {def.Name}…");

            if (Directory.Exists(def.Path))
            {
                long sz = SafeGetDirectorySize(def.Path, ct);
                totalBytes += sz;
                items.Add(new DevCacheItem
                {
                    Id = def.Id,
                    Name = def.Name,
                    ToolName = def.Tool,
                    Path = def.Path,
                    Description = def.Desc,
                    SizeBytes = sz,
                    Exists = true,
                    SafeToClean = !_pathGuard.IsProtected(def.Path)
                });
            }
        }

        // Vérifier les caches Visual Studio ComponentModelCache
        if (_customDefinitions == null)
        {
            var vsDir = Path.Combine(localAppData, "Microsoft", "VisualStudio");
            if (Directory.Exists(vsDir))
            {
                try
                {
                    foreach (var versionSub in Directory.GetDirectories(vsDir))
                    {
                        var compCache = Path.Combine(versionSub, "ComponentModelCache");
                        if (Directory.Exists(compCache))
                        {
                            var sz = SafeGetDirectorySize(compCache, ct);
                            totalBytes += sz;
                            items.Add(new DevCacheItem
                            {
                                Id = $"vs:{Path.GetFileName(versionSub)}",
                                Name = $"Cache ComponentModel Visual Studio ({Path.GetFileName(versionSub)})",
                                ToolName = "Visual Studio",
                                Path = compCache,
                                Description = "Cache interne MEF de Visual Studio. Se reconstruit automatiquement au prochain démarrage de l'EDI.",
                                SizeBytes = sz,
                                Exists = true,
                                SafeToClean = true
                            });
                        }
                    }
                }
                catch { }
            }
        }

        return new DevCacheScanResult(items, totalBytes);
    }

    public async Task<bool> CleanCacheAsync(DevCacheItem item, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            if (!item.SafeToClean || _pathGuard.IsProtected(item.Path)) return false;
            if (!Directory.Exists(item.Path)) return false;

            try
            {
                var di = new DirectoryInfo(item.Path);
                foreach (var file in di.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    try { file.Delete(); } catch { }
                }
                foreach (var dir in di.EnumerateDirectories())
                {
                    try { dir.Delete(recursive: true); } catch { }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }, ct);
    }

    private static long SafeGetDirectorySize(string path, CancellationToken ct)
    {
        long sz = 0;
        try
        {
            var di = new DirectoryInfo(path);
            int count = 0;
            foreach (var f in di.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                if ((count++ % 1000) == 0 && ct.IsCancellationRequested) break;
                try { sz += f.Length; } catch { }
            }
        }
        catch { }
        return sz;
    }
}
