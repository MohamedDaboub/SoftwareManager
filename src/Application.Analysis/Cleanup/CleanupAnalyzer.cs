using System;
using System.Collections.Generic;
using System.Linq;
using Application.Core.Models;

namespace Application.Analysis.Cleanup;

/// <summary>
/// Analyse et recommande. Ce type n'a AUCUNE dépendance vers le module de désinstallation :
/// il est structurellement incapable de modifier le système.
/// L'ancienneté ou la date d'installation ne sont jamais utilisées comme argument d'inutilité.
/// </summary>
public sealed class CleanupAnalyzer
{
    private static readonly Dictionary<DevToolKind, string[]> ConsumerHints = new()
    {
        [DevToolKind.Java] = new[] { "Android Studio", "IntelliJ", "Eclipse", "NetBeans", "Minecraft", "Gradle", "Maven", "Ghidra", "DBeaver", "Tomcat" },
        [DevToolKind.Python] = new[] { "Anaconda", "Miniconda", "PyCharm", "Blender", "Calibre", "Spyder", "Jupyter" },
        [DevToolKind.NodeJs] = new[] { "Yarn", "Visual Studio", "WebStorm" },
        [DevToolKind.CMake] = new[] { "CLion", "Qt Creator", "Visual Studio" },
        [DevToolKind.Ninja] = new[] { "CMake", "CLion", "Qt Creator", "Visual Studio", "Android Studio" },
        [DevToolKind.Gcc] = new[] { "CLion", "Code::Blocks", "Qt", "Dev-C++" },
        [DevToolKind.Clang] = new[] { "CLion", "Visual Studio", "Qt" },
        [DevToolKind.Git] = new[] { "GitHub Desktop", "GitKraken", "Sourcetree", "TortoiseGit", "Visual Studio", "Git Extensions" },
        [DevToolKind.Rust] = new[] { "RustRover", "CLion" },
        [DevToolKind.Go] = new[] { "GoLand" },
        [DevToolKind.MSBuild] = new[] { "Visual Studio" },
    };

    private static readonly string[] GamingPlatformKeywords =
    {
        "Steam", "Epic Games", "EA App", "Origin", "Ubisoft", "Battle.net",
        "Riot Games", "GOG GALAXY", "Discord", "GeForce Experience", "NVIDIA App", "Radeon"
    };

    /// <summary>
    /// Surcharge pour compatibilité ascendante existante.
    /// </summary>
    public IReadOnlyList<CleanupRecommendation> Analyze(IReadOnlyList<InstalledSoftware> all)
    {
        return Analyze(all, UserProfileKind.StandardUser, null);
    }

    /// <summary>
    /// Analyse complète avec prise en compte du profil utilisateur et de la liste d'exclusions.
    /// </summary>
    public IReadOnlyList<CleanupRecommendation> Analyze(
        IReadOnlyList<InstalledSoftware> all,
        UserProfileKind persona,
        IReadOnlySet<string>? excludedIds = null)
    {
        var tools = all.Where(s => s.DevTool != DevToolKind.None).ToList();
        var recommendations = new List<CleanupRecommendation>();

        foreach (var item in all)
        {
            // Vérification de la liste d'exclusions personnalisée
            if (excludedIds != null && excludedIds.Contains(item.Id))
            {
                recommendations.Add(new CleanupRecommendation(
                    Item: item,
                    Category: CleanupCategory.ProtectedSystem,
                    Reasons: new[] { "Élément protégé : présent dans votre liste d'exclusions personnalisée." },
                    Dependents: Array.Empty<string>(),
                    EstimatedSizeBytes: item.EstimatedSizeBytes,
                    Advice: "Cet élément est exclu de toutes les recommandations.",
                    ManagedByVisualStudio: false,
                    CanBeSelected: false));
                continue;
            }

            if (item.DevTool != DevToolKind.None)
            {
                recommendations.Add(EvaluateDevTool(item, tools, all, persona));
            }
            else
            {
                // Évaluation des applications générales, jeux et entrées orphelines
                recommendations.Add(EvaluateGeneralSoftware(item, all, persona));
            }
        }

        return recommendations
            .OrderBy(r => r.Category)
            .ThenByDescending(r => r.EstimatedSizeBytes ?? -1)
            .ToList();
    }

