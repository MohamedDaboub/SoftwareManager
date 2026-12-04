using System.Diagnostics;
using System.IO;
using Application.Core.Models;
using Application.Core.Services;
using Application.Security;

namespace Application.Analysis.Compression;

public sealed class FolderCompressionService : IFolderCompressionService
{
    private readonly PathGuard _pathGuard;

    public FolderCompressionService(PathGuard pathGuard)
    {
        _pathGuard = pathGuard;
    }

    public IReadOnlyList<CompressionAlgorithmInfo> GetSupportedAlgorithms() => new[]
    {
        new CompressionAlgorithmInfo(
            Algorithm: CompressionAlgorithm.Xpress8K,
            DisplayName: "CompactOS XPRESS8K (Équilibré — Recommandé)",
            CompactFlag: "XPRESS8K",
            Description: "Compromis optimal entre taux de réduction d'espace et rapidité de décompression.",
            SpeedRating: "⚡⚡⚡⚡ Rapide",
            CompressionRatioRating: "★★★☆☆ ~30 à 40 %",
            RecommendedFor: "Idéal pour les applications, jeux et outils de développement.",
            TradeoffNotice: "Décompression en temps réel transparente ; impact processeur minime à l'exécution."),

        new CompressionAlgorithmInfo(
            Algorithm: CompressionAlgorithm.Xpress4K,
            DisplayName: "CompactOS XPRESS4K (Ultra-Rapide)",
            CompactFlag: "XPRESS4K",
            Description: "Compression axée sur la vitesse avec une charge CPU négligeable lors de la lecture des fichiers.",
            SpeedRating: "⚡⚡⚡⚡⚡ Ultra-rapide",
            CompressionRatioRating: "★★☆☆☆ ~20 à 30 %",
            RecommendedFor: "Exécutables, compilateurs et outils fréquemment sollicités.",
            TradeoffNotice: "Gain d'espace modéré, mais vitesse d'exécution quasi-identique au non-compressé."),

        new CompressionAlgorithmInfo(
            Algorithm: CompressionAlgorithm.Lzx,
            DisplayName: "CompactOS LZX (Taux Maximal)",
            CompactFlag: "LZX",
            Description: "Algorithme le plus puissant (format WIM). Réduit fortement l'espace disque sur les gros dossiers.",
            SpeedRating: "⚡⚡ Lente à l'écriture, fluide en lecture",
            CompressionRatioRating: "★★★★★ ~40 à 55 %",
            RecommendedFor: "Dossiers de jeux, documentations volumineuses, SDKs rarement modifiés.",
            TradeoffNotice: "Temps de compression initial plus long. Très efficace pour les fichiers en lecture seule."),

        new CompressionAlgorithmInfo(
            Algorithm: CompressionAlgorithm.Xpress16K,
            DisplayName: "CompactOS XPRESS16K (Élevé)",
            CompactFlag: "XPRESS16K",
            Description: "Taux de compression intermédiaire entre XPRESS8K et LZX.",
            SpeedRating: "⚡⚡⚡ Modérée",
            CompressionRatioRating: "★★★★☆ ~35 à 45 %",
            RecommendedFor: "Bibliothèques partagées, runtimes et assets multimédias bruts.",
            TradeoffNotice: "Bon compromis pour les dossiers contenant de gros fichiers textuels ou binaires."),

        new CompressionAlgorithmInfo(
            Algorithm: CompressionAlgorithm.NtfsStandard,
            DisplayName: "NTFS Standard (LZNT1)",
            CompactFlag: "NTFS",
            Description: "Mécanisme de compression historique de Windows NTFS (blocs de 4 Ko).",
            SpeedRating: "⚡⚡⚡⚡ Rapide",
            CompressionRatioRating: "★★☆☆☆ ~15 à 25 %",
            RecommendedFor: "Compatibilité universelle sur tous disques et clés USB formatés en NTFS.",
            TradeoffNotice: "Moins dense que CompactOS, mais universellement pris en charge sans filtre WOF.")
    };

    public async Task<CompressibleFolderTarget> AnalyzeFolderAsync(
        string folderPath,
        InstalledSoftware? associatedSoftware = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return new CompressibleFolderTarget
            {
                FolderPath = folderPath ?? "",
                OriginalSizeBytes = 0,
                CompressedSizeBytes = 0,
                IsProtected = true,
                ProtectionReason = "Dossier introuvable."
            };
        }

        bool isProtected = _pathGuard.IsProtected(folderPath) || IsSystemFolder(folderPath);
        string? protectionReason = isProtected
            ? "Ce dossier appartient à une arborescence Windows protégée. La compression automatique y est désactivée par sécurité."
            : null;

