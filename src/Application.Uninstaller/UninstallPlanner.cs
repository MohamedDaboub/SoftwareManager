using Application.Analysis.Cleanup;
using Application.Core.Models;

namespace Application.Uninstaller;

/// <summary>
/// Transforme une sélection de logiciels en plan d'opérations rigoureusement défini.
/// Détermine le mécanisme officiel approprié : msiexec, désinstalleur d'origine, PowerShell Remove-AppxPackage, winget/choco/scoop ou VS Installer.
/// Ne démarre aucun processus.
/// </summary>
public sealed class UninstallPlanner
{
    private readonly string _vsInstallerPath;

    public UninstallPlanner(string? vsInstallerPath = null)
    {
        _vsInstallerPath = vsInstallerPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft Visual Studio", "Installer", "vs_installer.exe");
    }

    /// <param name="preferQuiet">Utiliser la commande silencieuse officielle (QuietUninstallString) si elle existe. Par défaut : commande standard.</param>
    public UninstallPlan Plan(IEnumerable<CleanupRecommendation> selection, bool dryRun, bool preferQuiet = false)
    {
        var ops = new List<UninstallOperation>();
        var skipped = new List<SkippedItem>();

        foreach (var rec in selection)
        {
            var item = rec.Item;
            if (rec.Category == CleanupCategory.ProtectedSystem)
            {
                skipped.Add(new(item.Id, item.Name, "Composant système protégé."));
                continue;
            }
            if (!rec.CanBeSelected)
            {
                skipped.Add(new(item.Id, item.Name, "Désinstallation automatique indisponible."));
                continue;
            }

            if (rec.ManagedByVisualStudio)
            {
                string summary = $"{item.Name} {item.DisplayVersion} — {item.Publisher ?? "éditeur inconnu"}. " +
                                 $"Taille estimée : {(rec.EstimatedSizeBytes is long b ? FormatSize(b) : "inconnue")}. " +
                                 "Ouvre Visual Studio Installer ; la modification se fait depuis cette interface.";
                ops.Add(new(item.Id, item.Name, item.Publisher, OperationKind.OpenVisualStudioInstaller,
                    _vsInstallerPath, "", summary, rec.EstimatedSizeBytes));
                continue;
            }

            var singlePlan = PlanItem(item, preferQuiet);
            if (singlePlan.Operation != null)
            {
                ops.Add(singlePlan.Operation);
            }
            else if (singlePlan.Skipped != null)
            {
                skipped.Add(singlePlan.Skipped);
            }
        }

        return new UninstallPlan(dryRun, ops, skipped);
    }

    /// <summary>
    /// Planifie la désinstallation d'un logiciel quelconque de la liste principale.
    /// </summary>
    public UninstallPlan PlanSoftware(IEnumerable<InstalledSoftware> items, bool dryRun, bool preferQuiet = false)
    {
        var ops = new List<UninstallOperation>();
        var skipped = new List<SkippedItem>();

        foreach (var item in items)
        {
            if (item.IsSystemComponent)
            {
                skipped.Add(new(item.Id, item.Name, "Composant système Windows protégé."));
                continue;
            }

            if (VisualStudioDetection.IsManagedByVisualStudio(item))
            {
                string summary = $"{item.Name} {item.DisplayVersion} — Géré par Visual Studio. Nécessite Visual Studio Installer.";
                ops.Add(new(item.Id, item.Name, item.Publisher, OperationKind.OpenVisualStudioInstaller,
                    _vsInstallerPath, "", summary, item.EstimatedSizeBytes));
                continue;
            }

            var singlePlan = PlanItem(item, preferQuiet);
            if (singlePlan.Operation != null)
            {
                ops.Add(singlePlan.Operation);
            }
            else if (singlePlan.Skipped != null)
            {
                skipped.Add(singlePlan.Skipped);
            }
        }

        return new UninstallPlan(dryRun, ops, skipped);
    }

