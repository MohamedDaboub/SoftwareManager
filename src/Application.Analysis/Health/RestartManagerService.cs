using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Application.Analysis.Health;

public class RestartManagerService : IRestartManagerService
{
    private static readonly HashSet<string> ProtectedSystemProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "smss", "csrss", "wininit", "services",
        "lsass", "lsm", "winlogon", "fontdrvhost", "dwm", "explorer", "svchost",
        "conhost", "taskmgr", "sihost", "ctfmon", "SecurityHealthService"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct RM_UNIQUE_PROCESS
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    private enum RM_APP_TYPE
    {
        RmUnknownApp = 0,
        RmMainWindow = 1,
        RmOtherWindow = 2,
        RmService = 3,
        RmExplorer = 4,
        RmConsole = 5,
        RmCritical = 1000
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RM_PROCESS_INFO
    {
        public RM_UNIQUE_PROCESS Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;
        public RM_APP_TYPE ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle,
        uint nFiles,
        string[]? rgsFileNames,
        uint nApplications,
        [In] RM_UNIQUE_PROCESS[]? rgApplications,
        uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle,
        out uint pnProcInfoNeeded,
        ref uint pnProcInfo,
        [In, Out] RM_PROCESS_INFO[] rgAffectedApps,
        out uint lpdwRebootReasons);

    private const int ERROR_SUCCESS = 0;
    private const int ERROR_MORE_DATA = 234;

    public async Task<List<LockingProcessInfo>> FindLockingProcessesAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<LockingProcessInfo>();
            var validPaths = paths.Where(p => !string.IsNullOrWhiteSpace(p) && (File.Exists(p) || Directory.Exists(p))).ToArray();
            if (validPaths.Length == 0) return results;

            string sessionKey = Guid.NewGuid().ToString("N");
            int res = RmStartSession(out uint sessionHandle, 0, sessionKey);
            if (res != ERROR_SUCCESS) return results;

            try
            {
                res = RmRegisterResources(sessionHandle, (uint)validPaths.Length, validPaths, 0, null, 0, null);
                if (res != ERROR_SUCCESS) return results;

                uint nProcInfoNeeded = 0;
                uint nProcInfo = 0;
                uint lpdwRebootReasons = 0;

                res = RmGetList(sessionHandle, out nProcInfoNeeded, ref nProcInfo, Array.Empty<RM_PROCESS_INFO>(), out lpdwRebootReasons);
                if (res != ERROR_MORE_DATA && res != ERROR_SUCCESS) return results;
                if (nProcInfoNeeded == 0) return results;

                RM_PROCESS_INFO[] processInfos = Array.Empty<RM_PROCESS_INFO>();
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    processInfos = new RM_PROCESS_INFO[nProcInfoNeeded];
                    nProcInfo = nProcInfoNeeded;
                    res = RmGetList(sessionHandle, out nProcInfoNeeded, ref nProcInfo, processInfos, out lpdwRebootReasons);
                    if (res == ERROR_SUCCESS) break;
                    if (res != ERROR_MORE_DATA) return results;
                }
                if (res != ERROR_SUCCESS) return results;

                var seenPids = new HashSet<int>();
                for (int i = 0; i < nProcInfo; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int pid = processInfos[i].Process.dwProcessId;
                    if (pid <= 4 || seenPids.Contains(pid)) continue;
                    seenPids.Add(pid);

                    string procName = processInfos[i].strAppName;
                    string exePath = "";
                    string windowTitle = "";
                    bool hasWindow = false;
                    DateTime? startTime = null;

                    try
                    {
                        using var proc = Process.GetProcessById(pid);
                        procName = proc.ProcessName;
                        windowTitle = proc.MainWindowTitle;
                        hasWindow = proc.MainWindowHandle != IntPtr.Zero;
                        startTime = proc.StartTime;
                        try { exePath = proc.MainModule?.FileName ?? ""; } catch { }
                    }
                    catch
                    {
                        // Process might have terminated
                    }

                    bool isProtected = IsProtectedProcess(pid, procName);

                    results.Add(new LockingProcessInfo
                    {
                        ProcessId = pid,
                        ProcessName = procName,
                        ExecutablePath = exePath,
                        ApplicationType = (RestartManagerAppType)(int)processInfos[i].ApplicationType,
                        StartTime = startTime,
                        MainWindowTitle = windowTitle,
                        HasWindow = hasWindow,
                        IsProtected = isProtected
                    });
                }
            }
            finally
            {
                RmEndSession(sessionHandle);
            }

            return results;
        }, cancellationToken);
    }

    public async Task<bool> CloseProcessGracefullyAsync(int processId, int timeoutMs = 3000, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            if (IsProtectedProcess(processId))
                throw new InvalidOperationException($"Le processus système (PID {processId}) est protégé et ne peut être arrêté.");

            try
            {
                using var proc = Process.GetProcessById(processId);
                if (proc.HasExited) return true;

                // Tente une fermeture gracieuse via CloseMainWindow
                if (proc.MainWindowHandle != IntPtr.Zero)
                {
                    proc.CloseMainWindow();
                    if (proc.WaitForExit(timeoutMs))
                        return true;
                }

                return false;
            }
            catch (ArgumentException)
            {
                // Process already dead
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to close process {processId}: {ex.Message}");
                return false;
            }
        }, cancellationToken);
    }

    public async Task<bool> KillProcessAsync(int processId, CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            if (IsProtectedProcess(processId))
                throw new InvalidOperationException($"Le processus système (PID {processId}) est sanctuarisé et ne peut pas être arrêté de force.");

            try
            {
                using var proc = Process.GetProcessById(processId);
                if (proc.HasExited) return true;

                proc.Kill(entireProcessTree: true);
                return proc.WaitForExit(3000);
            }
            catch (ArgumentException)
            {
                // Already dead
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to kill process {processId}: {ex.Message}");
                return false;
            }
        }, cancellationToken);
    }

    public bool IsProtectedProcess(int processId, string? processName = null)
    {
        if (processId <= 4) return true;

        if (string.IsNullOrWhiteSpace(processName))
        {
            try
            {
                using var proc = Process.GetProcessById(processId);
                processName = proc.ProcessName;
            }
            catch
            {
                return false;
            }
        }

        if (ProtectedSystemProcessNames.Contains(processName))
            return true;

        try
        {
            using var proc = Process.GetProcessById(processId);
            string? exe = proc.MainModule?.FileName;
            if (!string.IsNullOrEmpty(exe))
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (exe.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
                {
                    // Windows System32 core components
                    if (exe.Contains(@"\System32\", StringComparison.OrdinalIgnoreCase) ||
                        exe.Contains(@"\SysWOW64\", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Access Denied en Session 0 / processus système protégé (PPL/NT AUTHORITY\SYSTEM)
            try
            {
                using var proc = Process.GetProcessById(processId);
                if (proc.SessionId == 0)
                    return true;
            }
            catch { }
        }
        catch { }

        return false;
    }
}
