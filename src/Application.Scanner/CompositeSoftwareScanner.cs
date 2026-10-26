using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Moteur de détection composite orchestrant toutes les sources (Registre, AppX, Outils Dev, Gestionnaires de paquets, Portables).
/// Effectue l'agrégation et le dédoublonnage intelligent.
/// </summary>
public sealed class CompositeSoftwareScanner : ISoftwareScanner
{
    private readonly IReadOnlyList<ISoftwareScanner> _scanners;

    public CompositeSoftwareScanner() : this(null)
    {
    }

    public CompositeSoftwareScanner(IEnumerable<ISoftwareScanner>? scanners)
    {
        _scanners = scanners?.ToList() ?? new List<ISoftwareScanner>
        {
            new RegistrySoftwareScanner(),
            new AppxSoftwareScanner(),
            new DevToolsScanner(),
            new PackageManagerScanner(),
            new PortableSoftwareScanner()
        };
    }

    public async Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var allDiscovered = new List<InstalledSoftware>();

        foreach (var scanner in _scanners)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var items = await scanner.ScanAsync(progress, ct);
                allDiscovered.AddRange(items);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                progress?.Report($"Avertissement scanner ({scanner.GetType().Name}) : {ex.Message}");
            }
        }

        progress?.Report("Dédoublonnage et consolidation des logiciels détectés…");
        var consolidated = SoftwareDeduplicator.Merge(allDiscovered);

        progress?.Report($"{consolidated.Count} logiciels et composants consolidés.");
        return consolidated;
    }
}
