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
        var specs = new (string Cmd, string Args, string Id, string Name, string Publisher, DevToolKind Kind, Func<string, bool> Validator, Func<string, string?> VersionExtractor)[]
        {
            ("git", "--version", "CLI:git", "Git", "Git for Windows / Software Freedom Conservancy", DevToolKind.Git,
                o => o.StartsWith("git version", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString() ?? o.Replace("git version", "").Trim()),
            ("node", "--version", "CLI:nodejs", "Node.js", "OpenJS Foundation", DevToolKind.NodeJs,
                o => o.StartsWith("v", StringComparison.OrdinalIgnoreCase),
                o => o.Trim().TrimStart('v')),
            ("python", "--version", "CLI:python", "Python", "Python Software Foundation", DevToolKind.Python,
                o => o.Contains("Python", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString() ?? o.Trim()),
            ("rustc", "--version", "CLI:rust", "Rust Toolchain (rustc)", "Rust Foundation", DevToolKind.Rust,
                o => o.StartsWith("rustc", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString() ?? o.Trim()),
            ("go", "version", "CLI:go", "Go Programming Language", "Google LLC / Go Authors", DevToolKind.Go,
                o => o.StartsWith("go version", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString() ?? o.Trim()),
            ("cmake", "--version", "CLI:cmake", "CMake", "Kitware, Inc.", DevToolKind.CMake,
                o => o.Contains("cmake version", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString()),
            ("ninja", "--version", "CLI:ninja", "Ninja Build Tool", "Ninja Authors", DevToolKind.Ninja,
                o => !string.IsNullOrWhiteSpace(o) && char.IsDigit(o.Trim()[0]),
                o => o.Trim()),
            ("gcc", "--version", "CLI:gcc", "GCC Compiler", "GNU Project", DevToolKind.Gcc,
                o => o.Contains("gcc", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString()),
            ("clang", "--version", "CLI:clang", "LLVM Clang", "LLVM Project", DevToolKind.Clang,
                o => o.Contains("clang version", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString()),
            ("java", "-version", "CLI:java", "Java Development Kit / Runtime", "Oracle / Eclipse Adoptium", DevToolKind.Java,
                o => o.Contains("version", StringComparison.OrdinalIgnoreCase) || o.Contains("openjdk", StringComparison.OrdinalIgnoreCase),
                o => VersionParser.Extract(o)?.ToString())
        };

        var tasks = specs.Select(async spec =>
        {
            var output = await ExecuteCliAsync(spec.Cmd, spec.Args, ct);
            if (string.IsNullOrWhiteSpace(output) || !spec.Validator(output))
                return null;

            string? exePath = ResolveExecutableFromPath(spec.Cmd);
            string? installLoc = ResolveToolRootDirectory(exePath);
            var arch = exePath != null && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? VersionParser.DetectPeArchitecture(exePath, installLoc, spec.Name)
                : CpuArchitecture.Unknown;
            if (arch == CpuArchitecture.Unknown)
                arch = Environment.Is64BitOperatingSystem ? CpuArchitecture.X64 : CpuArchitecture.X86;

            return new InstalledSoftware
            {
                Id = spec.Id,
                Name = spec.Name,
                Publisher = spec.Publisher,
                DisplayVersion = VersionParser.Normalize(spec.VersionExtractor(output)) ?? spec.VersionExtractor(output),
                Architecture = arch,
                InstallationKind = InstallationKind.DevTool,
                InstallLocation = installLoc,
                DisplayIcon = exePath,
                Source = "CLI (PATH)",
                Confidence = DetectionConfidence.High,
                DevTool = spec.Kind
            };
        });

        var detected = await Task.WhenAll(tasks);
        foreach (var item in detected)
        {
            if (item != null) list.Add(item);
        }
    }

    private static string? ResolveExecutableFromPath(string commandName)
    {
        try
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv)) return null;

            foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmedDir = dir.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(trimmedDir)) continue;

                foreach (var ext in new[] { ".exe", ".cmd", ".bat" })
                {
                    string candidate = Path.Combine(trimmedDir, commandName + ext);
                    if (File.Exists(candidate)) return candidate;
                }
            }
        }
        catch { }
        return null;
    }

    private static string? ResolveToolRootDirectory(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        string? dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir)) return null;

        // Si le binaire est dans un sous-dossier "bin" ou "cmd", remonter au dossier parent du tool
        string folderName = Path.GetFileName(dir);
        if (folderName.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            folderName.Equals("cmd", StringComparison.OrdinalIgnoreCase))
        {
            string? parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrWhiteSpace(parent)) return parent;
        }
        return dir;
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

            using var reg = cts.Token.Register(() =>
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
            });

            var outTask = process.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = process.StandardError.ReadToEndAsync(cts.Token);

            await Task.WhenAll(outTask, errTask, process.WaitForExitAsync(cts.Token)).ConfigureAwait(false);

            if (process.ExitCode != 0)
                return null;

            var stdout = await outTask;
            var stderr = await errTask;

            var res = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            return res.Trim();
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
