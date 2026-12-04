using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Application.Analysis.Cleanup;
using Application.Core.Models;

namespace Application.Analysis.Dependencies;

public interface IDependencyGraphService
{
    IReadOnlyList<SoftwareDependencyProfile> BuildDependencyGraph(IReadOnlyList<InstalledSoftware> allSoftware);
    IReadOnlyList<DevRuntimeEntry> GetDevRuntimesSideBySide(IReadOnlyList<InstalledSoftware> allSoftware);
    IReadOnlyList<SoftwareDependencyProfile> GetSharedComponents(IReadOnlyList<SoftwareDependencyProfile> graph);
}

public sealed class DependencyGraphService : IDependencyGraphService
{
    // Runtimes Visual C++ connus
    private static readonly string[] VcRedistKeywords = 
    {
        "Visual C++", "Microsoft Visual C++", "vcredist", "vc_redist"
    };

    // Runtimes .NET connus
    private static readonly string[] DotNetRuntimeKeywords = 
    {
        "Microsoft .NET Runtime", "Microsoft .NET Core", "Microsoft Windows Desktop Runtime", 
        "Microsoft ASP.NET Core", ".NET Framework"
    };

    public IReadOnlyList<SoftwareDependencyProfile> BuildDependencyGraph(IReadOnlyList<InstalledSoftware> allSoftware)
    {
        var profiles = new Dictionary<string, SoftwareDependencyProfile>(StringComparer.OrdinalIgnoreCase);

        // 1. Initialiser les profils pour chaque logiciel
        foreach (var s in allSoftware)
        {
            bool isVc = IsVisualCRuntime(s);
            bool isDotNetRuntime = IsDotNetRuntime(s);
            bool isShared = isVc || isDotNetRuntime || IsSharedSystemComponent(s);
            bool isVsManaged = VisualStudioDetection.IsManagedByVisualStudio(s);

            string? sharedDesc = isVc
                ? "Bibliothèques d'exécution C/C++ Microsoft partagées par des centaines de jeux, logiciels bureautiques et outils système."
                : (isDotNetRuntime 
                    ? "Environnement d'exécution .NET partagé par les applications Windows Desktop et services locaux."
                    : (isShared ? "Composant système ou bibliothèque partagée par plusieurs applications." : null));

            profiles.TryAdd(s.Id, new SoftwareDependencyProfile
            {
                Software = s,
                Dependencies = new List<DependencyRelation>(),
                Dependents = new List<string>(),
                IsSharedComponent = isShared,
                SharedComponentDescription = sharedDesc,
                IsManagedByVisualStudio = isVsManaged,
                VisualStudioWorkload = isVsManaged ? "Charge de travail Visual Studio" : null
            });
        }

        // 2. Détecter et relier les dépendances
        foreach (var kvp in profiles)
        {
            var profile = kvp.Value;
            var s = profile.Software;

            // Détection pour les jeux et applications multimédias (exigent VC++)
            if (IsConsumerOfVisualC(s))
            {
                LinkDependency(profile, profiles, "Visual C++", "Visual C++ Runtime",
                    DependencyCertainty.Probable, DetectionMethodKind.BinaryImportPE,
                    "Application compilée en C++ requérant les bibliothèques d'exécution msvcp / vcruntime.");
            }

            // Détection pour les applications .NET Desktop
            if (IsConsumerOfDotNet(s))
            {
                LinkDependency(profile, profiles, ".NET", ".NET Runtime",
                    DependencyCertainty.Probable, DetectionMethodKind.RuntimeSignature,
                    "Application cliente Windows Desktop basée sur WPF ou Windows Forms requérant le runtime .NET.");
            }

            // Détection pour Java (Minecraft, DBeaver, IDEs...)
            if (IsConsumerOfJava(s))
            {
                LinkDependency(profile, profiles, "Java", "Java Runtime / JDK",
                    DependencyCertainty.Probable, DetectionMethodKind.EnvironmentHeuristic,
                    "Application Java requérant une machine virtuelle JVM (JRE / JDK).");
            }

            // Détection pour Python (Blender, Calibre, PyCharm, Anaconda...)
            if (IsConsumerOfPython(s))
            {
                LinkDependency(profile, profiles, "Python", "Python Interpreter",
                    DependencyCertainty.Probable, DetectionMethodKind.EnvironmentHeuristic,
                    "Application ou script dépendant de l'interpréteur Python et de sa bibliothèque standard.");
            }

            // Détection pour Node.js
            if (IsConsumerOfNode(s))
            {
                LinkDependency(profile, profiles, "Node.js", "Node.js Runtime",
                    DependencyCertainty.Probable, DetectionMethodKind.EnvironmentHeuristic,
                    "Environnement ou gestionnaire de paquets JavaScript dépendant du moteur Node.js.");
            }

            // Détection pour CMake / Ninja / Compilateurs
            if (IsConsumerOfBuildTools(s))
            {
                LinkDependency(profile, profiles, "CMake", "Build System",
                    DependencyCertainty.Confirmed, DetectionMethodKind.VisualStudioSuite,
                    "Environnement de développement utilisant CMake pour la génération des projets.");
            }
        }

        // 3. Règle d'or : sanctuariser tous les composants partagés
        // Ne jamais conclure à la non-utilisation d'un runtime partagé s'il n'a pas de dépendant détecté !
        foreach (var profile in profiles.Values)
        {
            if (profile.IsSharedComponent && profile.Dependents.Count == 0)
            {
                profile.Dependencies.Add(new DependencyRelation(
                    TargetComponentName: "Windows & Logiciels Portables / Jeux",
                    TargetKind: "Composant partagé non répertorié",
                    Certainty: DependencyCertainty.Possible,
                    Method: DetectionMethodKind.RuntimeSignature,
                    MethodExplanation: "Composant partagé critique : les jeux, installeurs autonomes et binaires portables l'utilisent sans inscription de dépendance dans Windows. Ne jamais supprimer sur la seule base de l'ancienneté.",
                    IsCriticalShared: true));
            }
        }

        return profiles.Values.OrderByDescending(p => p.IsSharedComponent)
                              .ThenByDescending(p => p.Dependents.Count)
                              .ThenBy(p => p.Software.Name)
                              .ToList();
    }

