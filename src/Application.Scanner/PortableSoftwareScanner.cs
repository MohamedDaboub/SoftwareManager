using System.Diagnostics;
using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Détecte les applications portables dans les répertoires d'outils connus.
/// Applique des heuristiques prudentes pour ne pas lister chaque fichier EXE ou bibliothèque.
/// </summary>
public sealed class PortableSoftwareScanner : ISoftwareScanner
{
    private static readonly string[] SearchLocations =
    {
        @"C:\PortableApps",
        @"C:\Tools",
        @"C:\Portable",
        @"C:\Bin"
    };

    private static readonly HashSet<string> ExcludedExeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "uninstall.exe", "unins000.exe", "helper.exe", "update.exe", "updater.exe",
        "crashreporter.exe", "elevate.exe", "cmd.exe", "powershell.exe", "conhost.exe"
    };

    public Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<InstalledSoftware>>(() => Scan(progress, ct), ct);

    private static IReadOnlyList<InstalledSoftware> Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var list = new List<InstalledSoftware>();

        foreach (var loc in SearchLocations)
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
            catch (Exception ex)
            {
                progress?.Report($"Accès refusé ou erreur dans {loc} : {ex.Message}");
            }
        }

        return list;
    }

    private static InstalledSoftware? IdentifyPortableAppInDirectory(string dirPath)
    {
        try
        {
            var dirName = Path.GetFileName(dirPath);
            if (string.IsNullOrWhiteSpace(dirName)) return null;

            var exeFiles = Directory.GetFiles(dirPath, "*.exe", SearchOption.TopDirectoryOnly);
            if (exeFiles.Length == 0) return null;

            // Trouver le meilleur exécutable principal : celui dont le nom ressemble le plus au dossier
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
            var name = !string.IsNullOrWhiteSpace(versionInfo.ProductName) ? versionInfo.ProductName : dirName;
            var publisher = !string.IsNullOrWhiteSpace(versionInfo.CompanyName) ? versionInfo.CompanyName : null;
            var version = !string.IsNullOrWhiteSpace(versionInfo.FileVersion) ? versionInfo.FileVersion : null;

            return new InstalledSoftware
            {
                Id = $"Portable:{dirPath}",
                Name = name,
                Publisher = publisher,
                DisplayVersion = version,
                InstallLocation = dirPath,
                DisplayIcon = primaryExe,
                Architecture = CpuArchitecture.X64,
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
