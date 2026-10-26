using Application.Analysis.Cleanup;
using Application.Core.Models;

namespace Application.Uninstaller;

/// <summary>Transforme une sélection en plan d'opérations. Ne démarre aucun processus.</summary>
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
            { skipped.Add(new(item.Id, item.Name, "Composant système protégé.")); continue; }
            if (!rec.CanBeSelected)
            { skipped.Add(new(item.Id, item.Name, "Désinstallation automatique indisponible.")); continue; }

            string summary = $"{item.Name} {item.DisplayVersion} — {item.Publisher ?? "éditeur inconnu"}. " +
                             $"Taille estimée : {(rec.EstimatedSizeBytes is long b ? FormatSize(b) : "inconnue")}.";

            if (rec.ManagedByVisualStudio)
            {
                ops.Add(new(item.Id, item.Name, item.Publisher, OperationKind.OpenVisualStudioInstaller,
                    _vsInstallerPath, "", summary + " Ouvre Visual Studio Installer ; la modification se fait depuis cette interface.", rec.EstimatedSizeBytes));
                continue;
            }

            string file, args;
            if (!string.IsNullOrWhiteSpace(item.WindowsInstallerProductCode))
            {
                file = "msiexec.exe";
                args = $"/x {item.WindowsInstallerProductCode}";
            }
            else
            {
                var command = preferQuiet && !string.IsNullOrWhiteSpace(item.QuietUninstallString)
                    ? item.QuietUninstallString : item.UninstallString ?? item.QuietUninstallString;
                if (!CommandLineParser.TryParse(command, out file, out args))
                { skipped.Add(new(item.Id, item.Name, "Commande de désinstallation illisible.")); continue; }
            }
            ops.Add(new(item.Id, item.Name, item.Publisher, OperationKind.RunUninstaller, file, args, summary, rec.EstimatedSizeBytes));
        }
        return new UninstallPlan(dryRun, ops, skipped);
    }

    public static string FormatSize(long bytes)
    {
        string[] u = { "o", "Ko", "Mo", "Go", "To" };
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return $"{v:0.#} {u[i]}";
    }
}
