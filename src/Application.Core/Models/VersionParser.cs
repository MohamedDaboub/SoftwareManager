using System.Text.RegularExpressions;

namespace Application.Core.Models;

public static class VersionParser
{
    private static readonly Regex Pattern = new(@"\d+(?:\.\d+){1,3}", RegexOptions.Compiled);

    /// <summary>Extrait la première version « x.y[.z[.w]] » trouvée dans le texte.</summary>
    public static Version? Extract(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        foreach (Match m in Pattern.Matches(text))
            if (Version.TryParse(m.Value, out var v)) return v;
        return null;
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
