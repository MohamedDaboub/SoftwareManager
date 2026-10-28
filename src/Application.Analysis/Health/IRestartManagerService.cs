using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Application.Analysis.Health;

public interface IRestartManagerService
{
    Task<List<LockingProcessInfo>> FindLockingProcessesAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default);
    Task<bool> CloseProcessGracefullyAsync(int processId, int timeoutMs = 3000, CancellationToken cancellationToken = default);
    Task<bool> KillProcessAsync(int processId, CancellationToken cancellationToken = default);
    bool IsProtectedProcess(int processId, string? processName = null);
}
