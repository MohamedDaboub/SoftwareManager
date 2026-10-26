namespace Application.Uninstaller;

public enum OperationKind
{
    RunUninstaller,
    OpenVisualStudioInstaller,
    RemoveAppxPackage,
    RunPackageManager,
    DeletePortableFolder
}

public sealed record UninstallOperation(
    string ItemId, string DisplayName, string? Publisher, OperationKind Kind,
    string FileName, string Arguments, string Summary, long? EstimatedSizeBytes,
    string? TargetFolderPath = null);

public sealed record SkippedItem(string ItemId, string DisplayName, string Reason);

public sealed record UninstallPlan(bool DryRun, IReadOnlyList<UninstallOperation> Operations, IReadOnlyList<SkippedItem> Skipped);

public enum OperationStatus
{
    Simulated, DeclinedByUser, Succeeded, SucceededRebootRequired, Failed, ElevationDenied, LaunchFailed, Cancelled
}

public sealed record OperationResult(UninstallOperation Operation, OperationStatus Status, int? ExitCode, string Message);

public sealed record ProcessRunResult(bool Started, int? ExitCode, string? Error, bool ElevationDenied = false);

public interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(string fileName, string arguments, bool waitForExit, CancellationToken ct);
}

public interface IConfirmationService
{
    /// <summary>Affiche le récapitulatif de l'opération et renvoie true uniquement sur accord explicite.</summary>
    Task<bool> ConfirmAsync(UninstallOperation operation, CancellationToken ct);
}
