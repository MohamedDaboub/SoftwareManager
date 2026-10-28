using System;

namespace Application.Analysis.Startup;

public enum StartupLocationType
{
    RegistryCurrentUserRun,
    RegistryCurrentUserRunOnce,
    RegistryLocalMachineRun,
    RegistryLocalMachineRunOnce,
    StartupFolderUser,
    StartupFolderCommon
}

public enum StartupImpact
{
    Low,
    Medium,
    High,
    Unknown
}

public enum ServiceStatus
{
    Running,
    Stopped,
    Paused,
    Unknown
}

public enum ServiceStartupType
{
    Automatic,
    Manual,
    Disabled,
    Unknown
}

public enum ScheduledTaskState
{
    Ready,
    Running,
    Disabled,
    Unknown
}

public sealed class StartupItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string CommandLine { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public StartupLocationType LocationType { get; set; }
    public string LocationDisplay { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public StartupImpact Impact { get; set; } = StartupImpact.Unknown;
    public string ImpactReason { get; set; } = string.Empty;
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
    public bool IsProtected { get; set; }
}

public sealed class BackgroundServiceItem
{
    public string ServiceName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BinaryPath { get; set; } = string.Empty;
    public ServiceStatus Status { get; set; } = ServiceStatus.Unknown;
    public ServiceStartupType StartupType { get; set; } = ServiceStartupType.Unknown;
    public string Account { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public bool IsThirdParty { get; set; } = true;
    public bool IsProtected { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}

public sealed class ScheduledTaskItem
{
    public string TaskName { get; set; } = string.Empty;
    public string TaskPath { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string TriggerDescription { get; set; } = string.Empty;
    public ScheduledTaskState State { get; set; } = ScheduledTaskState.Unknown;
    public bool IsEnabled { get; set; } = true;
    public DateTime? LastRunTime { get; set; }
    public DateTime? NextRunTime { get; set; }
    public bool IsThirdParty { get; set; } = true;
    public bool IsProtected { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}
