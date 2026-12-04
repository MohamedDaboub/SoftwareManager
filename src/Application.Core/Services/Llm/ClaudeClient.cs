using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Application.Core.Services.Llm;

/// <summary>Client pour l'API Messages d'Anthropic (Claude), réponse en flux SSE.</summary>
public sealed class ClaudeClient : ILlmClient
{
    public const string DefaultEndpoint = "https://api.anthropic.com/v1/messages";

    private static readonly TimeSpan FirstTokenTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(45);

    private readonly HttpClient _http;
    private readonly string _apiKey;

    public string ProviderName => "Claude";
    public string Model { get; }
    public string ActiveModel => Model;
    public string Endpoint { get; }

    public ClaudeClient(HttpClient http, string? endpoint, string apiKey, string model)
    {
        _http = http;
        Endpoint = string.IsNullOrWhiteSpace(endpoint) ? DefaultEndpoint : endpoint.Trim();
        _apiKey = apiKey.Trim();
        Model = model;
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(FirstTokenTimeout);

        HttpResponseMessage? response = null;
        StreamReader? reader = null;

        try
        {
            var turns = LlmMessageUtil.NormalizeTurns(request.Messages);
            if (turns.Count == 0)
                throw new AiProviderException(AiErrorKind.Other, "Aucune question à envoyer à Claude.");

            var body = new Dictionary<string, object?>
            {
                ["model"] = Model,
                ["max_tokens"] = request.MaxTokens,
                ["temperature"] = request.Temperature,
                ["stream"] = true,
                ["messages"] = turns.Select(m => new { role = m.Role, content = m.Content }).ToList()
            };

            string system = LlmMessageUtil.JoinSystem(request.Messages);
            if (system.Length > 0) body["system"] = system;

            using var message = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(body, LlmHttp.Json), Encoding.UTF8, "application/json")
            };
            message.Headers.Add("x-api-key", _apiKey);
            message.Headers.Add("anthropic-version", "2023-06-01");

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

                string? piece = null;
                bool stop = false;
                try
                {
                    using var doc = JsonDocument.Parse(payload);
                    var root = doc.RootElement;
                    string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";

                    switch (type)
                    {
                        case "content_block_delta":
                            if (root.TryGetProperty("delta", out var delta) &&
                                delta.TryGetProperty("type", out var dt) && dt.GetString() == "text_delta" &&
                                delta.TryGetProperty("text", out var text))
                            {
                                piece = text.GetString();
                            }
                            break;

                        case "message_stop":
                            stop = true;
                            break;

                        case "error":
                            throw new AiProviderException(AiErrorKind.Other,
                                $"Claude a signalé une erreur : {LlmHttp.ExtractErrorMessage(payload)}");
                    }
                }
                catch (JsonException)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(piece)) yield return piece;
                if (stop) yield break;
            }
        }
    }
}
