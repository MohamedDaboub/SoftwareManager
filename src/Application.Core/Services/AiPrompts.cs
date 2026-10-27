using System.Text;
using Application.Core.Models;

namespace Application.Core.Services;

/// <summary>Prompts et schémas envoyés aux modèles. Tout est en français, pensé pour de petits modèles locaux comme pour les gros modèles cloud.</summary>
public static class AiPrompts
{
    public const string ChatSystem =
        "Tu es l'assistant de SoftwareManager, une application Windows qui liste, désinstalle et nettoie les logiciels d'un PC. " +
        "Tu es expert de Windows, de ses logiciels, pilotes, runtimes et outils de développement.\n\n" +
        "Règles :\n" +
        "- Réponds toujours en français, de façon claire, concrète et concise (idéalement moins de 180 mots).\n" +
        "- Appuie-toi d'abord sur la fiche du logiciel fournie. Si une information manque ou si tu n'es pas certain, dis-le franchement au lieu d'inventer.\n" +
        "- Ne conseille jamais de supprimer à la main des fichiers système, des dossiers de C:\\Windows ou des clés de registre. " +
        "Pour désinstaller, recommande le bouton « Désinstaller » de SoftwareManager (désinstalleur officiel), puis l'analyse des résidus.\n" +
        "- Pour les composants système, pilotes et dépendances partagées (.NET, Visual C++, DirectX, WebView2…), déconseille la désinstallation sauf si l'utilisateur sait pourquoi.\n" +
        "- Format : Markdown simple uniquement (**gras**, listes à puces avec « - », `code`). Pas de titres, pas de tableaux.";

    public const string AnalysisSystem =
        "Tu es un expert Windows et sécurité informatique. Tu analyses un logiciel installé sur un PC Windows pour aider l'utilisateur à décider s'il peut le désinstaller. " +
        "Tu réponds UNIQUEMENT avec un objet JSON valide, sans texte avant ni après, sans bloc de code. " +
        "Écris en français. Reste factuel : si tu ne connais pas ce logiciel, dis-le dans le résumé et choisis un niveau prudent (ReviewNeeded).";

    public const string CacheSystem =
        "Tu es un expert senior en développement logiciel Windows. Réponds en français, de façon structurée, concise et rassurante, en Markdown simple (listes à puces, **gras**).";

    /// <summary>Schéma JSON de l'analyse, utilisé par Ollama pour contraindre la sortie (fiable même avec de petits modèles).</summary>
    public const string AnalysisJsonSchema = """
    {
      "type": "object",
      "properties": {
        "summary": { "type": "string" },
        "category": { "type": "string" },
        "targetAudience": { "type": "string" },
        "safetyLevel": { "type": "string", "enum": ["SafeToUninstall", "ReviewNeeded", "SharedDependency", "CriticalComponent"] },
        "uninstallAdvice": { "type": "string" },
        "systemImpact": { "type": "string" },
        "diskOptimizationTips": { "type": "string" },
        "alternatives": { "type": "string" }
      },
      "required": ["summary", "category", "targetAudience", "safetyLevel", "uninstallAdvice", "systemImpact", "diskOptimizationTips", "alternatives"]
    }
    """;

    public static string BuildAnalysisRequest(InstalledSoftware s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Analyse ce logiciel et renvoie un objet JSON avec exactement ces clés :");
        sb.AppendLine("- summary : à quoi sert ce logiciel, en 2 ou 3 phrases");
        sb.AppendLine("- category : catégorie courte (ex : Navigateur Web, Outil de développement, Pilote, Jeu)");
        sb.AppendLine("- targetAudience : à qui il s'adresse, en une phrase");
        sb.AppendLine("- safetyLevel : exactement l'une de ces valeurs : SafeToUninstall (sans risque), ReviewNeeded (dépend de l'usage), SharedDependency (utilisé par d'autres logiciels), CriticalComponent (système ou pilote essentiel)");
        sb.AppendLine("- uninstallAdvice : conseil précis avant désinstallation, en 1 ou 2 phrases");
        sb.AppendLine("- systemImpact : impact sur la RAM, le CPU et le démarrage, en 1 ou 2 phrases");
        sb.AppendLine("- diskOptimizationTips : comment libérer de la place (caches, données), en 1 ou 2 phrases");
        sb.AppendLine("- alternatives : alternatives possibles, ou « Aucune » si non pertinent");
        sb.AppendLine();
        sb.Append(DescribeSoftware(s));
        return sb.ToString();
    }

    /// <summary>Fiche factuelle du logiciel injectée dans les prompts (uniquement des données déjà collectées localement).</summary>
    public static string DescribeSoftware(InstalledSoftware s)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Fiche du logiciel :");
        sb.AppendLine($"- Nom : {s.Name}");
        sb.AppendLine($"- Éditeur : {Or(s.Publisher, "inconnu")}");
        sb.AppendLine($"- Version : {Or(s.DisplayVersion, "inconnue")}");
        sb.AppendLine($"- Type d'installation : {s.InstallationKind}");
        sb.AppendLine($"- Architecture : {s.Architecture}");
        sb.AppendLine($"- Emplacement : {Or(s.InstallLocation, "non renseigné")}");
        sb.AppendLine($"- Composant système Windows : {(s.IsSystemComponent ? "oui" : "non")}");
        if (s.DevTool != DevToolKind.None) sb.AppendLine($"- Outil de développement : {s.DevTool}");
        sb.AppendLine($"- Désinstalleur officiel disponible : {(s.HasUninstaller ? "oui" : "non")}");
        if (s.InstallDate is { } d) sb.AppendLine($"- Installé le : {d:dd/MM/yyyy}");

        if (s.EstimatedSizeBytes is { } size)
            sb.AppendLine($"- Taille ({(s.IsSizeMeasured ? "mesurée" : "déclarée")}) : {FormatSize(size)}");
        if (s.CacheSizeBytes is { } cache && cache > 0) sb.AppendLine($"- Caches détectés : {FormatSize(cache)}");
        if (s.UserDataSizeBytes is { } data && data > 0) sb.AppendLine($"- Données utilisateur : {FormatSize(data)}");
        if (s.HasUpdate == true) sb.AppendLine($"- Mise à jour disponible : {s.AvailableVersion}");

        return sb.ToString().TrimEnd();
    }

    public static string BuildCacheRequest(string cacheName, string toolEnvironment, string sizeText, string path) =>
        $"""
        L'utilisateur s'apprête à vider un cache de développement sur son PC Windows :
        - Nom du cache : {cacheName}
        - Outil / environnement : {toolEnvironment}
        - Taille occupée : {sizeText}
        - Emplacement : {path}

        Réponds en 4 points courts :
        1. **Rôle** : à quoi servent ces fichiers temporaires.
        2. **Conséquence** : ce qui se passe quand on les supprime.
        3. **Données personnelles** : précise si des projets, du code source ou des réglages risquent d'être perdus.
        4. **Recommandation** : vaut-il la peine de le vider pour gagner de la place ?
        """;

    private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value!;

    public static string FormatSize(long bytes)
    {
        string[] units = { "o", "Ko", "Mo", "Go", "To" };
        double len = bytes;
        int order = 0;
        while (len >= 1024 && order < units.Length - 1) { order++; len /= 1024; }
        return $"{len:0.##} {units[order]}";
    }
}