    private CleanupRecommendation EvaluateDevTool(
        InstalledSoftware item,
        List<InstalledSoftware> tools,
        IReadOnlyList<InstalledSoftware> all,
        UserProfileKind persona)
    {
        var reasons = new List<string>();
        var vs = VisualStudioDetection.IsManagedByVisualStudio(item);
        var consumers = FindConsumers(item, all);
        var cat = ClassifyDevTool(item, tools, reasons);

        // Ajustement selon les dépendances consommées
        if (cat == CleanupCategory.NeedsReview && consumers.Count > 0)
        {
            cat = CleanupCategory.PotentiallyRequired;
            reasons.Add($"Des applications susceptibles de l'utiliser sont installées ({string.Join(", ", consumers)}). " +
                        "Il est impossible de savoir quelle version elles utilisent réellement.");
        }

        // Ajustement selon le profil utilisateur
        ApplyPersonaToDevTool(item, persona, consumers, ref cat, reasons);

        if (vs) reasons.Add("Ce composant est géré par Visual Studio : le retirer isolément peut casser l'installation de Visual Studio.");
        if (item.EstimatedSizeBytes is null) reasons.Add("Taille inconnue.");

        bool canSelect = cat != CleanupCategory.ProtectedSystem && (vs || item.HasUninstaller);
        return new CleanupRecommendation(item, cat, reasons, consumers, item.EstimatedSizeBytes,
            BuildAdvice(item, cat, vs), vs, canSelect);
    }

    private CleanupRecommendation EvaluateGeneralSoftware(
        InstalledSoftware item,
        IReadOnlyList<InstalledSoftware> all,
        UserProfileKind persona)
    {
        var reasons = new List<string>();
        var cat = CleanupCategory.NeedsReview;

        if (item.IsSystemComponent)
        {
            reasons.Add("Entrée marquée « composant système » dans Windows : elle n'est jamais proposée à la suppression.");
            cat = CleanupCategory.ProtectedSystem;
        }
        else if (item.IsOrphanEntry)
        {
            reasons.Add("Entrée orpheline : le désinstalleur officiel ou les fichiers sur le disque n'existent plus.");
            reasons.Add("Le nettoyage permettra d'assainir la base de registre sans impacter le système.");
            cat = CleanupCategory.LikelyUnneeded;
        }
        else
        {
            // Vérifier s'il y a une version plus récente DU MÊME logiciel exact (jamais deux produits différents du même éditeur)
            var baseName = ExtractBaseAppName(item.Name);
            var newerVersion = (!string.IsNullOrWhiteSpace(baseName) && !string.IsNullOrWhiteSpace(item.DisplayVersion))
                ? all.FirstOrDefault(o =>
                    o.Id != item.Id &&
                    !o.IsSystemComponent &&
                    !string.IsNullOrWhiteSpace(o.DisplayVersion) &&
                    o.Architecture == item.Architecture &&
                    ExtractBaseAppName(o.Name).Equals(baseName, StringComparison.OrdinalIgnoreCase) &&
                    ArePublishersCompatible(item.Publisher, o.Publisher) &&
                    VersionParser.CompareVersions(o.DisplayVersion, item.DisplayVersion) > 0)
                : null;

            if (newerVersion != null)
            {
                reasons.Add($"Une version plus récente ({newerVersion.DisplayVersion}) de '{baseName}' est également installée.");
                reasons.Add("Cette version antérieure est probablement redondante.");
                cat = CleanupCategory.LikelyUnneeded;
            }
            else
            {
                // Ajustement selon le profil utilisateur
                ApplyPersonaToGeneralApp(item, persona, ref cat, reasons);
            }
        }

        if (item.EstimatedSizeBytes is null) reasons.Add("Taille inconnue.");

        bool canSelect = cat != CleanupCategory.ProtectedSystem && item.HasUninstaller;
        return new CleanupRecommendation(
            Item: item,
            Category: cat,
            Reasons: reasons,
            Dependents: Array.Empty<string>(),
            EstimatedSizeBytes: item.EstimatedSizeBytes,
            Advice: BuildAdvice(item, cat, false),
            ManagedByVisualStudio: false,
            CanBeSelected: canSelect);
    }

