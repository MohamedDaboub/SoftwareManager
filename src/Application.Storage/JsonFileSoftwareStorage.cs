using System.Text.Json;

namespace Application.Storage;

/// <summary>
/// Stockage persistant structuré sous format JSON avec écritures atomiques sécurisées.
/// Stocke l'historique des scans, les journaux de désinstallation, la configuration et le cache des tailles mesurées.
/// </summary>
public sealed class JsonFileSoftwareStorage : ISoftwareStorage
{
    private readonly string _storageDir;
    private readonly string _settingsPath;
    private readonly string _historyPath;
    private readonly string _logsPath;
    private readonly string _sizeCachePath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public JsonFileSoftwareStorage(string? customBaseDir = null)
    {
        _storageDir = customBaseDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SoftwareManager");

        Directory.CreateDirectory(_storageDir);

        _settingsPath = Path.Combine(_storageDir, "settings.json");
        _historyPath = Path.Combine(_storageDir, "scan_history.json");
        _logsPath = Path.Combine(_storageDir, "uninstall_logs.json");
        _sizeCachePath = Path.Combine(_storageDir, "sizes_cache.json");
    }

    public async Task<AppSettings> LoadSettingsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_settingsPath)) return new AppSettings();
            var json = await File.ReadAllTextAsync(_settingsPath, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return new AppSettings();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await AtomicWriteAsync(_settingsPath, JsonSerializer.Serialize(settings, JsonOptions), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<IReadOnlyList<ScanHistoryRecord>> GetScanHistoryAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadHistoryUnlockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<List<ScanHistoryRecord>> ReadHistoryUnlockedAsync(CancellationToken ct)
    {
        if (!File.Exists(_historyPath)) return new List<ScanHistoryRecord>();
        try
        {
            var json = await File.ReadAllTextAsync(_historyPath, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<ScanHistoryRecord>>(json, JsonOptions) ?? new List<ScanHistoryRecord>();
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return new List<ScanHistoryRecord>();
        }
    }

    public async Task AddScanHistoryAsync(ScanHistoryRecord record, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = await ReadHistoryUnlockedAsync(ct).ConfigureAwait(false);
            list.Add(record);
            if (list.Count > 100) list.RemoveAt(0); // Limiter à 100 entrées d'historique
            await AtomicWriteAsync(_historyPath, JsonSerializer.Serialize(list, JsonOptions), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<IReadOnlyList<UninstallLogRecord>> GetUninstallLogsAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ReadLogsUnlockedAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task<List<UninstallLogRecord>> ReadLogsUnlockedAsync(CancellationToken ct)
    {
        if (!File.Exists(_logsPath)) return new List<UninstallLogRecord>();
        try
        {
            var json = await File.ReadAllTextAsync(_logsPath, ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<List<UninstallLogRecord>>(json, JsonOptions) ?? new List<UninstallLogRecord>();
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return new List<UninstallLogRecord>();
        }
    }

    public async Task AddUninstallLogAsync(UninstallLogRecord record, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = await ReadLogsUnlockedAsync(ct).ConfigureAwait(false);
            list.Add(record);
            await AtomicWriteAsync(_logsPath, JsonSerializer.Serialize(list, JsonOptions), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private sealed class CachedSizeEntry
    {
        public string Key { get; set; } = "";
        public long SizeBytes { get; set; }
        public DateTime MeasuredAt { get; set; }
    }

    public async Task CacheMeasuredSizesAsync(Dictionary<string, (long SizeBytes, DateTime MeasuredAt)> sizeMap, CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var list = sizeMap.Select(kv => new CachedSizeEntry
            {
                Key = kv.Key,
                SizeBytes = kv.Value.SizeBytes,
                MeasuredAt = kv.Value.MeasuredAt
            }).ToList();

            await AtomicWriteAsync(_sizeCachePath, JsonSerializer.Serialize(list, JsonOptions), ct).ConfigureAwait(false);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task<Dictionary<string, (long SizeBytes, DateTime MeasuredAt)>> LoadMeasuredSizesCacheAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var result = new Dictionary<string, (long SizeBytes, DateTime MeasuredAt)>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(_sizeCachePath)) return result;

            try
            {
                var json = await File.ReadAllTextAsync(_sizeCachePath, ct).ConfigureAwait(false);
                var list = JsonSerializer.Deserialize<List<CachedSizeEntry>>(json, JsonOptions);
                if (list != null)
                {
                    foreach (var item in list)
                    {
                        result[item.Key] = (item.SizeBytes, item.MeasuredAt);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }

            return result;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private static async Task AtomicWriteAsync(string targetPath, string content, CancellationToken ct)
    {
        var tempPath = targetPath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllTextAsync(tempPath, content, ct);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
