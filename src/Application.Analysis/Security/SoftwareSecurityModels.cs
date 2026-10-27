using Application.Core.Models;
using Application.Security.Pua;
using Application.Security.Reputation;
using Application.Security.Signatures;

namespace Application.Analysis.Security;

public enum OverallSecurityStatus
{
    /// <summary>Signé par un éditeur certifié avec chaîne approuvée, aucune anomalie détectée.</summary>
    Trusted,

    /// <summary>Binaire non signé mais aucune alerte PUA ni détection suspecte (comportement normal).</summary>
    UnsignedNormal,

    /// <summary>Alerte modérée : certificat expiré, détection PUA/Adware ou réputation mitigée.</summary>
    Warning,

    /// <summary>Alerte critique : signature altérée/corrompue ou multiples détections malveillantes.</summary>
    Critical,

    /// <summary>Fichier exécutable introuvable ou non analysé.</summary>
    Unknown
}

/// <summary>
/// Bilan consolidé de sécurité et réputation d'un logiciel installé.
/// </summary>
public sealed record SoftwareSecurityReport
{
    public required InstalledSoftware Software { get; init; }
    public string? MainExecutablePath { get; init; }
    public AuthenticodeSignatureInfo? Signature { get; init; }
    public string? Sha256 { get; init; }
    public PuaDetection? PuaAlert { get; init; }
    public ReputationReport? Reputation { get; init; }
    public bool IsAnalyzed { get; init; }

    public OverallSecurityStatus OverallStatus
    {
        get
        {
            if (!IsAnalyzed) return OverallSecurityStatus.Unknown;

            // 1. Détection critique : signature altérée ou VirusTotal malveillant
            if (Signature?.Status == AuthenticodeStatus.Invalid ||
                Reputation?.Verdict == ReputationVerdict.Malicious)
            {
                return OverallSecurityStatus.Critical;
            }

            // 2. Détection d'avertissement : PUA actif (non ignoré), certificat expiré, ou VirusTotal suspect
            if ((PuaAlert != null && !PuaAlert.IsWhitelisted) ||
                Signature?.Status == AuthenticodeStatus.ExpiredOrUntrustedChain ||
                Reputation?.Verdict == ReputationVerdict.Suspicious)
            {
                return OverallSecurityStatus.Warning;
            }

            // 3. Fichier signé et approuvé
            if (Signature?.Status == AuthenticodeStatus.Valid)
            {
                return OverallSecurityStatus.Trusted;
            }

            // 4. Binaire non signé mais propre
            if (Signature?.Status == AuthenticodeStatus.Unsigned)
            {
                return OverallSecurityStatus.UnsignedNormal;
            }

            return OverallSecurityStatus.Unknown;
        }
    }

    public string OverallStatusLabel => OverallStatus switch
    {
        OverallSecurityStatus.Trusted => "Signé & De confiance",
        OverallSecurityStatus.UnsignedNormal => "Non signé (Neutre)",
        OverallSecurityStatus.Warning => "Vigilance recommandée",
        OverallSecurityStatus.Critical => "Alerte de sécurité critique",
        _ => "Non analysé"
    };

    public string OverallStatusColor => OverallStatus switch
    {
        OverallSecurityStatus.Trusted => "#10B981",          // Vert
        OverallSecurityStatus.UnsignedNormal => "#94A3B8",   // Gris ardoise (Règle déontologique : pas d'alarme pour du non signé)
        OverallSecurityStatus.Warning => "#F59E0B",          // Ambre
        OverallSecurityStatus.Critical => "#EF4444",         // Rouge vif
        _ => "#64748B"
    };

    public string SummaryText => OverallStatus switch
    {
        OverallSecurityStatus.Trusted =>
            $"Signature Authenticode certifiée ({Signature?.Publisher ?? "Éditeur vérifié"}). Aucun composant suspect détecté.",
        OverallSecurityStatus.UnsignedNormal =>
            "Ce logiciel n'est pas signé numériquement. Il ne présente aucune alerte PUA connue. Non signé ≠ malveillant.",
        OverallSecurityStatus.Warning =>
            PuaAlert != null && !PuaAlert.IsWhitelisted
                ? $"Signalé comme composant indésirable potentiel : {PuaAlert.RuleName}."
                : (Signature?.Status == AuthenticodeStatus.ExpiredOrUntrustedChain
                    ? "Le certificat numérique a expiré ou utilise une autorité de certification non standard."
                    : "Des indicateurs de réputation appellent à la vigilance."),
        OverallSecurityStatus.Critical =>
            Signature?.Status == AuthenticodeStatus.Invalid
                ? "DANGER : L'empreinte du binaire ne correspond pas à sa signature numérique (altération ou corruption de fichier)."
                : "Multiples moteurs de sécurité signalent ce binaire comme malveillant.",
        _ => "En attente d'audit."
    };
}
