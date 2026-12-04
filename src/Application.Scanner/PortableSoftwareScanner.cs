using System.Diagnostics;
using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Détecte les applications portables et installations autonomes utilisateur dans les répertoires dédiés.
/// Applique des heuristiques prudentes pour ne pas lister chaque fichier EXE ou bibliothèque.
/// </summary>
public sealed class PortableSoftwareScanner : ISoftwareScanner
{
    private static readonly string[] RelativeFolders =
    {
        "PortableApps", "Tools", "Portable", "Apps", "Bin"
    };

    private static readonly HashSet<string> ExcludedExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "uninstall.exe", "unins000.exe", "helper.exe", "update.exe", "updater.exe",
        "crashreporter.exe", "crashpad_handler.exe", "elevate.exe", "cmd.exe",
        "powershell.exe", "conhost.exe", "createdump.exe", "setup.exe"
    };

    public Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<InstalledSoftware>>(() => Scan(progress, ct), ct);

    private static IEnumerable<string> GetSearchLocations()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
        {
            foreach (var rel in RelativeFolders)
            {
                var p = Path.Combine(drive.RootDirectory.FullName, rel);
                if (seen.Add(p)) yield return p;
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var rel in new[] { "PortableApps", "Tools", "Portable", "Apps" })
        {
            var p = Path.Combine(userProfile, rel);
            if (seen.Add(p)) yield return p;
        }

        var localPrograms = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        if (seen.Add(localPrograms)) yield return localPrograms;
    }

    private static IReadOnlyList<InstalledSoftware> Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var list = new List<InstalledSoftware>();

        foreach (var loc in GetSearchLocations())
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(loc)) continue;

            progress?.Report($"Recherche d'applications portables dans {loc}…");

            try
            {
                var subDirs = Directory.GetDirectories(loc);
                foreach (var dir in subDirs)
                {
                    ct.ThrowIfCancellationRequested();
                    var app = IdentifyPortableAppInDirectory(dir);
                    if (app != null)
                    {
                        list.Add(app);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                progress?.Report($"Accès refusé ou erreur dans {loc} : {ex.Message}");
            }
        }

        return list;
    }

    public static InstalledSoftware? IdentifyPortableAppInDirectory(string dirPath)
    {
        try
        {
            var dirName = Path.GetFileName(dirPath);
            if (string.IsNullOrWhiteSpace(dirName) || dirName.StartsWith('.')) return null;

            var exeFiles = Directory.GetFiles(dirPath, "*.exe", SearchOption.TopDirectoryOnly);
            if (exeFiles.Length == 0)
            {
                // Vérifier un niveau plus bas (ex: App\bin\app.exe ou App\app\app.exe)
                string binSub = Path.Combine(dirPath, "bin");
                if (Directory.Exists(binSub))
                    exeFiles = Directory.GetFiles(binSub, "*.exe", SearchOption.TopDirectoryOnly);
                if (exeFiles.Length == 0) return null;
            }

            string? primaryExe = null;
            foreach (var exe in exeFiles)
            {
                var exeName = Path.GetFileName(exe);
                if (ExcludedExeNames.Contains(exeName)) continue;

                if (Path.GetFileNameWithoutExtension(exe).Equals(dirName, StringComparison.OrdinalIgnoreCase))
                {
                    primaryExe = exe;
                    break;
                }
            }

            primaryExe ??= exeFiles.FirstOrDefault(e => !ExcludedExeNames.Contains(Path.GetFileName(e)));
            if (primaryExe == null) return null;

            var versionInfo = FileVersionInfo.GetVersionInfo(primaryExe);
            var rawProd = versionInfo.ProductName?.Trim();
            var name = !string.IsNullOrWhiteSpace(rawProd) ? rawProd : dirName;
            var publisher = !string.IsNullOrWhiteSpace(versionInfo.CompanyName) ? versionInfo.CompanyName.Trim() : null;
            var dirVer = VersionParser.Extract(dirName)?.ToString();
            var exeVer = VersionParser.TryReadExecutableVersion(primaryExe);
            var version = VersionParser.ChooseBestDisplayVersion(dirVer, exeVer, name);
            var arch = VersionParser.DetectPeArchitecture(primaryExe, dirPath, name);
            if (arch == CpuArchitecture.Unknown) arch = ArchitectureDetector.FromText(dirName);

            return new InstalledSoftware
            {
                Id = $"Portable:{dirPath}",
                Name = name,
                Publisher = publisher,
                DisplayVersion = version,
                InstallLocation = dirPath,
                DisplayIcon = primaryExe,
                Architecture = arch,
                InstallationKind = InstallationKind.Portable,
                Source = "Application Portable",
                Confidence = DetectionConfidence.Medium,
                DevTool = DevToolClassifier.Classify(name, publisher),
                IsSystemComponent = false,
                IsPerUser = true
            };
        }
        catch
        {
            return null;
        }
    }
}
