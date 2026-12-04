using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Application.Core.Models;
using Application.Core.Services.Llm;

namespace Application.Core.Services;

public enum UninstallSafetyLevel
{
    SafeToUninstall,     // Sûr à désinstaller (ex: navigateur secondaire, jeu, utilitaire utilisateur)
    ReviewNeeded,        // À vérifier selon votre utilisation (ex: suite bureautique, outil de dev actif)
    SharedDependency,    // Dépendance partagée (ex: Visual C++ Redistributable, .NET Runtime, DirectX)
    CriticalComponent    // Composant système critique (ex: pilote, service Windows, runtime système)
}

public sealed record SoftwareAiAnalysis
{
    public required string SoftwareName { get; init; }
    public required string Summary { get; init; }
    public required string Category { get; init; }
    public required string TargetAudience { get; init; }
    public required UninstallSafetyLevel SafetyLevel { get; init; }
    public required string SafetyBadgeText { get; init; }
    public required string UninstallAdvice { get; init; }
    public required string SystemImpact { get; init; }
    public required string DiskOptimizationTips { get; init; }
    public string? Alternatives { get; init; }

    /// <summary>Origine de l'analyse : « Ollama · llama3.2 », « Moteur hors-ligne »…</summary>
    public string Source { get; init; } = "Moteur hors-ligne";

    /// <summary>Vrai si un modèle d'IA a rédigé l'analyse (sinon : base de connaissances intégrée).</summary>
    public bool IsFromModel { get; init; }

    /// <summary>Si l'IA configurée a échoué, la raison (affichée à l'utilisateur).</summary>
    public string? FallbackReason { get; init; }
}

public sealed record AiChatMessage
{
    public required string Sender { get; init; } // "Utilisateur" ou "Assistant IA"
    public required string Message { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;
    public bool IsAssistant { get; init; }
    public bool IsError { get; init; }
    public string? Source { get; init; }
}

public sealed class AiSettings
{
    public string Provider { get; set; } = "Offline"; // "Offline", "Ollama", "Claude", "OpenAI", "Gemini"
    public string ApiKey { get; set; } = "";
    public string EndpointUrl { get; set; } = "";
    public string ModelName { get; set; } = "";

    public AiSettings Clone() => new()
    {
        Provider = Provider,
        ApiKey = ApiKey,
        EndpointUrl = EndpointUrl,
        ModelName = ModelName
    };
}

/// <summary>Informations sur la dernière requête IA (qui a répondu, et pourquoi on est éventuellement retombé en hors-ligne).</summary>
public sealed record AiRunInfo
{
    public required string Provider { get; init; }
    public string Model { get; init; } = "";
    public bool UsedModel { get; init; }
    public string? FallbackReason { get; init; }
    public TimeSpan Elapsed { get; init; }

    public string Label => UsedModel
        ? (string.IsNullOrWhiteSpace(Model) ? Provider : $"{Provider} · {Model}")
        : "Moteur hors-ligne";
}

/// <summary>Fragment d'une réponse en flux. Le dernier élément porte <see cref="Run"/>.</summary>
public sealed record AiStreamChunk
{
    public string Text { get; init; } = "";

    /// <summary>Si vrai, <see cref="Text"/> remplace tout ce qui a été reçu jusque-là (ex. repli hors-ligne).</summary>
    public bool ReplaceAll { get; init; }

    public AiRunInfo? Run { get; init; }
}

public sealed record AiConnectionStatus
{
    public bool IsReachable { get; init; }
    public bool IsReady { get; init; }
    public string Message { get; init; } = "";
    public string? ServerVersion { get; init; }
    public IReadOnlyList<string> Models { get; init; } = Array.Empty<string>();
}

public interface IAiSoftwareAssistant
{
    Task<SoftwareAiAnalysis> AnalyzeSoftwareAsync(InstalledSoftware software, CancellationToken ct = default);
    Task<string> AskQuestionAsync(InstalledSoftware software, string userQuestion, IReadOnlyList<AiChatMessage> history, CancellationToken ct = default);

    /// <summary>Réponse en flux (mot à mot). <paramref name="history"/> contient les messages précédant la question.</summary>
    IAsyncEnumerable<AiStreamChunk> StreamAnswerAsync(InstalledSoftware software, string userQuestion, IReadOnlyList<AiChatMessage> history, CancellationToken ct = default);

    Task<string> AnalyzeCacheRisksAsync(string cacheName, string toolEnvironment, long? sizeBytes, string path, CancellationToken ct = default);

    /// <summary>Teste la configuration (celle passée en paramètre, ou l'actuelle) : serveur joignable, modèle prêt.</summary>
    Task<AiConnectionStatus> TestConnectionAsync(AiSettings? settings = null, CancellationToken ct = default);

    void UpdateSettings(AiSettings settings);
    AiSettings CurrentSettings { get; }
    AiRunInfo? LastRun { get; }
}

public sealed class AiSoftwareAssistant : IAiSoftwareAssistant
{
    private readonly HttpClient _httpClient;
    private AiSettings _settings = new();

    public AiSettings CurrentSettings => _settings;
    public AiRunInfo? LastRun { get; private set; }

