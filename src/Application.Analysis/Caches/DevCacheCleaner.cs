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
                ("pnpm", "Magasin pnpm", "Node.js / pnpm", Path.Combine(localAppData, "pnpm", "store"), "Magasin de paquets pnpm sur le disque.", "Développement"),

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
