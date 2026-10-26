using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Application.Core;
using Application.Core.Models;

namespace Application.Scanner;

/// <summary>
/// Détecte spécifiquement les outils de développement, SDKs, compilateurs et runtimes.
/// Interroge les CLI officielles en lecture seule, sans jamais modifier le système.
/// </summary>
public sealed class DevToolsScanner : ISoftwareScanner
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyList<InstalledSoftware>> ScanAsync(IProgress<string>? progress, CancellationToken ct)
    {
        var list = new List<InstalledSoftware>();

        // 1. .NET SDKs et Runtimes
        progress?.Report("Analyse des versions .NET SDK et Runtimes…");
        await ScanDotNetAsync(list, ct);

        // 2. Visual Studio et Build Tools via vswhere
        progress?.Report("Recherche des instances Visual Studio…");
        await ScanVisualStudioAsync(list, ct);

        // 3. Outils et compilateurs en ligne de commande
        progress?.Report("Détection des compilateurs et environnements (Git, Node, Python, Rust, Go, CMake)…");
        await ScanCliToolsAsync(list, ct);

        return list;
    }

    private static async Task ScanDotNetAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        // dotnet --list-sdks
        var sdkOutput = await ExecuteCliAsync("dotnet", "--list-sdks", ct);
        if (!string.IsNullOrWhiteSpace(sdkOutput))
        {
            var lines = sdkOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                // Format: "10.0.103 [C:\Program Files\dotnet\sdk]"
                var match = Regex.Match(line, @"^(\S+)\s+\[(.*)\]$");
                if (match.Success)
                {
                    var version = match.Groups[1].Value;
                    var path = Path.Combine(match.Groups[2].Value, version);
                    list.Add(new InstalledSoftware
                    {
                        Id = $"DotNetSdk:{version}",
                        Name = $".NET SDK {version}",
                        Publisher = "Microsoft Corporation",
                        DisplayVersion = version,
                        Architecture = CpuArchitecture.X64,
                        InstallationKind = InstallationKind.DevTool,
                        InstallLocation = Directory.Exists(path) ? path : match.Groups[2].Value,
                        Source = "dotnet --list-sdks",
                        Confidence = DetectionConfidence.High,
                        DevTool = DevToolKind.DotNetSdk,
                        IsSystemComponent = false
                    });
                }
            }
        }

        // dotnet --list-runtimes
        var runtimeOutput = await ExecuteCliAsync("dotnet", "--list-runtimes", ct);
        if (!string.IsNullOrWhiteSpace(runtimeOutput))
        {
            var lines = runtimeOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                // Format: "Microsoft.AspNetCore.App 10.0.13 [C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App]"
                var match = Regex.Match(line, @"^(\S+)\s+(\S+)\s+\[(.*)\]$");
                if (match.Success)
                {
                    var name = match.Groups[1].Value;
                    var version = match.Groups[2].Value;
                    var basePath = match.Groups[3].Value;
                    var fullPath = Path.Combine(basePath, version);

                    list.Add(new InstalledSoftware
                    {
                        Id = $"DotNetRuntime:{name}:{version}",
                        Name = $"{name} {version}",
                        Publisher = "Microsoft Corporation",
                        DisplayVersion = version,
                        Architecture = CpuArchitecture.X64,
                        InstallationKind = InstallationKind.DevTool,
                        InstallLocation = Directory.Exists(fullPath) ? fullPath : basePath,
                        Source = "dotnet --list-runtimes",
                        Confidence = DetectionConfidence.High,
                        DevTool = DevToolKind.DotNetRuntime,
                        IsSystemComponent = false
                    });
                }
            }
        }
    }

    private sealed class VsInstanceJson
    {
        public string? InstanceId { get; set; }
        public string? DisplayName { get; set; }
        public string? InstallationPath { get; set; }
        public string? InstallationVersion { get; set; }
        public string? ProductId { get; set; }
    }

    private static async Task ScanVisualStudioAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        var vswherePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Microsoft Visual Studio", "Installer", "vswhere.exe");

        if (!File.Exists(vswherePath)) return;

        var json = await ExecuteCliAsync(vswherePath, "-all -format json", ct);
        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            var instances = JsonSerializer.Deserialize<List<VsInstanceJson>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (instances == null) return;

            foreach (var vs in instances)
            {
                if (string.IsNullOrWhiteSpace(vs.DisplayName)) continue;

                var isBuildTools = vs.ProductId?.Contains("BuildTools", StringComparison.OrdinalIgnoreCase) ?? false;

                list.Add(new InstalledSoftware
                {
                    Id = $"VisualStudio:{vs.InstanceId}",
                    Name = vs.DisplayName,
                    Publisher = "Microsoft Corporation",
                    DisplayVersion = vs.InstallationVersion,
                    Architecture = CpuArchitecture.X64,
                    InstallationKind = InstallationKind.DevTool,
                    InstallLocation = vs.InstallationPath,
                    Source = "vswhere",
                    Confidence = DetectionConfidence.High,
                    DevTool = isBuildTools ? DevToolKind.VisualStudioBuildTools : DevToolKind.VisualStudio,
                    IsSystemComponent = false
                });
            }
        }
        catch { }
    }

    private static async Task ScanCliToolsAsync(List<InstalledSoftware> list, CancellationToken ct)
    {
        // Git
        var gitOut = await ExecuteCliAsync("git", "--version", ct);
        if (!string.IsNullOrWhiteSpace(gitOut) && gitOut.StartsWith("git version", StringComparison.OrdinalIgnoreCase))
        {
            var v = VersionParser.Extract(gitOut)?.ToString() ?? gitOut.Replace("git version", "").Trim();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:git",
                Name = "Git",
                Publisher = "Git for Windows / Software Freedom Conservancy",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Git
            });
        }

        // Node.js
        var nodeOut = await ExecuteCliAsync("node", "--version", ct);
        if (!string.IsNullOrWhiteSpace(nodeOut) && nodeOut.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            var v = nodeOut.Trim().TrimStart('v');
            list.Add(new InstalledSoftware
            {
                Id = "CLI:nodejs",
                Name = "Node.js",
                Publisher = "OpenJS Foundation",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.NodeJs
            });
        }

        // Python
        var pyOut = await ExecuteCliAsync("python", "--version", ct);
        if (!string.IsNullOrWhiteSpace(pyOut) && pyOut.Contains("Python", StringComparison.OrdinalIgnoreCase))
        {
            var v = VersionParser.Extract(pyOut)?.ToString() ?? pyOut.Trim();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:python",
                Name = "Python",
                Publisher = "Python Software Foundation",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Python
            });
        }

        // Rust
        var rustOut = await ExecuteCliAsync("rustc", "--version", ct);
        if (!string.IsNullOrWhiteSpace(rustOut) && rustOut.StartsWith("rustc", StringComparison.OrdinalIgnoreCase))
        {
            var v = VersionParser.Extract(rustOut)?.ToString() ?? rustOut.Trim();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:rust",
                Name = "Rust Toolchain (rustc)",
                Publisher = "Rust Foundation",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Rust
            });
        }

        // Go
        var goOut = await ExecuteCliAsync("go", "version", ct);
        if (!string.IsNullOrWhiteSpace(goOut) && goOut.StartsWith("go version", StringComparison.OrdinalIgnoreCase))
        {
            var v = VersionParser.Extract(goOut)?.ToString() ?? goOut.Trim();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:go",
                Name = "Go Programming Language",
                Publisher = "Google LLC / Go Authors",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Go
            });
        }

        // CMake
        var cmakeOut = await ExecuteCliAsync("cmake", "--version", ct);
        if (!string.IsNullOrWhiteSpace(cmakeOut) && cmakeOut.Contains("cmake version", StringComparison.OrdinalIgnoreCase))
        {
            var v = VersionParser.Extract(cmakeOut)?.ToString();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:cmake",
                Name = "CMake",
                Publisher = "Kitware, Inc.",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.CMake
            });
        }

        // Ninja
        var ninjaOut = await ExecuteCliAsync("ninja", "--version", ct);
        if (!string.IsNullOrWhiteSpace(ninjaOut))
        {
            var v = ninjaOut.Trim();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:ninja",
                Name = "Ninja Build Tool",
                Publisher = "Ninja Authors",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Ninja
            });
        }

        // Java
        var javaOut = await ExecuteCliAsync("java", "-version", ct);
        if (!string.IsNullOrWhiteSpace(javaOut) && (javaOut.Contains("version", StringComparison.OrdinalIgnoreCase) || javaOut.Contains("openjdk", StringComparison.OrdinalIgnoreCase)))
        {
            var v = VersionParser.Extract(javaOut)?.ToString();
            list.Add(new InstalledSoftware
            {
                Id = "CLI:java",
                Name = "Java Development Kit / Runtime",
                Publisher = "Oracle / Eclipse Adoptium",
                DisplayVersion = v,
                Architecture = CpuArchitecture.X64,
                InstallationKind = InstallationKind.DevTool,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = DevToolKind.Java
            });
        }
    }

    private static async Task<string?> ExecuteCliAsync(string fileName, string args, CancellationToken ct)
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
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process == null) return null;

            var outTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = process.StandardError.ReadToEndAsync(cts.Token);

            await process.WaitForExitAsync(cts.Token);

            var stdout = await outTask;
            var stderr = await errTask;

            var res = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            return res.Trim();
        }
        catch
        {
            return null;
        }
    }
}
