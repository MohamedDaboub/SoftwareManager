using Application.Core.Models;

namespace Application.Security.Pua;

/// <summary>
/// Moteur d'analyse heuristique des logiciels potentiellement indésirables (PUA / PUP / Adwares).
/// Règles transparentes basées sur un catalogue daté et des sources publiques reconnues.
/// </summary>
public sealed class PuaDetector : IPuaDetector
{
    private const string BaseSource = "Catalogue PUA SoftwareManager v2026.10 (Sources : Microsoft Defender PUA Catalog, Malwarebytes Research, CERT-FR)";

    private readonly HashSet<string> _userFalsePositives = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();

    private sealed record PuaRuleDefinition(
        string Id,
        string Name,
        PuaCategory Category,
        PuaAlertLevel Level,
        string Explanation,
        string[] NamePatterns,
        string[]? PublisherPatterns = null);

    private static readonly PuaRuleDefinition[] Rules = new[]
    {
        new PuaRuleDefinition(
            Id: "PUA.TOOLBAR.01",
            Name: "Barre d'outils résiduelle pour navigateur",
            Category: PuaCategory.ObsoleteToolbar,
            Level: PuaAlertLevel.Warning,
            Explanation: "Les barres d'outils tierces ralentissent les navigateurs Web, injectent des liens commerciaux et modifient souvent la page d'accueil sans valeur ajoutée technique.",
            NamePatterns: new[] { "Ask Toolbar", "Babylon Toolbar", "Conduit Toolbar", "Delta Toolbar", "SweetIM", "MyWebSearch", "Yahoo! Toolbar", "AOL Toolbar" },
            PublisherPatterns: new[] { "Ask.com", "Babylon", "Conduit", "Mindspark" }),

        new PuaRuleDefinition(
            Id: "PUA.HIJACK.01",
            Name: "Détourneur de paramètres de recherche (Search Hijacker)",
            Category: PuaCategory.SearchHijacker,
            Level: PuaAlertLevel.High,
            Explanation: "Ce composant modifie ou verrouille le moteur de recherche par défaut des navigateurs pour forcer la redirection vers des régies publicitaires.",
            NamePatterns: new[] { "Web Companion", "Search Protect", "DefaultTab", "Snap.do", "Search App by Ask", "Trovi", "Search-Results" },
            PublisherPatterns: new[] { "Lavasoft", "Adaware", "Conduit", "ClientConnect" }),

        new PuaRuleDefinition(
            Id: "PUA.BUNDLE.01",
            Name: "Module de bundleware / installateur tiers non sollicité",
            Category: PuaCategory.Bundleware,
            Level: PuaAlertLevel.High,
            Explanation: "Composant couramment pré-empaqueté avec d'autres utilitaires pour déployer silencieusement des logiciels sponsorisés ou rémunérés au clic.",
            NamePatterns: new[] { "OpenCandy", "InstallCore", "Amonetize", "Somoto", "FileTour", "Outfox TV", "Softonic Downloader" }),

        new PuaRuleDefinition(
            Id: "PUA.DECEPTIVE.01",
            Name: "Optimiseur trompeur ou scareware alarmiste",
            Category: PuaCategory.DeceptiveOptimizer,
            Level: PuaAlertLevel.Warning,
            Explanation: "Ce programme recourt à des diagnostics exagérés ou inventés (centaines d'erreurs supposées du registre) pour inciter financièrement l'utilisateur à payer une licence.",
            NamePatterns: new[] { "Segurazo", "Santivirus", "PC Speed Up", "OneClickOptimizer", "ByteFence", "Reimage Repair", "Advanced System Protector", "Driver Tonic", "WinZip Driver Updater" },
            PublisherPatterns: new[] { "DigitalOne", "Reimage", "Systweak", "Segurazo" }),

        new PuaRuleDefinition(
            Id: "PUA.ADWARE.01",
            Name: "Injecteur publicitaire (Adware)",
            Category: PuaCategory.Adware,
            Level: PuaAlertLevel.High,
            Explanation: "Programme générant des bannières pop-ups invasives, insérant des liens sponsorisés sur les pages Web consultées ou traquant les habitudes d'achat.",
            NamePatterns: new[] { "BrowseFox", "ShopperPro", "PriceMeter", "Coupon Server", "SuperFish", "SaveNet", "CinemaPlus" })
    };

    public PuaDetection? Analyze(InstalledSoftware software)
    {
        if (software == null) return null;

        var name = software.Name ?? "";
        var publisher = software.Publisher ?? "";

        // Vérifier si le composant est dans la liste d'exclusion utilisateur (faux positif approuvé)
        bool isWhitelisted;
        lock (_lock)
        {
            isWhitelisted = _userFalsePositives.Contains(software.Id) || _userFalsePositives.Contains(name);
        }

        foreach (var rule in Rules)
        {
            bool matchedName = rule.NamePatterns.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase));
            bool matchedPublisher = rule.PublisherPatterns != null && rule.PublisherPatterns.Any(p => publisher.Contains(p, StringComparison.OrdinalIgnoreCase));

            if (matchedName || matchedPublisher)
            {
                return new PuaDetection
                {
                    RuleId = rule.Id,
                    RuleName = rule.Name,
                    Category = rule.Category,
                    AlertLevel = rule.Level,
                    Explanation = rule.Explanation,
                    DatedSource = BaseSource,
                    IsWhitelisted = isWhitelisted
                };
            }
        }

        return null;
    }

    public void MarkAsFalsePositive(string softwareId)
    {
        if (string.IsNullOrWhiteSpace(softwareId)) return;
        lock (_lock)
        {
            _userFalsePositives.Add(softwareId);
        }
    }

    public void UnmarkFalsePositive(string softwareId)
    {
        if (string.IsNullOrWhiteSpace(softwareId)) return;
        lock (_lock)
        {
            _userFalsePositives.Remove(softwareId);
        }
    }

    public bool IsMarkedAsFalsePositive(string softwareId)
    {
        if (string.IsNullOrWhiteSpace(softwareId)) return false;
        lock (_lock)
        {
            return _userFalsePositives.Contains(softwareId);
        }
    }
}
