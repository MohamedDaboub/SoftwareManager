using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Application.Core.Services.Llm;

/// <summary>
/// Client pour toutes les API « chat/completions » compatibles OpenAI : OpenAI, Gemini (endpoint compatible),
/// LM Studio, vLLM, OpenRouter… Réponse en flux SSE.
/// </summary>
public sealed class OpenAiCompatibleClient : ILlmClient
{
    private static readonly TimeSpan FirstTokenTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);

    private readonly HttpClient _http;
    private readonly string? _apiKey;
    private readonly bool _supportsJsonMode;

    public string ProviderName { get; }
    public string Model { get; }
    public string ActiveModel => Model;
    public string Endpoint { get; }

    public OpenAiCompatibleClient(HttpClient http, string providerName, string endpoint, string? apiKey, string model, bool supportsJsonMode)
    {
        _http = http;
        ProviderName = providerName;
        Endpoint = NormalizeEndpoint(endpoint);
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        Model = model;
        _supportsJsonMode = supportsJsonMode;
    }

    /// <summary>Accepte « https://api.openai.com/v1 » ou l'URL complète « …/chat/completions ».</summary>
    public static string NormalizeEndpoint(string endpoint)
    {
        string url = endpoint.Trim().TrimEnd('/');
        return url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase) ? url : url + "/chat/completions";
    }

    // Les modèles de raisonnement (o1, o3, gpt-5…) refusent « temperature » et « max_tokens ».
    private static bool IsReasoningModel(string model) =>
        Regex.IsMatch(model, @"^(o\d|gpt-5)", RegexOptions.IgnoreCase);

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(FirstTokenTimeout);

        HttpResponseMessage? response = null;
        StreamReader? reader = null;

        try
        {
            var body = new Dictionary<string, object?>
            {
                ["model"] = Model,
                ["messages"] = request.Messages
                    .Where(m => !string.IsNullOrWhiteSpace(m.Content))
                    .Select(m => new { role = m.Role.ToLowerInvariant(), content = m.Content })
                    .ToList(),
                ["stream"] = true
            };

            if (IsReasoningModel(Model))
            {
                body["max_completion_tokens"] = Math.Max(request.MaxTokens, 2048);
            }
            else
            {
                body["temperature"] = request.Temperature;
                body["max_tokens"] = request.MaxTokens;
            }

            if (request.JsonOutput && _supportsJsonMode)
                body["response_format"] = new { type = "json_object" };

            using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(body, LlmHttp.Json), Encoding.UTF8, "application/json")
            };
            if (_apiKey != null)
                message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _apiKey);

            response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, idle.Token);
            await LlmHttp.ThrowIfErrorAsync(response, ProviderName, Model, idle.Token);
            reader = new StreamReader(await response.Content.ReadAsStreamAsync(idle.Token), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            reader?.Dispose();
            response?.Dispose();
            throw LlmHttp.Wrap(ex, ct, idle, ProviderName, Endpoint);
        }

        using (response)
        using (reader)
        {
            while (true)
            {
                string? line;
                try { line = await reader.ReadLineAsync(idle.Token); }
                catch (Exception ex) { throw LlmHttp.Wrap(ex, ct, idle, ProviderName, Endpoint); }

                if (line is null) yield break;
                idle.CancelAfter(IdleTimeout);

                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                string payload = line[5..].Trim();
                if (payload.Length == 0) continue;
                if (payload == "[DONE]") yield break;

                string? piece = null;
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    var root = doc.RootElement;

                    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out _))
                        throw new AiProviderException(AiErrorKind.Other,
                            $"{ProviderName} a signalé une erreur : {LlmHttp.ExtractErrorMessage(payload)}");

                    if (root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("choices", out var choices) &&
                        choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0 &&
                        choices[0].TryGetProperty("delta", out var delta) &&
                        delta.TryGetProperty("content", out var content) &&
                        content.ValueKind == JsonValueKind.String)
                    {
                        piece = content.GetString();
                    }
                }
                catch (JsonException)
                {
                    continue; // ligne de keep-alive ou fragment non JSON : on l'ignore
                }

                if (!string.IsNullOrEmpty(piece)) yield return piece;
            }
        }
    }
}
