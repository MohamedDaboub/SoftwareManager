using System;
using System.Collections.Generic;

namespace Application.Analysis.Health;

public enum RestartManagerAppType
{
    Unknown = 0,
    MainWindow = 1,
    OtherWindow = 2,
    Service = 3,
    Explorer = 4,
    Console = 5,
    Critical = 1000
}

public sealed class LockingProcessInfo
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public RestartManagerAppType ApplicationType { get; set; } = RestartManagerAppType.Unknown;
    public DateTime? StartTime { get; set; }
    public string MainWindowTitle { get; set; } = string.Empty;
    public bool HasWindow { get; set; }
    public bool IsProtected { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}

public sealed class FileLockDiagnostic
{
    public string TargetPath { get; set; } = string.Empty;
    public bool IsLocked { get; set; }
    public List<LockingProcessInfo> LockingProcesses { get; set; } = new();
    public string DiagnosticMessage { get; set; } = string.Empty;
}

public sealed class SoftwareProcessFootprint
{
    public int ProcessId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public long WorkingSetBytes { get; set; }
    public long PrivateMemoryBytes { get; set; }
    public int ThreadCount { get; set; }
    public DateTime? StartTime { get; set; }
    public string MainWindowTitle { get; set; } = string.Empty;
    public bool HasVisibleWindow { get; set; }
    public bool IsGhostProcess { get; set; }
    public string? GhostReason { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}

public sealed class SoftwareAggregatedFootprint
{
    public string SoftwareId { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string InstallLocation { get; set; } = string.Empty;
    public List<SoftwareProcessFootprint> Processes { get; set; } = new();
    public long TotalWorkingSetBytes { get; set; }
    public long TotalPrivateMemoryBytes { get; set; }
    public int ActiveProcessCount => Processes.Count;
    public int GhostProcessCount => Processes.FindAll(p => p.IsGhostProcess).Count;
    public bool HasGhostProcesses => GhostProcessCount > 0;
}

public sealed class SoftwareCrashEvent
{
    public int EventId { get; set; }
    public DateTime Timestamp { get; set; }
    public string ApplicationName { get; set; } = string.Empty;
    public string ApplicationPath { get; set; } = string.Empty;
    public string FaultingModuleName { get; set; } = string.Empty;
    public string ExceptionCode { get; set; } = string.Empty;
    public string FaultOffset { get; set; } = string.Empty;
    public string RawMessage { get; set; } = string.Empty;
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}

public sealed class SoftwareStabilityReport
{
    public string SoftwareId { get; set; } = string.Empty;
    public string SoftwareName { get; set; } = string.Empty;
    public int StabilityScore { get; set; } = 100; // 0 à 100
    public string StabilityVerdict { get; set; } = "Excellente";
    public int RecentCrashesCount { get; set; }
    public List<SoftwareCrashEvent> CrashHistory { get; set; } = new();
    public SoftwareAggregatedFootprint? ActiveFootprint { get; set; }
    public string DiagnosticSummary { get; set; } = string.Empty;
    public List<string> Recommendations { get; set; } = new();
}
