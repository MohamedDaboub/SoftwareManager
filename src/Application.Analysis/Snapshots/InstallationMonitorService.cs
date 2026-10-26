using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Application.Analysis.Snapshots;

public sealed class InstallationMonitorService
{
    private readonly SnapshotEngine _snapshotEngine;

    public InstallationMonitorService(SnapshotEngine snapshotEngine)
    {
        _snapshotEngine = snapshotEngine;
    }

    /// <summary>
    /// Surveille l'installation complète d'un exécutable ou package MSI en prenant un instantané avant,
    /// en lançant le processus d'installation, en attendant sa fermeture, puis en capturant l'instantané final.
    /// </summary>
    public async Task<SnapshotDiff> MonitorInstallationAsync(
        string installerPath,
        string appName,
        string? installerArgs = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(installerPath))
        {
            throw new FileNotFoundException($"Le fichier d'installation est introuvable : {installerPath}");
        }

        progress?.Report($"[Étape 1/4] Analyse initiale de l'état du système...");
        var beforeSnapshot = await _snapshotEngine.CreateSnapshotAsync(
            $"Avant - {appName}",
            customDirectories: null,
            progress: progress,
            cancellationToken: cancellationToken);

        await _snapshotEngine.SaveSnapshotAsync(beforeSnapshot);

        progress?.Report($"[Étape 2/4] Lancement de l'installeur : {Path.GetFileName(installerPath)}...");

        var psi = new ProcessStartInfo
        {
            FileName = installerPath,
            Arguments = installerArgs ?? string.Empty,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(installerPath) ?? string.Empty
        };

        using var process = Process.Start(psi);
        if (process == null)
        {
            throw new InvalidOperationException($"Impossible de démarrer l'installeur : {installerPath}");
        }

        progress?.Report($"Installation en cours... En attente de la fermeture de l'installeur (PID: {process.Id}).");
        await process.WaitForExitAsync(cancellationToken);

        progress?.Report("Installeur terminé. Stabilisation du disque et du registre (2s)...");
        await Task.Delay(2000, cancellationToken);

        progress?.Report($"[Étape 3/4] Analyse de l'état du système après installation...");
        var afterSnapshot = await _snapshotEngine.CreateSnapshotAsync(
            $"Après - {appName}",
            customDirectories: null,
            progress: progress,
            cancellationToken: cancellationToken);

        await _snapshotEngine.SaveSnapshotAsync(afterSnapshot);

        progress?.Report($"[Étape 4/4] Calcul de l'empreinte et des traces d'installation...");
        var diff = _snapshotEngine.ComputeDiff(
            beforeSnapshot,
            afterSnapshot,
            $"Installation : {appName}");

        await _snapshotEngine.SaveDiffAsync(diff);

        progress?.Report($"Terminé avec succès ! {diff.TotalAddedFilesCount} fichiers et {diff.TotalAddedRegistryCount} clés enregistrés.");
        return diff;
    }

    /// <summary>
    /// Compare deux instantanés existants sélectionnés par l'utilisateur.
    /// </summary>
    public async Task<SnapshotDiff> CompareExistingSnapshotsAsync(
        SystemSnapshot before,
        SystemSnapshot after,
        string diffName)
    {
        var diff = _snapshotEngine.ComputeDiff(before, after, diffName);
        await _snapshotEngine.SaveDiffAsync(diff);
        return diff;
    }
}
