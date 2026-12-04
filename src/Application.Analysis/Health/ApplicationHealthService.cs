using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Application.Analysis.Startup;
using Application.Core.Models;

namespace Application.Analysis.Health;

public class ApplicationHealthService : IApplicationHealthService
{
    private readonly IRestartManagerService _restartManager;

    private static readonly HashSet<string> KnownCrashOrphanKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "crashpad", "crashhandler", "werfault", "wermgr"
    };

    private static readonly HashSet<string> KnownHelperKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "updater", "update", "helper", "telemetry", "watcher", "agent"
    };

    private static readonly HashSet<string> ProtectedDevOrSystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "svchost", "dwm", "csrss", "smss", "wininit", "winlogon", "services", "lsass",
        "fontdrvhost", "audiodg", "spoolsv", "taskhostw", "sihost", "explorer",
        "searchindexer", "searchhost", "shellexperiencehost", "startmenuexperiencehost",
        "textinputhost", "ctfmon", "conhost", "runtimebroker", "applicationframehost",
        "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv",
        "msbuild", "vbcscompiler", "dotnet", "devenv", "servicehub"
    };

    private static readonly string WindowsDir =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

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

        string[] targetFiles;
        if (Directory.Exists(path))
        {
            try
            {
                // RmRegisterResources exige des chemins de fichiers (les dossiers seuls ne renvoient pas les processus)
                targetFiles = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    .Take(120)
                    .ToArray();
                if (targetFiles.Length == 0)
                    targetFiles = new[] { path };
            }
            catch
            {
                targetFiles = new[] { path };
            }
        }
        else
        {
            targetFiles = new[] { path };
        }

        var lockingProcesses = await _restartManager.FindLockingProcessesAsync(targetFiles, cancellationToken);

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

        diagnostic.DiagnosticMessage = diagnostic.IsLocked
            ? $"{lockingProcesses.Count} processus verrouille(nt) ce composant. Arrêtez-les proprement avant toute désinstallation ou mise à jour."
            : "Aucun verrou actif. Les fichiers applicatifs sont libres d'accès.";

        return diagnostic;
    }

    public async Task<bool> CloseLockingProcessAsync(int processId, bool force = false, CancellationToken cancellationToken = default)
    {
        if (force)
        {
            return await _restartManager.KillProcessAsync(processId, cancellationToken);
        }

        return await _restartManager.CloseProcessGracefullyAsync(processId, 3000, cancellationToken);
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
            var snapshots = new List<(int Id, int SessionId, string Name, string ExePath, string WindowTitle, bool HasWindow, long WorkingSet, long PrivateMemory, int Threads, DateTime? StartTime)>(allProcesses.Length);
            var visibleExeDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (var proc in allProcesses)
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (proc.Id <= 4) continue;

                        string procName = proc.ProcessName;
                        int sessionId = proc.SessionId;
                        string windowTitle = proc.MainWindowTitle;
                        bool hasWindow = proc.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(windowTitle);
                        long workingSet = proc.WorkingSet64;
                        long privateMemory = proc.PrivateMemorySize64;
                        int threadCount = proc.Threads.Count;
                        DateTime? startTime = null;
                        try { startTime = proc.StartTime; } catch { }

                        string exePath = "";
                        try { exePath = proc.MainModule?.FileName ?? ""; } catch { }

                        if (hasWindow && !string.IsNullOrWhiteSpace(exePath))
                        {
                            string? dir = Path.GetDirectoryName(exePath);
                            if (!string.IsNullOrWhiteSpace(dir))
                                visibleExeDirs.Add(dir.TrimEnd('\\'));
                        }

                        snapshots.Add((proc.Id, sessionId, procName, exePath, windowTitle, hasWindow, workingSet, privateMemory, threadCount, startTime));
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Process exited or access denied
                    }
                }
            }
            finally
            {
                foreach (var proc in allProcesses)
                {
                    try { proc.Dispose(); } catch { }
                }
            }

            foreach (var p in snapshots)
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool isGhost = EvaluateGhostProcess(
                    p.Name, p.ExePath, p.SessionId, p.HasWindow, visibleExeDirs, out string? ghostReason);

                var footprint = new SoftwareProcessFootprint
                {
                    ProcessId = p.Id,
                    ProcessName = p.Name,
                    ExecutablePath = p.ExePath,
                    WorkingSetBytes = p.WorkingSet,
                    PrivateMemoryBytes = p.PrivateMemory,
                    ThreadCount = p.Threads,
                    StartTime = p.StartTime,
                    MainWindowTitle = p.WindowTitle,
                    HasVisibleWindow = p.HasWindow,
                    IsGhostProcess = isGhost,
                    GhostReason = ghostReason
                };

                InstalledSoftware? match = null;
                if (softwareList != null && softwareList.Count > 0)
                {
                    match = FindMatchingSoftware(p.ExePath, p.Name, softwareList);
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
                    agg.TotalWorkingSetBytes += p.WorkingSet;
                    agg.TotalPrivateMemoryBytes += p.PrivateMemory;
                }
                else if (!string.IsNullOrEmpty(p.ExePath) && !IsWindowsSystemExecutable(p.ExePath, p.Name))
                {
                    unlinkedProcesses.Add(footprint);
                }
            }

            foreach (var g in unlinkedProcesses.GroupBy(p => p.ProcessName, StringComparer.OrdinalIgnoreCase))
            {
                var list = g.ToList();
                long totalWs = list.Sum(p => p.WorkingSetBytes);
                if (totalWs > 5 * 1024 * 1024)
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

    public static bool EvaluateGhostProcess(
        string processName,
        string executablePath,
        int sessionId,
        bool hasVisibleWindow,
        IReadOnlySet<string> visibleExecutableDirs,
        out string? ghostReason)
    {
        ghostReason = null;
        if (hasVisibleWindow || sessionId == 0)
            return false;

        if (IsWindowsSystemExecutable(executablePath, processName) ||
            ProtectedDevOrSystemProcessNames.Any(sys => processName.StartsWith(sys, StringComparison.OrdinalIgnoreCase)))
            return false;

        string? parentDir = string.IsNullOrWhiteSpace(executablePath)
            ? null
            : Path.GetDirectoryName(executablePath)?.TrimEnd('\\');
        bool parentAppVisible = !string.IsNullOrEmpty(parentDir) && visibleExecutableDirs.Contains(parentDir);

        if (KnownCrashOrphanKeywords.Any(k => processName.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            if (parentAppVisible) return false;
            ghostReason = "Rapporteur d'erreur / crash handler résiduel sans application parente ouverte";
            return true;
        }

        if (!parentAppVisible &&
            KnownHelperKeywords.Any(k => processName.Contains(k, StringComparison.OrdinalIgnoreCase)))
        {
            ghostReason = "Agent ou utilitaire de mise à jour actif en arrière-plan sans fenêtre principale";
            return true;
        }

        return false;
    }

    private static bool IsWindowsSystemExecutable(string? executablePath, string processName)
    {
        if (ProtectedDevOrSystemProcessNames.Contains(processName))
            return true;

        if (string.IsNullOrWhiteSpace(executablePath))
            return false;

        string normalized = executablePath.Trim().Trim('"').Replace('/', '\\');
        return normalized.StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains(@"\WindowsApps\Microsoft.", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);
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
            DateTime cutoff = DateTime.Now.AddDays(-days);

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "wevtutil.exe",
                    Arguments = "qe Application \"/q:*[System[(EventID=1000 or EventID=1001)]]\" /f:xml /c:50 /rd:true",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeoutCts.CancelAfter(5000);
                    using var reg = timeoutCts.Token.Register(() =>
                    {
                        try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                    });

                    var outTask = proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
                    outTask.GetAwaiter().GetResult();
                    proc.WaitForExit(5000);
                    return ParseCrashEventsXml(outTask.Result, cutoff, softwareList);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to query Event Log: {ex.Message}");
            }

            return new List<SoftwareCrashEvent>();
        }, cancellationToken);
    }

    public static List<SoftwareCrashEvent> ParseCrashEventsXml(
        string rawXmlOutput,
        DateTime cutoff,
        IReadOnlyList<InstalledSoftware>? softwareList = null)
    {
        var crashEvents = new List<SoftwareCrashEvent>();
        if (string.IsNullOrWhiteSpace(rawXmlOutput))
            return crashEvents;

        // wevtutil /f:xml emits consecutive <Event> elements without a single XML root
        string wrapped = $"<Events>{rawXmlOutput}</Events>";
        XDocument doc;
        try
        {
            doc = XDocument.Parse(wrapped);
        }
        catch
        {
            return crashEvents;
        }

        if (doc.Root == null) return crashEvents;

        foreach (var evt in doc.Root.Elements())
        {
            XNamespace ns = evt.Name.Namespace;
            var sys = evt.Element(ns + "System");
            if (sys == null) continue;

            if (!int.TryParse(sys.Element(ns + "EventID")?.Value, out int eventId))
                continue;

            string? timeAttr = sys.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
            DateTime timeStamp = DateTime.TryParse(
                timeAttr, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var utcTime)
                ? utcTime.ToLocalTime()
                : DateTime.Now;

            if (timeStamp < cutoff) continue;

            var eventData = evt.Element(ns + "EventData");
            if (eventData == null) continue;

            var namedData = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var positionalData = new List<string>();
            foreach (var dataNode in eventData.Elements(ns + "Data"))
            {
                string val = (dataNode.Value ?? "").Trim();
                positionalData.Add(val);
                string? attrName = dataNode.Attribute("Name")?.Value;
                if (!string.IsNullOrWhiteSpace(attrName))
                    namedData[attrName] = val;
            }

            string appName = GetDataField(namedData, positionalData, eventId == 1000 ? 0 : (eventId == 1001 ? 5 : -1), "AppName", "P1");
            string appPath = GetDataField(namedData, positionalData, eventId == 1000 ? 10 : -1, "AppPath");
            string modName = GetDataField(namedData, positionalData, eventId == 1000 ? 3 : (eventId == 1001 ? 8 : -1), "ModuleName", "P4");
            string excCode = GetDataField(namedData, positionalData, eventId == 1000 ? 6 : -1, "ExceptionCode", "P7");
            string faultOffset = GetDataField(namedData, positionalData, eventId == 1000 ? 7 : -1, "FaultOffset", "P8");

            // Event 1001 (Windows Error Reporting): ne conserver que les véritables rapports de plantage / blocage (Crash/Hang/BEX/CLR)
            if (eventId == 1001)
            {
                string werEvent = namedData.GetValueOrDefault("EventName") ?? positionalData.ElementAtOrDefault(2) ?? "";
                bool isRealCrashReport =
                    werEvent.Contains("Crash", StringComparison.OrdinalIgnoreCase) ||
                    werEvent.Contains("Hang", StringComparison.OrdinalIgnoreCase) ||
                    werEvent.Contains("BEX", StringComparison.OrdinalIgnoreCase) ||
                    werEvent.Contains("CLR", StringComparison.OrdinalIgnoreCase) ||
                    werEvent.Contains("Fault", StringComparison.OrdinalIgnoreCase);

                if (!isRealCrashReport)
                    continue;

                if (string.IsNullOrWhiteSpace(appName))
                    appName = namedData.GetValueOrDefault("P1") is { Length: > 0 } p1 ? p1 : werEvent;
            }

            if (string.IsNullOrWhiteSpace(appName) && !string.IsNullOrWhiteSpace(appPath))
                appName = Path.GetFileName(appPath);

            if (string.IsNullOrWhiteSpace(appName) && string.IsNullOrWhiteSpace(appPath))
                continue;

            // Dédupliquer le couple Event 1000 + Event 1001 généré pour le même plantage à quelques secondes d'écart
            bool duplicatePair = crashEvents.Any(existing =>
                string.Equals(existing.ApplicationName, appName, StringComparison.OrdinalIgnoreCase) &&
                Math.Abs((existing.Timestamp - timeStamp).TotalSeconds) <= 5);
            if (duplicatePair)
                continue;

            var crashEvent = new SoftwareCrashEvent
            {
                EventId = eventId,
                Timestamp = timeStamp,
                ApplicationName = appName,
                ApplicationPath = appPath,
                FaultingModuleName = modName,
                ExceptionCode = excCode,
                FaultOffset = faultOffset,
                RawMessage = evt.ToString()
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

        return crashEvents;
    }

    private static string GetDataField(
        Dictionary<string, string> named,
        List<string> positional,
        int index,
        params string[] candidateNames)
    {
        foreach (string key in candidateNames)
        {
            if (named.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        if (index >= 0 && index < positional.Count)
            return positional[index];

        return string.Empty;
    }

    public async Task<SoftwareStabilityReport> GenerateStabilityReportAsync(
        InstalledSoftware software,
        CancellationToken cancellationToken = default)
    {
        var allCrashes = await GetRecentCrashHistoryAsync(new[] { software }, 30, cancellationToken);
        var softwareCrashes = allCrashes.Where(c =>
            c.LinkedSoftwareId == software.Id ||
            (!string.IsNullOrEmpty(c.ApplicationName) && software.Name.Length >= 4 &&
             c.ApplicationName.Contains(software.Name, StringComparison.OrdinalIgnoreCase)) ||
            StartupManagerService.PathStartsWith(c.ApplicationPath, software.InstallLocation))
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

    public static InstalledSoftware? FindMatchingSoftware(
        string executablePath,
        string processName,
        IReadOnlyList<InstalledSoftware> softwareList)
    {
        if (softwareList.Count == 0) return null;

        // Priority 1: Exact normalized InstallLocation prefix match (longest root wins)
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var pathMatch = softwareList
                .Where(s => StartupManagerService.PathStartsWith(executablePath, s.InstallLocation))
                .OrderByDescending(s => s.InstallLocation!.Length)
                .FirstOrDefault();
            if (pathMatch != null) return pathMatch;

            // Priority 2: Exact DisplayIcon executable match
            string normExe = executablePath.Trim().Trim('"').Replace('/', '\\');
            var iconMatch = softwareList.FirstOrDefault(s =>
                !string.IsNullOrWhiteSpace(s.DisplayIcon) &&
                normExe.Equals(ExtractCleanPath(s.DisplayIcon).Replace('/', '\\'), StringComparison.OrdinalIgnoreCase));
            if (iconMatch != null) return iconMatch;
        }

        // Priority 3: Exact process name match (stripped .exe, min 4 chars to prevent false matches like "cmd" or "app")
        string cleanProc = Path.GetFileNameWithoutExtension(processName ?? "").Trim();
        if (cleanProc.Length >= 4)
        {
            string compactProc = cleanProc.Replace(" ", "");
            return softwareList.FirstOrDefault(s =>
                s.Name.Length >= 4 &&
                (s.Name.Equals(cleanProc, StringComparison.OrdinalIgnoreCase) ||
                 s.Name.Replace(" ", "").Equals(compactProc, StringComparison.OrdinalIgnoreCase)));
        }

        return null;
    }

    private static string ExtractCleanPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string clean = raw.Trim('\"', ' ');
        int comma = clean.IndexOf(',');
        if (comma > 0) clean = clean[..comma].Trim('\"', ' ');
        return clean;
    }
}
