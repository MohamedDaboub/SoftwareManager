using System.ComponentModel;
using System.IO;

namespace Application.Core.Models;

public enum CpuArchitecture { Unknown, X86, X64, Arm64 }

public enum DetectionConfidence { Low, Medium, High }

public enum InstallationKind
{
    Win32,
    Msi,
    Appx,
    DevTool,
    Winget,
    Chocolatey,
    Scoop,
    Portable,
    Unknown
}

public enum DevToolKind
{
    None, DotNetFramework, DotNetSdk, DotNetRuntime, VisualStudio, VisualStudioBuildTools,
    MSBuild, CMake, Ninja, Gcc, Clang, Python, NodeJs, Java, Git, Rust, Go,
    WindowsSdk, VcRedistributable
}

/// <summary>Logiciel détecté. Les tailles « déclarée » et « mesurée » sont volontairement distinctes ; null = inconnue.</summary>
public sealed record InstalledSoftware : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Publisher { get; init; }
    public string? DisplayVersion { get; init; }
    public DateOnly? InstallDate { get; init; }
    public CpuArchitecture Architecture { get; init; } = CpuArchitecture.Unknown;
    public InstallationKind InstallationKind { get; init; } = InstallationKind.Win32;
    public long? DeclaredSizeBytes { get; init; }
    public long? MeasuredSizeBytes { get; init; }
    public long? CacheSizeBytes { get; init; }
    public long? UserDataSizeBytes { get; init; }
    public DateTime? LastMeasuredDate { get; init; }
    public string? InstallLocation { get; init; }
    public string Source { get; init; } = "";
    public string? DisplayIcon { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string? WindowsInstallerProductCode { get; init; }
    public string? PackageFullName { get; init; }
    public string? PackageId { get; init; }
    public bool IsSystemComponent { get; init; }
    public bool IsPerUser { get; init; }
    public DetectionConfidence Confidence { get; init; } = DetectionConfidence.Low;
    public DevToolKind DevTool { get; init; } = DevToolKind.None;
    private string? _availableVersion;
    public string? AvailableVersion
    {
        get => _availableVersion;
        set
        {
            if (_availableVersion != value)
            {
                _availableVersion = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailableVersion)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasUpdate)));
            }
        }
    }
    public bool? HasUpdate => !string.IsNullOrWhiteSpace(AvailableVersion);

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool HasUninstaller =>
        !string.IsNullOrWhiteSpace(UninstallString) ||
        !string.IsNullOrWhiteSpace(QuietUninstallString) ||
        !string.IsNullOrWhiteSpace(WindowsInstallerProductCode) ||
        !string.IsNullOrWhiteSpace(PackageFullName) ||
        InstallationKind == InstallationKind.Portable;

    /// <summary>Taille mesurée si disponible, sinon déclarée, sinon null (« Taille inconnue »).</summary>
    public long? EstimatedSizeBytes => MeasuredSizeBytes ?? DeclaredSizeBytes;

    /// <summary>Indique si la taille affichée provient d'une mesure réelle sur les fichiers du disque.</summary>
    public bool IsSizeMeasured => MeasuredSizeBytes.HasValue;

    /// <summary>Badge d'origine de la taille ("Mesurée" si mesurée sur le disque, "Déclarée" si registre, ou null si inconnue).</summary>
    public string? SizeOriginBadge => MeasuredSizeBytes.HasValue ? "Mesurée" : (DeclaredSizeBytes.HasValue ? "Déclarée" : null);

    /// <summary>Total de l'espace associé (mesuré + cache + données locales).</summary>
    public long? TotalEstimatedSpaceBytes
    {
        get
        {
            if (EstimatedSizeBytes is null && CacheSizeBytes is null && UserDataSizeBytes is null)
                return null;
            return (EstimatedSizeBytes ?? 0) + (CacheSizeBytes ?? 0) + (UserDataSizeBytes ?? 0);
        }
    }

    /// <summary>
    /// Indique si cette entrée est orpheline (ex: fichier désinstalleur manquant ou lecteur cible absent/non connecté).
    /// </summary>
    public bool IsOrphanEntry
    {
        get
        {
            if (InstallationKind == InstallationKind.Appx || DevTool != DevToolKind.None)
                return false;

            // Vérifier si le lecteur cible (ex: D:\) existe sur le PC
            string? target = InstallLocation ?? ExtractExeFromUninstallString(UninstallString);
            if (!string.IsNullOrWhiteSpace(target) && target.Length >= 2 && target[1] == ':')
            {
                char driveLetter = char.ToUpperInvariant(target[0]);
                try
                {
                    if (!Directory.Exists($"{driveLetter}:\\"))
                        return true;
                }
                catch { return true; }
            }

            // Pour un logiciel Win32 standard avec commande de désinstallation pointant vers un .exe manquant
            if (InstallationKind == InstallationKind.Win32 && !string.IsNullOrWhiteSpace(UninstallString))
            {
                string? exe = ExtractExeFromUninstallString(UninstallString);
                if (!string.IsNullOrWhiteSpace(exe))
                {
                    try
                    {
                        if (!File.Exists(exe))
                            return true;
                    }
                    catch { }
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Raison précise expliquant pourquoi l'entrée est orpheline.
    /// </summary>
    public string? OrphanReason
    {
        get
        {
            string? target = InstallLocation ?? ExtractExeFromUninstallString(UninstallString);
            if (!string.IsNullOrWhiteSpace(target) && target.Length >= 2 && target[1] == ':')
            {
                char driveLetter = char.ToUpperInvariant(target[0]);
                try
                {
                    if (!Directory.Exists($"{driveLetter}:\\"))
                        return $"Lecteur {driveLetter}:\\ absent du système (partition ou disque non connecté)";
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(UninstallString))
            {
                string? exe = ExtractExeFromUninstallString(UninstallString);
                if (!string.IsNullOrWhiteSpace(exe) && !File.Exists(exe))
                {
                    return $"Fichier désinstalleur introuvable ({Path.GetFileName(exe)})";
                }
            }

            return "Désinstalleur ou fichiers introuvables";
        }
    }

    private static string? ExtractExeFromUninstallString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().Trim('"');
        int commaIdx = s.IndexOf(',');
        if (commaIdx > 0) s = s[..commaIdx].Trim().Trim('"');

        int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            return s[..(exeIdx + 4)].Trim('"');
        }
        return null;
    }
}
