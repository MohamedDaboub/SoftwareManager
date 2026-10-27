namespace Application.Security.Signatures;

/// <summary>
/// Statut de validation d'une signature numérique Authenticode.
/// Respecte la règle déontologique : "Ne pas déclarer un fichier malveillant uniquement parce qu'il n'est pas signé".
/// </summary>
public enum AuthenticodeStatus
{
    /// <summary>Signé et validé par une autorité de confiance reconnue par Windows.</summary>
    Valid,

    /// <summary>Aucune signature numérique présente dans le fichier exécutable.</summary>
    Unsigned,

    /// <summary>Signature corrompue ou binaire altéré après la signature (hachage PE non conforme).</summary>
    Invalid,

    /// <summary>Certificat expiré (sans horodatage valide) ou autorité racine non reconnue / auto-signée.</summary>
    ExpiredOrUntrustedChain,

    /// <summary>Le fichier binaire spécifié est introuvable sur le système de fichiers.</summary>
    FileNotFound
}

/// <summary>
/// Informations détaillées sur la signature Authenticode d'un binaire exécutable (.exe, .dll, .sys).
/// </summary>
public sealed record AuthenticodeSignatureInfo
{
    public required string FilePath { get; init; }
    public string FileName => System.IO.Path.GetFileName(FilePath);
    public AuthenticodeStatus Status { get; init; }

    /// <summary>Libellé court du statut (ex: "Signé &amp; Valide", "Non signé", "Signature altérée").</summary>
    public string StatusLabel => Status switch
    {
        AuthenticodeStatus.Valid => "Signé & Valide",
        AuthenticodeStatus.Unsigned => "Non signé",
        AuthenticodeStatus.Invalid => "Signature altérée / Invalide",
        AuthenticodeStatus.ExpiredOrUntrustedChain => "Certificat expiré ou non reconnu",
        AuthenticodeStatus.FileNotFound => "Fichier introuvable",
        _ => "Statut inconnu"
    };

    /// <summary>Explication pédagogique et transparente en français.</summary>
    public string Explanation => Status switch
    {
        AuthenticodeStatus.Valid => "Ce binaire possède une signature Authenticode intègre et certifiée par une autorité de confiance reconnue par Windows.",
        AuthenticodeStatus.Unsigned => "Aucune signature numérique n'est présente. De nombreux logiciels open-source, portables ou développés en interne ne sont pas signés ; cela ne signifie pas qu'ils sont malveillants.",
        AuthenticodeStatus.Invalid => "Alerte : L'empreinte de contrôle ne correspond pas au certificat. Le fichier a été modifié, corrompu ou altéré après sa signature.",
        AuthenticodeStatus.ExpiredOrUntrustedChain => "Le certificat de l'éditeur a expiré sans contre-signature d'horodatage valide, ou provient d'une autorité non approuvée (ex. certificat auto-signé).",
        AuthenticodeStatus.FileNotFound => "Le fichier exécutable ciblé n'a pas été trouvé à cet emplacement du disque.",
        _ => "Statut de vérification indéterminé."
    };

    /// <summary>Nom usuel de l'éditeur ou de l'entreprise signataire (ex: "Microsoft Corporation").</summary>
    public string? Publisher { get; init; }

    /// <summary>Autorité de certification émettrice (ex: "Microsoft Root Certificate Authority 2010").</summary>
    public string? Issuer { get; init; }

    /// <summary>Sujet X.509 complet du certificat.</summary>
    public string? Subject { get; init; }

    /// <summary>Date de début de validité du certificat.</summary>
    public DateTime? ValidFrom { get; init; }

    /// <summary>Date d'expiration du certificat.</summary>
    public DateTime? ValidTo { get; init; }

    /// <summary>Empreinte SHA-1 du certificat de signature.</summary>
    public string? CertificateThumbprint { get; init; }

    /// <summary>Algorithme de chiffrement / hachage de la signature (ex: sha256RSA).</summary>
    public string? SignatureAlgorithm { get; init; }

    /// <summary>Code de retour HRESULT natif WinVerifyTrust pour diagnostic technique.</summary>
    public int WinVerifyTrustResult { get; init; }

    public bool IsTrusted => Status == AuthenticodeStatus.Valid;

    /// <summary>Couleur d'accentuation recommandée pour l'interface utilisateur.</summary>
    public string StatusBadgeColor => Status switch
    {
        AuthenticodeStatus.Valid => "#10B981",              // Vert émeraude
        AuthenticodeStatus.Unsigned => "#94A3B8",           // Gris ardoise neutre
        AuthenticodeStatus.Invalid => "#EF4444",            // Rouge vif (danger)
        AuthenticodeStatus.ExpiredOrUntrustedChain => "#F59E0B", // Ambre orangé (attention)
        _ => "#64748B"
    };
}