    public AiSoftwareAssistant(HttpClient? httpClient = null)
    {
        // Les délais sont gérés requête par requête (chargement d'un modèle local = plusieurs dizaines de secondes).
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void UpdateSettings(AiSettings settings)
    {
        _settings = settings?.Clone() ?? new AiSettings();
    }

    private ILlmClient? CreateClient() => AiProviderInfo.CreateClient(_settings, _httpClient);

    // ───────────────────────── Analyse d'un logiciel ─────────────────────────

    public async Task<SoftwareAiAnalysis> AnalyzeSoftwareAsync(InstalledSoftware software, CancellationToken ct = default)
    {
        var offline = AnalyzeOffline(software);

        var client = CreateClient();
        if (client is null)
        {
            LastRun = OfflineRun(null);
            return offline;
        }

        var clock = Stopwatch.StartNew();
        string? failure;
        try
        {
            var request = new LlmRequest
            {
                Messages = new[]
                {
                    new LlmMessage("system", AiPrompts.AnalysisSystem),
                    new LlmMessage("user", AiPrompts.BuildAnalysisRequest(software))
                },
                Temperature = 0.2,
                MaxTokens = 1500,
                JsonOutput = true,
                JsonSchema = AiProviderInfo.Is(_settings.Provider, AiProviderInfo.Ollama) ? AiPrompts.AnalysisJsonSchema : null
            };

            string raw = await CompleteAsync(client, request, ct);
            string source = $"{client.ProviderName} · {client.ActiveModel}";
            var merged = SoftwareAnalysisParser.ParseAndMerge(raw, software, offline, source);
            if (merged is not null)
            {
                LastRun = new AiRunInfo
                {
                    Provider = client.ProviderName,
                    Model = client.ActiveModel,
                    UsedModel = true,
                    Elapsed = clock.Elapsed
                };
                return merged;
            }

            failure = "Le modèle a répondu dans un format inexploitable. Essayez un modèle plus grand ou relancez l'analyse.";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }

        LastRun = OfflineRun(failure, clock.Elapsed);
        return offline with { FallbackReason = failure };
    }

    // ───────────────────────── Questions / réponses ─────────────────────────

    public async Task<string> AskQuestionAsync(InstalledSoftware software, string userQuestion, IReadOnlyList<AiChatMessage> history, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        await foreach (var chunk in StreamAnswerAsync(software, userQuestion, history, ct))
        {
            if (chunk.ReplaceAll) sb.Clear();
            sb.Append(chunk.Text);
        }

        return sb.ToString();
    }

    public async IAsyncEnumerable<AiStreamChunk> StreamAnswerAsync(
        InstalledSoftware software,
        string userQuestion,
        IReadOnlyList<AiChatMessage> history,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userQuestion))
        {
            yield return new AiStreamChunk { Text = "Veuillez poser une question sur cette application.", Run = OfflineRun(null) };
            yield break;
        }

        var client = CreateClient();
        if (client is null)
        {
            var run = OfflineRun(null);
            LastRun = run;
            yield return new AiStreamChunk { Text = AnswerQuestionOffline(software, userQuestion), Run = run };
            yield break;
        }

        var clock = Stopwatch.StartNew();
        var request = new LlmRequest
        {
            Messages = BuildChatMessages(software, userQuestion, history),
            Temperature = 0.4,
            MaxTokens = 1500
        };

        var raw = new StringBuilder();
        string shown = "";
        string? failure = null;

        await using var enumerator = client.StreamAsync(request, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            string? piece = null;
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync();
                if (hasNext) piece = enumerator.Current;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
                break;
            }

            if (!hasNext) break;

            raw.Append(piece);
            string visible = ThinkTagFilter.Strip(raw.ToString(), final: false);
            if (visible.Length == 0) continue;

            if (visible.StartsWith(shown, StringComparison.Ordinal))
            {
                if (visible.Length > shown.Length)
                    yield return new AiStreamChunk { Text = visible[shown.Length..] };
            }
            else
            {
                yield return new AiStreamChunk { Text = visible, ReplaceAll = true };
            }

            shown = visible;
        }

        string finalText = ThinkTagFilter.Strip(raw.ToString(), final: true);

        if (failure is null && finalText.Length == 0)
            failure = "Le modèle n'a renvoyé aucune réponse (il a peut-être seulement « réfléchi »). Réessayez ou choisissez un autre modèle.";

        if (failure is null)
        {
            // Le flux a pu se terminer par des espaces retirés : on aligne l'affichage sur le texte final.
            var ok = new AiRunInfo { Provider = client.ProviderName, Model = client.ActiveModel, UsedModel = true, Elapsed = clock.Elapsed };
            LastRun = ok;
            yield return new AiStreamChunk
            {
                Text = finalText == shown ? "" : finalText,
                ReplaceAll = finalText != shown,
                Run = ok
            };
            yield break;
        }

