using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Application.Core.Models;

public static partial class VersionParser
{
    private static readonly Regex Pattern = new(@"\d+(?:\.\d+){1,3}", RegexOptions.Compiled);

    private static readonly HashSet<string> InvalidTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "-", "—", "n/a", "unknown", "inconnu", "none", "null", "undefined"
    };

    private static readonly HashSet<string> NonPrimaryExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "uninstall.exe", "unins000.exe", "unins001.exe", "helper.exe", "update.exe", "updater.exe",
        "crashreporter.exe", "crashpad_handler.exe", "elevate.exe", "setup.exe", "install.exe",
        "createdump.exe", "vc_redist.x64.exe", "vc_redist.x86.exe"
    };

    [GeneratedRegex(@"^(\d+),\s*(\d+)(?:,\s*(\d+))?(?:,\s*(\d+))?")]
    private static partial Regex CommaVersionRegex();

    [GeneratedRegex(@"^\s*[vV<>≤≥~^=\s]*(\d+(?:\.\d+){1,3})(?:-([0-9A-Za-z.]+))?(?:\+.*)?")]
    private static partial Regex CleanVersionRegex();

    /// <summary>Extrait la première version « x.y[.z[.w]] » trouvée dans le texte.</summary>
    public static Version? Extract(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string normalized = NormalizeCommas(text);
        foreach (Match m in Pattern.Matches(normalized))
            if (Version.TryParse(m.Value, out var v)) return v;
        return null;
    }

    /// <summary>
    /// Normalise une chaîne de version Windows/PE/CLI (ex: "3, 69, 6, 0" -> "3.69.6.0", "0.127.0+gc5cf008" -> "0.127.0").
    /// Retourne null si la chaîne est vide ou un marqueur inconnu ("Unknown", "N/A", "-").
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string trimmed = raw.Trim();
        if (InvalidTokens.Contains(trimmed) || trimmed.EndsWith("…", StringComparison.Ordinal))
            return null;

        trimmed = NormalizeCommas(trimmed);

        int plusIdx = trimmed.IndexOf('+');
        if (plusIdx > 0)
            trimmed = trimmed[..plusIdx].Trim();

        // Supprimer préfixes type "< 3.14.7" ou "v2.4.0" ou suffixes type "-OFFICIAL-xxx"
        if (trimmed.StartsWith("< ", StringComparison.Ordinal) || trimmed.StartsWith("> ", StringComparison.Ordinal))
            trimmed = trimmed[2..].Trim();
        if ((trimmed.StartsWith('v') || trimmed.StartsWith('V')) && trimmed.Length > 1 && char.IsDigit(trimmed[1]))
            trimmed = trimmed[1..];

        int officialIdx = trimmed.IndexOf("-OFFICIAL", StringComparison.OrdinalIgnoreCase);
        if (officialIdx > 0)
            trimmed = trimmed[..officialIdx].Trim();

        // Convertir suffixes d'architecture type "3.14-64" ou "3.12-32" en version numérique propre
        if (trimmed.EndsWith("-64", StringComparison.Ordinal) ||
            trimmed.EndsWith("-32", StringComparison.Ordinal) ||
            trimmed.EndsWith("-x64", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("-x86", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("-arm64", StringComparison.OrdinalIgnoreCase))
        {
            var extracted = Extract(trimmed);
            if (extracted != null)
                return extracted.ToString();
        }

        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    public static bool IsStubOrPlaceholder(string? raw)
    {
        var v = Extract(raw);
        if (v == null) return true;
        return v.Major == 0 && v.Minor == 0 && Math.Max(0, v.Build) == 0 && Math.Max(0, v.Revision) == 0 ||
               (v.Major == 1 && v.Minor == 0 && Math.Max(0, v.Build) == 0 && Math.Max(0, v.Revision) == 0);
    }

    public static bool IsMalformedOrPartial(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return true;
        string trimmed = raw.Trim();
        if (InvalidTokens.Contains(trimmed) ||
            trimmed.EndsWith("…", StringComparison.Ordinal) ||
            trimmed.StartsWith("<", StringComparison.Ordinal) ||
            trimmed.StartsWith(">", StringComparison.Ordinal))
            return true;

        return trimmed.EndsWith("-64", StringComparison.Ordinal) ||
               trimmed.EndsWith("-32", StringComparison.Ordinal) ||
               trimmed.Contains(' ');
    }

    /// <summary>
    /// Compare sémantiquement deux versions (> 0 si a est préférable / plus récent que b).
    /// </summary>
    public static int CompareVersions(string? a, string? b)
    {
        bool aValid = !string.IsNullOrWhiteSpace(a) && !InvalidTokens.Contains(a.Trim());
        bool bValid = !string.IsNullOrWhiteSpace(b) && !InvalidTokens.Contains(b.Trim());
        if (aValid != bValid) return aValid ? 1 : -1;
        if (!aValid) return 0;

        bool aTrunc = a!.Trim().EndsWith("…", StringComparison.Ordinal);
        bool bTrunc = b!.Trim().EndsWith("…", StringComparison.Ordinal);
        if (aTrunc != bTrunc) return aTrunc ? -1 : 1;

        var va = Extract(a);
        var vb = Extract(b);
        if (va == null && vb == null) return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        if (va == null) return -1;
        if (vb == null) return 1;

        int cmp = CompareVersionComponents(va, vb);
        if (cmp != 0) return cmp;

        // Égalité numérique (ex: "3.14.2" vs "3.14-64" ou "3.69.6" vs "3.69.6.0")
        bool aMal = IsMalformedOrPartial(a);
        bool bMal = IsMalformedOrPartial(b);
        if (aMal != bMal) return aMal ? -1 : 1;

        // Préférer le nombre de segments non nuls / précision sans bruit "+commit"
        int aParts = CountExplicitParts(a);
        int bParts = CountExplicitParts(b);
        if (aParts != bParts) return aParts.CompareTo(bParts);

        return 0;
    }

    /// <summary>
    /// Détermine la meilleure version entre celle du registre et celle extraite de l'exécutable réel sur disque.
    /// Met à jour automatiquement si l'application s'est auto-mise à jour sans rafraîchir le registre,
    /// tout en ignorant les stubs "1.0.0" des lanceurs.
    /// </summary>
    public static string? ChooseBestDisplayVersion(string? registryVersion, string? executableVersion, string? appName = null)
    {
        string? regNorm = Normalize(registryVersion);
        string? exeNorm = Normalize(executableVersion);

        if (string.IsNullOrWhiteSpace(regNorm))
        {
            if (!string.IsNullOrWhiteSpace(exeNorm) && !IsStubOrPlaceholder(exeNorm))
                return exeNorm;
            var nameVer = Extract(appName);
            return nameVer?.ToString() ?? exeNorm;
        }

        if (string.IsNullOrWhiteSpace(exeNorm) || IsStubOrPlaceholder(exeNorm))
        {
            // Si le registre est malformé (ex: "3.14-64") mais le nom contient "3.14.2"
            if (IsMalformedOrPartial(registryVersion))
            {
                var nameVer = Extract(appName);
                if (nameVer != null && CompareVersionComponents(nameVer, Extract(regNorm) ?? new Version(0, 0)) >= 0)
                    return nameVer.ToString();
            }
            return IsMalformedOrPartial(registryVersion) ? regNorm : registryVersion!.Trim();
        }

        var vReg = Extract(regNorm);
        var vExe = Extract(exeNorm);
        if (vReg == null) return exeNorm;
        if (vExe == null) return regNorm;

        // Si le registre est un stub ("1.0.0.0"), remplacer par la vraie version du binaire
        if (IsStubOrPlaceholder(regNorm) && !IsStubOrPlaceholder(exeNorm))
            return exeNorm;

        // Si le registre était malformé (ex: "3.14-64") et le binaire donne la précision complète ("3.14.2")
        if (IsMalformedOrPartial(registryVersion) && CompareVersionComponents(vExe, vReg) >= 0)
            return exeNorm;

        // Si le binaire a une version strictement plus récente (ex: auto-update Chrome / ShadowPlay / Discord)
        if (CompareVersionComponents(vExe, vReg) > 0)
        {
            if (vReg.Major == vExe.Major || vExe.Major == vReg.Major + 1)
                return exeNorm;
            // Saut majeur plausible d'auto-update sans accepter un n° interne aberrant (ex: 1.0 -> 100.0)
            if (vReg.Major > 0 && vExe.Major > vReg.Major && vExe.Major <= Math.Max(vReg.Major * 2, vReg.Major + 20))
                return exeNorm;
        }

        return IsMalformedOrPartial(registryVersion) ? regNorm : registryVersion!.Trim();
    }

    public static string? FindPrimaryExecutable(string? displayIconOrExe, string? installLocation, string? appName = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(displayIconOrExe))
            {
                string clean = displayIconOrExe.Trim().Trim('"');
                int comma = clean.IndexOf(',');
                if (comma > 0) clean = clean[..comma].Trim().Trim('"');
                if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(clean) &&
                    !IsNonPrimaryExecutable(Path.GetFileName(clean)))
                {
                    return clean;
                }
            }

            if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                var exes = Directory.EnumerateFiles(installLocation, "*.exe", SearchOption.TopDirectoryOnly)
                    .Where(e => !IsNonPrimaryExecutable(Path.GetFileName(e)))
                    .ToList();

                if (exes.Count > 0)
                {
                    if (!string.IsNullOrWhiteSpace(appName))
                    {
                        string compactApp = new string(appName.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
                        var matched = exes.FirstOrDefault(e =>
                        {
                            string stem = new string(Path.GetFileNameWithoutExtension(e).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
                            return stem.Length >= 3 && (compactApp.Contains(stem) || stem.Contains(compactApp));
                        });
                        if (matched != null) return matched;
                    }

                    return exes.OrderByDescending(e => { try { return new FileInfo(e).Length; } catch { return 0L; } }).First();
                }

                // Fallback: vérifier sous-dossier "bin" ou "app"
                foreach (var sub in new[] { "bin", "app", "Application" })
                {
                    string subDir = Path.Combine(installLocation, sub);
                    if (!Directory.Exists(subDir)) continue;
                    var subExes = Directory.EnumerateFiles(subDir, "*.exe", SearchOption.TopDirectoryOnly)
                        .Where(e => !IsNonPrimaryExecutable(Path.GetFileName(e)))
                        .ToList();
                    if (subExes.Count > 0)
                    {
                        return subExes.OrderByDescending(e => { try { return new FileInfo(e).Length; } catch { return 0L; } }).First();
                    }
                }
            }
        }
        catch { }

        return null;
    }

    public static string? TryReadExecutableVersion(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
        try
        {
            var vi = FileVersionInfo.GetVersionInfo(exePath);
            string? pv = Normalize(vi.ProductVersion);
            string? fv = Normalize(vi.FileVersion);

            if (string.IsNullOrWhiteSpace(pv)) return fv;
            if (string.IsNullOrWhiteSpace(fv)) return pv;

            if (IsStubOrPlaceholder(pv) && !IsStubOrPlaceholder(fv)) return fv;
            if (IsStubOrPlaceholder(fv) && !IsStubOrPlaceholder(pv)) return pv;

            return CompareVersions(pv, fv) >= 0 ? pv : fv;
        }
        catch
        {
            return null;
        }
    }

    public static CpuArchitecture DetectPeArchitecture(string? exePath, string? fallbackLocation = null, string? appName = null)
    {
        try
        {
            string? exe = FindPrimaryExecutable(exePath, fallbackLocation, appName);
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return CpuArchitecture.Unknown;

            using var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var br = new BinaryReader(fs);
            if (fs.Length < 64 || br.ReadUInt16() != 0x5A4D) return CpuArchitecture.Unknown;
            fs.Position = 0x3C;
            int peOffset = br.ReadInt32();
            if (peOffset <= 0 || peOffset + 6 >= fs.Length) return CpuArchitecture.Unknown;
            fs.Position = peOffset;
            if (br.ReadUInt32() != 0x00004550) return CpuArchitecture.Unknown;
            ushort machine = br.ReadUInt16();
            return machine switch
            {
                0x8664 => CpuArchitecture.X64,
                0x014C => CpuArchitecture.X86,
                0xAA64 => CpuArchitecture.Arm64,
                _ => CpuArchitecture.Unknown
            };
        }
        catch
        {
            return CpuArchitecture.Unknown;
        }
    }

    private static bool IsNonPrimaryExecutable(string fileName) =>
        NonPrimaryExeNames.Contains(fileName) ||
        fileName.StartsWith("unins", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCommas(string text) =>
        CommaVersionRegex().Replace(text, m =>
        {
            var parts = new List<string> { m.Groups[1].Value, m.Groups[2].Value };
            if (m.Groups[3].Success) parts.Add(m.Groups[3].Value);
            if (m.Groups[4].Success) parts.Add(m.Groups[4].Value);
            return string.Join('.', parts);
        });

    private static int CompareVersionComponents(Version a, Version b)
    {
        int c = a.Major.CompareTo(b.Major);
        if (c != 0) return c;
        c = Math.Max(0, a.Minor).CompareTo(Math.Max(0, b.Minor));
        if (c != 0) return c;
        c = Math.Max(0, a.Build).CompareTo(Math.Max(0, b.Build));
        if (c != 0) return c;
        return Math.Max(0, a.Revision).CompareTo(Math.Max(0, b.Revision));
    }

    private static int CountExplicitParts(string raw)
    {
        var m = CleanVersionRegex().Match(NormalizeCommas(raw));
        return m.Success ? m.Groups[1].Value.Split('.').Length : 0;
    }
}

