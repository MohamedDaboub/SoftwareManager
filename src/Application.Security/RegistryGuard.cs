using System.Text.RegularExpressions;

namespace Application.Security;

/// <summary>
/// Garde-fou strict pour toute opération sur le registre Windows.
/// Empêche formellement la modification ou suppression des ruches et clés système critiques.
/// </summary>
public sealed class RegistryGuard
{
    private static readonly string[] ForbiddenPrefixes =
    {
        @"SOFTWARE\MICROSOFT\WINDOWS",
        @"SOFTWARE\MICROSOFT\WINDOWS NT",
        @"SOFTWARE\MICROSOFT\.NETFRAMEWORK",
        @"SOFTWARE\MICROSOFT\CRYPTOGRAPHY",
        @"SOFTWARE\CLASSES",
        @"SOFTWARE\WOW6432NODE\MICROSOFT\WINDOWS",
        @"SOFTWARE\WOW6432NODE\MICROSOFT\WINDOWS NT",
        @"SOFTWARE\WOW6432NODE\MICROSOFT\.NETFRAMEWORK",
        @"SOFTWARE\WOW6432NODE\MICROSOFT\CRYPTOGRAPHY",
        @"SOFTWARE\WOW6432NODE\CLASSES",
        @"SYSTEM",
        @"SECURITY",
        @"SAM",
        @"HARDWARE",
        @"BCD00000000"
    };

    private static readonly string[] ProtectedPublishers =
    {
        "MICROSOFT",
        "WINDOWS",
        "WINDOWS DEFENDER",
        "WINDOWS NT"
    };

    /// <summary>
    /// Vérifie si un chemin de registre est protégé et ne doit jamais être altéré.
    /// </summary>
    public static bool IsProtectedKey(string? subKeyPath)
    {
        if (string.IsNullOrWhiteSpace(subKeyPath)) return true;

        var normalized = subKeyPath.Trim().Trim('\\').ToUpperInvariant();

        // Refuser les racines directes ou clés trop courtes (ex: SOFTWARE, SYSTEM)
        if (!normalized.Contains('\\')) return true;

        // Clés système interdites
        foreach (var forbidden in ForbiddenPrefixes)
        {
            if (normalized == forbidden || normalized.StartsWith(forbidden + "\\", StringComparison.Ordinal))
            {
                return true;
            }
        }

        // Si la clé est directement sous Software (ou Software\Wow6432Node) sans sous-dossier produit
        // on ne doit pas supprimer l'éditeur entier s'il peut contenir d'autres produits.
        var parts = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 2)
            return true;

        if (parts.Length <= 3 && parts[0] == "SOFTWARE" && parts[1] == "WOW6432NODE")
            return true;

        return false;
    }

    /// <summary>
    /// Vérifie si une clé de registre de résidu est sécuritaire à supprimer pour un logiciel spécifique.
    /// </summary>
    public static bool IsSafeForResidualRemoval(string? subKeyPath, string appName, string? publisher = null)
    {
        if (string.IsNullOrWhiteSpace(subKeyPath) || string.IsNullOrWhiteSpace(appName)) return false;
        if (IsProtectedKey(subKeyPath)) return false;

        var normalized = subKeyPath.Trim().Trim('\\').ToUpperInvariant();
        var normApp = appName.Trim().ToUpperInvariant();

        // Ne jamais supprimer une clé d'un éditeur protégé
        if (!string.IsNullOrWhiteSpace(publisher))
        {
            var normPub = publisher.Trim().ToUpperInvariant();
            if (ProtectedPublishers.Any(p => normPub.Contains(p)))
                return false;
        }

        // La clé doit correspondre au produit (en évitant les collisions sur segments courts < 5 caractères)
        var segments = normalized.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var lastSegment = segments[^1];

        return lastSegment.Equals(normApp, StringComparison.Ordinal) ||
               (normApp.Length >= 3 && lastSegment.Contains(normApp, StringComparison.Ordinal)) ||
               (lastSegment.Length >= 5 && normApp.Contains(lastSegment, StringComparison.Ordinal));
    }
}
