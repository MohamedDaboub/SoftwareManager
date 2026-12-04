using System.Text.RegularExpressions;

namespace Application.Security;

/// <summary>
/// Garde-fou pour toute opération destructive sur des chemins. Comparaison purement textuelle (indépendante de la plateforme),
/// insensible à la casse. Refuse les chemins relatifs et ceux contenant « .. ».
/// </summary>
public sealed class PathGuard
{
    private static readonly Regex DriveRoot = new(@"^[A-Za-z]:$", RegexOptions.Compiled);
    private readonly string[] _protectedTrees;
    private readonly string[] _protectedExact;

    /// <param name="protectedTrees">Dossiers protégés avec tout leur contenu (ex. C:\Windows).</param>
    /// <param name="protectedExact">Dossiers protégés eux-mêmes, mais dont les sous-dossiers peuvent être autorisés (ex. C:\Program Files).</param>
    public PathGuard(IEnumerable<string> protectedTrees, IEnumerable<string> protectedExact)
    {
        _protectedTrees = protectedTrees.Select(Normalize).Where(s => s.Length > 0).ToArray();
        _protectedExact = protectedExact.Select(Normalize).Where(s => s.Length > 0).ToArray();
    }

    public static PathGuard CreateDefault()
    {
        string Env(Environment.SpecialFolder f, string fallback)
        {
            var v = Environment.GetFolderPath(f);
            return string.IsNullOrWhiteSpace(v) ? fallback : v;
        }
        var win = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
        var pf = Env(Environment.SpecialFolder.ProgramFiles, @"C:\Program Files");
        var pf86 = Env(Environment.SpecialFolder.ProgramFilesX86, @"C:\Program Files (x86)");
        var pd = Env(Environment.SpecialFolder.CommonApplicationData, @"C:\ProgramData");
        var profile = Env(Environment.SpecialFolder.UserProfile, @"C:\Users\Default");
        var local = Env(Environment.SpecialFolder.LocalApplicationData, profile + @"\AppData\Local");
        var roaming = Env(Environment.SpecialFolder.ApplicationData, profile + @"\AppData\Roaming");

        var trees = new[]
        {
            win, pf + @"\WindowsApps", pf + @"\Common Files", pf86 + @"\Common Files",
            pf + @"\Windows NT", pf86 + @"\Windows NT", pf + @"\WindowsPowerShell", pf86 + @"\WindowsPowerShell",
            pd + @"\Microsoft\Windows", @"C:\Recovery", @"C:\System Volume Information",
        };
        var exact = new[] { pf, pf86, pd, profile, local, roaming, @"C:\Users", @"C:\Program Files", @"C:\Program Files (x86)" };
        return new PathGuard(trees, exact);
    }

    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var p = path.Trim().Trim('"').Replace('/', '\\');

        if (p.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            p = @"\\" + p[@"\\?\UNC\".Length..];
        else if (p.StartsWith(@"\\?\", StringComparison.Ordinal) && p.Length >= 6 && char.IsLetter(p[4]) && p[5] == ':')
            p = p[4..];

        p = p.TrimEnd('\\');
        return p;
    }

    private static bool IsDeviceOrUnsupportedUnc(string p) =>
        p.StartsWith(@"\\?\", StringComparison.Ordinal) ||
        p.StartsWith(@"\\.\", StringComparison.Ordinal);

    private static bool IsRooted(string p) =>
        (p.Length == 2 && char.IsLetter(p[0]) && p[1] == ':') ||
        (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && p[2] == '\\') ||
        p.StartsWith(@"\\", StringComparison.Ordinal);

    private static bool HasParentSegments(string p) => p.Split('\\').Any(seg => seg == "..");

    private static bool IsInside(string path, string root) =>
        path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private bool IsTextuallyProtected(string p)
    {
        if (p.Length == 0 || !IsRooted(p) || IsDeviceOrUnsupportedUnc(p) || HasParentSegments(p)) return true;

        try
        {
            if (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':')
                p = Path.GetFullPath(p).TrimEnd('\\');
        }
        catch
        {
            return true;
        }

        if (DriveRoot.IsMatch(p)) return true;
        if (p.StartsWith(@"\\", StringComparison.Ordinal) && p.Count(c => c == '\\') <= 3) return true; // racine UNC
        foreach (var t in _protectedTrees) if (Same(p, t) || IsInside(p, t)) return true;
        foreach (var e in _protectedExact) if (Same(p, e)) return true;
        return false;
    }

    public bool IsProtected(string? path)
    {
        var p = Normalize(path);
        if (IsTextuallyProtected(p)) return true; // en cas de doute : protégé

        // Vérifier si un lien symbolique / jonction NTFS existant redirige vers un chemin protégé
        try
        {
            var probe = p;
            while (!string.IsNullOrEmpty(probe) && !DriveRoot.IsMatch(probe))
            {
                if (File.Exists(probe))
                {
                    var target = File.ResolveLinkTarget(probe, returnFinalTarget: true);
                    if (target != null && IsTextuallyProtected(Normalize(target.FullName)))
                        return true;
                }
                else if (Directory.Exists(probe))
                {
                    var target = Directory.ResolveLinkTarget(probe, returnFinalTarget: true);
                    if (target != null && IsTextuallyProtected(Normalize(target.FullName)))
                        return true;
                }
                var parent = Path.GetDirectoryName(probe);
                if (string.IsNullOrEmpty(parent) || parent == probe) break;
                probe = parent.TrimEnd('\\');
            }
        }
        catch
        {
            return true;
        }

        return false;
    }

    /// <summary>Un chemin n'est supprimable que s'il est strictement à l'intérieur d'une racine approuvée non protégée.</summary>
    public bool IsAllowedForDeletion(string? candidate, string? approvedRoot)
    {
        var c = Normalize(candidate);
        var r = Normalize(approvedRoot);
        if (c.Length == 0 || r.Length == 0) return false;
        if (IsProtected(r) || IsProtected(c)) return false;
        return IsInside(c, r);
    }
}
