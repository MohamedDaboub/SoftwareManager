using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;

namespace Application.Analysis.Health;

public interface IApplicationHealthService
{
    Task<FileLockDiagnostic> DiagnoseLocksAsync(string path, IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default);
    Task<bool> CloseLockingProcessAsync(int processId, bool force = false, CancellationToken cancellationToken = default);

    Task<List<SoftwareAggregatedFootprint>> GetSoftwareFootprintsAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, CancellationToken cancellationToken = default);
    Task<bool> TerminateGhostProcessAsync(int processId, CancellationToken cancellationToken = default);

    Task<List<SoftwareCrashEvent>> GetRecentCrashHistoryAsync(IReadOnlyList<InstalledSoftware>? softwareList = null, int days = 14, CancellationToken cancellationToken = default);
    Task<SoftwareStabilityReport> GenerateStabilityReportAsync(InstalledSoftware software, CancellationToken cancellationToken = default);
}
