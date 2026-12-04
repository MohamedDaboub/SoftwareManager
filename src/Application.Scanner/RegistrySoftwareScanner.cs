using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.RegularExpressions;
using Application.Core;
using Application.Core.Models;
using Microsoft.Win32;

namespace Application.Scanner;

/// <summary>
/// Lit les clés « Uninstall » (HKLM 64/32 bits et HKCU). Lecture seule, droits utilisateur standard suffisants.
/// Ignore les mises à jour et sous-composants (ParentKeyName / ReleaseType).
/// </summary>
public sealed partial class RegistrySoftwareScanner : ISoftwareScanner
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    [GeneratedRegex(@"^\{[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\}$")]
    private static partial Regex GuidKey();

    public Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct) =>
        Task.Run<IReadOnlyList<InstalledSoftware>>(() => Scan(progress, ct), ct);

    private static IReadOnlyList<InstalledSoftware> Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var found = new List<InstalledSoftware>();
        bool os64 = Environment.Is64BitOperatingSystem;
        var sources = new List<(RegistryHive Hive, RegistryView View, string Label, bool PerUser)>
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM-64", false),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM-32", false),
            (RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU-64", true),
            (RegistryHive.CurrentUser, RegistryView.Registry32, "HKCU-32", true),
        };
        if (!os64) sources.RemoveAll(s => s.View == RegistryView.Registry64);

        foreach (var (hive, view, label, perUser) in sources)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report($"Lecture du registre ({label})…");
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(UninstallPath);
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        using var key = root.OpenSubKey(name);
                        if (key is null) continue;
                        var item = ReadEntry(key, name, label, view, perUser, os64);
                        if (item is not null) found.Add(item);
                    }
                    catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
                    {
                        progress?.Report($"Accès refusé ou entrée illisible ignorée : {name}");
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
            {
                progress?.Report($"Ruche inaccessible ({label}) : {ex.Message}");
            }
        }
        return SoftwareDeduplicator.Merge(found);
    }

    private static InstalledSoftware? ReadEntry(RegistryKey key, string keyName, string label, RegistryView view, bool perUser, bool os64)
    {
        var name = (key.GetValue("DisplayName") as string)?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        if (key.GetValue("ParentKeyName") is string parent && parent.Length > 0) return null;
        if (key.GetValue("ReleaseType") is string rel &&
            rel is "Update" or "Hotfix" or "Security Update" or "Service Pack" or "Update Rollup") return null;

        var publisher = (key.GetValue("Publisher") as string)?.Trim();
        var version = (key.GetValue("DisplayVersion") as string)?.Trim();
        var uninstall = (key.GetValue("UninstallString") as string)?.Trim();
        var quiet = (key.GetValue("QuietUninstallString") as string)?.Trim();
        var icon = (key.GetValue("DisplayIcon") as string)?.Trim().Trim('"');
        var location = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(location) && !(location.Length > 2 && (location[1] == ':' || location.StartsWith(@"\\"))))
            location = null;

        // Amélioration de la détection du dossier d'installation si manquant dans la clé de registre
        string? innoPath = (key.GetValue("Inno Setup: App Path") as string)?.Trim().Trim('"');
        location = ExtractDirectory(location ?? innoPath, icon, uninstall);

        var devTool = DevToolClassifier.Classify(name, publisher);

        // Amélioration de la détection de version réelle (exécutable / nom .NET & Python / registre)
        version = ExtractVersion(version, name, location, icon, devTool);

        string? productCode = null;
        if (GuidKey().IsMatch(keyName) &&
            (ToLong(key.GetValue("WindowsInstaller")) == 1 ||
             (uninstall?.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ?? false)))
            productCode = keyName;

        long? sizeKb = ToLong(key.GetValue("EstimatedSize"));
        var arch = ArchitectureDetector.FromText(name);
        if (arch == CpuArchitecture.Unknown)
        {
            arch = DetectPeArchitectureFromIconOrLocation(icon, location);
        }
        if (arch == CpuArchitecture.Unknown && os64)
        {
            if (view == RegistryView.Registry32) arch = CpuArchitecture.X86;
            else if (RuntimeInformation.OSArchitecture == Architecture.X64) arch = CpuArchitecture.X64;
        }

        bool hasUninstall = !string.IsNullOrEmpty(uninstall) || !string.IsNullOrEmpty(quiet) || productCode is not null;
        var confidence = hasUninstall && !string.IsNullOrEmpty(version) ? DetectionConfidence.High
                       : hasUninstall || !string.IsNullOrEmpty(version) ? DetectionConfidence.Medium
                       : DetectionConfidence.Low;

        return new InstalledSoftware
        {
            Id = $"{label}:{keyName}",
            Name = name,
            Publisher = publisher,
            DisplayVersion = version,
            InstallDate = ParseDate(key.GetValue("InstallDate") as string),
            Architecture = arch,
            InstallationKind = productCode is not null ? InstallationKind.Msi : InstallationKind.Win32,
            DeclaredSizeBytes = sizeKb is > 0 ? sizeKb * 1024 : null,
            InstallLocation = location,
            DisplayIcon = icon,
            Source = $"Registre ({label})",
            UninstallString = uninstall,
            QuietUninstallString = quiet,
            WindowsInstallerProductCode = productCode,
            IsSystemComponent = ToLong(key.GetValue("SystemComponent")) == 1,
            IsPerUser = perUser,
            Confidence = confidence,
            DevTool = devTool,
        };
    }

    private static string? ExtractDirectory(string? location, string? icon, string? uninstall)
    {
        if (!string.IsNullOrWhiteSpace(location))
        {
            string expandedLoc = Environment.ExpandEnvironmentVariables(location.Trim().Trim('"'));
            if (expandedLoc.Length > 2 && (expandedLoc[1] == ':' || expandedLoc.StartsWith(@"\\")))
            {
                try
                {
                    if (Directory.Exists(expandedLoc)) return expandedLoc;
                }
                catch { }
                // Si InstallLocation était explicitement fourni mais introuvable (ex: disque débranché / dossier supprimé),
                // le conserver plutôt que de le masquer avec System32 (msiexec).
                return expandedLoc;
            }
        }

        // Tenter d'extraire depuis l'icône
        string? fromIcon = ExtractDirFromPathString(icon);
        if (!string.IsNullOrEmpty(fromIcon)) return fromIcon;

        // Tenter d'extraire depuis la commande de désinstallation
        string? fromUninstall = ExtractDirFromPathString(uninstall);
        if (!string.IsNullOrEmpty(fromUninstall)) return fromUninstall;

        return location;
    }

    private static bool IsSystemOrCacheDir(string? dir)
    {
        if (string.IsNullOrWhiteSpace(dir)) return true;
        string d = dir.TrimEnd('\\', '/');
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        string sys32 = Path.Combine(win, "System32");
        string sysWow = Path.Combine(win, "SysWOW64");
        string installer = Path.Combine(win, "Installer");
        string pkgCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Package Cache");

        return d.Equals(win, StringComparison.OrdinalIgnoreCase) ||
               d.Equals(sys32, StringComparison.OrdinalIgnoreCase) ||
               d.Equals(sysWow, StringComparison.OrdinalIgnoreCase) ||
               d.Equals(installer, StringComparison.OrdinalIgnoreCase) ||
               d.StartsWith(installer + "\\", StringComparison.OrdinalIgnoreCase) ||
               d.Equals(pkgCache, StringComparison.OrdinalIgnoreCase) ||
               d.StartsWith(pkgCache + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExtractDirFromPathString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
        int commaIdx = s.IndexOf(',');
        if (commaIdx > 0) s = s[..commaIdx].Trim().Trim('"');

        int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            string exePath = s[..(exeIdx + 4)].Trim('"');
            try
            {
                string? dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir) && !IsSystemOrCacheDir(dir) && Directory.Exists(dir))
                {
                    return dir;
                }
            }
            catch { }
        }
        return null;
    }

    private static string? ExtractVersion(string? currentVersion, string name, string? location, string? icon, DevToolKind devTool)
    {
        if (devTool is DevToolKind.DotNetSdk or DevToolKind.DotNetRuntime or DevToolKind.Python)
        {
            var nameVer = VersionParser.Extract(name)?.ToString();
            if (!string.IsNullOrWhiteSpace(nameVer))
                return nameVer;
        }

        var mainExe = VersionParser.FindPrimaryExecutable(icon, location, name);
        var exeVersion = VersionParser.TryReadExecutableVersion(mainExe);
        return VersionParser.ChooseBestDisplayVersion(currentVersion, exeVersion, name);
    }

    private static CpuArchitecture DetectPeArchitectureFromIconOrLocation(string? icon, string? location) =>
        VersionParser.DetectPeArchitecture(icon, location);

    private static long? ToLong(object? v) => v switch
    {
        int i => (long)(uint)i, // REG_DWORD non signé
        long l => l,
        string s when long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
        _ => null,
    };

    private static DateOnly? ParseDate(string? s) =>
        !string.IsNullOrWhiteSpace(s) &&
        DateOnly.TryParseExact(s.Trim(), new[] { "yyyyMMdd", "yyyy/MM/dd", "yyyy-MM-dd" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
