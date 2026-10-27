using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace Application.Analysis.Recovery;

public interface IRecoveryService
{
    Task<RegistryBackupResult> BackupRegistryKeyAsync(string keyPath);
    Task<bool> RestoreRegistryBackupAsync(string backupFilePath);
    Task RecordOperationAsync(RecoveryOperationRecord record);
    Task<IReadOnlyList<RecoveryOperationRecord>> GetRecoveryHistoryAsync();
    Task ClearHistoryAsync();
}

public sealed class RecoveryService : IRecoveryService
{
    private readonly string _backupsDirectory;
    private readonly string _historyFilePath;
    private readonly object _syncLock = new();

    public RecoveryService(string? customBaseDir = null)
    {
        var baseDir = customBaseDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SoftwareManager");

        _backupsDirectory = Path.Combine(baseDir, "Backups", "Registry");
        _historyFilePath = Path.Combine(baseDir, "RecoveryLogs.json");

        Directory.CreateDirectory(_backupsDirectory);
    }

    public async Task<RegistryBackupResult> BackupRegistryKeyAsync(string keyPath)
    {
        if (string.IsNullOrWhiteSpace(keyPath))
        {
            return new RegistryBackupResult(false, null, keyPath, "Chemin de clé registre vide.");
        }

        try
        {
            Directory.CreateDirectory(_backupsDirectory);
            string sanitized = string.Join("_", keyPath.Split(Path.GetInvalidFileNameChars()))
                .Replace('\\', '_')
                .Replace('/', '_')
                .Trim('_');

            if (sanitized.Length > 60)
            {
                sanitized = sanitized[..60];
            }

            string fileName = $"Backup_{sanitized}_{DateTime.Now:yyyyMMdd_HHmmss}.reg";
            string filePath = Path.Combine(_backupsDirectory, fileName);

            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = $"export \"{keyPath}\" \"{filePath}\" /y",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                return new RegistryBackupResult(false, null, keyPath, "Impossible de démarrer reg.exe.");
            }

            await process.WaitForExitAsync();

            if (process.ExitCode == 0 && File.Exists(filePath))
            {
                return new RegistryBackupResult(true, filePath, keyPath, null);
            }

            string err = await process.StandardError.ReadToEndAsync();
            return new RegistryBackupResult(false, null, keyPath, string.IsNullOrWhiteSpace(err) ? "Échec de l'exportation." : err.Trim());
        }
        catch (Exception ex)
        {
            return new RegistryBackupResult(false, null, keyPath, ex.Message);
        }
    }

    public async Task<bool> RestoreRegistryBackupAsync(string backupFilePath)
    {
        if (!File.Exists(backupFilePath))
        {
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "reg.exe",
                Arguments = $"import \"{backupFilePath}\"",
                UseShellExecute = true, // Nécessite élévation si HKLM
                Verb = "runas"
            };

            using var process = Process.Start(psi);
            if (process == null) return false;

            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task RecordOperationAsync(RecoveryOperationRecord record)
    {
        var records = (await GetRecoveryHistoryAsync()).ToList();
        records.Insert(0, record);

        // Limiter à 500 enregistrements récents
        if (records.Count > 500)
        {
            records = records.Take(500).ToList();
        }

        await SaveRecordsAsync(records);
    }

    public async Task<IReadOnlyList<RecoveryOperationRecord>> GetRecoveryHistoryAsync()
    {
        if (!File.Exists(_historyFilePath))
        {
            return Array.Empty<RecoveryOperationRecord>();
        }

        try
        {
            string json;
            lock (_syncLock)
            {
                json = File.ReadAllText(_historyFilePath);
            }

            var records = JsonSerializer.Deserialize<List<RecoveryOperationRecord>>(json);
            return records ?? (IReadOnlyList<RecoveryOperationRecord>)Array.Empty<RecoveryOperationRecord>();
        }
        catch
        {
            return Array.Empty<RecoveryOperationRecord>();
        }
    }

    public Task ClearHistoryAsync()
    {
        lock (_syncLock)
        {
            if (File.Exists(_historyFilePath))
            {
                File.Delete(_historyFilePath);
            }
        }
        return Task.CompletedTask;
    }

    private async Task SaveRecordsAsync(List<RecoveryOperationRecord> records)
    {
        var options = new JsonSerializerOptions { WriteIndented = true };
        string json = JsonSerializer.Serialize(records, options);

        await Task.Run(() =>
        {
            lock (_syncLock)
            {
                File.WriteAllText(_historyFilePath, json);
            }
        });
    }
}
