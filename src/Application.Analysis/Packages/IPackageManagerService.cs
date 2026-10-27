using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;

namespace Application.Analysis.Packages;

public interface IPackageManagerService
{
    /// <summary>
    /// Détecte l'état et la version des gestionnaires WinGet, Scoop et Chocolatey.
    /// </summary>
    Task<IReadOnlyList<PackageManagerStatus>> GetManagersStatusAsync(CancellationToken ct = default);

    /// <summary>
    /// Récupère les sources et dépôts configurés pour chaque gestionnaire.
    /// </summary>
    Task<IReadOnlyList<PackageSourceItem>> GetConfiguredSourcesAsync(CancellationToken ct = default);

    /// <summary>
    /// Vérifie les mises à jour disponibles auprès des gestionnaires avec détection des conflits non gérés.
    /// </summary>
    Task<IReadOnlyList<PackageUpdateItem>> CheckForUpdatesAsync(
        IReadOnlyList<InstalledSoftware>? installedSoftware = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Recherche des logiciels dans les catalogues configurés.
    /// </summary>
    Task<IReadOnlyList<PackageSearchResult>> SearchPackagesAsync(
        string query,
        PackageManagerKind? manager = null,
        IReadOnlyList<InstalledSoftware>? installedSoftware = null,
        IProgress<string>? progress = null,
        CancellationToken ct = default);

    /// <summary>
    /// Récupère la fiche détaillée d'un paquet officiel (éditeur, description, licence, SHA256).
    /// </summary>
    Task<PackageDetails?> GetPackageDetailsAsync(
        string packageId,
        PackageManagerKind manager = PackageManagerKind.WinGet,
        CancellationToken ct = default);

    /// <summary>
    /// Prépare le plan d'action d'installation avec prévisualisation de la commande CLI.
    /// </summary>
    PackageOperationPlan PlanInstall(string packageId, PackageManagerKind manager, bool hasConflict = false);

    /// <summary>
    /// Prépare le plan d'action de mise à jour.
    /// </summary>
    PackageOperationPlan PlanUpgrade(PackageUpdateItem update);

    /// <summary>
    /// Prépare le plan d'action de désinstallation via le gestionnaire de paquets.
    /// </summary>
    PackageOperationPlan PlanUninstall(string packageId, PackageManagerKind manager);

    /// <summary>
    /// Exécute un plan d'action de gestion de paquets en temps réel avec journalisation.
    /// </summary>
    Task<PackageExecutionResult> ExecutePlanAsync(
        PackageOperationPlan plan,
        IProgress<string>? logProgress = null,
        CancellationToken ct = default);
}
