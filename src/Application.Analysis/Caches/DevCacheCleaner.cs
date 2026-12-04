using Application.Core.Services;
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
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var cacheDefinitions = _customDefinitions != null
            ? _customDefinitions.Select(d => (d.Id, d.Name, d.Tool, d.Path, d.Desc, Category: "Développement")).ToArray()
            : new (string Id, string Name, string Tool, string Path, string Desc, string Category)[]
            {
                // Caches de Développement
                ("nuget", "Cache des paquets NuGet", ".NET / NuGet", Path.Combine(userProfile, ".nuget", "packages"), "Cache local des dépendances et packages NuGet téléchargés.", "Développement"),
                ("npm", "Cache npm", "Node.js / npm", Path.Combine(localAppData, "npm-cache"), "Archives tarball et métadonnées temporaires de npm.", "Développement"),
                ("pip", "Cache pip", "Python / pip", Path.Combine(localAppData, "pip", "cache"), "Fichiers .whl et roues téléchargées par l'installateur pip.", "Développement"),
                ("cargo", "Cache des paquets Cargo", "Rust / Cargo", Path.Combine(userProfile, ".cargo", "registry", "cache"), "Caches compressés des crates Rust téléchargées via crates.io.", "Développement"),
                ("gradle", "Cache Gradle", "Java / Gradle", Path.Combine(userProfile, ".gradle", "caches"), "Dépendances JAR, artefacts et métadonnées de compilation Gradle.", "Développement"),
                ("yarn", "Cache Yarn", "Node.js / Yarn", Path.Combine(localAppData, "Yarn", "Cache"), "Cache global des packages JavaScript installés par Yarn.", "Développement"),
                ("pnpm", "Magasin pnpm", "Node.js / pnpm", ResolvePnpmStorePath(localAppData, userProfile), "Magasin content-addressable pnpm (seul l'espace non partagé par liens durs est comptabilisé comme libérable).", "Développement"),

                // Caches de Jeux Vidéo & Shaders Graphiques (DirectX, NVIDIA, AMD, Moteurs 3D)
                ("d3d_shaders", "Cache de shaders DirectX (D3D)", "DirectX / Jeux Vidéo", Path.Combine(localAppData, "D3DSCache"), "Cache universel de shaders DirectX 11/12 compilés pour vos jeux vidéo 3D afin d'éliminer les micro-saccades.", "Jeux & Shaders"),
                ("nvidia_dxcache", "Cache de shaders NVIDIA (DXCache)", "NVIDIA GeForce / Pilotes", Path.Combine(localAppData, "NVIDIA", "DXCache"), "Cache de shaders DirectX des cartes graphiques NVIDIA GeForce. Peut atteindre plus de 10 Go.", "Jeux & Shaders"),
                ("nvidia_glcache", "Cache de shaders NVIDIA (GLCache)", "NVIDIA GeForce / Vulkan", Path.Combine(localAppData, "NVIDIA", "GLCache"), "Cache de shaders OpenGL et Vulkan pour les jeux tournant sur GPU NVIDIA.", "Jeux & Shaders"),
                ("nvidia_computecache", "Cache NVIDIA Compute", "NVIDIA CUDA / Compute", Path.Combine(appData, "NVIDIA", "ComputeCache"), "Cache de calculs graphiques et CUDA NVIDIA.", "Jeux & Shaders"),
                ("amd_dxcache", "Cache de shaders AMD Radeon", "AMD Software / Radeon", Path.Combine(localAppData, "AMD", "DxCache"), "Cache de shaders DirectX compilés pour cartes graphiques AMD Radeon.", "Jeux & Shaders"),
                ("amd_glcache", "Cache OpenGL/Vulkan AMD", "AMD Software / Radeon", Path.Combine(localAppData, "AMD", "GLCache"), "Cache de shaders OpenGL et Vulkan pour cartes graphiques AMD.", "Jeux & Shaders"),
                ("intel_shaders", "Cache de shaders Intel Arc / Iris", "Intel Graphics", Path.Combine(localAppData, "Intel", "ShaderCache"), "Cache de shaders compilés pour cartes graphiques Intel Arc et Iris Xe.", "Jeux & Shaders"),
                ("unreal_engine", "Cache Dérivé & Shaders Unreal Engine", "Unreal Engine (UE4/UE5)", Path.Combine(localAppData, "UnrealEngine", "Common", "DerivedDataCache"), "Cache volumineux de shaders et textures compilés pour tous les jeux basés sur Unreal Engine (Fortnite, Hogwarts Legacy, etc.).", "Jeux & Shaders"),
                ("unity_cache", "Cache Shaders & Modules Unity", "Unity Technologies", Path.Combine(localAppData, "Unity", "cache"), "Cache de packages, shaders et ressources graphiques du moteur 3D Unity.", "Jeux & Shaders"),
                ("steam_htmlcache", "Cache Interface & Navigateur Steam", "Steam / Valve", Path.Combine(localAppData, "Steam", "htmlcache"), "Cache Web, images de jaquettes et données de navigation Steam.", "Jeux & Shaders"),
                ("epic_webcache", "Cache Epic Games Launcher", "Epic Games Store", Path.Combine(localAppData, "EpicGamesLauncher", "Saved", "webcache"), "Caches de navigation, aperçus de jeux et éléments temporaires Epic Games.", "Jeux & Shaders"),
            };

        foreach (var def in cacheDefinitions)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Examen de {def.Name}…");

            if (Directory.Exists(def.Path))
            {
                var metrics = NtfsDiskMetrics.MeasureDirectory(def.Path, ct);
                long reclaimable = metrics.ReclaimableBytes;
                totalBytes += reclaimable;

                string desc = def.Desc;
                if (metrics.SharedHardlinkBytes > 0)
                {
                    desc += $" [Attention : {FormatBytes(metrics.SharedHardlinkBytes)} liés en dur avec d'autres dossiers/node_modules ne seront pas libérés sans supprimer ces projets.]";
                }

                items.Add(new DevCacheItem
                {
                    Id = def.Id,
                    Name = def.Name,
                    ToolName = def.Tool,
                    Path = def.Path,
                    Description = desc,
                    SizeBytes = reclaimable,
                    LogicalSizeBytes = metrics.LogicalBytes,
                    SharedHardlinkBytes = metrics.SharedHardlinkBytes,
                    Exists = true,
                    SafeToClean = !_pathGuard.IsProtected(def.Path),
                    Category = def.Category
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
                            var metrics = NtfsDiskMetrics.MeasureDirectory(compCache, ct);
                            var sz = metrics.ReclaimableBytes;
                            totalBytes += sz;
                            items.Add(new DevCacheItem
                            {
                                Id = $"vs:{Path.GetFileName(versionSub)}",
                                Name = $"Cache ComponentModel Visual Studio ({Path.GetFileName(versionSub)})",
                                ToolName = "Visual Studio",
                                Path = compCache,
                                Description = "Cache interne MEF de Visual Studio. Se reconstruit automatiquement au prochain démarrage de l'EDI.",
                                SizeBytes = sz,
                                LogicalSizeBytes = metrics.LogicalBytes,
                                SharedHardlinkBytes = metrics.SharedHardlinkBytes,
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
                var opt = new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                };
                var di = new DirectoryInfo(item.Path);
                int deletedCount = 0;
                int failedCount = 0;
                foreach (var file in di.EnumerateFiles("*", opt))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if ((file.Attributes & FileAttributes.ReadOnly) != 0)
                            file.Attributes &= ~FileAttributes.ReadOnly;
                        file.Delete();
                        deletedCount++;
                    }
                    catch { failedCount++; }
                }
                foreach (var dir in di.EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if ((dir.Attributes & FileAttributes.ReparsePoint) != 0)
                            dir.Delete(recursive: false);
                        else
                            dir.Delete(recursive: true);
                        deletedCount++;
                    }
                    catch { failedCount++; }
                }
                return deletedCount > 0 || failedCount == 0;
            }
            catch
            {
                return false;
            }
        }, ct);
    }

    private static string ResolvePnpmStorePath(string localAppData, string userProfile)
    {
        var pnpmHome = Environment.GetEnvironmentVariable("PNPM_HOME");
        string[] candidates =
        {
            !string.IsNullOrWhiteSpace(pnpmHome) ? Path.Combine(pnpmHome, "store") : "",
            Path.Combine(localAppData, "pnpm", "store"),
            Path.Combine(localAppData, "pnpm-store"),
            Path.Combine(userProfile, ".pnpm-store")
        };

        foreach (var c in candidates)
        {
            if (!string.IsNullOrWhiteSpace(c) && Directory.Exists(c))
                return c;
        }

        return Path.Combine(localAppData, "pnpm", "store");
    }

    private static string FormatBytes(long bytes)
    {
        string[] u = { "o", "Ko", "Mo", "Go", "To" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {u[i]}";
    }
}
