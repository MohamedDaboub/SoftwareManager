using System.Text.RegularExpressions;

namespace Application.Uninstaller;

/// <summary>Sépare « exécutable » et « arguments » d'une commande de désinstallation sans jamais modifier les arguments.</summary>
public static class CommandLineParser
{
    private static readonly Regex Rooted = new(@"^([A-Za-z]:\\|\\\\)", RegexOptions.Compiled);

    public static bool TryParse(string? command, out string fileName, out string arguments)
    {
        fileName = ""; arguments = "";
        if (string.IsNullOrWhiteSpace(command)) return false;
        var c = command.Trim();

        if (c[0] == '"')
        {
            int end = c.IndexOf('"', 1);
            if (end < 2) return false;
            fileName = c[1..end];
            arguments = c[(end + 1)..].Trim();
            return true;
        }

        int from = 0;
        while (true)
        {
            int exe = c.IndexOf(".exe", from, StringComparison.OrdinalIgnoreCase);
            if (exe < 0) break;
            int after = exe + 4;
            if (after == c.Length || char.IsWhiteSpace(c[after]))
            {
                var candidate = c[..after];
                if (!candidate.Contains(' ') || Rooted.IsMatch(candidate))
                {
                    fileName = candidate;
                    arguments = c[after..].Trim();
                    return true;
                }
            }
            from = after;
        }

        int sp = c.IndexOf(' ');
        if (sp < 0) { fileName = c; return true; }
        fileName = c[..sp];
        arguments = c[(sp + 1)..].Trim();
        return true;
    }
}
