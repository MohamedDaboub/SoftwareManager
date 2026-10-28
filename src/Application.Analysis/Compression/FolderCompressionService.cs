using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Application.Core.Models;
using Application.Security;

namespace Application.Analysis.Compression;

public sealed class FolderCompressionService : IFolderCompressionService
{
    private readonly PathGuard _pathGuard;

    [DllImport("kernel32.dll", EntryPoint = "GetCompressedFileSizeW", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint GetCompressedFileSize(string lpFileName, out uint lpFileSizeHigh);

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

        return new CompressionExecutionResult
        {
            Success = exitCode == 0 || exitCode == 1, // 0 = succès, 1 = certains fichiers verrouillés ignorés mais reste compressé
            TargetPath = folderPath,
            BeforeSizeBytes = beforePhysical,
            AfterSizeBytes = afterPhysical,
            AlgorithmUsed = algorithm,
            Message = freed > 0
                ? $"Compression réussie : {CompressibleFolderTarget.FormatBytes(freed)} libérés ({pct:F1} % d'économie réelle)."
                : "Compression terminée : les fichiers étaient déjà compressés ou peu compressibles."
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
        await RunProcessAsync(compactExe, $"/u /exe /s:\"{folderPath}\" /i /q", ct).ConfigureAwait(false);
        await RunProcessAsync(compactExe, $"/u /s:\"{folderPath}\" /i /q", ct).ConfigureAwait(false);

        var (afterLogical, afterPhysical) = await MeasureFolderSizesAsync(folderPath, ct).ConfigureAwait(false);

        return new CompressionExecutionResult
        {
            Success = true,
            TargetPath = folderPath,
            BeforeSizeBytes = beforePhysical,
            AfterSizeBytes = afterPhysical,
            Message = "Décompression terminée : les fichiers ont retrouvé leur état standard d'origine."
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
            long logical = 0;
            long physical = 0;

            try
            {
                var dir = new DirectoryInfo(folderPath);
                var stack = new Stack<DirectoryInfo>();
                stack.Push(dir);

                while (stack.Count > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    var cur = stack.Pop();

                    FileInfo[] files;
                    try { files = cur.GetFiles(); } catch { continue; }

                    foreach (var f in files)
                    {
                        logical += f.Length;

                        // Taille physique réelle allouée sur disque
                        if (OperatingSystem.IsWindows())
                        {
                            uint high;
                            uint low = GetCompressedFileSize(f.FullName, out high);
                            if (low != 0xFFFFFFFF || Marshal.GetLastWin32Error() == 0)
                            {
                                physical += ((long)high << 32) | low;
                            }
                            else
                            {
                                physical += f.Length;
                            }
                        }
                        else
                        {
                            physical += f.Length;
                        }
                    }

                    DirectoryInfo[] subs;
                    try { subs = cur.GetDirectories(); } catch { continue; }
                    foreach (var s in subs)
                    {
                        if ((s.Attributes & FileAttributes.ReparsePoint) == 0)
                            stack.Push(s);
                    }
                }
            }
            catch
            {
                // Ignorer les erreurs d'accès partiel
            }

            return (logical, physical == 0 ? logical : physical);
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

            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static bool IsSystemFolder(string path)
    {
        var norm = PathGuard.Normalize(path);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        return norm.StartsWith(win, StringComparison.OrdinalIgnoreCase) ||
               norm.StartsWith(sys, StringComparison.OrdinalIgnoreCase);
    }
}
