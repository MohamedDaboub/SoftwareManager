using System.Diagnostics;

namespace Application.Security;

public sealed class SystemRestoreService
{
    /// <summary>
    /// Tente de créer un point de restauration système Windows via Checkpoint-Computer.
    /// Nécessite des privilèges d'élévation Windows ; en cas de refus ou de service désactivé, renvoie false sans bloquer.
    /// </summary>
    public static async Task<(bool Success, string Message)> CreateRestorePointAsync(string description, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            try
            {
                var cleanDesc = description.Replace("\"", "").Replace("'", "");
                var script = $"Checkpoint-Computer -Description '{cleanDesc}' -RestorePointType 'APPLICATION_UNINSTALL' -ErrorAction Stop";

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{script}\"",
                    Verb = "runas", // Demande l'élévation UAC si nécessaire
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using var p = Process.Start(psi);
                if (p == null) return (false, "Impossible de lancer le processus de restauration.");
                p.WaitForExit(45000); // 45s max

                if (p.ExitCode == 0)
                {
                    return (true, "Point de restauration créé avec succès.");
                }
                return (false, $"Windows a retourné le code {p.ExitCode} lors de la création du point de restauration.");
            }
            catch (Exception ex)
            {
                return (false, $"Échec de création du point de restauration : {ex.Message}");
            }
        }, ct);
    }
}
