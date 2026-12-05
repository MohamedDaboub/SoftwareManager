using System.Diagnostics;
using System.Text;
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

    private static string ResolveWingetPath()
    {
        var localApp = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        return File.Exists(localApp) ? localApp : "winget.exe";
    }

    private static string ResolveChocoPath()
    {
        var choco = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "chocolatey", "bin", "choco.exe");
        return File.Exists(choco) ? choco : "choco.exe";
    }

    private static string ResolveScoopPath()
    {
        var userScoop = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "scoop", "shims", "scoop.cmd");
        return File.Exists(userScoop) ? userScoop : "scoop.cmd";
    }

    private static async Task ScanWingetAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        try
        {
            var output = await RunCliAsync(ResolveWingetPath(), "list --accept-source-agreements", ct);
            if (string.IsNullOrWhiteSpace(output)) return;

            list.AddRange(ParseWingetListOutput(output, probeLocalDisk: true));
        }
        catch { }
    }

    public static IReadOnlyList<InstalledSoftware> ParseWingetListOutput(string output, bool probeLocalDisk = false)
    {
        var list = new List<InstalledSoftware>();
        if (string.IsNullOrWhiteSpace(output)) return list;

        var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        int dashIdx = -1;

        for (int i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (trimmed.StartsWith("---", StringComparison.Ordinal) && trimmed.Contains("------", StringComparison.Ordinal))
            {
                dashIdx = i;
                break;
            }
        }

        if (dashIdx < 0 || dashIdx + 1 >= lines.Length) return list;

        // Déterminer les offsets de colonnes depuis la ligne d'en-tête juste avant "---"
        var colStarts = dashIdx > 0 ? DetectHeaderColumns(lines[dashIdx - 1]) : null;

        for (int i = dashIdx + 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) continue;
            var trimmed = line.Trim();
            if (trimmed.StartsWith("<", StringComparison.Ordinal) || trimmed.EndsWith("...", StringComparison.Ordinal))
                continue;

            string name = "";
            string id = "";
            string? version = null;
            string? available = null;

            if (colStarts is { Count: >= 3 })
            {
                name = SliceColumn(line, colStarts[0], colStarts[1]);
                id = SliceColumn(line, colStarts[1], colStarts[2]);
                version = colStarts.Count >= 4
                    ? SliceColumn(line, colStarts[2], colStarts[3])
                    : SliceColumn(line, colStarts[2], line.Length);

                if (colStarts.Count >= 5)
                {
                    string availCand = SliceColumn(line, colStarts[3], colStarts[4]);
                    if (!IsSourceToken(availCand) && availCand.Any(char.IsDigit))
                        available = NullIfDash(availCand);
                }
                else if (colStarts.Count == 4)
                {
                    string tail = SliceColumn(line, colStarts[3], line.Length);
                    var tailParts = Regex.Split(tail, @"\s{2,}");
                    string availCand = tailParts.Length >= 2 && IsSourceToken(tailParts[^1]) ? tailParts[0].Trim() : tail;
                    if (!IsSourceToken(availCand) && availCand.Any(char.IsDigit))
                        available = NullIfDash(availCand);
                }
            }
            else
            {
                var tokens = Regex.Split(trimmed, @"\s{2,}");
                if (tokens.Length >= 2)
                {
                    name = tokens[0].Trim();
                    id = tokens[1].Trim();
                    version = tokens.Length >= 3 ? tokens[2].Trim() : null;
                    if (tokens.Length >= 4 && !IsSourceToken(tokens[3].Trim()))
                        available = NullIfDash(tokens[3].Trim());
                }
            }

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
            if (id.StartsWith("ARP\\", StringComparison.OrdinalIgnoreCase)) continue;

            name = name.TrimEnd('…').Trim();
            id = id.TrimEnd('…').Trim();

            string? rawVersion = version?.Trim();
            bool versionTruncated = rawVersion != null && rawVersion.EndsWith("…", StringComparison.Ordinal);
            version = versionTruncated ? null : (VersionParser.Normalize(rawVersion) ?? NullIfDash(rawVersion));
            available = NullIfDash(available?.TrimEnd('…').Trim());

            string? wingetLoc = probeLocalDisk ? FindStandardLocation(name, id) : null;
            var primaryExe = wingetLoc != null ? VersionParser.FindPrimaryExecutable(null, wingetLoc, name) : null;
            if (version == null && primaryExe != null)
            {
                version = VersionParser.TryReadExecutableVersion(primaryExe);
            }
            else if (version != null && primaryExe != null)
            {
                version = VersionParser.ChooseBestDisplayVersion(version, VersionParser.TryReadExecutableVersion(primaryExe), name);
            }

            var arch = primaryExe != null
                ? VersionParser.DetectPeArchitecture(primaryExe, wingetLoc, name)
                : ArchitectureDetector.FromText(name);

            list.Add(new InstalledSoftware
            {
                Id = $"Winget:{id}",
                Name = name,
                DisplayVersion = version,
                AvailableVersion = available,
                PackageId = id,
                Architecture = arch,
                InstallLocation = wingetLoc,
                DisplayIcon = primaryExe,
                InstallationKind = InstallationKind.Winget,
                Source = "Winget",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolClassifier.Classify(name, null)
            });
        }

        return list;
    }

    private static List<int>? DetectHeaderColumns(string headerLine)
    {
        if (string.IsNullOrWhiteSpace(headerLine)) return null;
        var wordMatches = Regex.Matches(headerLine, @"\S+");
        if (wordMatches.Count is >= 3 and <= 5)
            return wordMatches.Select(m => m.Index).ToList();

        var gapMatches = Regex.Matches(headerLine, @"(?:^|(?<=\s{2,}))\S");
        if (gapMatches.Count >= 3)
            return gapMatches.Select(m => m.Index).ToList();

        if (wordMatches.Count >= 3)
            return wordMatches.Select(m => m.Index).ToList();

        return null;
    }

    private static string SliceColumn(string line, int start, int end)
    {
        if (start >= line.Length) return string.Empty;
        int safeEnd = Math.Min(line.Length, end);
        if (safeEnd <= start) return string.Empty;
        return line[start..safeEnd].Trim();
    }

    private static bool IsSourceToken(string token) =>
        string.Equals(token, "winget", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(token, "msstore", StringComparison.OrdinalIgnoreCase);

    private static string? NullIfDash(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string t = value.Trim();
        return t is "-" or "—" or "N/A" ||
               t.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
               t.Equals("Inconnu", StringComparison.OrdinalIgnoreCase)
            ? null
            : t;
    }

    private static string? FindStandardLocation(string name, string packageId)
    {
        var candidates = new List<string> { name };
        if (packageId.Contains('.'))
        {
            var parts = packageId.Split('.', 2);
            candidates.Add(Path.Combine(parts[0], parts[1]));
            candidates.Add(parts[1]);
            candidates.Add($"{parts[0]} {parts[1]}");
        }

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        };

        foreach (var r in roots)
        {
            if (string.IsNullOrWhiteSpace(r) || !Directory.Exists(r)) continue;
            foreach (var cand in candidates)
            {
                try
                {
                    var path = Path.Combine(r, cand);
                    if (Directory.Exists(path)) return path;
                }
                catch { }
            }
        }

        return null;
    }

    private static async Task ScanChocolateyAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        try
        {
            // Utiliser --local-only en premier (sur Chocolatey v1.x, 'choco list' sans --local-only interroge le dépôt distant)
            var output = await RunCliAsync(ResolveChocoPath(), "list --local-only --limit-output", ct);
            if (string.IsNullOrWhiteSpace(output))
                output = await RunCliAsync(ResolveChocoPath(), "list --limit-output", ct);

            if (string.IsNullOrWhiteSpace(output)) return;

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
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
            var output = await RunCliAsync(ResolveScoopPath(), "list", ct);
            if (string.IsNullOrWhiteSpace(output)) return;

            var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int startIdx = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith("---", StringComparison.Ordinal) || lines[i].Contains("------", StringComparison.Ordinal))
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

                    string userScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps", name, "current");
                    string userScoopRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "scoop", "apps", name);
                    string globalScoop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "scoop", "apps", name, "current");
                    string? scoopLoc = Directory.Exists(userScoop) ? userScoop
                        : Directory.Exists(userScoopRoot) ? userScoopRoot
                        : Directory.Exists(globalScoop) ? globalScoop : null;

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
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            using var reg = cts.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });

            var outTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = process.StandardError.ReadToEndAsync(cts.Token);
            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(cts.Token)).ConfigureAwait(false);
            return await outTask;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
