using Application.Core.Models;

namespace Application.Storage;

public interface ISoftwareStorage
{
    Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default);
    Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default);

    Task<IReadOnlyList<ScanHistoryRecord>> GetScanHistoryAsync(CancellationToken ct = default);
    Task AddScanHistoryAsync(ScanHistoryRecord record, CancellationToken ct = default);

    Task<IReadOnlyList<UninstallLogRecord>> GetUninstallLogsAsync(CancellationToken ct = default);
    Task AddUninstallLogAsync(UninstallLogRecord record, CancellationToken ct = default);

    Task CacheMeasuredSizesAsync(Dictionary<string, (long SizeBytes, DateTime MeasuredAt)> sizeMap, CancellationToken ct = default);
    Task<Dictionary<string, (long SizeBytes, DateTime MeasuredAt)>> LoadMeasuredSizesCacheAsync(CancellationToken ct = default);
}