    public IReadOnlyList<DevRuntimeEntry> GetDevRuntimesSideBySide(IReadOnlyList<InstalledSoftware> allSoftware)
    {
        var runtimes = new List<DevRuntimeEntry>();
        var tools = allSoftware.Where(s => s.DevTool != DevToolKind.None || IsVisualCRuntime(s) || IsDotNetRuntime(s)).ToList();

        // 1. .NET SDKs et Runtimes
        var dotNetGroups = tools.Where(t => t.Name.Contains(".NET", StringComparison.OrdinalIgnoreCase)).ToList();
        var latestDotNetVersion = dotNetGroups
            .Select(d => d.DisplayVersion)
            .Where(v => !string.IsNullOrEmpty(v))
            .OrderByDescending(v => v, Comparer<string?>.Create(VersionParser.CompareVersions))
            .FirstOrDefault();

        foreach (var d in dotNetGroups)
        {
            bool isSdk = d.Name.Contains("SDK", StringComparison.OrdinalIgnoreCase);
            bool isFramework = d.Name.Contains("Framework", StringComparison.OrdinalIgnoreCase);
            string cat = isSdk ? ".NET SDK (Compilateur CLI)" : (isFramework ? ".NET Framework (Windows)" : ".NET Runtime (Exécution)");

            bool isLatest = d.DisplayVersion == latestDotNetVersion;
            string rec = isLatest 
                ? "Version moderne principale : à conserver pour la compilation et l'exécution de vos projets récents."
                : (isSdk 
                    ? "Version side-by-side : utile si vous maintenez d'anciennes solutions .NET ciblant cette version exacte."
                    : "Runtime partagé : indispensable aux applications compilées pour cette version.");

            runtimes.Add(new DevRuntimeEntry(
                Name: d.Name,
                Category: cat,
                Version: d.DisplayVersion ?? "Inconnue",
                InstallPath: d.InstallLocation ?? "Chemin standard (%ProgramFiles%\\dotnet)",
                IsManagedByVisualStudio: VisualStudioDetection.IsManagedByVisualStudio(d),
                IsActiveVersion: isLatest,
                DependentSoftware: FindConsumersForRuntime(d.Name, allSoftware),
                Recommendation: rec));
        }

        // 2. Python
        var pythons = tools.Where(t => t.DevTool == DevToolKind.Python || t.Name.Contains("Python", StringComparison.OrdinalIgnoreCase)).ToList();
        var latestPy = pythons
            .Select(p => p.DisplayVersion)
            .Where(v => !string.IsNullOrEmpty(v))
            .OrderByDescending(v => v, Comparer<string?>.Create(VersionParser.CompareVersions))
            .FirstOrDefault();

        foreach (var py in pythons)
        {
            bool isLatest = py.DisplayVersion == latestPy;
            runtimes.Add(new DevRuntimeEntry(
                Name: py.Name,
                Category: "Interpréteur Python",
                Version: py.DisplayVersion ?? "3.x",
                InstallPath: py.InstallLocation ?? "AppData / Program Files",
                IsManagedByVisualStudio: VisualStudioDetection.IsManagedByVisualStudio(py),
                IsActiveVersion: isLatest,
                DependentSoftware: FindConsumersForRuntime("Python", allSoftware),
                Recommendation: isLatest 
                    ? "Interpréteur Python principal : à conserver pour vos scripts et environnements virtuels."
                    : "Version secondaire : vérifiez si d'anciens environnements virtuels venv en dépendent avant suppression."));
        }

        // 3. Java JDK / JRE
        var javas = tools.Where(t => t.DevTool == DevToolKind.Java || t.Name.Contains("Java", StringComparison.OrdinalIgnoreCase) || t.Name.Contains("JDK", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var j in javas)
        {
            bool isJdk = j.Name.Contains("JDK", StringComparison.OrdinalIgnoreCase) || j.Name.Contains("Development", StringComparison.OrdinalIgnoreCase);
            runtimes.Add(new DevRuntimeEntry(
                Name: j.Name,
                Category: isJdk ? "Java Development Kit (JDK)" : "Java Runtime Environment (JRE)",
                Version: j.DisplayVersion ?? "Inconnue",
                InstallPath: j.InstallLocation ?? "%ProgramFiles%\\Java",
                IsManagedByVisualStudio: false,
                IsActiveVersion: true,
                DependentSoftware: FindConsumersForRuntime("Java", allSoftware),
                Recommendation: "Environnement Java : de nombreuses applications (Minecraft, DBeaver, Eclipse) nécessitent une version spécifique (8, 11, 17 ou 21)."));
        }

        // 4. Node.js
        var nodes = tools.Where(t => t.DevTool == DevToolKind.NodeJs || t.Name.Contains("Node.js", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var n in nodes)
        {
            runtimes.Add(new DevRuntimeEntry(
                Name: n.Name,
                Category: "Moteur d'Exécution Node.js",
                Version: n.DisplayVersion ?? "LTS",
                InstallPath: n.InstallLocation ?? "%ProgramFiles%\\nodejs",
                IsManagedByVisualStudio: VisualStudioDetection.IsManagedByVisualStudio(n),
                IsActiveVersion: true,
                DependentSoftware: FindConsumersForRuntime("Node", allSoftware),
                Recommendation: "Moteur JavaScript serveur et outillage web (npm, npx, vite). Recommandé de conserver la version LTS."));
        }

        // 5. Visual C++ Redistributables
        var vcs = allSoftware.Where(IsVisualCRuntime).ToList();
        foreach (var vc in vcs)
        {
            runtimes.Add(new DevRuntimeEntry(
                Name: vc.Name,
                Category: "Composant Partagé Visual C++",
                Version: vc.DisplayVersion ?? "Redistributable",
                InstallPath: vc.InstallLocation ?? "System32 / SysWOW64",
                IsManagedByVisualStudio: VisualStudioDetection.IsManagedByVisualStudio(vc),
                IsActiveVersion: true,
                DependentSoftware: FindConsumersForRuntime("Visual C++", allSoftware),
                Recommendation: "🛡️ COMPOSANT CRITIQUE : Ne jamais désinstaller. Utilisé par les jeux, pilotes et applications Windows tierces."));
        }

        return runtimes.OrderBy(r => r.Category).ThenByDescending(r => r.Version).ToList();
    }

    public IReadOnlyList<SoftwareDependencyProfile> GetSharedComponents(IReadOnlyList<SoftwareDependencyProfile> graph)
    {
        return graph.Where(p => p.IsSharedComponent).ToList();
    }

    // ═══════════════════════════════════════════════════════════════
    // Méthodes Heuristiques d'Appariement
    // ═══════════════════════════════════════════════════════════════

    private static void LinkDependency(
        SoftwareDependencyProfile consumerProfile,
        Dictionary<string, SoftwareDependencyProfile> allProfiles,
        string targetKeyword,
        string targetKind,
        DependencyCertainty certainty,
        DetectionMethodKind method,
        string explanation)
    {
        // Recherche des composants cibles correspondants
        var targets = allProfiles.Values
            .Where(p => (targetKeyword.Equals("Visual C++", StringComparison.OrdinalIgnoreCase) && p.IsSharedComponent && IsVisualCRuntime(p.Software)) ||
                        (targetKeyword.Equals(".NET", StringComparison.OrdinalIgnoreCase) && p.IsSharedComponent && IsDotNetRuntime(p.Software)) ||
                        p.Software.Name.Contains(targetKeyword, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (targets.Count > 0)
        {
            foreach (var target in targets)
            {
                consumerProfile.Dependencies.Add(new DependencyRelation(
                    TargetComponentName: target.Software.Name,
                    TargetKind: targetKind,
                    Certainty: certainty,
                    Method: method,
                    MethodExplanation: explanation,
                    IsCriticalShared: target.IsSharedComponent));

                if (!target.Dependents.Contains(consumerProfile.Software.Name))
                {
                    target.Dependents.Add(consumerProfile.Software.Name);
                }
            }
        }
        else
        {
            // La dépendance existe théoriquement mais n'est pas identifiée dans le catalogue
            consumerProfile.Dependencies.Add(new DependencyRelation(
                TargetComponentName: targetKeyword,
                TargetKind: targetKind,
                Certainty: DependencyCertainty.Possible,
                Method: method,
                MethodExplanation: explanation,
                IsCriticalShared: true));
        }
    }

    private static IReadOnlyList<string> FindConsumersForRuntime(string keyword, IReadOnlyList<InstalledSoftware> all)
    {
        var consumers = new List<string>();

        if (keyword.Contains("Visual C++", StringComparison.OrdinalIgnoreCase))
        {
            consumers.AddRange(all.Where(IsConsumerOfVisualC).Select(s => s.Name).Take(8));
        }
        else if (keyword.Contains("Java", StringComparison.OrdinalIgnoreCase))
        {
            consumers.AddRange(all.Where(IsConsumerOfJava).Select(s => s.Name).Take(8));
        }
        else if (keyword.Contains("Python", StringComparison.OrdinalIgnoreCase))
        {
            consumers.AddRange(all.Where(IsConsumerOfPython).Select(s => s.Name).Take(8));
        }
        else if (keyword.Contains("Node", StringComparison.OrdinalIgnoreCase))
        {
            consumers.AddRange(all.Where(IsConsumerOfNode).Select(s => s.Name).Take(8));
        }
        else if (keyword.Contains(".NET", StringComparison.OrdinalIgnoreCase))
        {
            consumers.AddRange(all.Where(IsConsumerOfDotNet).Select(s => s.Name).Take(8));
        }

        return consumers;
    }

    private static bool IsVisualCRuntime(InstalledSoftware s)
    {
        return VcRedistKeywords.Any(k => s.Name.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsDotNetRuntime(InstalledSoftware s)
    {
        return DotNetRuntimeKeywords.Any(k => s.Name.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSharedSystemComponent(InstalledSoftware s)
    {
        return s.IsSystemComponent || 
               s.Name.Contains("OpenAL", StringComparison.OrdinalIgnoreCase) ||
               s.Name.Contains("DirectX", StringComparison.OrdinalIgnoreCase) ||
               s.Name.Contains("PhysX", StringComparison.OrdinalIgnoreCase) ||
               s.Name.Contains("Vulkan", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConsumerOfVisualC(InstalledSoftware s)
    {
        if (IsVisualCRuntime(s) || IsDotNetRuntime(s)) return false;

        string name = s.Name;
        return name.Contains("Steam", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Epic Games", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Riot Client", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Riot Vanguard", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Blender", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Photoshop", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("GIMP", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("OBS Studio", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("VLC", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Audacity", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("7-Zip", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Git", StringComparison.OrdinalIgnoreCase) ||
               name.StartsWith("Git ", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Discord", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Visual Studio", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConsumerOfDotNet(InstalledSoftware s)
    {
        if (IsDotNetRuntime(s) || IsVisualCRuntime(s)) return false;

        string name = s.Name;
        return name.Contains("PowerToys", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Paint.NET", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("ScreenToGif", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("ShareX", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("HandBrake", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Visual Studio", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConsumerOfJava(InstalledSoftware s)
    {
        string name = s.Name;
        return name.Contains("Minecraft", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("DBeaver", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Eclipse", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("IntelliJ", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("NetBeans", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Android Studio", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Ghidra", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConsumerOfPython(InstalledSoftware s)
    {
        string name = s.Name;
        return name.Contains("PyCharm", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Anaconda", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Miniconda", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Calibre", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Spyder", StringComparison.OrdinalIgnoreCase) ||
               (name.Contains("Blender", StringComparison.OrdinalIgnoreCase) && !name.Contains("Python", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsConsumerOfNode(InstalledSoftware s)
    {
        string name = s.Name;
        return name.Contains("Yarn", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("WebStorm", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Postman", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsConsumerOfBuildTools(InstalledSoftware s)
    {
        string name = s.Name;
        return name.Contains("CLion", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Qt Creator", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Visual Studio", StringComparison.OrdinalIgnoreCase);
    }
}
