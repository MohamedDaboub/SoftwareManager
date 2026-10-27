namespace Application.Security.Reputation;

public enum ReputationVerdict
{
    /// <summary>Aucune détection malveillante parmi les moteurs d'analyse répertoriés.</summary>
    Clean,

    /// <summary>1 à 3 détections : suspicion faible ou heuristiques susceptibles d'être des faux positifs.</summary>
    Suspicious,

    /// <summary>Plus de 3 moteurs identifient ce binaire comme malveillant.</summary>
    Malicious,

    /// <summary>L'empreinte SHA-256 n'est pas encore répertoriée dans la base de réputation (ex. binaire récent ou propriétaire).</summary>
    Unknown,

    /// <summary>Aucune clé d'API VirusTotal n'a été configurée dans les paramètres de l'application.</summary>
    NotConfigured,

    /// <summary>L'utilisateur n'a pas encore validé son consentement explicite pour l'envoi externe de l'empreinte SHA-256.</summary>
    ConsentRequired,

    /// <summary>Erreur de communication réseau, quota d'API dépassé ou clé invalide.</summary>
    Error
}

/// <summary>
/// Rapport d'analyse de réputation (issu de VirusTotal ou source équivalente).
/// Important : Présente les résultats comme des indicateurs d'orientation, jamais comme une preuve définitive.
/// </summary>
public sealed record ReputationReport
{
    public required string Sha256 { get; init; }
    public ReputationVerdict Verdict { get; init; } = ReputationVerdict.NotConfigured;
    public int MaliciousCount { get; init; }
    public int SuspiciousCount { get; init; }
    public int UndetectedCount { get; init; }
    public int HarmlessCount { get; init; }

    public int TotalEngines => MaliciousCount + SuspiciousCount + UndetectedCount + HarmlessCount;

    public string DetectionRatio => TotalEngines > 0
        ? $"{MaliciousCount + SuspiciousCount}/{TotalEngines}"
        : "-";

    public int ReputationScore { get; init; }
    public IReadOnlyList<string> TopThreatNames { get; init; } = Array.Empty<string>();
    public DateTime? LastAnalysisDate { get; init; }
    public string? Permalink { get; init; }
    public string? ErrorMessage { get; init; }

    public const string LegalDisclaimer =
        "Avertissement de transparence : Les scores de réputation sont fournis à titre strictement indicatif " +
        "d'après des moteurs tiers. Ils ne constituent jamais une garantie absolue d'innocuité ou de malveillance. " +
        "Aucune suppression automatique n'est entreprise sur la seule foi d'un score.";

    public string Disclaimer => LegalDisclaimer;

    public string VerdictLabel => Verdict switch
    {
        ReputationVerdict.Clean => "Sain (0 détection)",
        ReputationVerdict.Suspicious => $"Suspect ({MaliciousCount + SuspiciousCount} alertes)",
        ReputationVerdict.Malicious => $"Malveillant ({MaliciousCount + SuspiciousCount} alertes)",
        ReputationVerdict.Unknown => "Non répertorié",
        ReputationVerdict.NotConfigured => "Clé API non configurée",
        ReputationVerdict.ConsentRequired => "Consentement requis",
        ReputationVerdict.Error => "Erreur d'analyse",
        _ => "Non analysé"
    };

    public string VerdictBadgeColor => Verdict switch
    {
        ReputationVerdict.Clean => "#10B981",              // Vert émeraude
        ReputationVerdict.Suspicious => "#F59E0B",         // Ambre
        ReputationVerdict.Malicious => "#EF4444",          // Rouge vif
        ReputationVerdict.Unknown => "#3B82F6",            // Bleu informatif
        ReputationVerdict.NotConfigured => "#64748B",      // Gris ardoise
        ReputationVerdict.ConsentRequired => "#8B5CF6",    // Violet
        ReputationVerdict.Error => "#EF4444",
        _ => "#64748B"
    };

    public string Explanation => Verdict switch
    {
        ReputationVerdict.Clean => $"Aucun moteur de sécurité parmi les {TotalEngines} interrogés ne signale ce fichier.",
        ReputationVerdict.Suspicious => $"Un nombre restreint de moteurs ({MaliciousCount + SuspiciousCount}/{TotalEngines}) émet une alerte. Cela peut correspondre à une heuristique générique ou un faux positif.",
        ReputationVerdict.Malicious => $"Multiples moteurs antivirus ({MaliciousCount + SuspiciousCount}/{TotalEngines}) identifient ce fichier comme dangereux ou potentiellement indésirable.",
        ReputationVerdict.Unknown => "Cette empreinte SHA-256 n'est pas encore indexée dans la base publique. C'est normal pour des outils propriétaires, des compilations locales ou des versions très récentes.",
        ReputationVerdict.NotConfigured => "Renseignez votre clé d'API gratuite VirusTotal dans les Paramètres pour activer la réputation en ligne.",
        ReputationVerdict.ConsentRequired => "La consultation externe nécessite votre consentement préalable pour respecter votre vie privée.",
        ReputationVerdict.Error => ErrorMessage ?? "Impossible de contacter le service de réputation.",
        _ => "En attente de vérification."
    };
}
