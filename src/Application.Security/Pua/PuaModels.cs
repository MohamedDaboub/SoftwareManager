namespace Application.Security.Pua;

public enum PuaCategory
{
    /// <summary>Installateur empaqueté distribuant des logiciels tiers non sollicités.</summary>
    Bundleware,

    /// <summary>Injecteur publicitaire et bannières intrusives.</summary>
    Adware,

    /// <summary>Détourneur de page d'accueil ou de moteur de recherche de navigateur Web.</summary>
    SearchHijacker,

    /// <summary>Optimiseur système agressif ou scareware simulant de fausses anomalies.</summary>
    DeceptiveOptimizer,

    /// <summary>Barre d'outils résiduelle pour navigateur obsolète ou intrusive.</summary>
    ObsoleteToolbar,

    /// <summary>Programme suspect exploitant intensivement les ressources de calcul en arrière-plan.</summary>
    BackgroundMiner
}

public enum PuaAlertLevel
{
    Notice,
    Warning,
    High
}

/// <summary>
/// Détection motivée d'un composant indésirable potentiel (PUA/PUP).
/// Conforme à l'exigence : sources identifiées et datées, règles explicites, possibilité de marquer un faux positif,
/// et INTERDICTION absolue de suppression automatique.
/// </summary>
public sealed record PuaDetection
{
    public required string RuleId { get; init; }
    public required string RuleName { get; init; }
    public PuaCategory Category { get; init; }
    public PuaAlertLevel AlertLevel { get; init; } = PuaAlertLevel.Warning;
    public required string Explanation { get; init; }

    /// <summary>Source documentaire externe datée justifiant la règle de sécurité.</summary>
    public required string DatedSource { get; init; }

    /// <summary>Indique si l'utilisateur a explicitement désactivé cette alerte en la marquant comme faux positif.</summary>
    public bool IsWhitelisted { get; init; }

    public string CategoryLabel => Category switch
    {
        PuaCategory.Bundleware => "Bundleware / Empaqueteur tiers",
        PuaCategory.Adware => "Adware publicitaire",
        PuaCategory.SearchHijacker => "Détourneur de recherche Web",
        PuaCategory.DeceptiveOptimizer => "Optimiseur trompeur / Scareware",
        PuaCategory.ObsoleteToolbar => "Barre d'outils résiduelle",
        PuaCategory.BackgroundMiner => "Calcul d'arrière-plan suspect",
        _ => "Application indésirable"
    };

    public string AlertBadgeColor => AlertLevel switch
    {
        PuaAlertLevel.Notice => "#3B82F6",
        PuaAlertLevel.Warning => "#F59E0B",
        PuaAlertLevel.High => "#EF4444",
        _ => "#64748B"
    };
}
