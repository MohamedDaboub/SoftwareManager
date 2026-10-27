using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Application.Analysis.Packages;

public enum PackageManagerKind
{
    WinGet,
    Scoop,
    Chocolatey
}

public enum PackageOperationType
{
    Install,
    Upgrade,
    Uninstall
}

/// <summary>
/// État de détection et version d'un gestionnaire de paquets officiel.
/// </summary>
public record PackageManagerStatus(
    PackageManagerKind Kind,
    string DisplayName,
    bool IsInstalled,
    string? Version,
    string? ExecutablePath)
{
    public string StatusBadge => IsInstalled ? "Opérationnel" : "Non détecté";
    public string StatusColor => IsInstalled ? "#10B981" : "#6B7280";
    public string VersionFormatted => IsInstalled && !string.IsNullOrWhiteSpace(Version) ? $"v{Version.TrimStart('v', 'V')}" : "Indisponible";
}

/// <summary>
/// Dépôt ou source officielle configurée pour les paquets.
/// </summary>
public record PackageSourceItem(
    PackageManagerKind ManagerKind,
    string Name,
    string Argument,
    bool IsOfficial,
    bool IsExplicit,
    string TrustDescription)
{
    public string ManagerLabel => ManagerKind switch
    {
        PackageManagerKind.WinGet => "WinGet",
        PackageManagerKind.Scoop => "Scoop",
        PackageManagerKind.Chocolatey => "Chocolatey",
        _ => "Autre"
    };

    public string TrustBadge => IsOfficial ? "Source Officielle Recommandée" : "Source Communautaire / Tierce";
    public string TrustColor => IsOfficial ? "#10B981" : "#F59E0B";
}

/// <summary>
/// Logiciel pour lequel une mise à jour officielle a été détectée.
/// </summary>
public class PackageUpdateItem : INotifyPropertyChanged
{
    public required string SoftwareName { get; init; }
    public required string PackageId { get; init; }
    public required PackageManagerKind ManagerKind { get; init; }
    public required string InstalledVersion { get; init; }
    public required string AvailableVersion { get; init; }
    public required string Source { get; init; }

    private bool _isSelected = true;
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

    private string? _conflictWarning;
    public string? ConflictWarning
    {
        get => _conflictWarning;
        init => _conflictWarning = value;
    }

    public bool HasConflictRisk => !string.IsNullOrEmpty(ConflictWarning);

    private string _statusText = "Prête pour mise à jour";
    public string StatusText
    {
        get => _statusText;
        set
        {
            if (_statusText != value)
            {
                _statusText = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusText)));
            }
        }
    }

    private string _statusColor = "#38BDF8";
    public string StatusColor
    {
        get => _statusColor;
        set
        {
            if (_statusColor != value)
            {
                _statusColor = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusColor)));
            }
        }
    }

    public string ManagerLabel => ManagerKind switch
    {
        PackageManagerKind.WinGet => "WinGet",
        PackageManagerKind.Scoop => "Scoop",
        PackageManagerKind.Chocolatey => "Chocolatey",
        _ => "Inconnu"
    };

    public string VersionTransition => $"{InstalledVersion} ➔ {AvailableVersion}";

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>
/// Résultat d'une recherche dans le catalogue de paquets.
/// </summary>
public record PackageSearchResult(
    string Name,
    string PackageId,
    string LatestVersion,
    PackageManagerKind ManagerKind,
    string Source,
    string? MatchReason,
    bool IsInstalled,
    string? InstalledVersion)
{
    public string ManagerLabel => ManagerKind switch
    {
        PackageManagerKind.WinGet => "WinGet",
        PackageManagerKind.Scoop => "Scoop",
        PackageManagerKind.Chocolatey => "Chocolatey",
        _ => "Inconnu"
    };

    public string InstallStatusText => IsInstalled
        ? (InstalledVersion != null ? $"Déjà installé ({InstalledVersion})" : "Déjà installé")
        : "Disponible à l'installation";

    public string InstallStatusColor => IsInstalled ? "#10B981" : "#94A3B8";
}

/// <summary>
/// Métadonnées détaillées d'un paquet officiel.
/// </summary>
public record PackageDetails(
    string PackageId,
    string Name,
    string Version,
    string? Publisher,
    string? Description,
    string? HomepageUrl,
    string? License,
    string? LicenseUrl,
    IReadOnlyList<string> Tags,
    string? InstallerUrl,
    string? InstallerSha256,
    string? InstallerType,
    bool IsOfficialSource,
    string TrustDescription);

/// <summary>
/// Plan d'action transparent avant toute opération sur les paquets.
/// </summary>
public record PackageOperationPlan(
    string Title,
    PackageManagerKind ManagerKind,
    PackageOperationType Type,
    string FileName,
    string Arguments,
    string PackageId,
    bool RequiresElevation,
    IReadOnlyList<string> PlannedSteps,
    IReadOnlyList<string> SafetyNotes)
{
    public string FullCommandLine => $"{FileName} {Arguments}".Trim();
}

/// <summary>
/// Résultat d'une exécution de commande de gestion de paquets.
/// </summary>
public record PackageExecutionResult(
    bool Success,
    int? ExitCode,
    string Output,
    string? ErrorMessage,
    bool RebootRequired = false,
    bool ElevationDenied = false);
