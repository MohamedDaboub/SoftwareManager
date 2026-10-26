using Application.Core.Models;

namespace Application.Analysis.Cleanup;

public static class VisualStudioDetection
{
    /// <summary>Vrai si le composant doit être modifié/retiré via Visual Studio Installer.</summary>
    public static bool IsManagedByVisualStudio(InstalledSoftware s)
    {
        if (s.DevTool is DevToolKind.VisualStudio or DevToolKind.VisualStudioBuildTools) return true;
        if (Has(s.InstallLocation, @"\microsoft visual studio\")) return true;
        if (Has(s.UninstallString, @"\microsoft visual studio\installer")) return true;
        return s.Name.Contains("from Visual Studio", StringComparison.OrdinalIgnoreCase);
    }

    private static bool Has(string? text, string fragment) =>
        text?.Replace('/', '\\').Contains(fragment, StringComparison.OrdinalIgnoreCase) ?? false;
}
