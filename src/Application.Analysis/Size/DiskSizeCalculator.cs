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

        // 1. Calcul du répertoire d'installation (ou déduit si non renseigné dans le registre)
        var installLoc = software.InstallLocation ?? InferInstallLocation(software);
        if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
        {
            if (!_pathGuard.IsProtected(installLoc) && !IsGenericRoot(installLoc))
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

    /// <summary>
    /// Déduit l'emplacement d'installation d'une application lorsque la clé de registre InstallLocation est absente.
    /// Vérifie Scoop, Chocolatey, DisplayIcon, UninstallString et les répertoires standards.
    /// </summary>
    public string? InferInstallLocation(InstalledSoftware s)
    {
        if (!string.IsNullOrWhiteSpace(s.InstallLocation) && Directory.Exists(s.InstallLocation))
            return s.InstallLocation;

        // 1. Déduire depuis DisplayIcon
        if (!string.IsNullOrWhiteSpace(s.DisplayIcon))
        {
            var iconPath = CleanPath(s.DisplayIcon);
            if (File.Exists(iconPath))
            {
                var dir = Path.GetDirectoryName(iconPath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !IsGenericRoot(dir))
                    return dir;
            }
        }

        // 2. Déduire depuis UninstallString
        if (!string.IsNullOrWhiteSpace(s.UninstallString))
        {
            var exe = ExtractExeFromCommand(s.UninstallString);
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                var dir = Path.GetDirectoryName(exe);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) && !IsGenericRoot(dir))
                    return dir;
            }
        }

        // 3. Scoop
        if (s.InstallationKind == InstallationKind.Scoop || s.Source == "Scoop")
        {
            var userScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps", s.Name);
            if (Directory.Exists(userScoop)) return userScoop;
            var globalScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "scoop", "apps", s.Name);
            if (Directory.Exists(globalScoop)) return globalScoop;
        }

        // 4. Chocolatey
        if (s.InstallationKind == InstallationKind.Chocolatey || s.Source == "Chocolatey")
        {
            var choco = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey", "lib", s.Name);
            if (Directory.Exists(choco)) return choco;
        }

        // 5. Répertoires d'applications standards (Program Files & Local AppData)
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        };

        foreach (var r in roots)
        {
            if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;

            if (!string.IsNullOrWhiteSpace(s.Publisher) && !s.Publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase))
            {
                var pubPath = Path.Combine(r, s.Publisher, s.Name);
                if (Directory.Exists(pubPath)) return pubPath;
            }

            var appPath = Path.Combine(r, s.Name);
            if (Directory.Exists(appPath)) return appPath;
        }

        return null;
    }

    public static bool IsGenericRoot(string path)
    {
        try
        {
            var p = Path.GetFullPath(path).TrimEnd('\\');
            return p.Length <= 3 ||
                   p.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
                   p.Equals(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase) ||
                   p.Equals(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) ||
                   p.Equals(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32"), StringComparison.OrdinalIgnoreCase);
        }
        catch { return true; }
    }

    private static string CleanPath(string raw)
    {
        var p = raw.Trim().Trim('"');
        var commaIdx = p.IndexOf(',');
        if (commaIdx > 0) p = p[..commaIdx].Trim().Trim('"');
        return p;
    }

    private static string? ExtractExeFromCommand(string raw)
    {
        var s = CleanPath(raw);
        var exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return s[..(exeIdx + 4)].Trim('"');
        }
        return null;
    }
}
