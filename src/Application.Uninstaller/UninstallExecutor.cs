using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Application.Uninstaller;

/// <summary>
/// Exécute un plan. Garanties :
///  - plan en simulation : aucun processus n'est lancé ;
///  - sinon : une confirmation explicite par opération est requise avant tout lancement ;
///  - la commande d'origine n'est pas modifiée (hors /x pour MSI, construit par le planificateur).
/// </summary>
public sealed class UninstallExecutor
{
    private readonly IProcessRunner _runner;
    private readonly IConfirmationService _confirm;
    private readonly ILogger _log;

    public UninstallExecutor(IProcessRunner runner, IConfirmationService confirm, ILogger<UninstallExecutor>? log = null)
    {
        _runner = runner; _confirm = confirm; _log = log ?? NullLogger<UninstallExecutor>.Instance;
    }

    public async Task<IReadOnlyList<OperationResult>> ExecuteAsync(UninstallPlan plan, CancellationToken ct, IProgress<OperationResult>? progress = null)
    {
        var results = new List<OperationResult>();
        void Add(OperationResult r) { results.Add(r); progress?.Report(r); _log.LogInformation("{Name} => {Status} ({Code}) {Msg}", r.Operation.DisplayName, r.Status, r.ExitCode, r.Message); }

        foreach (var op in plan.Operations)
        {
            if (ct.IsCancellationRequested) { Add(new(op, OperationStatus.Cancelled, null, "Annulé.")); break; }

            if (plan.DryRun)
            {
                Add(new(op, OperationStatus.Simulated, null, $"Simulation : exécuterait « {op.FileName} {op.Arguments} ». Rien n'a été modifié."));
                continue;
            }

            try
            {
                if (!await _confirm.ConfirmAsync(op, ct)) { Add(new(op, OperationStatus.DeclinedByUser, null, "Refusé par l'utilisateur.")); continue; }

                bool wait = op.Kind == OperationKind.RunUninstaller;
                var run = await _runner.RunAsync(op.FileName, op.Arguments, wait, ct);

                if (run.ElevationDenied) { Add(new(op, OperationStatus.ElevationDenied, null, "Élévation de privilèges refusée.")); continue; }
                if (!run.Started) { Add(new(op, OperationStatus.LaunchFailed, null, run.Error ?? "Lancement impossible.")); continue; }
                if (!wait) { Add(new(op, OperationStatus.Succeeded, null, "Visual Studio Installer ouvert.")); continue; }

                Add(MapExit(op, run.ExitCode));
            }
            catch (OperationCanceledException)
            {
                Add(new(op, OperationStatus.Cancelled, null, "Annulé."));
                break;
            }
        }
        return results;
    }

    private static OperationResult MapExit(UninstallOperation op, int? code) => code switch
    {
        0 => new(op, OperationStatus.Succeeded, 0, "Désinstallation terminée."),
        3010 or 1641 => new(op, OperationStatus.SucceededRebootRequired, code, "Terminée ; un redémarrage est requis."),
        1602 => new(op, OperationStatus.Failed, code, "Annulée dans l'assistant de désinstallation."),
        1618 => new(op, OperationStatus.Failed, code, "Une autre installation est en cours : réessayez plus tard."),
        1605 => new(op, OperationStatus.Failed, code, "Produit introuvable : déjà désinstallé ou installation corrompue."),
        null => new(op, OperationStatus.Failed, null, "Code de sortie indisponible."),
        _ => new(op, OperationStatus.Failed, code, $"Échec (code {code})."),
    };
}
