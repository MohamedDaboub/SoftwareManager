using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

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

public abstract class NotifyModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    public void NotifyPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class StartupItem : NotifyModelBase
{
    private bool _isEnabled = true;
    private StartupImpact _impact = StartupImpact.Unknown;
    private string _impactReason = string.Empty;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public string CommandLine { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public StartupLocationType LocationType { get; set; }
    public bool IsWow6432 { get; set; }
    public string LocationDisplay { get; set; } = string.Empty;

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public StartupImpact Impact
    {
        get => _impact;
        set => SetProperty(ref _impact, value);
    }

    public string ImpactReason
    {
        get => _impactReason;
        set => SetProperty(ref _impactReason, value);
    }

    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
    public bool IsProtected { get; set; }
}

public sealed class BackgroundServiceItem : NotifyModelBase
{
    private ServiceStatus _status = ServiceStatus.Unknown;
    private ServiceStartupType _startupType = ServiceStartupType.Unknown;

    public string ServiceName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string BinaryPath { get; set; } = string.Empty;

    public ServiceStatus Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public ServiceStartupType StartupType
    {
        get => _startupType;
        set => SetProperty(ref _startupType, value);
    }

    public string Account { get; set; } = string.Empty;
    public string Publisher { get; set; } = string.Empty;
    public bool IsThirdParty { get; set; } = true;
    public bool IsProtected { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}

public sealed class ScheduledTaskItem : NotifyModelBase
{
    private ScheduledTaskState _state = ScheduledTaskState.Unknown;
    private bool _isEnabled = true;

    public string TaskName { get; set; } = string.Empty;
    public string TaskPath { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string TriggerDescription { get; set; } = string.Empty;

    public ScheduledTaskState State
    {
        get => _state;
        set => SetProperty(ref _state, value);
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }

    public DateTime? LastRunTime { get; set; }
    public DateTime? NextRunTime { get; set; }
    public bool IsThirdParty { get; set; } = true;
    public bool IsProtected { get; set; }
    public string? LinkedSoftwareId { get; set; }
    public string? LinkedSoftwareName { get; set; }
}
