using System.ComponentModel;
using System.Diagnostics;

namespace Application.Uninstaller;

/// <summary>Lance le désinstalleur via ShellExecute : Windows affiche lui-même l'invite UAC si le manifeste de l'installeur l'exige.</summary>
public sealed class WindowsProcessRunner : IProcessRunner
{
    public async Task<ProcessRunResult> RunAsync(string fileName, string arguments, bool waitForExit, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = fileName, Arguments = arguments, UseShellExecute = true };
            using var p = Process.Start(psi);
            if (p is null) return new ProcessRunResult(false, null, "Le processus n'a pas pu démarrer.");
            if (!waitForExit) return new ProcessRunResult(true, null, null);
            await p.WaitForExitAsync(ct);
            return new ProcessRunResult(true, p.ExitCode, null);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new ProcessRunResult(false, null, "Demande d'élévation annulée.", ElevationDenied: true);
        }
        catch (Win32Exception ex)
        {
            return new ProcessRunResult(false, null, ex.Message);
        }
    }
}
