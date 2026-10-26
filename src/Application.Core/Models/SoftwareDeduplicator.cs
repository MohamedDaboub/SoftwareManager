namespace Application.Core.Models;

/// <summary>Fusionne les entrées identiques (même nom, version, éditeur, architecture, portée utilisateur/machine).</summary>
public static class SoftwareDeduplicator
{
    public static IReadOnlyList<InstalledSoftware> Merge(IEnumerable<InstalledSoftware> items) =>
        items.GroupBy(i => (Norm(i.Name), Norm(i.DisplayVersion), Norm(i.Publisher), i.Architecture, i.IsPerUser))
             .Select(g => g.Count() == 1 ? g.First() : MergeGroup(g.ToList()))
             .ToList();

    private static InstalledSoftware MergeGroup(List<InstalledSoftware> g)
    {
        var best = g.OrderByDescending(Score).First();
        return best with
        {
            InstallLocation = best.InstallLocation ?? g.Select(x => x.InstallLocation).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            DeclaredSizeBytes = best.DeclaredSizeBytes ?? g.Select(x => x.DeclaredSizeBytes).FirstOrDefault(x => x.HasValue),
            UninstallString = best.UninstallString ?? g.Select(x => x.UninstallString).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            WindowsInstallerProductCode = best.WindowsInstallerProductCode ?? g.Select(x => x.WindowsInstallerProductCode).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
        };
    }

    private static int Score(InstalledSoftware s) =>
        (string.IsNullOrWhiteSpace(s.UninstallString) ? 0 : 2) + (s.DeclaredSizeBytes.HasValue ? 1 : 0) +
        (string.IsNullOrWhiteSpace(s.InstallLocation) ? 0 : 1) + (s.WindowsInstallerProductCode is null ? 0 : 1);

    private static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant();
}
