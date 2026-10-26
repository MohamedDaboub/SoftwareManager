using System.Diagnostics;
using System.Text.RegularExpressions;
using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Détecte les paquets gérés via Winget, Chocolatey et Scoop.
/// Permet notamment de récupérer l'identifiant exact du paquet et les mises à jour disponibles.
/// </summary>
public sealed class PackageManagerScanner : ISoftwareScanner
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);

    public async Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var list = new List<InstalledSoftware>();

        // 1. Winget
        progress?.Report("Interrogation du catalogue Winget…");
        await ScanWingetAsync(list, ct);

        // 2. Chocolatey
        progress?.Report("Interrogation des paquets Chocolatey…");
        await ScanChocolateyAsync(list, ct);

        // 3. Scoop
        progress?.Report("Interrogation des applications Scoop…");
        await ScanScoopAsync(list, ct);

        return list;
    }

    private static async Task ScanWingetAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        try
        {
            var output = await RunCliAsync("winget.exe", "list --accept-source-agreements", ct);
            if (string.IsNullOrWhiteSpace(output)) return;

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int headerIdx = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("---") || lines[i].Contains("------"))
                {
                    headerIdx = i;
                    break;
                }
            }

            if (headerIdx < 0 || headerIdx + 1 >= lines.Length) return;

            for (int i = headerIdx + 1; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.StartsWith("<entrées", StringComparison.OrdinalIgnoreCase)) continue;

                // Format typique winget list:
                // Nom                                 ID                             Version     Disponible Source
                // Audacity 3.1.2                      Audacity.Audacity              3.1.2       4.0.1      winget
                // On extrait par colonnes ou découpage intelligent
                var tokens = Regex.Split(line.Trim(), @"\s{2,}");
                if (tokens.Length >= 2)
                {
                    var name = tokens[0].Trim();
                    var id = tokens[1].Trim();
                    string? version = tokens.Length >= 3 ? tokens[2].Trim() : null;
                    string? available = null;

                    if (tokens.Length >= 4)
                    {
                        var col3 = tokens[3].Trim();
                        if (col3 != "winget" && col3 != "msstore")
                        {
                            available = col3;
                        }
                    }

                    // Ignorer les identifiants internes Windows ARP s'ils ne sont pas de vrais paquets winget
                    if (id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string? wingetLoc = FindStandardLocation(name);

                    list.Add(new InstalledSoftware
                    {
                        Id = $"Winget:{id}",
                        Name = name,
                        DisplayVersion = version,
                        AvailableVersion = available,
                        PackageId = id,
                        InstallLocation = wingetLoc,
                        InstallationKind = InstallationKind.Winget,
                        Source = "Winget",
                        Confidence = DetectionConfidence.High,
                        DevTool = DevToolClassifier.Classify(name, null)
                    });
                }
            }
        }
        catch { }
    }

    private static string? FindStandardLocation(string name)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
        };

        foreach (var r in roots)
        {
            if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;
            var path = Path.Combine(r, name);
            if (Directory.Exists(path)) return path;
        }

        return null;
    }

    private static async Task ScanChocolateyAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        try
        {
            var output = await RunCliAsync("choco.exe", "list --local-only --limit-output", ct);
            if (string.IsNullOrWhiteSpace(output)) return;

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                // Format: id|version
                var parts = line.Split('|');
                if (parts.Length >= 2)
                {
                    var id = parts[0].Trim();
                    var ver = parts[1].Trim();
                    if (string.IsNullOrEmpty(id) || id.Equals("chocolatey", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string chocoDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "chocolatey", "lib", id);
                    string? chocoLoc = Directory.Exists(chocoDir) ? chocoDir : null;

                    list.Add(new InstalledSoftware
                    {
                        Id = $"Choco:{id}",
                        Name = id,
                        DisplayVersion = ver,
                        PackageId = id,
                        InstallLocation = chocoLoc,
                        InstallationKind = InstallationKind.Chocolatey,
                        Source = "Chocolatey",
                        Confidence = DetectionConfidence.High,
                        DevTool = DevToolClassifier.Classify(id, null)
                    });
                }
            }
        }
        catch { }
    }

    private static async Task ScanScoopAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        try
        {
            var output = await RunCliAsync("scoop.cmd", "list", ct);
            if (string.IsNullOrWhiteSpace(output)) return;

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int startIdx = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("---") || lines[i].Contains("------"))
                {
                    startIdx = i + 1;
                    break;
                }
            }

            if (startIdx < 0) return;

            for (int i = startIdx; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;

                var parts = Regex.Split(line, @"\s+");
                if (parts.Length >= 2)
                {
                    var name = parts[0];
                    var ver = parts[1];

                    string userScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps", name);
                    string globalScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "scoop", "apps", name);
                    string? scoopLoc = Directory.Exists(userScoop) ? userScoop : (Directory.Exists(globalScoop) ? globalScoop : null);

                    list.Add(new InstalledSoftware
                    {
                        Id = $"Scoop:{name}",
                        Name = name,
                        DisplayVersion = ver,
                        PackageId = name,
                        InstallLocation = scoopLoc,
                        InstallationKind = InstallationKind.Scoop,
                        Source = "Scoop",
                        Confidence = DetectionConfidence.High,
                        DevTool = DevToolClassifier.Classify(name, null)
                    });
                }
            }
        }
        catch { }
    }

    private static async Task<string?> RunCliAsync(string fileName, string args, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(CommandTimeout);

            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
                StandardErrorEncoding = System.Text.Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            var stdout = await process.StandardOutput.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            return stdout;
        }
        catch
        {
            return null;
        }
    }
}
