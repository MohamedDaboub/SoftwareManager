namespace Application.Security.Reputation;

public interface IFileHashCalculator
{
    /// <summary>
    /// Calcule de manière asynchrone l'empreinte cryptographique SHA-256 d'un fichier avec streaming.
    /// </summary>
    /// <param name="filePath">Chemin d'accès vers le fichier.</param>
    /// <param name="ct">Jeton d'annulation facultatif.</param>
    /// <returns>Empreinte SHA-256 en minuscules (64 caractères hexadécimaux), ou null si le fichier est inaccessible.</returns>
    Task<string?> ComputeSha256Async(string filePath, CancellationToken ct = default);

    /// <summary>
    /// Calcule de manière synchrone l'empreinte SHA-256 d'un fichier.
    /// </summary>
    string? ComputeSha256(string filePath);
}
