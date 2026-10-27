using System;
using System.Collections.Generic;
using Application.Core.Models;

namespace Application.Analysis.Cleanup;

public enum CleanupCategory
{
    /// <summary>Probablement inutile : version remplacée par un correctif plus récent de la même branche, application orpheline ou composant non utilisé sans dépendance connue.</summary>
    LikelyUnneeded = 0,
    /// <summary>À vérifier : utilité non déterminable automatiquement ou application non alignée avec le profil utilisateur.</summary>
    NeedsReview = 1,
    /// <summary>Potentiellement nécessaire : utilisé ou susceptible d'être requis par d'autres applications ou protégé par le profil.</summary>
    PotentiallyRequired = 2,
    /// <summary>Composant système protégé ou exclu manuellement : jamais proposé à la suppression.</summary>
    ProtectedSystem = 3,
}

public sealed record CleanupRecommendation(
    InstalledSoftware Item,
    CleanupCategory Category,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> Dependents,
    long? EstimatedSizeBytes,
    string Advice,
    bool ManagedByVisualStudio,
    bool CanBeSelected);

public sealed record CleanupExclusionItem(
    string SoftwareId,
    string SoftwareName,
    DateTime ExcludedAt);

public sealed record CleanupSummary(int SelectedCount, long KnownBytes, int UnknownSizeCount)
{
    public static CleanupSummary From(IEnumerable<CleanupRecommendation> recs)
    {
        int n = 0, unknown = 0; long bytes = 0;
        foreach (var r in recs)
        {
            n++;
            if (r.EstimatedSizeBytes is long b) bytes += b; else unknown++;
        }
        return new CleanupSummary(n, bytes, unknown);
    }
}
