using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Application.Core.Models;
using Microsoft.Win32;

namespace Application.Analysis.Startup;

public class StartupManagerService : IStartupManagerService
{
    static StartupManagerService()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    [DllImport("shlwapi.dll", BestFitMapping = false, CharSet = CharSet.Unicode, ExactSpelling = true, ThrowOnUnmappableChar = false)]
    private static extern int SHLoadIndirectString(string pszSource, StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    private static readonly HashSet<string> ProtectedServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "WinDefend", "WdNisSvc", "Sense", "SecurityHealthService",
        "RpcSs", "RpcEptMapper", "DcomLaunch", "PlugPlay",
        "EventLog", "Schedule", "CryptSvc", "Audiosrv", "AudioEndpointBuilder",
        "SamSs", "LsapSvc", "LSM", "CoreMessagingRegistrar",
        "BFE", "mpssvc", "Winmgmt", "Dhcp", "Dnscache", "nsi",
        "LanmanServer", "LanmanWorkstation", "Power", "ProfSvc",
        "BrokerInfrastructure", "StateRepository", "TokenBroker", "UserManager"
    };

    private static readonly HashSet<string> HighImpactKnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Steam", "EpicGamesLauncher", "Epic Games Launcher", "Discord", "Spotify",
        "Docker Desktop", "Docker", "OneDrive", "Dropbox", "GoogleDrive", "Creative Cloud",
        "Adobe Creative Cloud", "Battle.net", "Origin", "EA Desktop", "RiotClient"
    };

    private static readonly string WindowsDir =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

    private static readonly HashSet<string> GenericRootDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        @"C:",
        @"D:",
        WindowsDir,
        Path.Combine(WindowsDir, "System32"),
        Path.Combine(WindowsDir, "SysWOW64"),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles).TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86).TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\'),
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\'),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft").TrimEnd('\\'),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs").TrimEnd('\\'),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps").TrimEnd('\\')
    };

    public async Task<List<StartupItem>> GetStartupItemsAsync(
        IReadOnlyList<InstalledSoftware>? softwareList = null,
        CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var items = new List<StartupItem>();

            var hkcuRunApproved = LoadStartupApprovedStates(
                Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            var hkcuFolderApproved = LoadStartupApprovedStates(
                Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");
            var hklmRunApproved = LoadStartupApprovedStates(
                Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
            var hklmRun32Approved = LoadStartupApprovedStates(
                Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32");
            var hklmFolderApproved = LoadStartupApprovedStates(
                Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");

            // 1. HKCU\...\Run
            ScanRegistryRunKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryCurrentUserRun, isWow6432: false,
                "Registre (Utilisateur : Run)", hkcuRunApproved, items);

            // 2. HKCU\...\RunOnce
            ScanRegistryRunKey(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupLocationType.RegistryCurrentUserRunOnce, isWow6432: false,
                "Registre (Utilisateur : RunOnce)", hkcuRunApproved, items);

            // 3. HKLM\...\Run
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryLocalMachineRun, isWow6432: false,
                "Registre (Système : Run)", hklmRunApproved, items);

            // 4. HKLM\...\RunOnce
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                StartupLocationType.RegistryLocalMachineRunOnce, isWow6432: false,
                "Registre (Système : RunOnce)", hklmRunApproved, items);

            // 5. HKLM WOW6432Node
            ScanRegistryRunKey(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
                StartupLocationType.RegistryLocalMachineRun, isWow6432: true,
                "Registre (Système 32-bit : Run)", hklmRun32Approved, items);

            // 6. User Startup folder
            string userStartup = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            ScanStartupFolder(userStartup, StartupLocationType.StartupFolderUser,
                "Dossier Démarrage (Utilisateur)", hkcuFolderApproved, items);

            // 7. Common Startup folder
            string commonStartup = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            ScanStartupFolder(commonStartup, StartupLocationType.StartupFolderCommon,
                "Dossier Démarrage (Tous les utilisateurs)", hklmFolderApproved, items);

            // Associate with installed software & calculate impact
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                EnrichStartupItem(item, softwareList);
            }

            return items;
        }, cancellationToken);
    }

    private static void ScanRegistryRunKey(
        RegistryKey root,
        string subKeyPath,
        StartupLocationType locType,
        bool isWow6432,
        string displayLocation,
        IReadOnlyDictionary<string, bool> approvedStatus,
        List<StartupItem> results)
    {
        try
        {
            using var key = root.OpenSubKey(subKeyPath, writable: false);
            if (key == null) return;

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

                bool isProtected = name.Equals("SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
                                   exePath.Contains("SecurityHealthSystray", StringComparison.OrdinalIgnoreCase);

                results.Add(new StartupItem
                {
                    Name = name,
                    CommandLine = commandLine,
                    ExecutablePath = exePath,
                    LocationType = locType,
                    IsWow6432 = isWow6432,
                    LocationDisplay = displayLocation,
                    IsEnabled = isEnabled,
                    IsProtected = isProtected
                });
            }
        }
        catch
        {
            // Ignore access errors on restricted keys
        }
    }

    private static void ScanStartupFolder(
        string folderPath,
        StartupLocationType locType,
        string displayLocation,
        IReadOnlyDictionary<string, bool> approvedStatus,
        List<StartupItem> results)
    {
        try
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath)) return;

            foreach (var file in Directory.GetFiles(folderPath))
            {
                string ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext is not (".lnk" or ".bat" or ".cmd" or ".exe" or ".vbs")) continue;

                string fileName = Path.GetFileName(file);
                string name = Path.GetFileNameWithoutExtension(file);
                bool isEnabled = true;
                if (approvedStatus.TryGetValue(fileName, out bool appVal))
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

    private static Dictionary<string, bool> LoadStartupApprovedStates(RegistryKey root, string subKeyPath)
    {
        var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var key = root.OpenSubKey(subKeyPath, false);
            if (key != null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (key.GetValue(name) is byte[] bytes && bytes.Length > 0)
                    {
                        // Windows StartupApproved: 0x02 or 0x06 (even) = Enabled; 0x03 or 0x07 (odd) = Disabled
                        dict[name] = (bytes[0] & 0x01) == 0;
                    }
                }
            }
        }
        catch { }

        return dict;
    }

    private void EnrichStartupItem(StartupItem item, IReadOnlyList<InstalledSoftware>? softwareList)
    {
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

        if (softwareList != null && softwareList.Count > 0)
        {
            var match = FindMatchingSoftware(item.Name, item.ExecutablePath, softwareList);
            if (match != null)
            {
                item.LinkedSoftwareId = match.Id;
                item.LinkedSoftwareName = match.Name;
                if (string.IsNullOrEmpty(item.Publisher) && !string.IsNullOrEmpty(match.Publisher))
                    item.Publisher = match.Publisher;
            }
        }

        AssessStartupImpact(item);
    }

    public static InstalledSoftware? FindMatchingSoftware(
        string itemName,
        string? executablePath,
        IReadOnlyList<InstalledSoftware> softwareList)
    {
        if (softwareList.Count == 0)
            return null;

        static bool NamesOverlap(string startupName, string softwareName) =>
            (startupName.Length >= 4 && softwareName.Contains(startupName, StringComparison.OrdinalIgnoreCase)) ||
            (softwareName.Length >= 5 && startupName.Contains(softwareName, StringComparison.OrdinalIgnoreCase));

        bool hasExe = !string.IsNullOrEmpty(executablePath);

        return
            (hasExe
                ? softwareList
                    .Where(s => !string.IsNullOrEmpty(s.DisplayIcon) &&
                                executablePath!.Equals(ExtractExecutablePath(s.DisplayIcon), StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(s => NamesOverlap(itemName, s.Name))
                    .FirstOrDefault()
                : null)
            ?? (hasExe
                ? softwareList
                    .Where(s => PathStartsWith(executablePath, s.InstallLocation) && NamesOverlap(itemName, s.Name))
                    .OrderByDescending(s => s.InstallLocation!.Length)
                    .FirstOrDefault()
                : null)
            ?? softwareList.FirstOrDefault(s => s.Name.Equals(itemName, StringComparison.OrdinalIgnoreCase))
            ?? softwareList
                .Where(s => NamesOverlap(itemName, s.Name))
                .OrderByDescending(s => s.Name.Length)
                .FirstOrDefault()
            ?? (hasExe
                ? softwareList
                    .Where(s => PathStartsWith(executablePath, s.InstallLocation))
                    .OrderByDescending(s => s.InstallLocation!.Length)
                    .FirstOrDefault()
                : null);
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
        if (item.IsProtected)
        {
            item.NotifyPropertyChanged(nameof(StartupItem.IsEnabled));
            return false;
        }

        return await Task.Run(() =>
        {
            try
            {
                bool isLocalMachine = item.LocationType is
                    StartupLocationType.RegistryLocalMachineRun or
                    StartupLocationType.RegistryLocalMachineRunOnce or
                    StartupLocationType.StartupFolderCommon;

                RegistryKey root = isLocalMachine ? Registry.LocalMachine : Registry.CurrentUser;

                string subPath = item.LocationType is StartupLocationType.StartupFolderUser or StartupLocationType.StartupFolderCommon
                    ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder"
                    : item.IsWow6432
                        ? @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32"
                        : @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

                string valueName = item.LocationType is StartupLocationType.StartupFolderUser or StartupLocationType.StartupFolderCommon
                    && !string.IsNullOrEmpty(item.CommandLine)
                    ? Path.GetFileName(item.CommandLine)
                    : item.Name;

                using var key = root.CreateSubKey(subPath, writable: true);
                if (key != null)
                {
                    byte[] data = new byte[12];
                    data[0] = (byte)(enable ? 0x02 : 0x03);
                    key.SetValue(valueName, data, RegistryValueKind.Binary);
                    item.IsEnabled = enable;
                    return true;
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                Debug.WriteLine($"Admin privileges required to toggle {item.Name}: {ex.Message}");
            }
            catch (SecurityException ex)
            {
                Debug.WriteLine($"Security exception toggling {item.Name}: {ex.Message}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to toggle startup item {item.Name}: {ex.Message}");
            }

            item.NotifyPropertyChanged(nameof(StartupItem.IsEnabled));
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
            var liveStates = QueryServiceLiveStates();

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

                            var rawImagePath = subKey.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                            if (rawImagePath == null) continue;

                            string imagePath = rawImagePath.ToString() ?? "";
                            string binaryExe = ExtractExecutablePath(NormalizeSystemPath(imagePath));

                            int type = subKey.GetValue("Type") is int t ? t : 0;
                            if (type is 1 or 2) continue; // Kernel / FileSystem driver

                            string rawDisplayName = subKey.GetValue("DisplayName")?.ToString() ?? serviceName;
                            string displayName = ResolveIndirectString(rawDisplayName, serviceName);
                            string rawDescription = subKey.GetValue("Description")?.ToString() ?? "";
                            string description = ResolveIndirectString(rawDescription, string.Empty);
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

                            string publisher = string.Empty;
                            if (!string.IsNullOrEmpty(binaryExe) && File.Exists(binaryExe))
                            {
                                try
                                {
                                    var vi = FileVersionInfo.GetVersionInfo(binaryExe);
                                    if (!string.IsNullOrWhiteSpace(vi.CompanyName))
                                        publisher = vi.CompanyName.Trim();
                                }
                                catch { }
                            }

                            bool isWindowsBinary = IsWindowsSystemBinary(binaryExe);
                            bool isMicrosoftPublisher = publisher.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

                            bool isProtected = ProtectedServiceNames.Contains(serviceName) ||
                                               binaryExe.Contains(@"Windows Defender", StringComparison.OrdinalIgnoreCase) ||
                                               binaryExe.Contains(@"SecurityHealth", StringComparison.OrdinalIgnoreCase) ||
                                               (isWindowsBinary && isMicrosoftPublisher && startupType == ServiceStartupType.Automatic);

                            bool isThirdParty = !isProtected &&
                                                !isWindowsBinary &&
                                                !isMicrosoftPublisher &&
                                                !string.IsNullOrEmpty(binaryExe);

                            var serviceItem = new BackgroundServiceItem
                            {
                                ServiceName = serviceName,
                                DisplayName = displayName,
                                Description = description,
                                BinaryPath = binaryExe,
                                StartupType = startupType,
                                Status = status,
                                Account = account,
                                Publisher = publisher,
                                IsProtected = isProtected,
                                IsThirdParty = isThirdParty
                            };

                            if (softwareList != null && softwareList.Count > 0)
                            {
                                var match = softwareList.FirstOrDefault(s =>
                                    PathStartsWith(binaryExe, s.InstallLocation) ||
                                    (s.Name.Length >= 4 && displayName.Contains(s.Name, StringComparison.OrdinalIgnoreCase)) ||
                                    (s.Name.Length >= 4 && serviceName.Contains(s.Name.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)));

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
                StandardOutputEncoding = GetOemEncoding()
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
                        var matchState = Regex.Match(line, @"^\s*[^:\r\n]+\s*:\s*\d+\s+([A-Z_]+)", RegexOptions.IgnoreCase);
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
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                _ = proc.StandardOutput.ReadToEnd();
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
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                _ = proc.StandardOutput.ReadToEnd();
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
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var proc = Process.Start(psi);
            if (proc != null)
            {
                _ = proc.StandardOutput.ReadToEnd();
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
                    StandardOutputEncoding = GetOemEncoding()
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

                            // Skip repeated CSV header lines if schtasks repeats them per folder
                            if (string.IsNullOrWhiteSpace(taskName) ||
                                taskName.Equals("Nom de la tâche", StringComparison.OrdinalIgnoreCase) ||
                                taskName.Equals("TaskName", StringComparison.OrdinalIgnoreCase))
                                continue;

                            bool isProtected = taskName.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase);
                            bool isThirdParty = !isProtected &&
                                                !taskName.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase) &&
                                                !author.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

                            bool isEnabled = !schedState.Contains("Désactiv", StringComparison.OrdinalIgnoreCase) &&
                                             !schedState.Contains("Disabled", StringComparison.OrdinalIgnoreCase) &&
                                             !statusStr.Contains("Désactiv", StringComparison.OrdinalIgnoreCase) &&
                                             !statusStr.Contains("Disabled", StringComparison.OrdinalIgnoreCase);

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

                            if (softwareList != null && softwareList.Count > 0)
                            {
                                string cleanExe = ExtractExecutablePath(NormalizeSystemPath(action));
                                var match = softwareList.FirstOrDefault(s =>
                                    PathStartsWith(cleanExe, s.InstallLocation) ||
                                    (!string.IsNullOrEmpty(author) && !string.IsNullOrEmpty(s.Publisher) &&
                                     author.Contains(s.Publisher, StringComparison.OrdinalIgnoreCase)) ||
                                    (s.Name.Length >= 4 && taskName.Contains(s.Name, StringComparison.OrdinalIgnoreCase)));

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

            task.NotifyPropertyChanged(nameof(ScheduledTaskItem.IsEnabled));
            return false;
        }, cancellationToken);
    }

    public static bool PathStartsWith(string? candidatePath, string? rootDir)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(rootDir))
            return false;

        string normalizedCandidate = candidatePath.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
        string normalizedRoot = Environment.ExpandEnvironmentVariables(rootDir.Trim().Trim('"')).Replace('/', '\\').TrimEnd('\\');

        if (normalizedRoot.Length < 4 || GenericRootDirectories.Contains(normalizedRoot))
            return false;

        return normalizedCandidate.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase) ||
               normalizedCandidate.StartsWith(normalizedRoot + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeSystemPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return string.Empty;

        string expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim());
        if (expanded.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
        {
            expanded = Path.Combine(WindowsDir, expanded[@"\SystemRoot\".Length..]);
        }
        else if (expanded.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
        {
            expanded = Path.Combine(WindowsDir, expanded);
        }
        else if (expanded.StartsWith(@"\??\", StringComparison.OrdinalIgnoreCase))
        {
            expanded = expanded[4..];
        }
        return expanded;
    }

    public static bool IsWindowsSystemBinary(string? binaryPath)
    {
        if (string.IsNullOrWhiteSpace(binaryPath)) return false;

        string normalized = NormalizeSystemPath(binaryPath).Replace('/', '\\').Trim('"');
        if (normalized.StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase))
            return true;

        if (normalized.Equals("svchost.exe", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("services.exe", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("lsass.exe", StringComparison.OrdinalIgnoreCase))
            return true;

        return normalized.Contains(@"\WindowsApps\Microsoft.", StringComparison.OrdinalIgnoreCase) ||
               normalized.Contains(@"\Windows Defender\", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveIndirectString(string? rawValue, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawValue)) return fallback;
        string trimmed = rawValue.Trim();
        if (!trimmed.StartsWith('@')) return trimmed;

        try
        {
            var sb = new StringBuilder(512);
            if (SHLoadIndirectString(trimmed, sb, sb.Capacity, IntPtr.Zero) == 0)
            {
                string resolved = sb.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(resolved))
                    return resolved;
            }
        }
        catch { }

        return string.IsNullOrEmpty(fallback) ? "" : fallback;
    }

    private static Encoding GetOemEncoding()
    {
        try
        {
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch
        {
            return Encoding.Default;
        }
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

        string trimmed = NormalizeSystemPath(commandLine);
        if (trimmed.StartsWith("\""))
        {
            int nextQuote = trimmed.IndexOf('"', 1);
            if (nextQuote > 1)
                return trimmed[1..nextQuote].Trim();
        }

        int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
            return trimmed[..(exeIdx + 4)].Trim('"', ' ');

        return trimmed.Split(' ')[0].Trim('"', ' ');
    }
}
