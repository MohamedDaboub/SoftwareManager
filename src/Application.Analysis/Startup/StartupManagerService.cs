using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;
using Microsoft.Win32;

namespace Application.Analysis.Startup;

public class StartupManagerService : IStartupManagerService
{
    private static readonly HashSet<string> ProtectedServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService",
        "RpcSs", "RpcEptMapper", "DcomLaunch", "PlugPlay",
        "EventLog", "Schedule", "CryptSvc", "Audiosrv",
        "SamSs", "LsapSvc", "LSM", "CoreMessagingRegistrar"
    };

    private static readonly HashSet<string> HighImpactKnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Steam", "EpicGamesLauncher", "Epic Games Launcher", "Discord", "Spotify",
        "Docker Desktop", "Docker", "OneDrive", "Dropbox", "GoogleDrive", "Creative Cloud",
        "Adobe Creative Cloud", "Battle.net", "Origin", "EA Desktop", "RiotClient"
    };

    public async Task<List<StartupItem>> GetStartupItemsAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var items = new List<StartupItem>();

            // 1. HKCU\...\Run
            ScanRegistryRunKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryCurrentUserRun, "Registre (Utilisateur : Run)", items);

            // 2. HKCU\...\RunOnce
            ScanRegistryRunKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupLocationType.RegistryCurrentUserRunOnce, "Registre (Utilisateur : RunOnce)", items);

            // 3. HKLM\...\Run
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryLocalMachineRun, "Registre (Système : Run)", items);

            // 4. HKLM\...\RunOnce
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupLocationType.RegistryLocalMachineRunOnce, "Registre (Système : RunOnce)", items);

            // 5. HKLM WOW6432Node
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryLocalMachineRun, "Registre (Système 32-bit : Run)", items);

            // 6. User Startup folder
            string userStartup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            ScanStartupFolder(userStartup, StartupLocationType.StartupFolderUser, "Dossier Démarrage (Utilisateur)", items);

            // 7. Common Startup folder
            string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            ScanStartupFolder(commonStartup, StartupLocationType.StartupFolderCommon, "Dossier Démarrage (Tous les utilisateurs)", items);

            // Associate with installed software & calculate impact
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnrichStartupItem(item, softwareList);
            }

            return items;
        }, cancellationToken);
    }

    private void ScanRegistryRunKey(
        RegistryKey root,
        string subKeyPath,
        StartupLocationType locType,
        string displayLocation,
        List<StartupItem> results)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath, writable: false);
            if (key == null) return;

            // Load StartupApproved states if available
            var approvedStatus = LoadStartupApprovedStates();

            foreach (string name in key.GetValueNames())
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                var rawValue = key.GetValue(name);
                if (rawValue == null) continue;

                string commandLine = rawValue.ToString() ?? "";
                string exePath = ExtractExecutablePath(commandLine);

                bool isEnabled = true;
                if (approvedStatus.TryGetValue(name, out bool approved))
                {
                    isEnabled = approved;
                }

                results.Add(new StartupItem
                {
                    Name = name,
                    CommandLine = commandLine,
                    ExecutablePath = exePath,
                    LocationType = locType,
                    LocationDisplay = displayLocation,
                    IsEnabled = isEnabled
                });
            }
        }
        catch
        {
            // Ignore access errors on restricted keys
        }
    }

    private void ScanStartupFolder(
        string folderPath,
        StartupLocationType locType,
        string displayLocation,
        List<StartupItem> results)
    {
        try
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath)) return;

            var approvedStatus = LoadStartupApprovedStates();

            foreach (var file in Directory.GetFiles(folderPath))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".lnk" or ".bat" or ".cmd" or ".exe" or ".vbs")) continue;

                string name = Path.GetFileNameWithoutExtension(file);
                bool isEnabled = true;
                if (approvedStatus.TryGetValue(Path.GetFileName(file), out bool appVal))
                    isEnabled = appVal;
                else if (approvedStatus.TryGetValue(name, out bool appVal2))
                    isEnabled = appVal2;

                results.Add(new StartupItem
                {
                    Name = name,
                    CommandLine = file,
                    ExecutablePath = file,
                    LocationType = locType,
                    LocationDisplay = displayLocation,
                    IsEnabled = isEnabled
                });
            }
        }
        catch
        {
            // Ignore directory access errors
        }
    }

    private Dictionary<string, bool> LoadStartupApprovedStates()
    {
        var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", false);
            if (key != null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (key.GetValue(name) is byte[] bytes && bytes.Length > 0)
                    {
                        // 0x02 = Enabled, 0x03 (or other) = Disabled
                        dict[name] = bytes[0] == 0x02;
                    }
                }
            }
        }
        catch { }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", false);
            if (key != null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (key.GetValue(name) is byte[] bytes && bytes.Length > 0)
                    {
                        dict[name] = bytes[0] == 0x02;
                    }
                }
            }
        }
        catch { }

        return dict;
    }

    private void EnrichStartupItem(StartupItem item, IReadOnlyList<InstalledSoftware>? softwareList)
    {
        // Publisher & details from executable
        if (!string.IsNullOrEmpty(item.ExecutablePath) && File.Exists(item.ExecutablePath))
        {
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(item.ExecutablePath);
                if (!string.IsNullOrWhiteSpace(vi.CompanyName))
                    item.Publisher = vi.CompanyName.Trim();
                else if (!string.IsNullOrWhiteSpace(vi.ProductName))
                    item.Publisher = vi.ProductName.Trim();
            }
            catch { }
        }

        // Link with installed software
        if (softwareList != null && softwareList.Count > 0)
        {
            var match = softwareList.FirstOrDefault(s =>
                (!string.IsNullOrEmpty(item.ExecutablePath) && !string.IsNullOrEmpty(s.InstallLocation) &&
                 item.ExecutablePath.StartsWith(s.InstallLocation, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrEmpty(item.ExecutablePath) && !string.IsNullOrEmpty(s.DisplayIcon) &&
                 item.ExecutablePath.Equals(ExtractExecutablePath(s.DisplayIcon), StringComparison.OrdinalIgnoreCase)) ||
                s.Name.Equals(item.Name, StringComparison.OrdinalIgnoreCase) ||
                item.Name.Contains(s.Name, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                item.LinkedSoftwareId = match.Id;
                item.LinkedSoftwareName = match.Name;
                if (string.IsNullOrEmpty(item.Publisher) && !string.IsNullOrEmpty(match.Publisher))
                    item.Publisher = match.Publisher;
            }
        }

        // Assess Impact
        AssessStartupImpact(item);
    }

    private void AssessStartupImpact(StartupItem item)
    {
        if (HighImpactKnownNames.Contains(item.Name) ||
            (!string.IsNullOrEmpty(item.LinkedSoftwareName) && HighImpactKnownNames.Contains(item.LinkedSoftwareName)))
        {
            item.Impact = StartupImpact.High;
            item.ImpactReason = "Application complète et volumineuse avec multiples processus d'arrière-plan";
            return;
        }

        if (!string.IsNullOrEmpty(item.ExecutablePath) && File.Exists(item.ExecutablePath))
        {
            try
            {
                var fi = new FileInfo(item.ExecutablePath);
                if (fi.Length > 20 * 1024 * 1024)
                {
                    item.Impact = StartupImpact.High;
                    item.ImpactReason = $"Exécutable volumineux ({fi.Length / (1024 * 1024)} Mo)";
                    return;
                }
                if (fi.Length > 3 * 1024 * 1024)
                {
                    item.Impact = StartupImpact.Medium;
                    item.ImpactReason = $"Exécutable modéré ({fi.Length / (1024 * 1024)} Mo)";
                    return;
                }
            }
            catch { }
        }

        if (item.Name.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
            item.CommandLine.Contains("update", StringComparison.OrdinalIgnoreCase) ||
            item.CommandLine.Contains("tray", StringComparison.OrdinalIgnoreCase))
        {
            item.Impact = StartupImpact.Medium;
            item.ImpactReason = "Vérificateur de mise à jour ou icône de barre d'état";
            return;
        }

        item.Impact = StartupImpact.Low;
        item.ImpactReason = "Agent léger avec faible impact sur le temps de chargement";
    }

    public async Task<bool> ToggleStartupItemAsync(StartupItem item, bool enable, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                // Write to StartupApproved key
                string subPath = item.LocationType is StartupLocationType.StartupFolderUser or StartupLocationType.StartupFolderCommon
                    ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder"
                    : @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

                using var key = Registry.CurrentUser.CreateSubKey(subPath, writable: true);
                if (key != null)
                {
                    byte[] data = new byte[12];
                    data[0] = (byte)(enable ? 0x02 : 0x03);
                    key.SetValue(item.Name, data, RegistryValueKind.Binary);
                    item.IsEnabled = enable;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to toggle startup item {item.Name}: {ex.Message}");
            }
            return false;
        }, cancellationToken);
    }

    public async Task<List<BackgroundServiceItem>> GetBackgroundServicesAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var services = new List<BackgroundServiceItem>();

            // Query live running/stopped states from sc.exe query state= all
            var liveStates = QueryServiceLiveStates();

            // Read registry HKLM\SYSTEM\CurrentControlSet\Services
            try
            {
                using var servicesKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services", false);
                if (servicesKey != null)
                {
                    foreach (string serviceName in servicesKey.GetSubKeyNames())
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        try
                        {
                            using var subKey = servicesKey.OpenSubKey(serviceName, false);
                            if (subKey == null) continue;

                            // Filter: must have ImagePath
                            var rawImagePath = subKey.GetValue("ImagePath");
                            if (rawImagePath == null) continue;

                            string imagePath = rawImagePath.ToString() ?? "";
                            string binaryExe = ExtractExecutablePath(imagePath);

                            // Skip kernel drivers (type 1 or 2)
                            var rawType = subKey.GetValue("Type");
                            int type = rawType is int t ? t : 0;
                            if (type == 1 || type == 2) continue; // Kernel/FileSystem driver

                            string displayName = subKey.GetValue("DisplayName")?.ToString() ?? serviceName;
                            string description = subKey.GetValue("Description")?.ToString() ?? "";
                            string account = subKey.GetValue("ObjectName")?.ToString() ?? "";

                            int startVal = subKey.GetValue("Start") is int s ? s : 3;
                            ServiceStartupType startupType = startVal switch
                            {
                                2 => ServiceStartupType.Automatic,
                                3 => ServiceStartupType.Manual,
                                4 => ServiceStartupType.Disabled,
                                _ => ServiceStartupType.Unknown
                            };

                            ServiceStatus status = ServiceStatus.Stopped;
                            if (liveStates.TryGetValue(serviceName, out var liveStatus))
                                status = liveStatus;

                            bool isProtected = ProtectedServiceNames.Contains(serviceName) ||
                                               binaryExe.Contains(@"Windows Defender", StringComparison.OrdinalIgnoreCase) ||
                                               binaryExe.Contains(@"SecurityHealth", StringComparison.OrdinalIgnoreCase);

                            bool isThirdParty = !isProtected &&
                                                !binaryExe.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);

                            var serviceItem = new BackgroundServiceItem
                            {
                                ServiceName = serviceName,
                                DisplayName = displayName,
                                Description = description,
                                BinaryPath = binaryExe,
                                StartupType = startupType,
                                Status = status,
                                Account = account,
                                IsProtected = isProtected,
                                IsThirdParty = isThirdParty
                            };

                            // Publisher from exe
                            if (!string.IsNullOrEmpty(binaryExe) && File.Exists(binaryExe))
                            {
                                try
                                {
                                    var vi = FileVersionInfo.GetVersionInfo(binaryExe);
                                    if (!string.IsNullOrWhiteSpace(vi.CompanyName))
                                        serviceItem.Publisher = vi.CompanyName.Trim();
                                }
                                catch { }
                            }

                            // Link to software
                            if (softwareList != null && softwareList.Count > 0)
                            {
                                var match = softwareList.FirstOrDefault(s =>
                                    (!string.IsNullOrEmpty(binaryExe) && !string.IsNullOrEmpty(s.InstallLocation) &&
                                     binaryExe.StartsWith(s.InstallLocation, StringComparison.OrdinalIgnoreCase)) ||
                                    (!string.IsNullOrEmpty(serviceItem.Publisher) && !string.IsNullOrEmpty(s.Publisher) &&
                                     serviceItem.Publisher.Equals(s.Publisher, StringComparison.OrdinalIgnoreCase)) ||
                                    displayName.Contains(s.Name, StringComparison.OrdinalIgnoreCase) ||
                                    serviceName.Contains(s.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase));

                                if (match != null)
                                {
                                    serviceItem.LinkedSoftwareId = match.Id;
                                    serviceItem.LinkedSoftwareName = match.Name;
                                    if (string.IsNullOrEmpty(serviceItem.Publisher) && !string.IsNullOrEmpty(match.Publisher))
                                        serviceItem.Publisher = match.Publisher;
                                }
                            }

                            services.Add(serviceItem);
                        }
                        catch { }
                    }
                }
            }
            catch { }

            return services;
        }, cancellationToken);
    }

    private Dictionary<string, ServiceStatus> QueryServiceLiveStates()
    {
        var dict = new Dictionary<string, ServiceStatus>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = "query state= all",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                string? currentService = null;
                while (!proc.StandardOutput.EndOfStream)
                {
                    string? line = proc.StandardOutput.ReadLine();
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    var matchName = Regex.Match(line, @"^SERVICE_NAME:\s*(.+)$", RegexOptions.IgnoreCase);
                    if (matchName.Success)
                    {
                        currentService = matchName.Groups[1].Value.Trim();
                        continue;
                    }

                    if (currentService != null)
                    {
                        var matchState = Regex.Match(line, @"^\s*STATE\s*:\s*\d+\s+([A-Z_]+)", RegexOptions.IgnoreCase);
                        if (matchState.Success)
                        {
                            string stateStr = matchState.Groups[1].Value.Trim().ToUpperInvariant();
                            dict[currentService] = stateStr switch
                            {
                                "RUNNING" => ServiceStatus.Running,
                                "STOPPED" => ServiceStatus.Stopped,
                                "PAUSED" => ServiceStatus.Paused,
                                _ => ServiceStatus.Unknown
                            };
                            currentService = null;
                        }
                    }
                }
                proc.WaitForExit(3000);
            }
        }
        catch { }

        return dict;
    }

    public async Task<bool> ChangeServiceStartupTypeAsync(
        BackgroundServiceItem service,
        ServiceStartupType newType,
        CancellationToken cancellationToken = default)
    {
        if (service.IsProtected)
            throw new InvalidOperationException($"Le service critique {service.ServiceName} est protégé et ne peut être modifié.");

        return await Task.Run(() =>
        {
            string startArg = newType switch
            {
                ServiceStartupType.Automatic => "auto",
                ServiceStartupType.Manual => "demand",
                ServiceStartupType.Disabled => "disabled",
                _ => "demand"
            };

            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"config \"{service.ServiceName}\" start= {startArg}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                proc.WaitForExit(5000);
                if (proc.ExitCode == 0)
                {
                    service.StartupType = newType;
                    return true;
                }
            }
            return false;
        }, cancellationToken);
    }

    public async Task<bool> StartServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"start \"{service.ServiceName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                proc.WaitForExit(7000);
                if (proc.ExitCode == 0)
                {
                    service.Status = ServiceStatus.Running;
                    return true;
                }
            }
            return false;
        }, cancellationToken);
    }

    public async Task<bool> StopServiceAsync(BackgroundServiceItem service, CancellationToken cancellationToken = default)
    {
        if (service.IsProtected)
            throw new InvalidOperationException($"Le service {service.ServiceName} est protégé et ne peut pas être arrêté.");

        return await Task.Run(() =>
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sc.exe",
                Arguments = $"stop \"{service.ServiceName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                proc.WaitForExit(7000);
                if (proc.ExitCode == 0)
                {
                    service.Status = ServiceStatus.Stopped;
                    return true;
                }
            }
            return false;
        }, cancellationToken);
    }

    public async Task<List<ScheduledTaskItem>> GetScheduledTasksAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var tasks = new List<ScheduledTaskItem>();

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = "/query /fo csv /v",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.Default
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    using var reader = proc.StandardOutput;
                    string? headerLine = reader.ReadLine();
                    if (headerLine != null)
                    {
                        var headers = ParseCsvRow(headerLine);
                        int idxName = FindColumnIndex(headers, "Nom de la tâche", "TaskName");
                        int idxAction = FindColumnIndex(headers, "Tâche à exécuter", "Task To Run");
                        int idxAuthor = FindColumnIndex(headers, "Auteur", "Author");
                        int idxStatus = FindColumnIndex(headers, "Statut", "Status");
                        int idxSchedule = FindColumnIndex(headers, "Statut de la tâche planifiée", "Scheduled Task State");
                        int idxLastRun = FindColumnIndex(headers, "Heure de la dernière exécution", "Last Run Time");
                        int idxNextRun = FindColumnIndex(headers, "Prochaine exécution", "Next Run Time");

                        while (!reader.EndOfStream)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            string? rowLine = reader.ReadLine();
                            if (string.IsNullOrWhiteSpace(rowLine)) continue;

                            var row = ParseCsvRow(rowLine);
                            if (row.Count <= Math.Max(idxName, idxAction)) continue;

                            string taskName = idxName >= 0 && idxName < row.Count ? row[idxName] : "";
                            string action = idxAction >= 0 && idxAction < row.Count ? row[idxAction] : "";
                            string author = idxAuthor >= 0 && idxAuthor < row.Count ? row[idxAuthor] : "";
                            string statusStr = idxStatus >= 0 && idxStatus < row.Count ? row[idxStatus] : "";
                            string schedState = idxSchedule >= 0 && idxSchedule < row.Count ? row[idxSchedule] : "";

                            if (string.IsNullOrWhiteSpace(taskName)) continue;

                            bool isProtected = taskName.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);
                            bool isThirdParty = !isProtected &&
                                                !taskName.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase);

                            bool isEnabled = !schedState.Contains("Désactiv", StringComparison.OrdinalIgnoreCase) &&
                                             !statusStr.Contains("Désactiv", StringComparison.OrdinalIgnoreCase);

                            ScheduledTaskState state = statusStr.ToLowerInvariant() switch
                            {
                                var s when s.Contains("en cours") || s.Contains("running") => ScheduledTaskState.Running,
                                var s when s.Contains("prêt") || s.Contains("ready") => ScheduledTaskState.Ready,
                                var s when s.Contains("désactiv") || s.Contains("disabled") => ScheduledTaskState.Disabled,
                                _ => ScheduledTaskState.Unknown
                            };

                            DateTime? lastRun = null;
                            if (idxLastRun >= 0 && idxLastRun < row.Count && DateTime.TryParse(row[idxLastRun], out var lr))
                                lastRun = lr;

                            DateTime? nextRun = null;
                            if (idxNextRun >= 0 && idxNextRun < row.Count && DateTime.TryParse(row[idxNextRun], out var nr))
                                nextRun = nr;

                            var item = new ScheduledTaskItem
                            {
                                TaskName = taskName,
                                TaskPath = taskName,
                                Author = author,
                                Action = action,
                                TriggerDescription = schedState,
                                State = state,
                                IsEnabled = isEnabled,
                                LastRunTime = lastRun,
                                NextRunTime = nextRun,
                                IsProtected = isProtected,
                                IsThirdParty = isThirdParty
                            };

                            // Link with software
                            if (softwareList != null && softwareList.Count > 0)
                            {
                                string cleanExe = ExtractExecutablePath(action);
                                var match = softwareList.FirstOrDefault(s =>
                                    (!string.IsNullOrEmpty(cleanExe) && !string.IsNullOrEmpty(s.InstallLocation) &&
                                     cleanExe.StartsWith(s.InstallLocation, StringComparison.OrdinalIgnoreCase)) ||
                                    (!string.IsNullOrEmpty(author) && !string.IsNullOrEmpty(s.Publisher) &&
                                     author.Contains(s.Publisher, StringComparison.OrdinalIgnoreCase)) ||
                                    taskName.Contains(s.Name, StringComparison.OrdinalIgnoreCase));

                                if (match != null)
                                {
                                    item.LinkedSoftwareId = match.Id;
                                    item.LinkedSoftwareName = match.Name;
                                }
                            }

                            tasks.Add(item);
                        }
                    }
                    proc.WaitForExit(5000);
                }
            }
            catch { }

            return tasks;
        }, cancellationToken);
    }

    public async Task<bool> ToggleScheduledTaskAsync(ScheduledTaskItem task, bool enable, CancellationToken cancellationToken = default)
    {
        if (task.IsProtected)
            throw new InvalidOperationException($"La tâche système {task.TaskName} est protégée et ne peut pas être modifiée.");

        return await Task.Run(() =>
        {
            string flag = enable ? "/enable" : "/disable";
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/change /tn \"{task.TaskName}\" {flag}",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                proc.WaitForExit(5000);
                if (proc.ExitCode == 0)
                {
                    task.IsEnabled = enable;
                    task.State = enable ? ScheduledTaskState.Ready : ScheduledTaskState.Disabled;
                    return true;
                }
            }
            return false;
        }, cancellationToken);
    }

    private static int FindColumnIndex(List<string> headers, params string[] candidates)
    {
        for (int i = 0; i < headers.Count; i++)
        {
            foreach (var c in candidates)
            {
                if (headers[i].Contains(c, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
        }
        return -1;
    }

    private static List<string> ParseCsvRow(string row)
    {
        var list = new List<string>();
        bool inQuotes = false;
        var sb = new StringBuilder();

        for (int i = 0; i < row.Length; i++)
        {
            char ch = row[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < row.Length && row[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == ',' && !inQuotes)
            {
                list.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }
        list.Add(sb.ToString().Trim());
        return list;
    }

    public static string ExtractExecutablePath(string commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return "";

        string trimmed = commandLine.Trim();
        if (trimmed.StartsWith("\""))
        {
            int nextQuote = trimmed.IndexOf('"', 1);
            if (nextQuote > 1)
                return trimmed[1..nextQuote].Trim();
        }

        // Find .exe
        int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return trimmed[..(exeIdx + 4)].Trim('"', ' ');

        return trimmed.Split(' ')[0].Trim('"', ' ');
    }
}
