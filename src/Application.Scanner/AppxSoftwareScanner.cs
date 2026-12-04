using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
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
        public bool? IsFramework { get; set; }
        public bool? IsResourcePackage { get; set; }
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
                Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"[Console]::OutputEncoding=[System.Text.Encoding]::UTF8; Get-AppxPackage | Select-Object Name, Publisher, Version, PackageFullName, InstallLocation, NonRemovable, IsFramework, IsResourcePackage, Architecture | ConvertTo-Json -Compress\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return result;

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            using var regCancellation = cts.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            });

            var outTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = process.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(cts.Token)).ConfigureAwait(false);
            var output = await outTask;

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

                // Ignorer les paquets de ressources purement linguistiques
                if (item.IsResourcePackage == true)
                    continue;

                var manifestInfo = ReadManifestDisplayAndIcon(item.InstallLocation);
                var cleanName = !string.IsNullOrWhiteSpace(manifestInfo.DisplayName)
                    ? manifestInfo.DisplayName
                    : CleanDisplayName(item.Name);

                var isSystem = (item.NonRemovable ?? false) || (item.IsFramework ?? false);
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
                    DisplayIcon = manifestInfo.IconPath,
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

    private static (string? DisplayName, string? IconPath) ReadManifestDisplayAndIcon(string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(installLocation)) return (null, null);
        try
        {
            string manifestPath = Path.Combine(installLocation, "AppxManifest.xml");
            if (!File.Exists(manifestPath)) return (null, null);

            var doc = XDocument.Load(manifestPath);
            var props = doc.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
            if (props == null) return (null, null);

            string? dispName = props.Elements().FirstOrDefault(e => e.Name.LocalName == "DisplayName")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(dispName) && dispName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                dispName = null;

            string? logoRel = props.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value?.Trim();
            string? resolvedIcon = null;
            if (!string.IsNullOrWhiteSpace(logoRel))
            {
                string direct = Path.Combine(installLocation, logoRel.Replace('/', '\\'));
                if (File.Exists(direct))
                    resolvedIcon = direct;
                else
                {
                    // Chercher variante scaled (ex: Assets\Logo.scale-100.png ou Logo.png)
                    string? logoDir = Path.GetDirectoryName(direct);
                    string stem = Path.GetFileNameWithoutExtension(direct);
                    string ext = Path.GetExtension(direct);
                    if (!string.IsNullOrWhiteSpace(logoDir) && Directory.Exists(logoDir))
                    {
                        resolvedIcon = Directory.EnumerateFiles(logoDir, $"{stem}*{ext}", SearchOption.TopDirectoryOnly)
                            .FirstOrDefault();
                    }
                }
            }

            return (dispName, resolvedIcon);
        }
        catch
        {
            return (null, null);
        }
    }

    private static string CleanDisplayName(string rawName)
    {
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
                if (trimmed.StartsWith("O=", StringComparison.OrdinalIgnoreCase))
                    return trimmed[2..];
            }
            foreach (var part in parts)
            {
                var trimmed = part.Trim();
                if (trimmed.StartsWith("CN=", StringComparison.OrdinalIgnoreCase))
                    return trimmed[3..];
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
