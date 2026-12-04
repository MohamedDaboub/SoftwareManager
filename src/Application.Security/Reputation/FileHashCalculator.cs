using System.IO;
using System.Security.Cryptography;

namespace Application.Security.Reputation;

/// <summary>
/// Service haute performance de calcul d'empreinte SHA-256 avec accès partagé non-bloquant.
/// </summary>
public sealed class FileHashCalculator : IFileHashCalculator
{
    private const int BufferSize = 64 * 1024; // 64 Ko pour débit optimal sans pression GC

    public async Task<string?> ComputeSha256Async(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            // Partage ReadWrite | Delete pour éviter les échecs de verrouillage sur des exécutables en cours d'exécution
            await using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

            var hashBytes = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
            return Convert.ToHexStringLower(hashBytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    public string? ComputeSha256(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return null;

        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                BufferSize,
                FileOptions.SequentialScan);

            var hashBytes = SHA256.HashData(stream);
            return Convert.ToHexStringLower(hashBytes);
        }
        catch
        {
            return null;
        }
    }
}
