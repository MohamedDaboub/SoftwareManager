using System.Text.Json;
using Application.Core.Models;
using Application.Core.Services.Llm;

namespace Application.Core.Services;

/// <summary>
/// Transforme la réponse JSON d'un modèle en <see cref="SoftwareAiAnalysis"/>, en s'appuyant sur l'analyse hors-ligne
/// pour les champs absents — et sans jamais laisser un modèle minimiser un risque connu.
/// </summary>
public static class SoftwareAnalysisParser
{
    public static SoftwareAiAnalysis? ParseAndMerge(string rawModelOutput, InstalledSoftware software, SoftwareAiAnalysis baseline, string source)
    {
        string text = ThinkTagFilter.Strip(rawModelOutput);
        string? json = ThinkTagFilter.ExtractJsonObject(text);
        if (json is null) return null;

        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException) { return null; }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;

            string? summary = Read(doc.RootElement, "summary");
            if (summary is null) return null; // sans résumé, la réponse n'a aucune valeur

            var modelLevel = ParseLevel(Read(doc.RootElement, "safetyLevel"));

            // Règle de prudence : le modèle peut renforcer un avertissement, jamais l'affaiblir.
            var floor = software.IsSystemComponent ? UninstallSafetyLevel.CriticalComponent : baseline.SafetyLevel;
            var level = (UninstallSafetyLevel)Math.Max((int)(modelLevel ?? floor), (int)floor);

            bool escalated = modelLevel is not null && level > modelLevel.Value;
            bool sameAsBaseline = level == baseline.SafetyLevel;

            string advice = escalated
                ? baseline.UninstallAdvice // le conseil du modèle contredirait le niveau retenu
                : Read(doc.RootElement, "uninstallAdvice") ?? baseline.UninstallAdvice;

            return new SoftwareAiAnalysis
            {
                SoftwareName = software.Name,
                Summary = summary,
                Category = Read(doc.RootElement, "category") ?? baseline.Category,
                TargetAudience = Read(doc.RootElement, "targetAudience") ?? baseline.TargetAudience,
                SafetyLevel = level,
                SafetyBadgeText = sameAsBaseline ? baseline.SafetyBadgeText : BadgeFor(level),
                UninstallAdvice = advice,
                SystemImpact = Read(doc.RootElement, "systemImpact") ?? baseline.SystemImpact,
                DiskOptimizationTips = Read(doc.RootElement, "diskOptimizationTips") ?? baseline.DiskOptimizationTips,
                Alternatives = Read(doc.RootElement, "alternatives") ?? baseline.Alternatives,
                Source = source,
                IsFromModel = true
            };
        }
    }

    public static string BadgeFor(UninstallSafetyLevel level) => level switch
    {
        UninstallSafetyLevel.SafeToUninstall => "🟢 Sûr à désinstaller",
        UninstallSafetyLevel.ReviewNeeded => "🟡 À vérifier selon usage",
        UninstallSafetyLevel.SharedDependency => "🟠 Dépendance partagée — prudence",
        UninstallSafetyLevel.CriticalComponent => "🔴 Composant critique — ne pas supprimer",
        _ => "⚪ Statut inconnu"
    };

    private static UninstallSafetyLevel? ParseLevel(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Enum.TryParse<UninstallSafetyLevel>(value.Trim(), true, out var exact)) return exact;

        string v = value.ToLowerInvariant();
        if (v.Contains("critical") || v.Contains("critique")) return UninstallSafetyLevel.CriticalComponent;
        if (v.Contains("shared") || v.Contains("partag")) return UninstallSafetyLevel.SharedDependency;
        if (v.Contains("review") || v.Contains("vérif") || v.Contains("verif")) return UninstallSafetyLevel.ReviewNeeded;
        if (v.Contains("safe") || v.Contains("sûr") || v.Contains("sur ")) return UninstallSafetyLevel.SafeToUninstall;
        return null;
    }

    /// <summary>Lit une propriété sans tenir compte de la casse ; accepte aussi un tableau ou un nombre.</summary>
    private static string? Read(JsonElement obj, string name)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (!prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;

            string? text = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString(),
                JsonValueKind.Array => string.Join(", ", prop.Value.EnumerateArray()
                    .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString())
                    .Where(x => !string.IsNullOrWhiteSpace(x))),
                JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => prop.Value.ToString(),
                _ => null
            };

            text = text?.Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        return null;
    }
}
