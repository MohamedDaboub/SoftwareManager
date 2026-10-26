using System.Diagnostics;
using System.Security;
using System.Text.Json;
using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Détecte les applications Microsoft Store et packages MSIX/AppX de l'utilisateur.
/// Exécution en mode utilisateur standard via PowerShell / Get-AppxPackage sans privilèges élevés.
/// </summary>
public sealed class AppxSoftwareScanner : ISoftwareScanner
{
    private sealed class RawAppx
    {
        public string? Name { get; set; }
        public string? Publisher { get; set; }
        public string? Version { get; set; }
        public string? PackageFullName { get; set; }
        public string? InstallLocation { get; set; }
        public bool? NonRemovable { get; set; }
        public string? Architecture { get; set; }
    }

    public async Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var result = new List<InstalledSoftware>();
        progress?.Report("Recherche des packages Microsoft Store (AppX/MSIX)…");

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"Get-AppxPackage | Select-Object Name, Publisher, Version, PackageFullName, InstallLocation, NonRemovable, Architecture | ConvertTo-Json -Compress\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return result;

            using var regCancellation = ct.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            });

            var output = await process.StandardOutput.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            if (string.IsNullOrWhiteSpace(output)) return result;

            var trimmed = output.Trim();
            List<RawAppx>? items = null;

            if (trimmed.StartsWith("["))
            {
                items = JsonSerializer.Deserialize<List<RawAppx>>(trimmed, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            else if (trimmed.StartsWith("{"))
            {
                var single = JsonSerializer.Deserialize<RawAppx>(trimmed, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (single != null) items = new List<RawAppx> { single };
            }

            if (items == null) return result;

            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.Name) || string.IsNullOrWhiteSpace(item.PackageFullName))
                    continue;

                // Filtrer les frameworks internes purs invisibles dans le menu démarrer si nécessaire,
                // mais les conserver s'ils sont des runtimes identifiables.
                var cleanName = CleanDisplayName(item.Name);
                var isSystem = item.NonRemovable ?? false;
                var arch = ParseArchitecture(item.Architecture);

                var software = new InstalledSoftware
                {
                    Id = $"AppX:{item.PackageFullName}",
                    Name = cleanName,
                    Publisher = CleanPublisher(item.Publisher),
                    DisplayVersion = item.Version,
                    Architecture = arch,
                    InstallationKind = InstallationKind.Appx,
                    InstallLocation = item.InstallLocation,
                    PackageFullName = item.PackageFullName,
                    Source = "Microsoft Store / AppX",
                    IsSystemComponent = isSystem,
                    IsPerUser = true,
                    Confidence = DetectionConfidence.High,
                    DevTool = DevToolClassifier.Classify(cleanName, item.Publisher)
                };

                result.Add(software);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            progress?.Report($"Erreur lors de la détection AppX : {ex.Message}");
        }

        return result;
    }

    private static string CleanDisplayName(string rawName)
    {
        // Enlever les préfixes de type Microsoft.Windows. ou les UUID
        if (rawName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase))
        {
            var shortName = rawName["Microsoft.".Length..];
            if (shortName.Length > 0) return shortName;
        }
        return rawName;
    }

    private static string? CleanPublisher(string? rawPublisher)
    {
        if (string.IsNullOrWhiteSpace(rawPublisher)) return null;
        if (rawPublisher.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
        {
            var parts = rawPublisher.Split(',');
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                    return trimmed[3..];
                if (trimmed.StartsWith("O=", StringComparison.OrdinalIgnoreCase))
                    return trimmed[2..];
            }
        }
        return rawPublisher;
    }

    private static CpuArchitecture ParseArchitecture(string? arch) => arch?.ToLowerInvariant() switch
    {
        "x64" => CpuArchitecture.X64,
        "x86" => CpuArchitecture.X86,
        "arm64" => CpuArchitecture.Arm64,
        _ => CpuArchitecture.Unknown
    };
}
