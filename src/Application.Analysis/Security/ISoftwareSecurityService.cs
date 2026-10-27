using Application.Core.Models;
using Application.Security.Pua;
using Application.Security.Reputation;
using Application.Security.Signatures;

namespace Application.Analysis.Security;

public interface ISoftwareSecurityService
{
    IAuthenticodeVerifier AuthenticodeVerifier { get; }
    IFileHashCalculator HashCalculator { get; }
    IVirusTotalClient VirusTotalClient { get; }
    IPuaDetector PuaDetector { get; }

    /// <summary>
    /// Recherche l'exécutable principal (.exe) associé à un logiciel installé.
    /// </summary>
    string? FindMainExecutable(InstalledSoftware software);

    /// <summary>
    /// Effectue un audit de sécurité complet pour un logiciel spécifique (signature Authenticode, SHA-256, PUA, réputation en option).
    /// </summary>
    Task<SoftwareSecurityReport> AuditSoftwareAsync(
        InstalledSoftware software,
        string? apiKey = null,
        bool consentGiven = false,
        bool queryReputation = false,
        CancellationToken ct = default);

    /// <summary>
    /// Effectue un audit par lot sur une collection de logiciels installés (signatures et PUA en local).
    /// </summary>
    Task<IReadOnlyList<SoftwareSecurityReport>> AuditBatchAsync(
        IEnumerable<InstalledSoftware> softwareList,
        IProgress<(int Current, int Total, string CurrentName)>? progress = null,
        CancellationToken ct = default);
}
