namespace Application.Security.Reputation;

public interface IVirusTotalClient
{
    /// <summary>
    /// Interroge VirusTotal pour obtenir le rapport d'analyse d'une empreinte SHA-256.
    /// Ne transmet STRICTEMENT QUE le hash SHA-256 (aucun binaire ni métadonnée nominative).
    /// </summary>
    /// <param name="sha256">L'empreinte SHA-256 du fichier.</param>
    /// <param name="apiKey">Clé API VirusTotal configurée par l'utilisateur.</param>
    /// <param name="hasConsent">Indicateur de consentement explicite.</param>
    /// <param name="ct">Jeton d'annulation.</param>
    Task<ReputationReport> CheckHashAsync(
        string sha256,
        string? apiKey,
        bool hasConsent,
        CancellationToken ct = default);
}