        if (finalText.Length == 0)
        {
            // Rien reçu : repli transparent sur le moteur hors-ligne, en expliquant pourquoi.
            var run = OfflineRun(failure, clock.Elapsed);
            LastRun = run;
            yield return new AiStreamChunk
            {
                Text = AnswerQuestionOffline(software, userQuestion),
                ReplaceAll = true,
                Run = run
            };
        }
        else
        {
            // Réponse partielle puis coupure : on garde ce qui a été reçu et on signale l'interruption.
            var run = new AiRunInfo
            {
                Provider = client.ProviderName,
                Model = client.ActiveModel,
                UsedModel = true,
                FallbackReason = failure,
                Elapsed = clock.Elapsed
            };
            LastRun = run;
            yield return new AiStreamChunk { Text = $"\n\n*Réponse interrompue : {failure}*", Run = run };
        }
    }

    private static List<LlmMessage> BuildChatMessages(InstalledSoftware software, string question, IReadOnlyList<AiChatMessage> history)
    {
        var messages = new List<LlmMessage>
        {
            new("system", AiPrompts.ChatSystem + "\n\n" + AiPrompts.DescribeSoftware(software))
        };

        var past = history.Where(m => !m.IsError && !string.IsNullOrWhiteSpace(m.Message)).ToList();

        // L'appelant peut avoir déjà ajouté la question en fin d'historique : on évite le doublon.
        if (past.Count > 0 && !past[^1].IsAssistant &&
            string.Equals(past[^1].Message.Trim(), question.Trim(), StringComparison.Ordinal))
        {
            past.RemoveAt(past.Count - 1);
        }

        foreach (var m in past.TakeLast(10))
        {
            string text = m.Message.Length > 1500 ? m.Message[..1500] + "…" : m.Message;
            messages.Add(new LlmMessage(m.IsAssistant ? "assistant" : "user", text));
        }

        messages.Add(new LlmMessage("user", question.Trim()));
        return messages;
    }

    private static async Task<string> CompleteAsync(ILlmClient client, LlmRequest request, CancellationToken ct)
    {
        var sb = new StringBuilder();
        await foreach (var piece in client.StreamAsync(request, ct))
            sb.Append(piece);
        return sb.ToString();
    }

    private static AiRunInfo OfflineRun(string? reason, TimeSpan elapsed = default) => new()
    {
        Provider = "Offline",
        UsedModel = false,
        FallbackReason = reason,
        Elapsed = elapsed
    };

    // ───────────────────────── Test de connexion ─────────────────────────

    public async Task<AiConnectionStatus> TestConnectionAsync(AiSettings? settings = null, CancellationToken ct = default)
    {
        var s = settings ?? _settings;

        if (AiProviderInfo.IsOffline(s.Provider))
        {
            return new AiConnectionStatus
            {
                IsReachable = true,
                IsReady = true,
                Message = "Mode hors-ligne : la base de connaissances intégrée répond, aucune donnée ne quitte votre PC."
            };
        }

        if (AiProviderInfo.Is(s.Provider, AiProviderInfo.Ollama))
            return await TestOllamaAsync(s, ct);

        if (!AiProviderInfo.IsOnlineConfigured(s))
        {
            return new AiConnectionStatus
            {
                Message = $"Il manque la clé d'API {s.Provider}. Collez-la dans le champ ci-dessus."
            };
        }

        var client = AiProviderInfo.CreateClient(s, _httpClient)!;
        try
        {
            var request = new LlmRequest
            {
                Messages = new[] { new LlmMessage("user", "Réponds uniquement par le mot OK.") },
                Temperature = 0,
                MaxTokens = 32
            };

            string answer = await CompleteAsync(client, request, ct);
            if (string.IsNullOrWhiteSpace(answer))
            {
                return new AiConnectionStatus
                {
                    IsReachable = true,
                    IsReady = false,
                    Message = $"Connexion établie avec {client.ProviderName}, mais le modèle {client.ActiveModel} a renvoyé une réponse vide."
                };
            }

            return new AiConnectionStatus
            {
                IsReachable = true,
                IsReady = true,
                Message = $"Connexion réussie à {client.ProviderName} avec le modèle {client.ActiveModel}."
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiProviderException ex)
        {
            return new AiConnectionStatus
            {
                IsReachable = ex.Kind is not (AiErrorKind.Unreachable or AiErrorKind.Timeout),
                Message = ex.Message
            };
        }
        catch (Exception ex)
        {
            return new AiConnectionStatus { Message = ex.Message };
        }
    }

    private async Task<AiConnectionStatus> TestOllamaAsync(AiSettings s, CancellationToken ct)
    {
        var client = new OllamaClient(_httpClient, s.EndpointUrl, s.ModelName);

        string? version = await client.GetVersionAsync(ct);
        if (version is null)
        {
            return new AiConnectionStatus
            {
                Message = $"Ollama ne répond pas sur {client.BaseUrl}. Lancez l'application Ollama (ou « ollama serve »), " +
                          "ou téléchargez-la sur ollama.com si elle n'est pas installée."
            };
        }

        IReadOnlyList<OllamaModelInfo> installed;
        try
        {
            installed = await client.ListModelsAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AiConnectionStatus { IsReachable = true, ServerVersion = version, Message = ex.Message };
        }

        var names = installed.Select(m => m.Name).ToList();

        if (installed.Count == 0)
        {
            return new AiConnectionStatus
            {
                IsReachable = true,
                ServerVersion = version,
                Message = $"Ollama {version} fonctionne, mais aucun modèle n'est installé. Dans un terminal : ollama pull llama3.2"
            };
        }

        if (string.IsNullOrWhiteSpace(s.ModelName))
        {
            return new AiConnectionStatus
            {
                IsReachable = true,
                IsReady = true,
                ServerVersion = version,
                Models = names,
                Message = $"Ollama {version} est prêt. Le modèle « {names[0]} » sera utilisé automatiquement."
            };
        }

        if (!OllamaClient.IsInstalled(s.ModelName, installed))
        {
            return new AiConnectionStatus
            {
                IsReachable = true,
                ServerVersion = version,
                Models = names,
                Message = $"Le modèle « {s.ModelName} » n'est pas installé. Installez-le avec : ollama pull {s.ModelName} — ou choisissez un modèle installé ({string.Join(", ", names.Take(4))})."
            };
        }

        return new AiConnectionStatus
        {
            IsReachable = true,
            IsReady = true,
            ServerVersion = version,
            Models = names,
            Message = $"Ollama {version} est prêt avec le modèle « {s.ModelName} »."
        };
    }

    // ───────────────────────── Analyse des caches ─────────────────────────

    public async Task<string> AnalyzeCacheRisksAsync(string cacheName, string toolEnvironment, long? sizeBytes, string path, CancellationToken ct = default)
    {
        string sizeStr = sizeBytes.HasValue ? AiPrompts.FormatSize(sizeBytes.Value) : "taille inconnue";

        var client = CreateClient();
        if (client is null)
            return GetOfflineCacheRiskAnalysis(cacheName, toolEnvironment, sizeStr, path);

        try
        {
            var request = new LlmRequest
            {
                Messages = new[]
                {
                    new LlmMessage("system", AiPrompts.CacheSystem),
                    new LlmMessage("user", AiPrompts.BuildCacheRequest(cacheName, toolEnvironment, sizeStr, path))
                },
                Temperature = 0.3,
                MaxTokens = 900
            };

            string text = ThinkTagFilter.Strip(await CompleteAsync(client, request, ct));
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Repli sur l'analyse hors-ligne ci-dessous.
        }

        return GetOfflineCacheRiskAnalysis(cacheName, toolEnvironment, sizeStr, path);
    }

    // ───────────────────────── Base de connaissances hors-ligne ─────────────────────────

    private static SoftwareAiAnalysis AnalyzeOffline(InstalledSoftware s)
    {
        string normName = s.Name.ToLowerInvariant();
        string normPub = (s.Publisher ?? "").ToLowerInvariant();

        // 1. Vérification dans la base de connaissances locale intégrée
        if (TryGetPredefinedSoftware(normName, normPub, out var predefined))
        {
            return predefined with { SoftwareName = s.Name };
        }

        // 2. Analyse heuristique approfondie
        return AnalyzeHeuristically(s);
    }

    private static bool TryGetPredefinedSoftware(string name, string pub, out SoftwareAiAnalysis analysis)
    {
        // Navigateurs
        if (name.Contains("brave"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Brave Browser",
                Summary = "Brave est un navigateur web moderne, rapide et open-source basé sur Chromium. Il intègre un bloqueur de publicités et de trackers natif (Brave Shields) et protège la vie privée de l'utilisateur.",
                Category = "Navigateur Web",
                TargetAudience = "Tous publics recherchant un navigateur rapide et respectueux de la vie privée.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Peut être désinstallé sans aucun risque pour le bon fonctionnement de Windows si vous disposez d'un autre navigateur (ex: Edge, Chrome ou Firefox).",
                SystemImpact = "Consommation RAM modérée à élevée (moteur Chromium), processus en tâche de fond pour les mises à jour et les boucliers de protection.",
                DiskOptimizationTips = "Pour libérer de la place sans le désinstaller : videz le cache de navigation dans les paramètres de Brave et purgez le dossier AppData\\Local\\BraveSoftware\\Brave-Browser\\User Data\\Default\\Cache.",
                Alternatives = "Firefox (moteur Gecko indépendant), Google Chrome, Microsoft Edge, Vivaldi."
            };
            return true;
        }

        if (name.Contains("chrome"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Google Chrome",
                Summary = "Navigateur web phare de Google, extrêmement populaire, rapide et disposant d'un immense écosystème d'extensions et d'une synchronisation multi-appareils.",
                Category = "Navigateur Web",
                TargetAudience = "Tous publics.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Peut être désinstallé sans danger pour Windows.",
                SystemImpact = "Consommation mémoire vive importante avec de nombreux onglets. Services de mise à jour automatique en arrière-plan (Google Update).",
                DiskOptimizationTips = "Le cache Chrome peut occuper plusieurs gigaoctets. Videz les données de navigation périodiquement.",
                Alternatives = "Brave, Firefox, Edge."
            };
            return true;
        }

        if (name.Contains("firefox"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Mozilla Firefox",
                Summary = "Navigateur web open-source respectueux de la vie privée développé par la fondation Mozilla, utilisant le moteur de rendu Gecko indépendant de Chromium.",
                Category = "Navigateur Web",
                TargetAudience = "Tous publics privilégiant le logiciel libre et la confidentialité.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Désinstallation sans aucun risque.",
                SystemImpact = "Impact modéré, isolation stricte des processus d'onglets.",
                DiskOptimizationTips = "Videz les caches et les fichiers de cookies temporaires.",
                Alternatives = "Brave, LibreWolf, Waterfox."
            };
            return true;
        }

        // Runtimes & Composants Système
        if (name.Contains("visual c++") || name.Contains("vcredist"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Microsoft Visual C++ Redistributable",
                Summary = "Bibliothèques d'exécution (runtimes) requises par des centaines de programmes, logiciels multimédias, outils graphiques et jeux vidéo développés en C++ sous Visual Studio.",
                Category = "Composant Système / Dépendance Partagée",
                TargetAudience = "Composant partagé Windows pour toutes les applications C++.",
                SafetyLevel = UninstallSafetyLevel.SharedDependency,
                SafetyBadgeText = "🟠 Dépendance Partagée — Prudence",
                UninstallAdvice = "⚠️ Déconseillé de désinstaller ! Si vous supprimez ce composant, de nombreuses applications et jeux afficheront une erreur « MSVCP*.dll manquant » et refuseront de démarrer.",
                SystemImpact = "Aucun impact au démarrage ni processus d'arrière-plan permanent ; bibliothèques chargées uniquement à la demande.",
                DiskOptimizationTips = "Prend très peu de place disque (quelques dizaines de mégaoctets). Ne nécessite aucun nettoyage.",
                Alternatives = "Aucune (composant d'exécution requis par les logiciels compilés avec VC++)."
            };
            return true;
        }

        if (name.Contains("dotnet", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(name, @"(^|[\s_\-(])\.net\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            bool isSdk = name.Contains("sdk");
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = isSdk ? ".NET SDK" : ".NET Runtime",
                Summary = isSdk 
                    ? "Kit de développement logiciel (SDK) de Microsoft permettant de créer, compiler, tester et exécuter des applications en C#, F# et Visual Basic."
                    : "Environnement d'exécution .NET requis pour faire fonctionner les applications modernes développées avec la plateforme .NET de Microsoft.",
                Category = isSdk ? "Outil de Développement" : "Runtime / Framework Partagé",
                TargetAudience = isSdk ? "Développeurs logiciels." : "Tous les utilisateurs exécutant des programmes .NET.",
                SafetyLevel = isSdk ? UninstallSafetyLevel.ReviewNeeded : UninstallSafetyLevel.SharedDependency,
                SafetyBadgeText = isSdk ? "🟡 À vérifier (Outil Dev)" : "🟠 Dépendance Partagée",
                UninstallAdvice = isSdk 
                    ? "Peut être désinstallé si vous n'êtes pas développeur .NET ou si vous possédez une version plus récente du SDK."
                    : "Conservez ce runtime si des applications sur votre PC en ont besoin. La désinstallation peut empêcher certaines applications de se lancer.",
                SystemImpact = "Aucun impact au repos ; compilateur JIT et moteur CLR actifs pendant l'exécution d'applications .NET.",
                DiskOptimizationTips = "Les anciens SDKs non utilisés peuvent être désinstallés pour libérer 1 à 2 Go chacun.",
                Alternatives = "Mono (environnement legacy), runtime .NET d'une version LTS supérieure."
            };
            return true;
        }

        // Outils Dev
        if (name.Contains("visual studio code") || name.Contains("vscode"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Visual Studio Code",
                Summary = "Éditeur de code source open-source développé par Microsoft, extrêmement populaire, léger, extensible et compatible avec quasiment tous les langages de programmation.",
                Category = "Outil de Développement / Éditeur de Code",
                TargetAudience = "Développeurs, ingénieurs et créateurs de scripts.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Peut être désinstallé en toute sécurité si vous ne l'utilisez pas ou utilisez un autre IDE.",
                SystemImpact = "Léger au repos, impact variable selon le nombre d'extensions installées lors de son utilisation.",
                DiskOptimizationTips = "Les caches d'extensions (.vscode/extensions) peuvent grossir. Supprimez les extensions inutilisées.",
                Alternatives = "JetBrains Fleet, Sublime Text, Cursor, Neovim."
            };
            return true;
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"\bgit\b"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Git for Windows",
                Summary = "Système de contrôle de version distribué standard de l'industrie, permettant de suivre l'historique des modifications de fichiers et collaborer sur des projets logiciels.",
                Category = "Outil de Développement",
                TargetAudience = "Développeurs, administrateurs système et data scientists.",
                SafetyLevel = UninstallSafetyLevel.ReviewNeeded,
                SafetyBadgeText = "🟡 À vérifier selon usage",
                UninstallAdvice = "Sûr à désinstaller si vous ne faites pas de développement ou de gestion de dépôts de code.",
                SystemImpact = "Aucun impact de fond permanent.",
                DiskOptimizationTips = "Nettoyer les dépôts locaux avec 'git gc --prune=now'.",
                Alternatives = "GitHub Desktop, GitKraken, SourceTree."
            };
            return true;
        }

        if (name.Contains("python"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Python",
                Summary = "Langage de programmation de haut niveau, interprété et polyvalent, très utilisé en intelligence artificielle, science des données, automatisation et développement web.",
                Category = "Environnement de Développement / Interpréteur",
                TargetAudience = "Développeurs, scientifiques, étudiants et scripts système.",
                SafetyLevel = UninstallSafetyLevel.ReviewNeeded,
                SafetyBadgeText = "🟡 À vérifier selon usage",
                UninstallAdvice = "Peut être désinstallé si vous n'exécutez aucun script Python ni application dépendant de Python.",
                SystemImpact = "Aucun service permanent.",
                DiskOptimizationTips = "Purger les caches pip via 'pip cache purge' pour récupérer plusieurs gigaoctets.",
                Alternatives = "PyPy, distribution Anaconda, Miniconda."
            };
            return true;
        }

        if (name.Contains("node.js") || name.Contains("nodejs"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Node.js",
                Summary = "Environnement d'exécution JavaScript open-source côté serveur basé sur le moteur V8 de Google Chrome, incluant le gestionnaire de paquets npm.",
                Category = "Environnement d'Exécution & Développement",
                TargetAudience = "Développeurs web et frontend/backend.",
                SafetyLevel = UninstallSafetyLevel.ReviewNeeded,
                SafetyBadgeText = "🟡 À vérifier selon usage",
                UninstallAdvice = "Sûr à désinstaller si vous ne développez pas en JavaScript/TypeScript.",
                SystemImpact = "Aucun processus résident hors session de build.",
                DiskOptimizationTips = "Purger le cache npm ('npm cache clean --force') et supprimer les dossiers node_modules obsolètes.",
                Alternatives = "Deno, Bun."
            };
            return true;
        }

        // Utilitaires populaires
        if (name.Contains("7-zip") || name.Contains("winrar"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = name.Contains("7-zip") ? "7-Zip" : "WinRAR",
                Summary = "Utilitaire d'archivage et de compression de fichiers à haute performance prenant en charge les formats ZIP, 7Z, RAR, TAR, GZ et ISO.",
                Category = "Utilitaire Système",
                TargetAudience = "Tous publics.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Peut être désinstallé sans aucun risque pour Windows, qui dispose d'un décompresseur ZIP natif.",
                SystemImpact = "Négligeable (quelques entrées de menu contextuel dans l'Explorateur Windows).",
                DiskOptimizationTips = "Occupe moins de 10 Mo sur le disque.",
                Alternatives = "PeaZip, Bandizip, décompresseur natif de Windows 11."
            };
            return true;
        }

        if (name.Contains("vlc"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "VLC Media Player",
                Summary = "Lecteur multimédia open-source ultra-populaire et autonome capable de lire pratiquement tous les formats audio et vidéo sans installer de codecs tiers.",
                Category = "Multimédia & Vidéo",
                TargetAudience = "Tous publics.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Désinstallation sans risque si vous utilisez un autre lecteur multimédia.",
                SystemImpact = "Aucun service d'arrière-plan.",
                DiskOptimizationTips = "Nettoyer le cache des pochettes d'albums et sous-titres dans AppData\\Roaming\\vlc.",
                Alternatives = "mpv, MPC-HC, PotPlayer."
            };
            return true;
        }

        if (name.Equals("steam", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("steam ", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("valve steam", StringComparison.OrdinalIgnoreCase))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Steam",
                Summary = "Plateforme numérique de distribution de jeux vidéo et réseau social de Valve Corporation pour acheter, télécharger et lancer des jeux PC.",
                Category = "Jeux Vidéo & Lanceur",
                TargetAudience = "Joueurs PC (Gamers).",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller (Attention aux jeux)",
                UninstallAdvice = "⚠️ Si vous désinstallez Steam, sauvegardez au préalable vos jeux installés ou vos sauvegardes locales dans steamapps/common !",
                SystemImpact = "Service Steam Client en arrière-plan, démarrage automatique avec Windows recommandé à désactiver pour booster le démarrage.",
                DiskOptimizationTips = "Désinstallez les jeux non joués depuis l'interface Steam pour récupérer des dizaines ou centaines de gigaoctets.",
                Alternatives = "GOG Galaxy, Epic Games Store, Xbox App."
            };
            return true;
        }

        if (name.Contains("discord"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Discord",
                Summary = "Application de communication vocale, vidéo et textuelle populaire conçue pour les communautés, les gamers et les équipes de projet.",
                Category = "Communication & Messagerie",
                TargetAudience = "Gamers, étudiants, créateurs et communautés.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Désinstallation sûre et réversible à tout moment.",
                SystemImpact = "Consommation RAM modérée (application Electron), démarre souvent avec Windows.",
                DiskOptimizationTips = "Le cache Discord dans AppData\\Roaming\\discord\\Cache peut dépasser 1 Go avec le temps. Vous pouvez le supprimer.",
                Alternatives = "Element (Matrix), Telegram, Signal, Microsoft Teams."
            };
            return true;
        }

        if (name.Contains("spotify"))
        {
            analysis = new SoftwareAiAnalysis
            {
                SoftwareName = "Spotify",
                Summary = "Service de streaming musical et de podcasts en ligne permettant d'écouter des millions de titres avec ou sans abonnement.",
                Category = "Musique & Audio",
                TargetAudience = "Tous publics mélomanes.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Sûr à désinstaller",
                UninstallAdvice = "Désinstallation sans risque.",
                SystemImpact = "Processus en arrière-plan et démarrage automatique activé par défaut.",
                DiskOptimizationTips = "Spotify stocke plusieurs gigaoctets de musique en cache hors-ligne dans AppData\\Local\\Spotify\\Storage. Vous pouvez purger ce cache.",
                Alternatives = "Tidal, Deezer, Apple Music, YouTube Music."
            };
            return true;
        }

        analysis = null!;
        return false;
    }

    private static SoftwareAiAnalysis AnalyzeHeuristically(InstalledSoftware s)
    {
        string name = s.Name;
        string pub = s.Publisher ?? "Inconnu";
        string normName = name.ToLowerInvariant();
        string normPub = pub.ToLowerInvariant();

        // 1. Détection composant système
        if (s.IsSystemComponent || normPub.Contains("microsoft") && (normName.Contains("driver") || normName.Contains("windows") || normName.Contains("subsystem")))
        {
            return new SoftwareAiAnalysis
            {
                SoftwareName = name,
                Summary = $"Composant ou pilote système lié à Windows édité par {pub}.",
                Category = "Composant Système Protégé",
                TargetAudience = "Système d'exploitation Windows.",
                SafetyLevel = UninstallSafetyLevel.CriticalComponent,
                SafetyBadgeText = "🔴 Composant Critique — Ne pas supprimer",
                UninstallAdvice = "Ce composant est essentiel pour la stabilité ou la sécurité de votre matériel et de Windows. Ne tentez pas de le désinstaller.",
                SystemImpact = "Intégré au système Windows.",
                DiskOptimizationTips = "Ne pas modifier.",
                Alternatives = "Aucune alternative."
            };
        }

        // 2. Détection Outils de développement
        if (s.DevTool != DevToolKind.None || s.InstallationKind == InstallationKind.DevTool ||
            normName.Contains("sdk") || normName.Contains("compiler") || normName.Contains("build tools"))
        {
            return new SoftwareAiAnalysis
            {
                SoftwareName = name,
                Summary = $"Outil technique ou environnement de développement édité par {pub}.",
                Category = "Outil de Développement / SDK",
                TargetAudience = "Développeurs et ingénieurs logiciels.",
                SafetyLevel = UninstallSafetyLevel.ReviewNeeded,
                SafetyBadgeText = "🟡 À vérifier (Outil Dev)",
                UninstallAdvice = "À conserver si vous compilez ou développez des logiciels. Si vous ne développez plus de projets avec cet outil, vous pouvez le désinstaller.",
                SystemImpact = "Généralement neutre hors des sessions de compilation.",
                DiskOptimizationTips = "Vérifiez la présence d'anciens dossiers de build ou caches associés.",
                Alternatives = "Versions plus récentes du même outil ou conteneurs Docker isolés."
            };
        }

        // 3. Détection Pilotes / Constructeurs
        if (normName.Contains("driver") || normName.Contains("audio") || normName.Contains("nvidia") || normName.Contains("amd") || normName.Contains("intel") || normName.Contains("realtek"))
        {
            return new SoftwareAiAnalysis
            {
                SoftwareName = name,
                Summary = $"Pilote matériel ou logiciel de gestion de périphérique de {pub}.",
                Category = "Pilote / Logiciel Matériel (OEM)",
                TargetAudience = "Gestion et performance de vos composants matériels (carte graphique, carte son, chipset).",
                SafetyLevel = UninstallSafetyLevel.CriticalComponent,
                SafetyBadgeText = "🔴 Pilote Matériel — Prudence extrême",
                UninstallAdvice = "La désinstallation de ce pilote peut dégrader les performances graphiques, couper le son ou bloquer certains périphériques. Préférez une mise à jour officielle.",
                SystemImpact = "Pilote de périphérique chargé au démarrage du noyau Windows.",
                DiskOptimizationTips = "Nettoyez les anciens packages d'installation de pilotes (ex: NVIDIA Installer Cache).",
                Alternatives = "Pilotes génériques Windows Update."
            };
        }

        // 4. Détection portable
        if (s.InstallationKind == InstallationKind.Portable)
        {
            return new SoftwareAiAnalysis
            {
                SoftwareName = name,
                Summary = $"Application autonome (portable) exécutable sans installation enregistrée dans le registre Windows, éditée par {pub}.",
                Category = "Application Portable",
                TargetAudience = "Utilisateurs préférant des outils autonomes sans dépendances.",
                SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
                SafetyBadgeText = "🟢 Application Portable — Sûre à supprimer",
                UninstallAdvice = "Peut être supprimée simplement en effaçant son dossier d'origine sans laisser de traces dans les programmes installés.",
                SystemImpact = "Aucun résidu système officiel ; peut avoir créé des fichiers de configuration locaux.",
                DiskOptimizationTips = "Vérifiez si des caches existent dans le répertoire du logiciel.",
                Alternatives = "Version installateur officiel si disponible."
            };
        }

        // 5. Cas général par défaut
        return new SoftwareAiAnalysis
        {
            SoftwareName = name,
            Summary = $"Application logicielle Windows standard éditée par {pub}.",
            Category = "Application Logicielle Utilisateur",
            TargetAudience = "Utilisateur du PC.",
            SafetyLevel = UninstallSafetyLevel.SafeToUninstall,
            SafetyBadgeText = "🟢 Sûr à désinstaller",
            UninstallAdvice = "Si vous n'utilisez plus cette application, vous pouvez la désinstaller via le bouton de désinstallation officiel pour libérer de l'espace disque.",
            SystemImpact = "Vérifiez dans le gestionnaire des tâches si un processus de mise à jour ou de démarrage est associé.",
            DiskOptimizationTips = "Désinstallez le logiciel proprement puis lancez l'analyse des résidus pour supprimer les clés de registre et caches orphelins.",
            Alternatives = "Consultez le site officiel de l'éditeur pour les alternatives modernes."
        };
    }

    private static string AnswerQuestionOffline(InstalledSoftware s, string q)
    {
        string normQ = q.ToLowerInvariant();
        var analysis = AnalyzeOffline(s);

        if (normQ.Contains("à quoi sert") || normQ.Contains("a quoi sert") || normQ.Contains("c'est quoi") || normQ.Contains("qui utilise"))
        {
            return $"**À quoi sert {s.Name} ?**\n\n{analysis.Summary}\n\n• **Catégorie :** {analysis.Category}\n• **Public cible :** {analysis.TargetAudience}\n• **Éditeur :** {s.Publisher ?? "Non spécifié"}\n• **Emplacement :** `{s.InstallLocation ?? "Standard Windows"}`";
        }

        if (normQ.Contains("désinstall") || normQ.Contains("supprimer") || normQ.Contains("risque") || normQ.Contains("danger") || normQ.Contains("peux-je"))
        {
            return $"**Sécurité de désinstallation pour {s.Name} :**\n\n**Statut :** {analysis.SafetyBadgeText}\n\n**Recommandation de l'Agent IA :**\n{analysis.UninstallAdvice}\n\n*Méthode conseillée : Utilisez le bouton « Désinstaller » de SoftwareManager pour invoquer le désinstalleur officiel, puis analysez les résidus pour un nettoyage parfait.*";
        }

        if (normQ.Contains("lent") || normQ.Contains("démarrage") || normQ.Contains("performance") || normQ.Contains("impact") || System.Text.RegularExpressions.Regex.IsMatch(normQ, @"\bram\b") || normQ.Contains("cpu"))
        {
            return $"**Impact système et performances de {s.Name} :**\n\n{analysis.SystemImpact}\n\n• **Taille occupée :** {s.EstimatedSizeBytes switch { long b => b / (1024 * 1024) + " Mo", _ => "Non déterminée" }}\n• **Composant système :** {(s.IsSystemComponent ? "Oui (protégé)" : "Non (application utilisateur)")}\n• **Conseil :** Si vous remarquez un démarrage lent, désactivez son lancement automatique dans l'onglet Démarrage du Gestionnaire des tâches.";
        }

        if (normQ.Contains("place") || normQ.Contains("disque") || normQ.Contains("nettoyer") || normQ.Contains("optimis") || normQ.Contains("cache"))
        {
            return $"**Optimisation de l'espace disque pour {s.Name} :**\n\n{analysis.DiskOptimizationTips}\n\n• **Taille mesurée des fichiers :** {s.MeasuredSizeBytes switch { long b => b / (1024 * 1024) + " Mo", _ => "Non calculée (cliquez sur 'Calculer la taille réelle')" }}\n• **Caches détectés :** {s.CacheSizeBytes switch { long b => b / (1024 * 1024) + " Mo", _ => "0 Mo" }}\n• **Données utilisateur :** {s.UserDataSizeBytes switch { long b => b / (1024 * 1024) + " Mo", _ => "0 Mo" }}";
        }

        if (normQ.Contains("alternative") || normQ.Contains("remplacer") || normQ.Contains("équivalent"))
        {
            return $"**Alternatives recommandées pour {s.Name} :**\n\n{analysis.Alternatives ?? "Aucune alternative directe répertoriée pour cette application spécifique. Recherchez des logiciels open-source équivalents dans la catégorie " + analysis.Category + "."}";
        }

        // Réponse générale riche et structurée
        return $"**Analyse de l'Agent IA pour {s.Name} :**\n\n" +
               $"• **Rôle :** {analysis.Summary}\n\n" +
               $"• **Sécurité :** {analysis.SafetyBadgeText} — {analysis.UninstallAdvice}\n\n" +
               $"• **Impact système :** {analysis.SystemImpact}\n\n" +
               $"• **Conseil de gestion :** {analysis.DiskOptimizationTips}";
    }

    private static string GetOfflineCacheRiskAnalysis(string cacheName, string toolEnv, string sizeStr, string path)
    {
        string lower = (cacheName + " " + toolEnv).ToLowerInvariant();

        if (lower.Contains("gradle"))
        {
            return $"ℹ️ Analyse du Cache Gradle ({sizeStr}) :\n\n" +
                   $"• Rôle : Stocke les binaires, bibliothèques Java/Kotlin/Android et distributions wrappers téléchargées depuis Maven Central ou Google Maven.\n" +
                   $"• Conséquence : La suppression libère immédiatement {sizeStr}. Gradle retéléchargera automatiquement ce dont il a besoin lors de la prochaine compilation (`gradle build` ou ouverture sous Android Studio).\n" +
                   $"• Sécurité : 100% sûr. Aucun code source, projet local ni configuration ne sera supprimé.\n" +
                   $"• Recommandation : Conseillé sans hésitation si vous manquez d'espace disque.";
        }

        if (lower.Contains("npm"))
        {
            return $"ℹ️ Analyse du Cache npm ({sizeStr}) :\n\n" +
                   $"• Rôle : Conserve les archives tarball compressées (.tgz) des paquets JavaScript téléchargés depuis le registre npmjs.\n" +
                   $"• Conséquence : Libère {sizeStr} d'espace. Les paquets seront simplement re-téléchargés depuis Internet lors d'un prochain `npm install`.\n" +
                   $"• Sécurité : 100% sûr. Vos dossiers `node_modules` actuels et vos projets Node.js existants ne sont absolument pas modifiés.\n" +
                   $"• Recommandation : Très recommandé pour récupérer de l'espace sur le disque C:.";
        }

        if (lower.Contains("pip"))
        {
            return $"ℹ️ Analyse du Cache pip ({sizeStr}) :\n\n" +
                   $"• Rôle : Garde une copie des roues (wheels .whl) et sources Python téléchargées depuis PyPI pour éviter de les re-télécharger.\n" +
                   $"• Conséquence : Libère {sizeStr}. Si vous réinstallez un paquet, pip le téléchargera à nouveau.\n" +
                   $"• Sécurité : 100% sûr. Vos environnements virtuels (venv, virtualenv, conda) et vos scripts Python ne sont pas altérés.\n" +
                   $"• Recommandation : Totalement sans risque.";
        }

        if (lower.Contains("nuget"))
        {
            return $"ℹ️ Analyse du Cache NuGet ({sizeStr}) :\n\n" +
                   $"• Rôle : Emplacement global (.nuget/packages) des bibliothèques C# / .NET téléchargées pour vos projets Visual Studio ou dotnet.\n" +
                   $"• Conséquence : Libère {sizeStr}. Lors de la compilation suivante d'une solution .NET, `dotnet restore` téléchargera uniquement les packages requis par cette solution.\n" +
                   $"• Sécurité : 100% sûr. Vos fichiers .csproj et code C# restent intacts.\n" +
                   $"• Recommandation : Conseillé si vous avez accumulé plusieurs gigaoctets de vieux packages.";
        }

        if (lower.Contains("cargo"))
        {
            return $"ℹ️ Analyse du Cache Cargo ({sizeStr}) :\n\n" +
                   $"• Rôle : Registre des crates Rust et index Git téléchargés lors des `cargo build`.\n" +
                   $"• Conséquence : Libère {sizeStr}. Cargo reconstruira son index et retéléchargera les dépendances au prochain build.\n" +
                   $"• Sécurité : Vos fichiers source `.rs` et `Cargo.toml` ne sont pas touchés.\n" +
                   $"• Recommandation : Sûr à vider pour optimiser l'espace.";
        }

        if (lower.Contains("pnpm"))
        {
            return $"ℹ️ Analyse du Magasin pnpm ({sizeStr}) :\n\n" +
                   $"• Rôle : Magasin partagé adressable par contenu des paquets pnpm sur le système.\n" +
                   $"• Conséquence : Libère {sizeStr}. pnpm ré-instanciera les fichiers lors des futures installations.\n" +
                   $"• Sécurité : Vos projets restent fonctionnels tant que leurs liens existants sont valides.\n" +
                   $"• Recommandation : Purge conseillée (`pnpm store prune`).";
        }

        if (lower.Contains("visual studio") || lower.Contains("componentmodel"))
        {
            return $"ℹ️ Analyse du Cache Visual Studio ({sizeStr}) :\n\n" +
                   $"• Rôle : Cache de composition MEF des extensions et composants d'interface de Visual Studio.\n" +
                   $"• Conséquence : Visual Studio reconstruira ce cache proprement au prochain démarrage (le premier lancement pourra prendre quelques secondes de plus).\n" +
                   $"• Sécurité : Très bénéfique pour réparer des extensions qui bloquent ou des erreurs de menu dans Visual Studio.\n" +
                   $"• Recommandation : Recommandé.";
        }

        if (lower.Contains("shader") || lower.Contains("d3d") || lower.Contains("dxcache") || lower.Contains("glcache") || lower.Contains("computecache"))
        {
            return $"🎮 Analyse du Cache de Shaders Graphiques ({sizeStr}) :\n\n" +
                   $"• Rôle : Stocke les micro-programmes graphiques (shaders DirectX 11/12, Vulkan ou OpenGL) précompilés par votre carte graphique pour éliminer les micro-saccades en cours de jeu.\n" +
                   $"• Conséquence : Libère immédiatement {sizeStr}. Vos jeux et sauvegardes sont 100% intacts ! Les shaders requis se régénèrent automatiquement et silencieusement au fil de vos prochaines parties.\n" +
                   $"• Sécurité : 100% sûr et sans danger. C'est même fortement recommandé après une mise à jour de pilotes graphiques (NVIDIA GeForce, AMD Radeon, Intel) pour éliminer les artefacts ou shaders corrompus.\n" +
                   $"• Recommandation : Très conseillé si vous avez besoin d'espace.";
        }

        if (lower.Contains("unreal") || lower.Contains("deriveddata"))
        {
            return $"⚡ Analyse du Cache Dérivé Unreal Engine ({sizeStr}) :\n\n" +
                   $"• Rôle : Cache de données et de shaders dérivés (DDC) utilisé par l'éditeur Unreal Engine et tous les jeux 3D sous UE4/UE5 (Fortnite, Hogwarts Legacy, etc.).\n" +
                   $"• Conséquence : Libère {sizeStr} sans altérer vos jeux ni vos fichiers de sauvegarde.\n" +
                   $"• Sécurité : 100% sans risque. L'ensemble des assets du jeu sont régénérés au besoin.\n" +
                   $"• Recommandation : Recommandé.";
        }

        if (lower.Contains("steam") || lower.Contains("epic"))
        {
            return $"🚀 Analyse du Cache de Téléchargement & Lanceur ({sizeStr}) :\n\n" +
                   $"• Rôle : Cache Web, aperçus de jaquettes de jeux, données de navigation et fragments de téléchargement temporaires du lanceur.\n" +
                   $"• Conséquence : Libère {sizeStr}. Vos jeux installés et vos sauvegardes restent totalement intouchés.\n" +
                   $"• Sécurité : 100% sûr.\n" +
                   $"• Recommandation : Conseillé si le dossier a pris beaucoup d'ampleur.";
        }

        return $"ℹ️ Analyse du Cache {cacheName} ({sizeStr}) :\n\n" +
               $"• Rôle : Fichiers temporaires et données intermédiaires de l'outil {toolEnv}.\n" +
               $"• Conséquence : Libère {sizeStr} immédiatement. L'outil régénérera automatiquement ses fichiers si nécessaire.\n" +
               $"• Sécurité : 100% sûr. Vos codes sources et projets personnels sont préservés.\n" +
               $"• Recommandation : Suppression sans risque pour optimiser votre espace disque.";
    }

}