    private (UninstallOperation? Operation, SkippedItem? Skipped) PlanItem(InstalledSoftware item, bool preferQuiet)
    {
        string summary = $"{item.Name} {item.DisplayVersion ?? ""} — {item.Publisher ?? "éditeur inconnu"}. " +
                         $"Taille estimée : {(item.EstimatedSizeBytes is long b ? FormatSize(b) : "inconnue")}.";

        // 1. Applications Windows Store / AppX
        if (!string.IsNullOrWhiteSpace(item.PackageFullName) || item.InstallationKind == InstallationKind.Appx)
        {
            if (string.IsNullOrWhiteSpace(item.PackageFullName))
                return (null, new SkippedItem(item.Id, item.Name, "Nom complet du package AppX manquant."));

            var args = $"-NoProfile -Command \"Remove-AppxPackage -Package '{item.PackageFullName}'\"";
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RemoveAppxPackage,
                "powershell.exe", args, summary + " Désinstallation via Remove-AppxPackage.", item.EstimatedSizeBytes), null);
        }

        // 2. Gestionnaires de paquets (Winget / Chocolatey / Scoop)
        if (item.InstallationKind == InstallationKind.Winget && !string.IsNullOrWhiteSpace(item.PackageId))
        {
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RunPackageManager,
                ResolveToolPath("winget.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "winget.exe")),
                $"uninstall --id \"{item.PackageId}\" --exact --accept-source-agreements", summary + " Désinstallation via Winget.", item.EstimatedSizeBytes), null);
        }

        if (item.InstallationKind == InstallationKind.Chocolatey && !string.IsNullOrWhiteSpace(item.PackageId))
        {
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RunPackageManager,
                ResolveToolPath("choco.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey", "bin", "choco.exe")),
                $"uninstall {item.PackageId} -y", summary + " Désinstallation via Chocolatey.", item.EstimatedSizeBytes), null);
        }

        if (item.InstallationKind == InstallationKind.Scoop && !string.IsNullOrWhiteSpace(item.PackageId))
        {
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RunPackageManager,
                ResolveToolPath("scoop.cmd", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "shims", "scoop.cmd")),
                $"uninstall {item.PackageId}", summary + " Désinstallation via Scoop.", item.EstimatedSizeBytes), null);
        }

        // 3. Applications portables
        if (item.InstallationKind == InstallationKind.Portable && !string.IsNullOrWhiteSpace(item.InstallLocation))
        {
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.DeletePortableFolder,
                "Explorer", "", summary + $" Suppression du dossier portable : {item.InstallLocation}", item.EstimatedSizeBytes, item.InstallLocation), null);
        }

        // 4. MSI via ProductCode
        if (!string.IsNullOrWhiteSpace(item.WindowsInstallerProductCode))
        {
            return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RunUninstaller,
                "msiexec.exe", $"/x {item.WindowsInstallerProductCode}", summary + " Désinstallation via Windows Installer (msiexec /x).", item.EstimatedSizeBytes), null);
        }

        // 5. Exécutable de désinstallation standard (UninstallString / QuietUninstallString)
        var command = preferQuiet && !string.IsNullOrWhiteSpace(item.QuietUninstallString)
            ? item.QuietUninstallString : item.UninstallString ?? item.QuietUninstallString;

        if (!CommandLineParser.TryParse(command, out var file, out var arguments))
        {
            return (null, new SkippedItem(item.Id, item.Name, "Désinstallation automatique indisponible ou commande illisible."));
        }

        return (new UninstallOperation(item.Id, item.Name, item.Publisher, OperationKind.RunUninstaller,
            file, arguments, summary + $" Commande officielle : {file} {arguments}", item.EstimatedSizeBytes), null);
    }

    private static string ResolveToolPath(string fallbackName, string fullPath) =>
        File.Exists(fullPath) ? fullPath : fallbackName;

    public static string FormatSize(long bytes)
    {
        string[] u = { "o", "Ko", "Mo", "Go", "To" };
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {u[i]}";
    }
}
