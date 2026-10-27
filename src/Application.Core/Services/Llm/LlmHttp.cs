using System.Net;
using System.Text.Json;

namespace Application.Core.Services.Llm;

internal static class LlmHttp
{
    public static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Extrait le message d'erreur d'un corps JSON ({"error":"…"} ou {"error":{"message":"…"}}).</summary>
    public static string ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0];

            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var err))
            {
                if (err.ValueKind == JsonValueKind.String) return err.GetString() ?? "";
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var msg))
                    return msg.GetString() ?? "";
            }
        }
        catch (JsonException) { }

        return body.Length > 300 ? body[..300] : body;
    }

    public static async Task ThrowIfErrorAsync(HttpResponseMessage response, string provider, string model, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;

        string body = "";
        try { body = await response.Content.ReadAsStringAsync(ct); } catch { }
        string detail = ExtractErrorMessage(body);

        throw FromStatus(response.StatusCode, provider, model, detail);
    }

    public static AiProviderException FromStatus(HttpStatusCode status, string provider, string model, string detail)
    {
        string suffix = string.IsNullOrWhiteSpace(detail) ? "" : $" Détail : {detail}";

        return status switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new AiProviderException(AiErrorKind.Unauthorized,
                    $"{provider} a refusé la clé d'API (HTTP {(int)status}). Vérifiez la clé dans les paramètres.{suffix}"),
            HttpStatusCode.NotFound =>
                new AiProviderException(AiErrorKind.ModelNotFound,
                    provider == "Ollama"
                        ? $"Le modèle « {model} » n'est pas installé dans Ollama. Installez-le avec : ollama pull {model}"
                        : $"{provider} ne trouve pas le modèle « {model} » ou l'adresse du serveur (HTTP 404).{suffix}"),
            HttpStatusCode.TooManyRequests =>
                new AiProviderException(AiErrorKind.RateLimited,
                    $"{provider} limite le nombre de requêtes (HTTP 429). Patientez un instant puis réessayez.{suffix}"),
            _ =>
                new AiProviderException(AiErrorKind.Other,
                    $"{provider} a répondu avec une erreur HTTP {(int)status}.{suffix}")
        };
    }

    /// <summary>Convertit une exception réseau/annulation en erreur claire ; conserve l'annulation voulue par l'utilisateur.</summary>
    public static Exception Wrap(Exception ex, CancellationToken userCt, CancellationTokenSource idle, string provider, string target)
    {
        if (ex is AiProviderException) return ex;

        if (ex is OperationCanceledException)
        {
            if (userCt.IsCancellationRequested) return new OperationCanceledException(userCt);
            if (idle.IsCancellationRequested)
                return new AiProviderException(AiErrorKind.Timeout,
                    $"{provider} n'a pas répondu à temps. Si le modèle vient d'être lancé, il est peut-être encore en cours de chargement : réessayez dans un instant.", ex);
            return ex;
        }

        if (ex is HttpRequestException)
        {
            return new AiProviderException(AiErrorKind.Unreachable,
                provider == "Ollama"
                    ? $"Impossible de joindre Ollama sur {target}. Vérifiez qu'Ollama est lancé (icône dans la barre des tâches, ou commande « ollama serve »)."
                    : $"Impossible de joindre {provider} ({target}). Vérifiez votre connexion Internet et l'adresse du serveur.", ex);
        }

        if (ex is JsonException)
            return new AiProviderException(AiErrorKind.BadResponse, $"{provider} a renvoyé une réponse illisible.", ex);

        return new AiProviderException(AiErrorKind.Other, $"{provider} : {ex.Message}", ex);
    }
}
