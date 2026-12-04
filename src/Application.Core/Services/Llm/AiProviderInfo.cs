namespace Application.Core.Services.Llm;

/// <summary>Valeurs par défaut et règles propres à chaque fournisseur d'IA.</summary>
public static class AiProviderInfo
{
    public const string Offline = "Offline";
    public const string Ollama = "Ollama";
    public const string Claude = "Claude";
    public const string OpenAi = "OpenAI";
    public const string Gemini = "Gemini";

    public static readonly IReadOnlyList<string> All = new[] { Offline, Ollama, Claude, OpenAi, Gemini };

    public static bool Is(string? provider, string expected) =>
        string.Equals(provider?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    public static bool IsOffline(string? provider) =>
        string.IsNullOrWhiteSpace(provider) || Is(provider, Offline);

    /// <summary>Ollama (local) n'a pas besoin de clé ; les autres si, sauf serveur compatible OpenAI personnalisé.</summary>
    public static bool RequiresApiKey(AiSettings s)
    {
        if (IsOffline(s.Provider) || Is(s.Provider, Ollama)) return false;
        if (Is(s.Provider, OpenAi) && IsCustomOpenAiEndpoint(s.EndpointUrl)) return false; // LM Studio, vLLM…
        return true;
    }

    public static bool IsOnlineConfigured(AiSettings s) =>
        !IsOffline(s.Provider) && (!RequiresApiKey(s) || !string.IsNullOrWhiteSpace(s.ApiKey));

    public static bool IsCustomOpenAiEndpoint(string? endpoint) =>
        !string.IsNullOrWhiteSpace(endpoint) &&
        !endpoint.Contains("api.openai.com", StringComparison.OrdinalIgnoreCase);

    public static string DefaultEndpoint(string? provider) => provider?.Trim() switch
    {
        _ when Is(provider, Ollama) => OllamaClient.DefaultBaseUrl,
        _ when Is(provider, Claude) => ClaudeClient.DefaultEndpoint,
        _ when Is(provider, Gemini) => "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions",
        _ when Is(provider, OpenAi) => "https://api.openai.com/v1/chat/completions",
        _ => ""
    };

    public static string DefaultModel(string? provider) => provider?.Trim() switch
    {
        _ when Is(provider, Claude) => "claude-sonnet-4-5",
        _ when Is(provider, Gemini) => "gemini-2.5-flash",
        _ when Is(provider, OpenAi) => "gpt-4o-mini",
        _ => "" // Ollama : on choisit automatiquement parmi les modèles installés
    };

    public static ILlmClient? CreateClient(AiSettings s, HttpClient http)
    {
        if (!IsOnlineConfigured(s)) return null;

        string endpoint = string.IsNullOrWhiteSpace(s.EndpointUrl) ? DefaultEndpoint(s.Provider) : s.EndpointUrl.Trim();
        string model = string.IsNullOrWhiteSpace(s.ModelName) ? DefaultModel(s.Provider) : s.ModelName.Trim();

        if (Is(s.Provider, Ollama)) return new OllamaClient(http, s.EndpointUrl, s.ModelName);
        if (Is(s.Provider, Claude)) return new ClaudeClient(http, endpoint, s.ApiKey, model);

        bool jsonMode = Is(s.Provider, Gemini) || (Is(s.Provider, OpenAi) && !IsCustomOpenAiEndpoint(endpoint));
        if (string.IsNullOrWhiteSpace(endpoint)) return null;
        return new OpenAiCompatibleClient(http, s.Provider.Trim(), endpoint, s.ApiKey, model, jsonMode);
    }
}
