using System.Text.RegularExpressions;

namespace Application.Core.Models;

/// <summary>
/// Déduplication intelligente multi-critères :
/// 1. Même code produit MSI (WindowsInstallerProductCode).
/// 2. Même identifiant de package AppX/MSIX (PackageFullName ou PackageId).
/// 3. Même dossier d'installation physique (InstallLocation).
/// 4. Même nom normalisé (sans bruit d'architecture ni version intégrée) avec version compatible.
/// Fusionne intelligemment en conservant la meilleure fiabilité, architecture et données de taille.
/// </summary>
public static class SoftwareDeduplicator
{
    private static readonly Regex ArchSuffixRegex = new(
        @"\s*(\((x64|x86|32-bit|64-bit|arm64|win32)\)|\[(x64|x86|arm64)\])\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static IReadOnlyList<InstalledSoftware> Merge(IEnumerable<InstalledSoftware> items)
    {
        var list = items.ToList();
        if (list.Count <= 1) return list;

        int n = list.Count;
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;

        int Find(int i)
        {
            if (parent[i] == i) return i;
            return parent[i] = Find(parent[i]);
        }

        void Union(int i, int j)
        {
            int rootI = Find(i);
            int rootJ = Find(j);
            if (rootI != rootJ)
            {
                parent[rootI] = rootJ;
            }
        }

        // Regrouper par comparaisons de paires
        for (int i = 0; i < n; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                if (AreDuplicates(list[i], list[j]))
                {
                    Union(i, j);
                }
            }
        }

        var groups = new Dictionary<int, List<InstalledSoftware>>();
        for (int i = 0; i < n; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out var g))
            {
                g = new List<InstalledSoftware>();
                groups[root] = g;
            }
            g.Add(list[i]);
        }

        return groups.Values
            .Select(g => g.Count == 1 ? g[0] : MergeGroup(g))
            .ToList();
    }

    public static bool AreDuplicates(InstalledSoftware a, InstalledSoftware b)
    {
        // 1. Même ProductCode MSI
        if (!string.IsNullOrWhiteSpace(a.WindowsInstallerProductCode) &&
            !string.IsNullOrWhiteSpace(b.WindowsInstallerProductCode) &&
            string.Equals(a.WindowsInstallerProductCode, b.WindowsInstallerProductCode, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 2. Même PackageFullName ou PackageId
        if (!string.IsNullOrWhiteSpace(a.PackageFullName) &&
            !string.IsNullOrWhiteSpace(b.PackageFullName) &&
            string.Equals(a.PackageFullName, b.PackageFullName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(a.PackageId) &&
            !string.IsNullOrWhiteSpace(b.PackageId) &&
            string.Equals(a.PackageId, b.PackageId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 3. Même dossier d'installation physique (ou sous-dossier direct parent/enfant d'une même installation)
        string? locA = NormalizePath(a.InstallLocation);
        string? locB = NormalizePath(b.InstallLocation);
        bool pathsOverlap = !string.IsNullOrEmpty(locA) && !string.IsNullOrEmpty(locB) &&
                            ((locA + "\\").StartsWith(locB + "\\", StringComparison.OrdinalIgnoreCase) ||
                             (locB + "\\").StartsWith(locA + "\\", StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrEmpty(locA) && !string.IsNullOrEmpty(locB))
        {
            if (string.Equals(locA, locB, StringComparison.OrdinalIgnoreCase))
            {
                if (!IsGenericRoot(locA))
                {
                    return true;
                }
            }
            else if (!pathsOverlap && !IsGenericRoot(locA) && !IsGenericRoot(locB))
            {
                // Deux dossiers physiques distincts non imbriqués : installations distinctes
                return false;
            }
        }

        // 4. Comparaison des noms normalisés et des versions
        string verA = CleanVersion(a.DisplayVersion);
        string verB = CleanVersion(b.DisplayVersion);

        string nameA = CleanName(a.Name);
        string nameB = CleanName(b.Name);

        // Supprimer la version intégrée dans le nom pour la comparaison si présente
        string baseNameA = StripVersionFromName(nameA, verA);
        string baseNameB = StripVersionFromName(nameB, verB);

        bool namesMatch = string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(baseNameA, baseNameB, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(baseNameA, nameB, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(nameA, baseNameB, StringComparison.OrdinalIgnoreCase);

        if (namesMatch)
        {
            if (ArePublishersCompatible(a.Publisher, b.Publisher))
            {
                if (AreVersionsCompatible(verA, verB))
                    return true;

                // Si l'une vient d'un gestionnaire de paquets / CLI officiel et l'autre du Registre,
                // le registre peut contenir une version obsolète après mise à jour : on fusionne !
                bool crossAuthorityUpgrade =
                    IsRegistryOrPortable(a.InstallationKind) != IsRegistryOrPortable(b.InstallationKind) ||
                    (IsSingletonDevTool(a.DevTool) && a.DevTool == b.DevTool);
                bool archCompatible = a.Architecture == b.Architecture ||
                                      a.Architecture == CpuArchitecture.Unknown ||
                                      b.Architecture == CpuArchitecture.Unknown;
                if (crossAuthorityUpgrade && archCompatible)
                    return true;
            }
        }

        // 5. Cas spécifique DevTools / SDKs (ex: "Microsoft .NET SDK 10.0.113 (x64)" vs ".NET SDK 10.0.113")
        if (IsDotNetSdkOrRuntime(a) && IsDotNetSdkOrRuntime(b))
        {
            if (a.DevTool == b.DevTool &&
                AreVersionsCompatible(verA, verB))
            {
                return true;
            }
        }

        // 6. Outils CLI / DevTools singletons (ex: "CLI:git" + "Git version 2.45" du registre ou winget)
        if (IsSingletonDevTool(a.DevTool) && a.DevTool == b.DevTool && AreVersionsCompatible(verA, verB))
        {
            return true;
        }

        return false;
    }

    private static bool IsRegistryOrPortable(InstallationKind kind) =>
        kind is InstallationKind.Win32 or InstallationKind.Msi or InstallationKind.Portable;

    private static bool IsSingletonDevTool(DevToolKind kind) => kind is
        DevToolKind.Git or DevToolKind.NodeJs or DevToolKind.CMake or DevToolKind.Ninja or
        DevToolKind.Rust or DevToolKind.Go or DevToolKind.Gcc or DevToolKind.Clang;

    private static bool IsGenericRoot(string path)
    {
        string p = path.TrimEnd('\\', '/').ToLowerInvariant();
        if (p.Length <= 3) return true; // C: ou C:\
        return p.EndsWith(@"program files") ||
               p.EndsWith(@"program files (x86)") ||
               p.EndsWith(@"common files") ||
               p.EndsWith(@"programdata") ||
               p.EndsWith(@"tools") ||
               p.EndsWith(@"windows") ||
               p.EndsWith(@"system32") ||
               p.EndsWith(@"syswow64") ||
               p.EndsWith(@"appdata\local") ||
               p.EndsWith(@"appdata\roaming") ||
               p.EndsWith(@"appdata\local\programs") ||
               p.EndsWith(@"appdata\local\microsoft") ||
               p.EndsWith(@"users");
    }

    private static string? NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            return path.Trim().TrimEnd('\\', '/').ToLowerInvariant();
        }
        catch
        {
            return path.Trim().ToLowerInvariant();
        }
    }

    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        string s = name.Trim();
        // Supprimer suffixes d'architecture comme (x64), (x86), (64-bit)
        s = ArchSuffixRegex.Replace(s, "");
        // Normaliser les préfixes courants ("Microsoft .NET SDK" -> ".NET SDK", etc.)
        if (s.StartsWith("Microsoft .NET", StringComparison.OrdinalIgnoreCase))
            s = ".NET" + s["Microsoft .NET".Length..];
        else if (s.StartsWith("Microsoft Visual C++", StringComparison.OrdinalIgnoreCase))
            s = "Visual C++" + s["Microsoft Visual C++".Length..];

        return s.Trim().ToLowerInvariant();
    }

    private static string StripVersionFromName(string name, string? ver)
    {
        if (string.IsNullOrWhiteSpace(ver) || ver.Length < 2) return name;
        int idx = name.IndexOf(ver, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0)
        {
            string stripped = (name[..idx] + name[(idx + ver.Length)..]).Trim();
            return string.IsNullOrWhiteSpace(stripped) ? name : stripped;
        }
        return name;
    }

    private static string CleanVersion(string? ver)
    {
        if (string.IsNullOrWhiteSpace(ver)) return "";
        string v = ver.Trim().ToLowerInvariant();
        while (v.EndsWith(".0") && v.Length > 3)
        {
            v = v[..^2];
        }
        return v;
    }

    private static bool AreVersionsCompatible(string vA, string vB)
    {
        if (string.IsNullOrEmpty(vA) || string.IsNullOrEmpty(vB)) return true;
        if (vA == vB) return true;
        if (vA.StartsWith(vB + ".", StringComparison.Ordinal) || vB.StartsWith(vA + ".", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static bool ArePublishersCompatible(string? pA, string? pB)
    {
        if (string.IsNullOrWhiteSpace(pA) || string.IsNullOrWhiteSpace(pB)) return true;
        string a = pA.Trim().ToLowerInvariant();
        string b = pB.Trim().ToLowerInvariant();
        if (a == b) return true;
        if (a.Contains(b) || b.Contains(a)) return true;
        return false;
    }

    private static bool IsDotNetSdkOrRuntime(InstalledSoftware s) =>
        s.DevTool is DevToolKind.DotNetSdk or DevToolKind.DotNetRuntime or DevToolKind.DotNetFramework;

    private static InstalledSoftware MergeGroup(List<InstalledSoftware> g)
    {
        var best = g.OrderByDescending(Score).First();

        // Récupérer la meilleure architecture
        var arch = g.Select(x => x.Architecture).FirstOrDefault(x => x is CpuArchitecture.X64 or CpuArchitecture.Arm64);
        if (arch == CpuArchitecture.Unknown)
        {
            arch = g.Select(x => x.Architecture).FirstOrDefault(x => x == CpuArchitecture.X86);
            if (arch == CpuArchitecture.Unknown) arch = best.Architecture;
        }

        // Récupérer la version la plus récente et la plus fiable sémantiquement (jamais par longueur de chaîne).
        // Exception critique : pour les SDK/Runtimes .NET et sous-composants Python MSI, la version dans le nom
        // ou issue des outils CLI reflète la vraie version (les MSI exposent des numéros internes type 10.1.1526 ou 3.14.3150).
        string? bestVersion;
        if (best.DevTool is DevToolKind.DotNetSdk or DevToolKind.DotNetRuntime or DevToolKind.Python)
        {
            bestVersion = g.Select(x => VersionParser.Extract(x.Name)?.ToString())
                              .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
                          ?? g.Select(x => x.DisplayVersion)
                              .Where(x => !string.IsNullOrWhiteSpace(x))
                              .OrderByDescending(v => v, Comparer<string?>.Create(VersionParser.CompareVersions))
                              .FirstOrDefault()
                          ?? best.DisplayVersion;
        }
        else
        {
            bestVersion = g.Select(x => x.DisplayVersion)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .OrderByDescending(v => v, Comparer<string?>.Create(VersionParser.CompareVersions))
                .FirstOrDefault() ?? best.DisplayVersion;
        }

        bestVersion = VersionParser.Normalize(bestVersion) ?? bestVersion;

        return best with
        {
            Architecture = arch,
            DisplayVersion = bestVersion,
            InstallLocation = best.InstallLocation ?? g.Select(x => x.InstallLocation).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            DeclaredSizeBytes = best.DeclaredSizeBytes ?? g.Select(x => x.DeclaredSizeBytes).FirstOrDefault(x => x.HasValue),
            MeasuredSizeBytes = best.MeasuredSizeBytes ?? g.Select(x => x.MeasuredSizeBytes).FirstOrDefault(x => x.HasValue),
            CacheSizeBytes = best.CacheSizeBytes ?? g.Select(x => x.CacheSizeBytes).FirstOrDefault(x => x.HasValue),
            UserDataSizeBytes = best.UserDataSizeBytes ?? g.Select(x => x.UserDataSizeBytes).FirstOrDefault(x => x.HasValue),
            LastMeasuredDate = best.LastMeasuredDate ?? g.Select(x => x.LastMeasuredDate).FirstOrDefault(x => x.HasValue),
            UninstallString = best.UninstallString ?? g.Select(x => x.UninstallString).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            QuietUninstallString = best.QuietUninstallString ?? g.Select(x => x.QuietUninstallString).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            WindowsInstallerProductCode = best.WindowsInstallerProductCode ?? g.Select(x => x.WindowsInstallerProductCode).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            PackageFullName = best.PackageFullName ?? g.Select(x => x.PackageFullName).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            PackageId = best.PackageId ?? g.Select(x => x.PackageId).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            DisplayIcon = best.DisplayIcon ?? g.Select(x => x.DisplayIcon).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            AvailableVersion = best.AvailableVersion ?? g.Select(x => x.AvailableVersion).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            Confidence = (DetectionConfidence)Math.Max((int)best.Confidence, g.Max(x => (int)x.Confidence))
        };
    }

    private static int Score(InstalledSoftware s) =>
        (string.IsNullOrWhiteSpace(s.UninstallString) ? 0 : 3) +
        (string.IsNullOrWhiteSpace(s.QuietUninstallString) ? 0 : 1) +
        (s.DeclaredSizeBytes.HasValue ? 1 : 0) +
        (s.MeasuredSizeBytes.HasValue ? 2 : 0) +
        (!string.IsNullOrWhiteSpace(s.InstallLocation) ? 2 : 0) +
        (!string.IsNullOrWhiteSpace(s.DisplayIcon) ? 1 : 0) +
        (s.WindowsInstallerProductCode is not null ? 2 : 0) +
        (s.PackageFullName is not null ? 2 : 0) +
        (s.Confidence == DetectionConfidence.High ? 4 : s.Confidence == DetectionConfidence.Medium ? 2 : 0);
}