public static class SoftwareExtensions
{
    /// <summary>
    /// Version « logique » du composant. Pour .NET et Python, le nom est plus fiable que DisplayVersion
    /// (les bundles .NET exposent des DisplayVersion internes sans rapport avec la version du runtime).
    /// </summary>
    public static Version? GetComponentVersion(this InstalledSoftware s)
    {
        bool nameFirst = s.DevTool is DevToolKind.DotNetRuntime or DevToolKind.DotNetSdk or DevToolKind.Python;
        return nameFirst
            ? VersionParser.Extract(s.Name) ?? VersionParser.Extract(s.DisplayVersion)
            : VersionParser.Extract(s.DisplayVersion) ?? VersionParser.Extract(s.Name);
    }
}

public static class ArchitectureDetector
{
    public static CpuArchitecture FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return CpuArchitecture.Unknown;
        var t = text.ToLowerInvariant();
        if (t.Contains("arm64")) return CpuArchitecture.Arm64;
        if (t.Contains("x64") || t.Contains("64-bit") || t.Contains("amd64") || t.Contains("64 bits")) return CpuArchitecture.X64;
        if (t.Contains("x86") || t.Contains("32-bit") || t.Contains("32 bits")) return CpuArchitecture.X86;
        return CpuArchitecture.Unknown;
    }
}
