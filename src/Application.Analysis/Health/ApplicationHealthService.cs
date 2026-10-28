using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;

namespace Application.Analysis.Health;

public class ApplicationHealthService : IApplicationHealthService
{
    private readonly IRestartManagerService _restartManager;

    private static readonly HashSet<string> KnownGhostKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad", "crashhandler", "werfault", "update", "updater",
        "helper", "background", "agent", "telemetry", "watcher"
    };

    public ApplicationHealthService(IRestartManagerService? restartManager = null)
    {
        _restartManager = restartManager ?? new RestartManagerService();
    }

    public async Task<FileLockDiagnostic> DiagnoseLocksAsync(
        string path,
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        var diagnostic = new FileLockDiagnostic { TargetPath = path };

        if (string.IsNullOrWhiteSpace(path) || (!File.Exists(path) && !Directory.Exists(path)))
        {
            diagnostic.DiagnosticMessage = "Le chemin spécifié est introuvable sur le disque.";
            return diagnostic;
        }

        var lockingProcesses = await _restartManager.FindLockingProcessesAsync(new[] { path }, cancellationToken);

        // Enrich with installed software links
        if (softwareList != null && softwareList.Count > 0)
        {
            foreach (var proc in lockingProcesses)
            {
                var match = FindMatchingSoftware(proc.ExecutablePath, proc.ProcessName, softwareList);
                if (match != null)
                {
                    proc.LinkedSoftwareId = match.Id;
                    proc.LinkedSoftwareName = match.Name;
                }
            }
        }

        diagnostic.LockingProcesses = lockingProcesses;
        diagnostic.IsLocked = lockingProcesses.Count > 0;

        if (diagnostic.IsLocked)
        {
            diagnostic.DiagnosticMessage = $"{lockingProcesses.Count} processus verrouille(nt) ce composant. Arrêtez-les proprement avant toute désinstallation ou mise à jour.";
        }
        else
        {
            diagnostic.DiagnosticMessage = "Aucun verrou actif. Les fichiers applicatifs sont libres d'accès.";
        }

        return diagnostic;
    }

    public async Task<bool> CloseLockingProcessAsync(int processId, bool force = false, CancellationToken cancellationToken = default)
    {
        if (force)
        {
            return await _restartManager.KillProcessAsync(processId, cancellationToken);
        }

        bool graceful = await _restartManager.CloseProcessGracefullyAsync(processId, 3000, cancellationToken);
        if (!graceful)
        {
            // If graceful failed, caller can request force kill
            return false;
        }
        return true;
    }

    public async Task<List<SoftwareAggregatedFootprint>> GetSoftwareFootprintsAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var aggregatedMap = new Dictionary<string, SoftwareAggregatedFootprint>(StringComparer.OrdinalIgnoreCase);
            var unlinkedProcesses = new List<SoftwareProcessFootprint>();

            var allProcesses = Process.GetProcesses();

            foreach (var proc in allProcesses)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (proc.Id <= 4) continue;

                string procName = proc.ProcessName;
                string exePath = "";
                string windowTitle = "";
                bool hasWindow = false;
                long workingSet = 0;
                long privateMemory = 0;
                int threadCount = 0;
                DateTime? startTime = null;

                try
                {
                    windowTitle = proc.MainWindowTitle;
                    hasWindow = proc.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(windowTitle);
                    workingSet = proc.WorkingSet64;
                    privateMemory = proc.PrivateMemorySize64;
                    threadCount = proc.Threads.Count;
                    startTime = proc.StartTime;
                    try { exePath = proc.MainModule?.FileName ?? ""; } catch { }
                }
                catch
                {
                    // Process may have exited or requires elevation
                    continue;
                }

                bool isGhost = false;
                string? ghostReason = null;

                // Ghost detection: no visible window and running background agent or long elapsed time
                if (!hasWindow)
                {
                    if (KnownGhostKeywords.Any(k => procName.Contains(k, StringComparison.OrdinalIgnoreCase)))
                    {
                        isGhost = true;
                        ghostReason = "Agent d'arrière-plan ou rapporteur de crash sans interface";
                    }
                    else if (startTime.HasValue && (DateTime.Now - startTime.Value).TotalMinutes > 15)
                    {
                        isGhost = true;
                        ghostReason = "Processus d'arrière-plan actif prolongé sans fenêtre ouverte";
                    }
                }

                var footprint = new SoftwareProcessFootprint
                {
                    ProcessId = proc.Id,
                    ProcessName = procName,
                    ExecutablePath = exePath,
                    WorkingSetBytes = workingSet,
                    PrivateMemoryBytes = privateMemory,
                    ThreadCount = threadCount,
                    StartTime = startTime,
                    MainWindowTitle = windowTitle,
                    HasVisibleWindow = hasWindow,
                    IsGhostProcess = isGhost,
                    GhostReason = ghostReason
                };

                // Link to software
                InstalledSoftware? match = null;
                if (softwareList != null && softwareList.Count > 0)
                {
                    match = FindMatchingSoftware(exePath, procName, softwareList);
                }

                if (match != null)
                {
                    footprint.LinkedSoftwareId = match.Id;
                    footprint.LinkedSoftwareName = match.Name;

                    if (!aggregatedMap.TryGetValue(match.Id, out var agg))
                    {
                        agg = new SoftwareAggregatedFootprint
                        {
                            SoftwareId = match.Id,
                            SoftwareName = match.Name,
                            Publisher = match.Publisher ?? "Inconnu",
                            InstallLocation = match.InstallLocation ?? ""
                        };
                        aggregatedMap[match.Id] = agg;
                    }

                    agg.Processes.Add(footprint);
                    agg.TotalWorkingSetBytes += workingSet;
                    agg.TotalPrivateMemoryBytes += privateMemory;
                }
                else
                {
                    // Only keep standalone third-party processes that consume memory
                    if (!string.IsNullOrEmpty(exePath) &&
                        !exePath.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase))
                    {
                        unlinkedProcesses.Add(footprint);
                    }
                }
            }

            // Create standalone footprints for significant unlinked third-party processes
            var unlinkedGroups = unlinkedProcesses.GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase);
            foreach (var g in unlinkedGroups)
            {
                var list = g.ToList();
                long totalWs = list.Sum(p => p.WorkingSetBytes);
                if (totalWs > 5 * 1024 * 1024) // > 5 MB
                {
                    var agg = new SoftwareAggregatedFootprint
                    {
                        SoftwareId = $"Proc_{g.Key}",
                        SoftwareName = g.Key,
                        Publisher = "Exécutable autonome",
                        InstallLocation = list.FirstOrDefault(p => !string.IsNullOrEmpty(p.ExecutablePath))?.ExecutablePath ?? "",
                        Processes = list,
                        TotalWorkingSetBytes = totalWs,
                        TotalPrivateMemoryBytes = list.Sum(p => p.PrivateMemoryBytes)
                    };
                    aggregatedMap[agg.SoftwareId] = agg;
                }
            }

            return aggregatedMap.Values
                .OrderByDescending(a => a.TotalWorkingSetBytes)
                .ToList();
        }, cancellationToken);
    }

    public async Task<bool> TerminateGhostProcessAsync(int processId, CancellationToken cancellationToken = default)
    {
        return await _restartManager.CloseProcessGracefullyAsync(processId, 2500, cancellationToken) ||
               await _restartManager.KillProcessAsync(processId, cancellationToken);
    }

    public async Task<List<SoftwareCrashEvent>> GetRecentCrashHistoryAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        int days = 14,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var crashEvents = new List<SoftwareCrashEvent>();
            DateTime cutoff = DateTime.Now.AddDays(-days);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "wevtutil.exe",
                    Arguments = "qe Application \"/q:*[System[(EventID=1000 or EventID=1001)]]\" /f:text /c:50 /rd:true",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = System.Text.Encoding.UTF8
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    string output = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(4000);

                    var rawEvents = output.Split(new[] { "Event[" }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var rawEvt in rawEvents)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        string dateStr = ExtractRegex(rawEvt, @"Date:\s*([^\r\n]+)") ?? "";
                        DateTime timeStamp = DateTime.TryParse(dateStr, out var dt) ? dt.ToLocalTime() : DateTime.Now;

                        if (timeStamp < cutoff) continue;

                        string eventIdStr = ExtractRegex(rawEvt, @"Event ID:\s*(\d+)") ?? "1000";
                        int.TryParse(eventIdStr, out int eventId);

                        string appName = ExtractRegex(rawEvt, @"(?:Nom de l'application défaillante|Faulting application name)\s*:\s*([^,\r\n]+)") ?? "";
                        string appPath = ExtractRegex(rawEvt, @"(?:Chemin de l'application défaillante|Faulting application path)\s*:\s*([^\r\n]+)") ?? "";
                        string modName = ExtractRegex(rawEvt, @"(?:Nom du module défaillant|Faulting module name)\s*:\s*([^,\r\n]+)") ?? "";
                        string excCode = ExtractRegex(rawEvt, @"(?:Code d'exception|Exception code)\s*:\s*([^,\r\n]+)") ?? "";
                        string faultOffset = ExtractRegex(rawEvt, @"(?:Décalage d'erreur|Fault offset)\s*:\s*([^,\r\n]+)") ?? "";

                        if (string.IsNullOrWhiteSpace(appName) && !string.IsNullOrWhiteSpace(appPath))
                            appName = Path.GetFileName(appPath);

                        if (string.IsNullOrWhiteSpace(appName) && string.IsNullOrWhiteSpace(appPath))
                            continue;

                        var crashEvent = new SoftwareCrashEvent
                        {
                            EventId = eventId,
                            Timestamp = timeStamp,
                            ApplicationName = appName.Trim(),
                            ApplicationPath = appPath.Trim(),
                            FaultingModuleName = modName.Trim(),
                            ExceptionCode = excCode.Trim(),
                            FaultOffset = faultOffset.Trim(),
                            RawMessage = rawEvt
                        };

                        if (softwareList != null && softwareList.Count > 0)
                        {
                            var match = FindMatchingSoftware(crashEvent.ApplicationPath, crashEvent.ApplicationName, softwareList);
                            if (match != null)
                            {
                                crashEvent.LinkedSoftwareId = match.Id;
                                crashEvent.LinkedSoftwareName = match.Name;
                            }
                        }

                        crashEvents.Add(crashEvent);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to query Event Log: {ex.Message}");
            }

            return crashEvents;
        }, cancellationToken);
    }

    public async Task<SoftwareStabilityReport> GenerateStabilityReportAsync(
        InstalledSoftware software,
        CancellationToken cancellationToken = default)
    {
        var allCrashes = await GetRecentCrashHistoryAsync(new[] { software }, 30, cancellationToken);
        var softwareCrashes = allCrashes.Where(c =>
            c.LinkedSoftwareId == software.Id ||
            (!string.IsNullOrEmpty(c.ApplicationName) && c.ApplicationName.Contains(software.Name, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(software.InstallLocation) && !string.IsNullOrEmpty(c.ApplicationPath) &&
             c.ApplicationPath.StartsWith(software.InstallLocation, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var footprints = await GetSoftwareFootprintsAsync(new[] { software }, cancellationToken);
        var footprint = footprints.FirstOrDefault(f => f.SoftwareId == software.Id);

        int crashCount = softwareCrashes.Count;
        int score = 100;
        string verdict = "Excellente";

        if (crashCount == 1)
        {
            score = 85;
            verdict = "Bonne";
        }
        else if (crashCount is >= 2 and <= 4)
        {
            score = 65;
            verdict = "Instable (Plantages occasionnels)";
        }
        else if (crashCount >= 5)
        {
            score = 40;
            verdict = "Critique (Plantages fréquents)";
        }

        var recommendations = new List<string>
        {
            "Ne pas désinstaller précipitamment : un historique d'erreur isolé ne justifie pas une suppression sans diagnostic."
        };

        if (crashCount > 0)
        {
            recommendations.Add("Vérifiez si une mise à jour corrective plus récente de l'application est disponible chez l'éditeur.");

            bool hasKernelCrash = softwareCrashes.Any(c => c.FaultingModuleName.Contains("kernelbase", StringComparison.OrdinalIgnoreCase) ||
                                                           c.FaultingModuleName.Contains("ntdll", StringComparison.OrdinalIgnoreCase));
            if (hasKernelCrash)
            {
                recommendations.Add("L'erreur implique une bibliothèque noyau Windows (KERNELBASE/ntdll). Une vérification de l'intégrité système (sfc /scannow) peut réparer d'éventuels fichiers système corrompus.");
            }

            bool hasGraphicsCrash = softwareCrashes.Any(c => c.FaultingModuleName.Contains("nvwgf2um", StringComparison.OrdinalIgnoreCase) ||
                                                             c.FaultingModuleName.Contains("amdxc", StringComparison.OrdinalIgnoreCase) ||
                                                             c.FaultingModuleName.Contains("igx", StringComparison.OrdinalIgnoreCase) ||
                                                             c.FaultingModuleName.Contains("d3d", StringComparison.OrdinalIgnoreCase));
            if (hasGraphicsCrash)
            {
                recommendations.Add("Un crash vidéo ou DirectX a été identifié. Pensez à actualiser vos pilotes de carte graphique.");
            }
        }
        else
        {
            recommendations.Add("Aucun événement de plantage récent n'a été enregistré dans le journal des applications Windows.");
        }

        string summary = crashCount == 0
            ? "L'application présente une excellente stabilité sans aucun plantage recensé sur les 30 derniers jours."
            : $"L'application a généré {crashCount} événement(s) de plantage (Event ID 1000/1001) sur les 30 derniers jours.";

        return new SoftwareStabilityReport
        {
            SoftwareId = software.Id,
            SoftwareName = software.Name,
            StabilityScore = score,
            StabilityVerdict = verdict,
            RecentCrashesCount = crashCount,
            CrashHistory = softwareCrashes,
            ActiveFootprint = footprint,
            DiagnosticSummary = summary,
            Recommendations = recommendations
        };
    }

    private static InstalledSoftware? FindMatchingSoftware(
        string executablePath,
        string processName,
        IReadOnlyList<InstalledSoftware> softwareList)
    {
        return softwareList.FirstOrDefault(s =>
            (!string.IsNullOrEmpty(executablePath) && !string.IsNullOrEmpty(s.InstallLocation) &&
             executablePath.StartsWith(s.InstallLocation, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(executablePath) && !string.IsNullOrEmpty(s.DisplayIcon) &&
             executablePath.Equals(ExtractCleanPath(s.DisplayIcon), StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(processName) && s.Name.StartsWith(processName, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrEmpty(processName) && processName.StartsWith(s.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)));
    }

    private static string ExtractCleanPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string clean = raw.Trim('\"', ' ');
        int comma = clean.IndexOf(',');
        if (comma > 0) clean = clean[..comma].Trim('\"', ' ');
        return clean;
    }

    private static string? ExtractRegex(string input, string pattern)
    {
        var match = Regex.Match(input, pattern, RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }
}
