using System;
using System.Collections.Generic;
using Application.Core.Models;

namespace Application.Analysis.Dependencies;

/// <summary>
/// Degré de certitude d'une relation de dépendance entre deux composants.
/// </summary>
public enum DependencyCertainty
{
    /// <summary>
    /// Dépendance explicitement déclarée dans un manifeste officiel (WinGet, MSI, package spec).
    /// </summary>
    Confirmed,

    /// <summary>
    /// Dépendance binaire hautement probable déduite des tables d'import PE (msvcp, vcruntime, etc.) ou de frameworks standards.
    /// </summary>
    Probable,

    /// <summary>
    /// Dépendance possible basée sur l'environnement d'exécution, mais non formellement vérifiable.
    /// Règle d'or : ne jamais conclure à une non-utilisation sur simple absence de preuve formelle.
    /// </summary>
    Possible
}

/// <summary>
/// Méthode d'analyse ayant permis d'identifier la relation.
/// </summary>
public enum DetectionMethodKind
{
    OfficialManifest,
    VisualStudioSuite,
    BinaryImportPE,
    RuntimeSignature,
    EnvironmentHeuristic,
    WindowsRegistry
}

/// <summary>
/// Relation orientée entre un logiciel consommateur et un composant requis.
/// </summary>
public record DependencyRelation(
    string TargetComponentName,
    string TargetKind,
    DependencyCertainty Certainty,
    DetectionMethodKind Method,
    string MethodExplanation,
    bool IsCriticalShared)
{
    public string CertaintyBadge => Certainty switch
    {
        DependencyCertainty.Confirmed => "Confirmée",
        DependencyCertainty.Probable => "Probable",
        DependencyCertainty.Possible => "Possible",
        _ => "Inconnue"
    };

    public string CertaintyColor => Certainty switch
    {
        DependencyCertainty.Confirmed => "#10B981", // Vert
        DependencyCertainty.Probable => "#38BDF8",  // Bleu ciel
        DependencyCertainty.Possible => "#F59E0B",  // Ambre
        _ => "#94A3B8"
    };

    public string MethodBadge => Method switch
    {
        DetectionMethodKind.OfficialManifest => "Manifeste officiel (WinGet/MSI)",
        DetectionMethodKind.VisualStudioSuite => "Composant suite Visual Studio",
        DetectionMethodKind.BinaryImportPE => "Import binaire DLL / PE",
        DetectionMethodKind.RuntimeSignature => "Signature runtime / Framework",
        DetectionMethodKind.EnvironmentHeuristic => "Heuristique environnement",
        DetectionMethodKind.WindowsRegistry => "Registre Windows",
        _ => "Déduction"
    };
}

/// <summary>
/// Profil complet d'un logiciel dans le graphe de dépendances.
/// </summary>
public class SoftwareDependencyProfile
{
    public required InstalledSoftware Software { get; init; }
    public required List<DependencyRelation> Dependencies { get; init; } = new();
    public required List<string> Dependents { get; init; } = new();

    public bool IsSharedComponent { get; init; }
    public string? SharedComponentDescription { get; init; }
    public bool IsManagedByVisualStudio { get; init; }
    public string? VisualStudioWorkload { get; init; }

    public string ComponentRole => IsSharedComponent 
        ? "Composant partagé critique" 
        : (Software.DevTool != DevToolKind.None ? "Outil de développement / SDK" : "Application cliente");

    public string RoleBadgeColor => IsSharedComponent 
        ? "#EF4444" 
        : (Software.DevTool != DevToolKind.None ? "#8B5CF6" : "#3B82F6");

    public string DependentsSummary => Dependents.Count > 0 
        ? $"{Dependents.Count} application(s) utilisatrice(s) : {string.Join(", ", Dependents)}" 
        : (IsSharedComponent 
            ? "Aucune application spécifique liée dans l'inventaire, mais des jeux ou logiciels portables peuvent l'exiger à tout moment." 
            : "Aucun consommateur identifié.");

    public string DependenciesSummary => Dependencies.Count > 0 
        ? $"{Dependencies.Count} prérequis identifié(s) : {string.Join(", ", Dependencies.Select(d => d.TargetComponentName))}" 
        : "Aucune dépendance externe requise.";
}

/// <summary>
/// Représentation unifiée d'un runtime de dev pour l'affichage côte à côte des versions.
/// </summary>
public record DevRuntimeEntry(
    string Name,
    string Category,
    string Version,
    string InstallPath,
    bool IsManagedByVisualStudio,
    bool IsActiveVersion,
    IReadOnlyList<string> DependentSoftware,
    string Recommendation)
{
    public string ManagedBadge => IsManagedByVisualStudio 
        ? "Géré par Visual Studio" 
        : "Autonome (Indépendant)";

    public string ManagedColor => IsManagedByVisualStudio ? "#F59E0B" : "#10B981";

    public string ActiveBadge => IsActiveVersion ? "Version Active / Récente" : "Version Parallèle (Side-by-Side)";

    public string DependentsText => DependentSoftware.Count > 0
        ? string.Join(", ", DependentSoftware)
        : "Aucune application liée détectée (utilisable par vos projets locaux).";
}