    private static void ApplyPersonaToDevTool(
        InstalledSoftware item,
        UserProfileKind persona,
        List<string> consumers,
        ref CleanupCategory cat,
        List<string> reasons)
    {
        switch (persona)
        {
            case UserProfileKind.StandardUser:
                if (consumers.Count == 0 && cat == CleanupCategory.NeedsReview)
                {
                    reasons.Add("Profil Utilisateur Standard : aucun outil de bureautique ou jeu ne semble utiliser cet environnement technique.");
                }
                break;

            case UserProfileKind.DotNetDeveloper:
                if (item.DevTool is DevToolKind.DotNetSdk or DevToolKind.DotNetRuntime or DevToolKind.MSBuild)
                {
                    if (cat != CleanupCategory.ProtectedSystem && cat != CleanupCategory.LikelyUnneeded)
                    {
                        cat = CleanupCategory.PotentiallyRequired;
                        reasons.Add("Profil Développeur .NET : cet outil fait partie de votre environnement de travail quotidien.");
                    }
                }
                break;

            case UserProfileKind.CppDeveloper:
                if (item.DevTool is DevToolKind.CMake or DevToolKind.Ninja or DevToolKind.Gcc or DevToolKind.Clang or DevToolKind.MSBuild)
                {
                    if (cat != CleanupCategory.ProtectedSystem && cat != CleanupCategory.LikelyUnneeded)
                    {
                        cat = CleanupCategory.PotentiallyRequired;
                        reasons.Add("Profil Développeur C/C++ : chaîne de compilation protégée pour vos projets natifs.");
                    }
                }
                break;

            case UserProfileKind.WebDeveloper:
                if (item.DevTool is DevToolKind.NodeJs or DevToolKind.Python or DevToolKind.Git)
                {
                    if (cat != CleanupCategory.ProtectedSystem && cat != CleanupCategory.LikelyUnneeded)
                    {
                        cat = CleanupCategory.PotentiallyRequired;
                        reasons.Add("Profil Développeur Web : outil indispensable pour vos applications JavaScript / Python.");
                    }
                }
                break;
        }
    }

    private static void ApplyPersonaToGeneralApp(
        InstalledSoftware item,
        UserProfileKind persona,
        ref CleanupCategory cat,
        List<string> reasons)
    {
        var name = item.Name;

        if (persona == UserProfileKind.Gamer)
        {
            if (GamingPlatformKeywords.Any(k => name.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                cat = CleanupCategory.PotentiallyRequired;
                reasons.Add("Profil Joueur PC : plateforme ou composant gaming protégé.");
                return;
            }
        }

        reasons.Add("Application standard installée. Vérifiez si vous l'utilisez toujours.");
    }

    private static CleanupCategory ClassifyDevTool(InstalledSoftware item, List<InstalledSoftware> tools, List<string> reasons)
    {
        if (item.IsSystemComponent)
        {
            reasons.Add("Entrée marquée « composant système » dans le registre : elle n'est pas proposée à la suppression.");
            return CleanupCategory.ProtectedSystem;
        }

        switch (item.DevTool)
        {
            case DevToolKind.DotNetFramework:
                reasons.Add(".NET Framework est un composant de Windows ou requis par celui-ci. Il n'est jamais proposé à la suppression.");
                return CleanupCategory.ProtectedSystem;

            case DevToolKind.VcRedistributable:
                reasons.Add("Les redistribuables Visual C++ sont partagés par de nombreux jeux et applications, y compris quand plusieurs versions coexistent. " +
                            "Aucune application dépendante ne peut être listée avec certitude.");
                return CleanupCategory.PotentiallyRequired;

            case DevToolKind.DotNetRuntime:
                return ClassifyRuntime(item, tools, reasons);

            case DevToolKind.DotNetSdk:
                return ClassifySdk(item, tools, reasons);

            default:
                return ClassifyGeneric(item, tools, reasons);
        }
    }

    private static CleanupCategory ClassifyRuntime(InstalledSoftware item, List<InstalledSoftware> tools, List<string> reasons)
    {
        var v = item.GetComponentVersion();
        if (v is null)
        {
            reasons.Add("Version du runtime non déterminée : analyse impossible.");
            return CleanupCategory.NeedsReview;
        }
        var flavor = RuntimeFlavor(item.Name);
        var newerPatch = tools.FirstOrDefault(p =>
            p.Id != item.Id && p.DevTool == DevToolKind.DotNetRuntime && !p.IsSystemComponent &&
            RuntimeFlavor(p.Name) == flavor && p.Architecture == item.Architecture &&
            p.GetComponentVersion() is { } pv && pv.Major == v.Major && pv.Minor == v.Minor && pv > v);

        if (newerPatch is not null)
        {
            reasons.Add($"Un correctif plus récent de la même branche ({newerPatch.GetComponentVersion()}) est installé. " +
                        "Par défaut, les applications .NET s'exécutent sur le dernier correctif de leur branche.");
            reasons.Add("Exception rare : une application configurée pour exiger précisément cette version.");
            return CleanupCategory.LikelyUnneeded;
        }
        reasons.Add($"Dernière version installée de la branche {v.Major}.{v.Minor} ({flavor}). Les applications ciblant cette branche en ont besoin ; " +
                    "l'application ne peut pas lister lesquelles.");
        return CleanupCategory.PotentiallyRequired;
    }

    private static CleanupCategory ClassifySdk(InstalledSoftware item, List<InstalledSoftware> tools, List<string> reasons)
    {
        var v = item.GetComponentVersion();
        if (v is null || v.Build < 0)
        {
            reasons.Add("Version du SDK non déterminée : analyse impossible.");
            return CleanupCategory.NeedsReview;
        }
        int band = v.Build / 100;
        var others = tools.Where(p => p.Id != item.Id && p.DevTool == DevToolKind.DotNetSdk && !p.IsSystemComponent &&
                                      p.Architecture == item.Architecture && p.GetComponentVersion() is { Build: >= 0 }).ToList();

        var sameBandNewer = others.FirstOrDefault(p => p.GetComponentVersion() is { } pv &&
            pv.Major == v.Major && pv.Minor == v.Minor && pv.Build / 100 == band && pv > v);
        if (sameBandNewer is not null)
        {
            reasons.Add($"Le SDK {sameBandNewer.GetComponentVersion()} (même bande de fonctionnalités) est installé et le remplace.");
            reasons.Add("Un fichier global.json peut épingler une version précise : vérifiez vos projets si vous en utilisez.");
            return CleanupCategory.LikelyUnneeded;
        }
        var newer = others.FirstOrDefault(p => p.GetComponentVersion() is { } pv && pv > v);
        if (newer is not null)
        {
            reasons.Add($"Un SDK plus récent ({newer.GetComponentVersion()}) est installé, mais cela ne prouve pas que celui-ci est inutile : " +
                        "un projet peut l'épingler via global.json. Le SDK est distinct des runtimes : le supprimer ne retire pas les runtimes.");
            return CleanupCategory.NeedsReview;
        }
        reasons.Add("SDK le plus récent installé : probablement celui utilisé par défaut (commande « dotnet »).");
        return CleanupCategory.PotentiallyRequired;
    }

    private static CleanupCategory ClassifyGeneric(InstalledSoftware item, List<InstalledSoftware> tools, List<string> reasons)
    {
        var v = item.GetComponentVersion();
        var newer = v is null ? null : tools.FirstOrDefault(p =>
            p.Id != item.Id && p.DevTool == item.DevTool && !p.IsSystemComponent && p.Architecture == item.Architecture &&
            p.GetComponentVersion() is { } pv && pv > v);

        if (newer is not null)
            reasons.Add($"Une version plus récente ({newer.GetComponentVersion()}) est installée. Cela ne prouve pas que celle-ci est inutile : " +
                        "projets, environnements virtuels ou applications peuvent dépendre d'une version précise.");
        else
            reasons.Add("Utilité non déterminable automatiquement : aucune dépendance connue détectée, mais l'absence de preuve n'est pas une preuve d'inutilité.");
        return CleanupCategory.NeedsReview;
    }

    private static string RuntimeFlavor(string name)
    {
        var n = name.ToLowerInvariant();
        if (n.Contains("asp.net")) return "ASP.NET Core";
        if (n.Contains("desktop")) return "Windows Desktop";
        if (n.Contains("host")) return "Host";
        return ".NET Runtime";
    }

    private static List<string> FindConsumers(InstalledSoftware item, IReadOnlyList<InstalledSoftware> all)
    {
        if (!ConsumerHints.TryGetValue(item.DevTool, out var hints)) return new List<string>();
        return all.Where(o => o.Id != item.Id && o.DevTool != item.DevTool &&
                              !o.Name.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase) &&
                              hints.Any(h => o.Name.Contains(h, StringComparison.OrdinalIgnoreCase)))
                  .Select(o => o.Name).Distinct().ToList();
    }

