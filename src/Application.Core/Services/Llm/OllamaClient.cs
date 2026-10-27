using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Application.Core.Services.Llm;

public sealed record OllamaModelInfo(string Name, long SizeBytes, string? ParameterSize, string? Quantization)
{
    public string Display
    {
        get
        {
            var parts = new List<string> { Name };
            if (!string.IsNullOrWhiteSpace(ParameterSize)) parts.Add(ParameterSize!);
            return parts.Count > 1 ? $"{parts[0]}  ·  {parts[1]}" : parts[0];
        }
    }
}

/// <summary>
/// Client natif Ollama (API /api/chat en NDJSON) : flux de texte, liste des modèles installés,
/// détection du serveur. Aucune clé d'API requise.
/// </summary>
public sealed class OllamaClient : ILlmClient
{
    public const string DefaultBaseUrl = "http://localhost:11434";

    // Le premier jeton peut tarder : Ollama doit charger le modèle en mémoire.
    private static readonly TimeSpan FirstTokenTimeout = TimeSpan.FromSeconds(180);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan QuickTimeout = TimeSpan.FromSeconds(6);

    private readonly HttpClient _http;

    public string ProviderName => "Ollama";
    public string Model { get; }
    public string BaseUrl { get; }

    /// <summary>Modèle réellement utilisé (le premier installé si aucun n'est configuré).</summary>
    public string? ResolvedModel { get; private set; }
    public string ActiveModel => ResolvedModel ?? Model;

    public OllamaClient(HttpClient http, string? endpoint, string? model)
    {
        _http = http;
        BaseUrl = NormalizeBaseUrl(endpoint);
        Model = model?.Trim() ?? "";
    }

    /// <summary>
    /// Accepte toutes les formes courantes : « localhost:11434 », « http://127.0.0.1:11434/ »,
    /// « http://localhost:11434/v1/chat/completions », variable OLLAMA_HOST… et renvoie l'URL racine du serveur.
    /// </summary>
    public static string NormalizeBaseUrl(string? endpoint)
    {
        string url = endpoint?.Trim() ?? "";
        if (url.Length == 0) url = Environment.GetEnvironmentVariable("OLLAMA_HOST")?.Trim() ?? "";
        if (url.Length == 0) return DefaultBaseUrl;

        if (!url.Contains("://")) url = "http://" + url;

        url = url.TrimEnd('/');
        foreach (var suffix in new[] { "/v1/chat/completions", "/api/chat", "/api/generate", "/api/tags", "/api/version", "/v1", "/api" })
        {
            if (url.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                url = url[..^suffix.Length];
                break;
            }
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return DefaultBaseUrl;

        string host = uri.Host;
        if (host is "0.0.0.0" or "::" or "[::]") host = "localhost";

        // « http://localhost » sans port : Ollama écoute par défaut sur 11434.
        bool explicitPort = Regex.IsMatch(url, @"://[^/]*:\d+");
        int port = explicitPort ? uri.Port : (uri.IsLoopback || host == "localhost" ? 11434 : uri.Port);

        return $"{uri.Scheme}://{host}:{port}{uri.AbsolutePath.TrimEnd('/')}".TrimEnd('/');
    }

    // ───────────────────────── Découverte du serveur ─────────────────────────

    public async Task<string?> GetVersionAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(QuickTimeout);
        try
        {
            using var response = await _http.GetAsync($"{BaseUrl}/api/version", cts.Token);
            if (!response.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            return doc.RootElement.TryGetProperty("version", out var v) ? v.GetString() : null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>Liste les modèles installés (hors modèles d'embedding, inutilisables pour discuter).</summary>
    public async Task<IReadOnlyList<OllamaModelInfo>> ListModelsAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(QuickTimeout);

        try
        {
            using var response = await _http.GetAsync($"{BaseUrl}/api/tags", cts.Token);
            await LlmHttp.ThrowIfErrorAsync(response, ProviderName, Model, cts.Token);

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
            var list = new List<OllamaModelInfo>();
            if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in models.EnumerateArray())
                {
                    string name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (name.Length == 0 || name.Contains("embed", StringComparison.OrdinalIgnoreCase)) continue;

                    long size = m.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt64() : 0;
                    string? paramSize = null, quant = null;
                    if (m.TryGetProperty("details", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        paramSize = d.TryGetProperty("parameter_size", out var ps) ? ps.GetString() : null;
                        quant = d.TryGetProperty("quantization_level", out var q) ? q.GetString() : null;
                    }

                    list.Add(new OllamaModelInfo(name, size, paramSize, quant));
                }
            }

            return list.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is not AiProviderException)
        {
            throw LlmHttp.Wrap(ex, ct, cts, ProviderName, BaseUrl);
        }
    }

    /// <summary>Le nom configuré correspond-il à un modèle installé ? (« llama3.2 » ≙ « llama3.2:latest »)</summary>
    public static bool IsInstalled(string configured, IEnumerable<OllamaModelInfo> installed)
    {
        if (string.IsNullOrWhiteSpace(configured)) return false;
        string wanted = configured.Trim();
        bool hasTag = wanted.Contains(':');

        return installed.Any(m =>
            m.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
            (!hasTag && m.Name.Equals(wanted + ":latest", StringComparison.OrdinalIgnoreCase)));
    }

    private async Task<string> ResolveModelAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(Model)) return Model;

        var installed = await ListModelsAsync(ct);
        if (installed.Count == 0)
            throw new AiProviderException(AiErrorKind.ModelNotFound,
                "Ollama est lancé mais aucun modèle n'est installé. Installez-en un, par exemple : ollama pull llama3.2");

        return installed[0].Name;
    }

