using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;

namespace Application.Analysis.Startup;

public interface IStartupManagerService
{
    Task<List<StartupItem>> GetStartupItemsAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default);
    Task<bool> ToggleStartupItemAsync(StartupItem item, bool enable, CancellationToken cancellationToken = default);

    Task<List<BackgroundServiceItem>> GetBackgroundServicesAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default);
    Task<bool> ChangeServiceStartupTypeAsync(BackgroundServiceItem service, ServiceStartupType newType, CancellationToken cancellationToken = default);
    Task<bool> StartServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default);
    Task<bool> StopServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default);

    Task<List<ScheduledTaskItem>> GetScheduledTasksAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default);
    Task<bool> ToggleScheduledTaskAsync(ScheduledTaskItem task, bool enable, CancellationToken cancellationToken = default);
}
