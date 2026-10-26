using Application.Core.Models;

namespace Application.Core;

public interface ISoftwareScanner
{
    /// <summary>Détection en lecture seule. Ne lance jamais de désinstallation.</summary>
    Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct);
}
