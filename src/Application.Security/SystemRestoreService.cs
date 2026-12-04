using System.Diagnostics;
using System.Text;

namespace Application.Security;

public sealed class SystemRestoreService
{
    /// <summary>
    /// Tente de créer un point de restauration système Windows via Checkpoint-Computer.
    /// Nécessite des privilèges d'élévation Windows ; en cas de refus ou de service désactivé, renvoie false sans bloquer.
    /// </summary>
    public static async Task<(bool Success, string Message)> CreateRestorePointAsync(string description, CancellationToken ct = default)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var cleanDesc = (description ?? "SoftwareManager").Replace("\"", "").Replace("'", "").Trim();
            if (cleanDesc.Length > 128) cleanDesc = cleanDesc[..128];
            var script = $"Checkpoint-Computer -Description '{cleanDesc}' -RestorePointType 'APPLICATION_UNINSTALL' -ErrorAction Stop";
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -EncodedCommand {encoded}",
                Verb = "runas", // Demande l'élévation UAC si nécessaire
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var p = Process.Start(psi);
            if (p == null) return (false, "Impossible de lancer le processus de restauration.");

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

            try
            {
                await p.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return (false, "Délai dépassé (45s) lors de la création du point de restauration.");
            }

            if (p.ExitCode == 0)
            {
                return (true, "Point de restauration créé avec succès.");
            }
            return (false, $"Windows a retourné le code {p.ExitCode} lors de la création du point de restauration.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, $"Échec de création du point de restauration : {ex.Message}");
        }
    }
}
