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
            MeasuredSizeBytes = best.MeasuredSizeBytes ?? g.Select(x => x.MeasuredSizeBytes).FirstOrDefault(x => x.HasValue),
            CacheSizeBytes = best.CacheSizeBytes ?? g.Select(x => x.CacheSizeBytes).FirstOrDefault(x => x.HasValue),
            UserDataSizeBytes = best.UserDataSizeBytes ?? g.Select(x => x.UserDataSizeBytes).FirstOrDefault(x => x.HasValue),
            LastMeasuredDate = best.LastMeasuredDate ?? g.Select(x => x.LastMeasuredDate).FirstOrDefault(x => x.HasValue),
            UninstallString = best.UninstallString ?? g.Select(x => x.UninstallString).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            QuietUninstallString = best.QuietUninstallString ?? g.Select(x => x.QuietUninstallString).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            WindowsInstallerProductCode = best.WindowsInstallerProductCode ?? g.Select(x => x.WindowsInstallerProductCode).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            PackageFullName = best.PackageFullName ?? g.Select(x => x.PackageFullName).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            PackageId = best.PackageId ?? g.Select(x => x.PackageId).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            DisplayIcon = best.DisplayIcon ?? g.Select(x => x.DisplayIcon).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
            AvailableVersion = best.AvailableVersion ?? g.Select(x => x.AvailableVersion).FirstOrDefault(x => !string.IsNullOrEmpty(x)),
        };
    }

    private static int Score(InstalledSoftware s) =>
        (string.IsNullOrWhiteSpace(s.UninstallString) ? 0 : 2) +
        (s.DeclaredSizeBytes.HasValue ? 1 : 0) +
        (s.MeasuredSizeBytes.HasValue ? 2 : 0) +
        (string.IsNullOrWhiteSpace(s.InstallLocation) ? 0 : 1) +
        (s.WindowsInstallerProductCode is null ? 0 : 1) +
        (s.PackageFullName is not null ? 2 : 0) +
        (s.Confidence == DetectionConfidence.High ? 3 : s.Confidence == DetectionConfidence.Medium ? 1 : 0);

    private static string Norm(string? s) => (s ?? "").Trim().ToLowerInvariant();
}