    // ───────────────────────── Génération en flux ─────────────────────────

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(FirstTokenTimeout);

        string model;
        HttpResponseMessage response;
        StreamReader reader;

        try
        {
            model = await ResolveModelAsync(idle.Token);
            ResolvedModel = model;

            var messages = request.Messages
                .Where(m => !string.IsNullOrWhiteSpace(m.Content))
                .Select(m => new { role = m.Role.ToLowerInvariant(), content = m.Content })
                .ToList();

            var body = new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = messages,
                ["stream"] = true,
                ["keep_alive"] = "10m",
                ["options"] = new Dictionary<string, object?>
                {
                    ["temperature"] = request.Temperature,
                    ["num_predict"] = request.MaxTokens,
                    ["num_ctx"] = 4096
                }
            };

            if (request.JsonOutput)
            {
                if (!string.IsNullOrWhiteSpace(request.JsonSchema))
                    body["format"] = JsonDocument.Parse(request.JsonSchema).RootElement.Clone();
                else
                    body["format"] = "json";
            }

            using var message = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}/api/chat")
            {
                Content = new StringContent(JsonSerializer.Serialize(body, LlmHttp.Json), Encoding.UTF8, "application/json")
            };

            response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, idle.Token);
            await LlmHttp.ThrowIfErrorAsync(response, ProviderName, model, idle.Token);

            reader = new StreamReader(await response.Content.ReadAsStreamAsync(idle.Token), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            throw LlmHttp.Wrap(ex, ct, idle, ProviderName, BaseUrl);
        }

        using (response)
        using (reader)
        {
            while (true)
            {
                string? line;
                try
                {
                    line = await reader.ReadLineAsync(idle.Token);
                }
                catch (Exception ex)
                {
                    throw LlmHttp.Wrap(ex, ct, idle, ProviderName, BaseUrl);
                }

                if (line is null) yield break;
                if (line.Length == 0) continue;

                idle.CancelAfter(IdleTimeout);

                string? piece = null;
                bool done = false;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("error", out var err))
                    {
                        string detail = err.ValueKind == JsonValueKind.String ? err.GetString() ?? "" : err.ToString();
                        bool notFound = detail.Contains("not found", StringComparison.OrdinalIgnoreCase);
                        throw new AiProviderException(
                            notFound ? AiErrorKind.ModelNotFound : AiErrorKind.Other,
                            notFound
                                ? $"Le modèle « {model} » n'est pas installé dans Ollama. Installez-le avec : ollama pull {model}"
                                : $"Ollama a signalé une erreur : {detail}");
                    }

                    if (root.TryGetProperty("message", out var msg) &&
                        msg.TryGetProperty("content", out var content) &&
                        content.ValueKind == JsonValueKind.String)
                    {
                        piece = content.GetString();
                    }

                    done = root.TryGetProperty("done", out var d) && d.ValueKind == JsonValueKind.True;
                }
                catch (JsonException ex)
                {
                    throw new AiProviderException(AiErrorKind.BadResponse, "Ollama a renvoyé une réponse illisible.", ex);
                }

                if (!string.IsNullOrEmpty(piece)) yield return piece;
                if (done) yield break;
            }
        }
    }
}
