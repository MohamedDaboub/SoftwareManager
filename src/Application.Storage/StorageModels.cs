using Application.Core.Models;

namespace Application.Storage;

public sealed record ScanHistoryRecord
{
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public int SoftwareCount { get; init; }
    public long TotalEstimatedBytes { get; init; }
    public int DevToolCount { get; init; }
}

public sealed record UninstallLogRecord
{
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public required string SoftwareId { get; init; }
    public required string SoftwareName { get; init; }
    public string? Publisher { get; init; }
    public string? Version { get; init; }
    public string Status { get; init; } = "";
    public int? ExitCode { get; init; }
    public string Message { get; init; } = "";
    public long? FreedBytes { get; init; }
}

public sealed class AppSettings
{
    public string Language { get; set; } = "fr";
    public string UpdateChannel { get; set; } = "Stable";
    public bool AutoCheckAppUpdates { get; set; } = true;
    public bool DarkMode { get; set; } = true;
    public bool AutoCalculateSizeOnSelection { get; set; } = false;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public bool ConfirmSensitiveActions { get; set; } = true;
    public string DefaultExportDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    // Configuration Assistant IA
    public string AiProvider { get; set; } = "Offline";
    public string AiApiKey { get; set; } = "";
    public string AiEndpointUrl { get; set; } = "";
    public string AiModelName { get; set; } = "";

    // Configuration Sécurité & Réputation (VirusTotal)
    public string VirusTotalApiKey { get; set; } = "";
    public bool VirusTotalConsentGiven { get; set; } = false;
    public bool VirusTotalAutoCheck { get; set; } = false;
}