        var (logicalSize, physicalSize) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        return new CompressibleFolderTarget
        {
            FolderPath = folderPath,
            OriginalSizeBytes = logicalSize,
            CompressedSizeBytes = physicalSize,
            AssociatedSoftware = associatedSoftware,
            IsProtected = isProtected,
            ProtectionReason = protectionReason
        };
    }

    public async Task<CompressionExecutionResult> CompressFolderAsync(
        string folderPath,
        CompressionAlgorithm algorithm,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return new CompressionExecutionResult
            {
                Success = false,
                TargetPath = folderPath ?? "",
                Message = "Le dossier cible est introuvable."
            };
        }

        if (_pathGuard.IsProtected(folderPath) || IsSystemFolder(folderPath))
        {
            return new CompressionExecutionResult
            {
                Success = false,
                TargetPath = folderPath,
                Message = "Opération refusée : ce dossier est protégé par le système de sécurité PathGuard."
            };
        }

        var (beforeLogical, beforePhysical) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        progress?.Report($"Compression en cours avec {algorithm}...");

        string compactExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "compact.exe");
        if (!File.Exists(compactExe)) compactExe = "compact.exe";

        string arguments = algorithm == CompressionAlgorithm.NtfsStandard
            ? $"/c /s:\"{folderPath}\" /i /q"
            : $"/c /exe:{GetCompactFlag(algorithm)} /s:\"{folderPath}\" /i /q";

        int exitCode = await RunProcessAsync(compactExe, arguments, ct).ConfigureAwait(false);

        var (afterLogical, afterPhysical) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        long freed = Math.Max(0L, beforePhysical - afterPhysical);
        double pct = beforePhysical > 0 ? (double)freed / beforePhysical * 100.0 : 0.0;

        bool success = exitCode == 0 || (exitCode == 1 && freed > 0);
        return new CompressionExecutionResult
        {
            Success = success,
            TargetPath = folderPath,
            BeforeSizeBytes = beforePhysical,
            AfterSizeBytes = afterPhysical,
            AlgorithmUsed = algorithm,
            Message = freed > 0
                ? $"Compression réussie : {CompressibleFolderTarget.FormatBytes(freed)} libérés ({pct:F1} % d'économie réelle)."
                : (success
                    ? "Compression terminée : les fichiers étaient déjà compressés ou peu compressibles."
                    : $"Échec de la compression (code compact.exe : {exitCode}). Vérifiez les permissions ou le système de fichiers NTFS.")
        };
    }

    public async Task<CompressionExecutionResult> DecompressFolderAsync(
        string folderPath,
        IProgress<string>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            return new CompressionExecutionResult
            {
                Success = false,
                TargetPath = folderPath ?? "",
                Message = "Dossier introuvable."
            };
        }

        if (_pathGuard.IsProtected(folderPath) || IsSystemFolder(folderPath))
        {
            return new CompressionExecutionResult
            {
                Success = false,
                TargetPath = folderPath,
                Message = "Dossier protégé par PathGuard."
            };
        }

        var (beforeLogical, beforePhysical) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        progress?.Report("Décompression du dossier en cours...");

        string compactExe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "compact.exe");
        if (!File.Exists(compactExe)) compactExe = "compact.exe";

        // Décompression à la fois CompactOS et NTFS classique
        int exitExe = await RunProcessAsync(compactExe, $"/u /exe /s:\"{folderPath}\" /i /q", ct).ConfigureAwait(false);
        int exitNtfs = await RunProcessAsync(compactExe, $"/u /s:\"{folderPath}\" /i /q", ct).ConfigureAwait(false);

        var (afterLogical, afterPhysical) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        bool decompSuccess = exitExe == 0 && exitNtfs == 0;
        return new CompressionExecutionResult
        {
            Success = decompSuccess,
            TargetPath = folderPath,
            BeforeSizeBytes = beforePhysical,
            AfterSizeBytes = afterPhysical,
            Message = decompSuccess
                ? "Décompression terminée : les fichiers ont retrouvé leur état standard d'origine."
                : $"Décompression partielle ou refusée (codes : {exitExe}/{exitNtfs})."
        };
    }

    private static string GetCompactFlag(CompressionAlgorithm algorithm) => algorithm switch
    {
        CompressionAlgorithm.Xpress4K => "XPRESS4K",
        CompressionAlgorithm.Xpress8K => "XPRESS8K",
        CompressionAlgorithm.Xpress16K => "XPRESS16K",
        CompressionAlgorithm.Lzx => "LZX",
        _ => "XPRESS8K"
    };

    private static Task<(long LogicalSize, long PhysicalSize)> MeasureFolderSizesAsync(string folderPath, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var metrics = NtfsDiskMetrics.MeasureDirectory(folderPath, ct);
            return (metrics.LogicalBytes, metrics.PhysicalBytes == 0 && metrics.LogicalBytes > 0 ? metrics.LogicalBytes : metrics.PhysicalBytes);
        }, ct);
    }

    private static async Task<int> RunProcessAsync(string exe, string args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null) return -1;

            using var reg = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });

            // Drainer stdout et stderr en parallèle pour éviter tout deadlock sur le buffer OS (4 Ko)
            var outTask = process.StandardOutput.ReadToEndAsync(ct);
            var errTask = process.StandardError.ReadToEndAsync(ct);
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(ct)).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return -1;
        }
    }

    private static bool IsSystemFolder(string path)
    {
        var norm = PathGuard.Normalize(path);
        var win = PathGuard.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        var sys = PathGuard.Normalize(Environment.GetFolderPath(Environment.SpecialFolder.System));
        return norm.Equals(win, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(win + "\\", StringComparison.OrdinalIgnoreCase) ||
               norm.Equals(sys, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(sys + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
