using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Application.Core.Models;
using Application.Core.Services;
using Application.Core.Services.Llm;
using Xunit;

namespace Application.Tests;

/// <summary>Tests de la couche IA (Ollama, OpenAI-compatible, Claude) sans aucun accès réseau réel.</summary>
public class AiProviderTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string?, HttpResponseMessage> _respond;
        public List<(string Path, string Body)> Requests { get; } = new();

        public StubHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) => _respond = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!.AbsolutePath, body ?? ""));
            return _respond(request, body);
        }
    }

    private static HttpResponseMessage Ok(string content) =>
        new(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private static string Ndjson(params string[] pieces) =>
        string.Concat(pieces.Select(p => JsonSerializer.Serialize(new { message = new { role = "assistant", content = p }, done = false }) + "\n")) +
        "{\"done\":true}\n";

    private static InstalledSoftware Sw(string name, bool system = false) =>
        new() { Id = Guid.NewGuid().ToString(), Name = name, Publisher = "Acme", IsSystemComponent = system };

    private static AiSoftwareAssistant AssistantFor(StubHandler handler, string provider = "Ollama", string model = "llama3.2")
    {
        var assistant = new AiSoftwareAssistant(new HttpClient(handler));
        assistant.UpdateSettings(new AiSettings { Provider = provider, ModelName = model, EndpointUrl = "http://localhost:11434" });
        return assistant;
    }

    [Fact]
    public void Ollama_BaseUrl_IsNormalizedFromEveryCommonForm()
    {
        Assert.Equal("http://localhost:11434", OllamaClient.NormalizeBaseUrl("http://localhost:11434/v1/chat/completions"));
        Assert.Equal("http://localhost:11434", OllamaClient.NormalizeBaseUrl("localhost"));
        Assert.Equal("http://127.0.0.1:11500", OllamaClient.NormalizeBaseUrl("127.0.0.1:11500/"));
        Assert.Equal("http://192.168.1.20:11434", OllamaClient.NormalizeBaseUrl("http://192.168.1.20:11434/api/chat"));
    }

    [Fact]
    public void ApiKey_IsNotRequired_ForOllamaOrCustomOpenAiServers()
    {
        Assert.True(AiProviderInfo.IsOnlineConfigured(new AiSettings { Provider = "Ollama" }));
        Assert.True(AiProviderInfo.IsOnlineConfigured(new AiSettings { Provider = "OpenAI", EndpointUrl = "http://localhost:1234/v1" }));
        Assert.False(AiProviderInfo.IsOnlineConfigured(new AiSettings { Provider = "Claude" }));
        Assert.False(AiProviderInfo.IsOnlineConfigured(new AiSettings { Provider = "OpenAI", EndpointUrl = "https://api.openai.com/v1" }));
        Assert.False(AiProviderInfo.IsOnlineConfigured(new AiSettings { Provider = "Offline" }));
    }

    [Fact]
    public async Task Ollama_WithoutApiKey_StreamsTheModelAnswer()
    {
        var handler = new StubHandler((_, _) => Ok(Ndjson("<think>hmm</think>", "Bonjour", " !")));
        var assistant = AssistantFor(handler);

        string answer = await assistant.AskQuestionAsync(Sw("Foo"), "Salut ?", Array.Empty<AiChatMessage>());

        Assert.Equal("Bonjour !", answer);
        Assert.True(assistant.LastRun is { UsedModel: true, Provider: "Ollama" });
        Assert.Single(handler.Requests);
        Assert.Equal("/api/chat", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Chat_DoesNotDuplicateTheQuestion_WhenHistoryAlreadyEndsWithIt()
    {
        var handler = new StubHandler((_, _) => Ok(Ndjson("ok")));
        var assistant = AssistantFor(handler);
        var history = new[]
        {
            new AiChatMessage { Sender = "Assistant IA", Message = "Bonjour", IsAssistant = true },
            new AiChatMessage { Sender = "Vous", Message = "Salut ?" }
        };

        await assistant.AskQuestionAsync(Sw("Foo"), "Salut ?", history);

        using var doc = JsonDocument.Parse(handler.Requests[0].Body);
        var messages = doc.RootElement.GetProperty("messages");
        int userTurns = messages.EnumerateArray().Count(m => m.GetProperty("role").GetString() == "user");
        Assert.Equal(1, userTurns);
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Ollama_MissingModel_FallsBackOffline_AndExplainsHowToInstall()
    {
        var handler = new StubHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"error\":\"model 'foo' not found\"}") });
        var assistant = AssistantFor(handler, model: "foo");

        var analysis = await assistant.AnalyzeSoftwareAsync(Sw("Brave"));

        Assert.False(analysis.IsFromModel);
        Assert.Contains("ollama pull foo", analysis.FallbackReason);
    }

    [Fact]
    public async Task Ollama_Unreachable_FallsBackOffline()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("connection refused"));
        var assistant = AssistantFor(handler);

        var analysis = await assistant.AnalyzeSoftwareAsync(Sw("Brave"));

        Assert.False(analysis.IsFromModel);
        Assert.Contains("Impossible de joindre Ollama", analysis.FallbackReason);
    }

    [Fact]
    public async Task Analysis_ModelCannotDowngrade_ASystemComponent()
    {
        string json = "{\"summary\":\"Petit outil.\",\"category\":\"Utilitaire\",\"targetAudience\":\"Tous\",\"safetyLevel\":\"SafeToUninstall\"," +
                      "\"uninstallAdvice\":\"Sans risque.\",\"systemImpact\":\"Faible\",\"diskOptimizationTips\":\"Rien\",\"alternatives\":\"Aucune\"}";
        var handler = new StubHandler((_, _) => Ok(Ndjson(json)));
        var assistant = AssistantFor(handler);

        var analysis = await assistant.AnalyzeSoftwareAsync(Sw("Pilote graphique", system: true));

        Assert.True(analysis.IsFromModel);
        Assert.Equal("Petit outil.", analysis.Summary);
        Assert.Equal(UninstallSafetyLevel.CriticalComponent, analysis.SafetyLevel);
    }

    [Fact]
    public async Task Analysis_AcceptsJsonWrappedInCodeFence_AndMissingFields()
    {
        string wrapped = "```json\n{\"summary\":\"Lecteur vidéo.\",\"safetyLevel\":\"safe\"}\n```";
        var handler = new StubHandler((_, _) => Ok(Ndjson(wrapped)));
        var assistant = AssistantFor(handler);

        var analysis = await assistant.AnalyzeSoftwareAsync(Sw("Quelque chose"));

        Assert.True(analysis.IsFromModel);
        Assert.Equal("Lecteur vidéo.", analysis.Summary);
        Assert.False(string.IsNullOrWhiteSpace(analysis.UninstallAdvice)); // complété par le moteur hors-ligne
    }

    [Fact]
    public async Task TestConnection_ReportsInstalledModels_AndMissingModel()
    {
        var handler = new StubHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/api/version" => Ok("{\"version\":\"0.9.0\"}"),
            "/api/tags" => Ok("{\"models\":[{\"name\":\"llama3.2:latest\",\"size\":1},{\"name\":\"nomic-embed-text:latest\",\"size\":1}]}"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        var assistant = AssistantFor(handler);

        var ready = await assistant.TestConnectionAsync(new AiSettings { Provider = "Ollama", ModelName = "llama3.2" });
        Assert.True(ready.IsReady);
        Assert.Equal(new[] { "llama3.2:latest" }, ready.Models.ToArray()); // les modèles d'embedding sont ignorés

        var missing = await assistant.TestConnectionAsync(new AiSettings { Provider = "Ollama", ModelName = "mistral" });
        Assert.False(missing.IsReady);
        Assert.Contains("ollama pull mistral", missing.Message);
    }

    [Fact]
    public void ThinkTagFilter_RemovesReasoningBlocks()
    {
        Assert.Equal("Salut", ThinkTagFilter.Strip("<think>a réfléchi</think>Salut"));
        Assert.Equal("Salut", ThinkTagFilter.Strip("Salut<think>réflexion non terminée"));
        Assert.Equal("Salut ", ThinkTagFilter.Strip("Salut <thi", final: false));
    }

    [Fact]
    public void DigitalEditions_IsNotMistakenForGit()
    {
        var analysis = new AiSoftwareAssistant().AnalyzeSoftwareAsync(Sw("Adobe Digital Editions")).GetAwaiter().GetResult();
        Assert.DoesNotContain("contrôle de version", analysis.Summary);
    }
}
