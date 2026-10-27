using System;

namespace Application.Analysis.Recovery;

public enum RecoveryOperationKind
{
    Uninstall,
    OrphanRegistryClean,
    ResidualsClean,
    DevCacheClean,
    PackageUpgrade
}

/// <summary>
/// Enregistrement d'une opération pour l'historique de récupération et le retour arrière.
/// </summary>
public record RecoveryOperationRecord(
    string Id,
    DateTime Timestamp,
    RecoveryOperationKind OperationKind,
    string TargetName,
    string TargetDetails,
    string? BackupFilePath,
    bool IsReversible,
    string? ReinstallCommand,
    string? OfficialWebsiteUrl,
    string RecoveryInstructions,
    string SafetyNotice)
{
    public string OperationBadge => OperationKind switch
    {
        RecoveryOperationKind.Uninstall => "Désinstallation",
        RecoveryOperationKind.OrphanRegistryClean => "Nettoyage Registre Orphelin",
        RecoveryOperationKind.ResidualsClean => "Nettoyage Résidus",
        RecoveryOperationKind.DevCacheClean => "Purge de Caches",
        RecoveryOperationKind.PackageUpgrade => "Mise à Jour Paquet",
        _ => "Opération"
    };

    public string OperationColor => OperationKind switch
    {
        RecoveryOperationKind.Uninstall => "#EF4444",           // Rouge
        RecoveryOperationKind.OrphanRegistryClean => "#38BDF8", // Bleu ciel
        RecoveryOperationKind.ResidualsClean => "#F59E0B",      // Ambre
        RecoveryOperationKind.DevCacheClean => "#8B5CF6",       // Violet
        RecoveryOperationKind.PackageUpgrade => "#10B981",      // Vert
        _ => "#94A3B8"
    };

    public string ReversibilityBadge => IsReversible 
        ? "Réversible (Sauvegarde disponible)" 
        : "Irréversible (Fichiers supprimés définitivement)";

    public string ReversibilityColor => IsReversible ? "#10B981" : "#F59E0B";

    public bool HasBackupFile => !string.IsNullOrWhiteSpace(BackupFilePath) && System.IO.File.Exists(BackupFilePath);
    public bool HasReinstallCommand => !string.IsNullOrWhiteSpace(ReinstallCommand);
}

/// <summary>
/// Résultat de la sauvegarde automatique d'une clé de registre avant modification.
/// </summary>
public record RegistryBackupResult(
    bool Success,
    string? BackupFilePath,
    string KeyPath,
    string? ErrorMessage);
