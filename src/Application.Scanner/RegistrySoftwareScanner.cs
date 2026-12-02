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

    [GeneratedRegex(@"\bv?([0-9]+\.[0-9]+(\.[0-9]+(\.[0-9]+)?)?)")]
    private static partial Regex VersionFromTextRegex();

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

        // Amélioration de la détection de version si manquante via métadonnées exécutable ou nom
        version = ExtractVersion(version, name, location, icon);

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
            DevTool = DevToolClassifier.Classify(name, publisher),
        };
    }

    private static string? ExtractDirectory(string? location, string? icon, string? uninstall)
    {
        if (!string.IsNullOrWhiteSpace(location) && location.Length > 2 && (location[1] == ':' || location.StartsWith(@"\\")))
        {
            try
            {
                if (Directory.Exists(location)) return location;
            }
            catch { }
        }

        // Tenter d'extraire depuis l'icône
        string? fromIcon = ExtractDirFromPathString(icon);
        if (!string.IsNullOrEmpty(fromIcon)) return fromIcon;

        // Tenter d'extraire depuis la commande de désinstallation
        string? fromUninstall = ExtractDirFromPathString(uninstall);
        if (!string.IsNullOrEmpty(fromUninstall)) return fromUninstall;

        return location;
    }

    private static string? ExtractDirFromPathString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().Trim('"');
        int commaIdx = s.IndexOf(',');
        if (commaIdx > 0) s = s[..commaIdx].Trim().Trim('"');

        int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            string exePath = s[..(exeIdx + 4)].Trim('"');
            try
            {
                if (File.Exists(exePath))
                {
                    return Path.GetDirectoryName(exePath);
                }
                string? dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    return dir;
                }
            }
            catch { }
        }
        return null;
    }

    private static string? ExtractVersion(string? currentVersion, string name, string? location, string? icon)
    {
        if (!string.IsNullOrWhiteSpace(currentVersion)) return currentVersion;

        // 1. Tenter depuis les métadonnées de l'exécutable
        try
        {
            string? exe = null;
            if (!string.IsNullOrWhiteSpace(icon))
            {
                string s = icon.Trim().Trim('"');
                int comma = s.IndexOf(',');
                if (comma > 0) s = s[..comma].Trim().Trim('"');
                if (File.Exists(s) && s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = s;
            }

            if (exe == null && !string.IsNullOrWhiteSpace(location) && Directory.Exists(location))
            {
                exe = Directory.EnumerateFiles(location, "*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
            }

            if (exe != null && File.Exists(exe))
            {
                var vi = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
                string? v = !string.IsNullOrWhiteSpace(vi.ProductVersion) ? vi.ProductVersion : vi.FileVersion;
                if (!string.IsNullOrWhiteSpace(v)) return v.Trim();
            }
        }
        catch { }

        // 2. Tenter d'extraire depuis le nom de l'application
        var m = VersionFromTextRegex().Match(name);
        if (m.Success && m.Groups.Count > 1)
        {
            return m.Groups[1].Value.Trim();
        }

        return null;
    }

    private static CpuArchitecture DetectPeArchitectureFromIconOrLocation(string? icon, string? location)
    {
        try
        {
            string? exe = null;
            if (!string.IsNullOrWhiteSpace(icon))
            {
                string clean = icon.Trim().Trim('"');
                int comma = clean.IndexOf(',');
                if (comma > 0) clean = clean[..comma].Trim().Trim('"');
                if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(clean))
                    exe = clean;
            }

            if (exe == null && !string.IsNullOrWhiteSpace(location) && Directory.Exists(location))
            {
                exe = Directory.EnumerateFiles(location, "*.exe", SearchOption.TopDirectoryOnly).FirstOrDefault();
            }

            if (exe == null || !File.Exists(exe)) return CpuArchitecture.Unknown;

            using var fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var br = new BinaryReader(fs);
            if (fs.Length < 64 || br.ReadUInt16() != 0x5A4D) return CpuArchitecture.Unknown; // MZ
            fs.Position = 0x3C;
            int peOffset = br.ReadInt32();
            if (peOffset <= 0 || peOffset + 6 >= fs.Length) return CpuArchitecture.Unknown;
            fs.Position = peOffset;
            if (br.ReadUInt32() != 0x00004550) return CpuArchitecture.Unknown; // PE\0\0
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
