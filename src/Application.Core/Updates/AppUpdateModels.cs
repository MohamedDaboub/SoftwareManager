namespace Application.Core.Updates;

public enum UpdateChannel
{
    Stable = 0,
    Nightly = 1
}

public sealed record AppReleaseInfo(
    string TagName,
    string Title,
    string NormalizedVersion,
    bool IsPrerelease,
    bool IsNightly,
    DateTimeOffset PublishedAt,
    string ReleaseNotes,
    string HtmlUrl,
    string? DownloadUrl,
    string? AssetFileName,
    long? AssetSizeBytes,
    string? Sha256DownloadUrl,
    bool IsNewer);

public sealed record AppUpdateCheckResult(
    string CurrentVersion,
    UpdateChannel Channel,
    bool UpdateAvailable,
    AppReleaseInfo? LatestRelease,
    DateTimeOffset CheckedAt,
    string? ErrorMessage = null);

public interface IAppUpdateService
{
    Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        UpdateChannel channel,
        string? currentVersionOverride = null,
        CancellationToken ct = default);

    Task<string?> DownloadAndVerifyUpdateAsync(
        AppReleaseInfo release,
        IProgress<double>? progress = null,
        CancellationToken ct = default);

    bool TryLaunchDownloadedUpdate(string downloadedFilePath, out string message);
}