    private static string BuildAdvice(InstalledSoftware item, CleanupCategory cat, bool vs)
    {
        if (cat == CleanupCategory.ProtectedSystem) return "Composant protégé : aucune désinstallation n'est proposée.";
        if (vs) return "Géré par Visual Studio : utilisez Visual Studio Installer (Modifier) pour retirer ce composant.";
        if (item.HasUninstaller) return "Désinstallation possible via le désinstalleur officiel enregistré par le logiciel.";
        return "Désinstallation automatique indisponible : utilisez Paramètres > Applications ou la procédure documentée de l'outil.";
    }

    private static string ExtractBaseAppName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        string cleaned = SoftwareDeduplicator.CleanName(name);
        // Supprimer uniquement les suffixes de version numériques ou d'installation utilisateur en fin de nom
        cleaned = System.Text.RegularExpressions.Regex.Replace(
            cleaned,
            @"\s+(?:v?\d+(?:\.\d+){1,3}|\(user\)|\(machine\)|en-us|fr-fr)$",
            "",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return cleaned;
    }

    private static bool ArePublishersCompatible(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return true;
        string na = a.Trim();
        string nb = b.Trim();
        return na.Equals(nb, StringComparison.OrdinalIgnoreCase) ||
               na.Contains(nb, StringComparison.OrdinalIgnoreCase) ||
               nb.Contains(na, StringComparison.OrdinalIgnoreCase);
    }
}
