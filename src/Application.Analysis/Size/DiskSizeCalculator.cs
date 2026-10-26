using Application.Core.Models;
using Application.Security;

namespace Application.Analysis.Size;

public sealed record SoftwareSizeBreakdown
{
    public long? MeasuredSizeBytes { get; init; }
    public long? CacheSizeBytes { get; init; }
    public long? UserDataSizeBytes { get; init; }
    public long? RecoverableSizeBytes { get; init; }
    public IReadOnlyList<string> AssociatedDirectories { get; init; } = Array.Empty<string>();
    public DateTime CalculatedAt { get; init; } = DateTime.UtcNow;

    public long? TotalEstimatedSpaceBytes =>
        (MeasuredSizeBytes ?? 0) + (CacheSizeBytes ?? 0) + (UserDataSizeBytes ?? 0) is > 0
            ? (MeasuredSizeBytes ?? 0) + (CacheSizeBytes ?? 0) + (UserDataSizeBytes ?? 0)
            : null;
}

public sealed class DiskSizeCalculator
{
    private readonly PathGuard _pathGuard;

    public DiskSizeCalculator(PathGuard? pathGuard = null)
    {
        _pathGuard = pathGuard ?? PathGuard.CreateDefault();
    }

    public async Task<SoftwareSizeBreakdown> CalculateAsync(InstalledSoftware software, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        return await Task.Run(() => Calculate(software, progress, ct), ct);
    }

    private SoftwareSizeBreakdown Calculate(InstalledSoftware software, IProgress<string>? progress, CancellationToken ct)
    {
        long? installSize = null;
        var associatedDirs = new List<string>();

        // 1. Calcul du répertoire d'installation
        var installLoc = software.InstallLocation;
        if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
        {
            if (!_pathGuard.IsProtected(installLoc))
            {
                progress?.Report($"Calcul de la taille pour {installLoc}…");
                installSize = SafeGetDirectorySize(installLoc, ct);
                associatedDirs.Add(installLoc);
            }
        }

        // 2. Recherche et calcul des dossiers associés dans AppData et ProgramData
        long cacheSize = 0;
        long userDataSize = 0;

        var associatedLocations = FindAssociatedFolders(software);
        foreach (var (folder, isCache) in associatedLocations)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(folder) && !_pathGuard.IsProtected(folder))
            {
                var sz = SafeGetDirectorySize(folder, ct);
                associatedDirs.Add(folder);
                if (isCache) cacheSize += sz;
                else userDataSize += sz;
            }
        }

        long? recoverable = (installSize ?? 0) + cacheSize;
        if (recoverable == 0 && installSize is null) recoverable = null;

        return new SoftwareSizeBreakdown
        {
            MeasuredSizeBytes = installSize,
            CacheSizeBytes = cacheSize > 0 ? cacheSize : null,
            UserDataSizeBytes = userDataSize > 0 ? userDataSize : null,
            RecoverableSizeBytes = recoverable,
            AssociatedDirectories = associatedDirs,
            CalculatedAt = DateTime.UtcNow
        };
    }

    private long SafeGetDirectorySize(string directoryPath, CancellationToken ct)
    {
        long totalSize = 0;
        var dirStack = new Stack<string>();
        dirStack.Push(directoryPath);

        while (dirStack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var currentDir = dirStack.Pop();

            try
            {
                var dirInfo = new DirectoryInfo(currentDir);
                // Éviter les points de jonction et liens symboliques pour éviter les boucles infinies
                if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0 && currentDir != directoryPath)
                {
                    continue;
                }

                foreach (var file in dirInfo.EnumerateFiles())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        totalSize += file.Length;
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }

                foreach (var subDir in dirInfo.EnumerateDirectories())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if ((subDir.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            dirStack.Push(subDir.FullName);
                        }
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (Exception) { }
        }

        return totalSize;
    }

    private static List<(string Path, bool IsCache)> FindAssociatedFolders(InstalledSoftware s)
    {
        var result = new List<(string, bool)>();
        if (string.IsNullOrWhiteSpace(s.Name)) return result;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        var names = new List<string> { s.Name };
        if (!string.IsNullOrWhiteSpace(s.Publisher) && !s.Publisher.Equals("Microsoft Corporation", StringComparison.OrdinalIgnoreCase))
        {
            names.Add(Path.Combine(s.Publisher, s.Name));
        }

        foreach (var sub in names)
        {
            var pLocal = Path.Combine(localAppData, sub);
            var pRoaming = Path.Combine(roamingAppData, sub);
            var pProgData = Path.Combine(programData, sub);

            if (Directory.Exists(pLocal)) result.Add((pLocal, true)); // Local AppData est souvent considéré comme cache/local
            if (Directory.Exists(pRoaming)) result.Add((pRoaming, false)); // Roaming = config/données utilisateur
            if (Directory.Exists(pProgData)) result.Add((pProgData, false));
        }

        return result;
    }
}
