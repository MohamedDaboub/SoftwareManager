using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Application.Core.Services;
using Application.Core.Services.Llm;
using Application.Storage;
using Application.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISoftwareStorage _storage;
    private readonly IDialogService _dialogService;
    private readonly IAiSoftwareAssistant _aiAssistant;

    private readonly Dictionary<string, string> _keysByProvider = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _testCts;
    private bool _isLoading;

    /// <summary>Levé après chargement ou enregistrement : la configuration IA active a changé.</summary>
    public event Action? AiSettingsApplied;

    [ObservableProperty]
    private bool _autoCalculateSize;

    [ObservableProperty]
    private bool _confirmSensitiveActions;

    [ObservableProperty]
    private bool _checkUpdatesOnStartup;

    [ObservableProperty]
    private string _defaultExportDir = "";

    // ───────────────────────── Sécurité & Réputation (VirusTotal) ─────────────────────────
    [ObservableProperty]
    private string _virusTotalApiKey = "";

    [ObservableProperty]
    private bool _virusTotalConsentGiven;

    [ObservableProperty]
    private bool _virusTotalAutoCheck;

    [ObservableProperty]
    private bool _showVirusTotalKey;

    [RelayCommand]
    public void ToggleVirusTotalKeyVisibility() => ShowVirusTotalKey = !ShowVirusTotalKey;

    // ───────────────────────── Assistant IA ─────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOllama), nameof(IsOfflineMode), nameof(NeedsApiKey), nameof(ShowEndpoint), nameof(ProviderHint))]
    private string _aiProvider = "Offline";

    [ObservableProperty]
    private string _aiApiKey = "";

    [ObservableProperty]
    private string _aiEndpointUrl = "";

    [ObservableProperty]
    private string _aiModelName = "";

    /// <summary>Modèles proposés dans la liste (installés pour Ollama, suggestions pour les autres).</summary>
    [ObservableProperty]
    private ObservableCollection<string> _availableModels = new();

    /// <summary>Modèles réellement installés dans Ollama (détectés au test de connexion).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInstalledModels))]
    private ObservableCollection<string> _installedModels = new();

    public bool HasInstalledModels => InstalledModels.Count > 0;

    /// <summary>« idle », « testing », « ok » ou « error » — pilote la couleur du voyant.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTesting))]
    private string _connectionState = "idle";

    [ObservableProperty]
    private string _connectionMessage = "";

    [ObservableProperty]
    private bool _showApiKey;

    public bool IsTesting => ConnectionState == "testing";
    public bool IsOllama => AiProviderInfo.Is(AiProvider, AiProviderInfo.Ollama);
    public bool IsOfflineMode => AiProviderInfo.IsOffline(AiProvider);
    public bool NeedsApiKey => !IsOfflineMode && !IsOllama;
    public bool ShowEndpoint => !IsOfflineMode;

    public string ProviderHint => AiProvider switch
    {
        "Ollama" => "Modèles exécutés sur votre PC : gratuit, privé, sans clé d'API. Ollama doit être lancé.",
        "Claude" => "API Anthropic. Les fiches de logiciel sont envoyées à Anthropic pour être analysées.",
        "OpenAI" => "API OpenAI, ou tout serveur compatible (LM Studio, vLLM…) en changeant l'adresse.",
        "Gemini" => "API Google Gemini. Les fiches de logiciel sont envoyées à Google pour être analysées.",
        _ => "Base de connaissances intégrée : instantanée, 100 % privée, sans aucune connexion."
    };

    public IReadOnlyList<string> AiProviders => AiProviderInfo.All;

    partial void OnAiProviderChanged(string? oldValue, string newValue)
    {
        if (_isLoading) return;

        // Chaque fournisseur garde sa propre clé pendant la session.
        if (!string.IsNullOrEmpty(oldValue)) _keysByProvider[oldValue] = AiApiKey;
        AiApiKey = _keysByProvider.TryGetValue(newValue, out var key) ? key : "";

        AiEndpointUrl = AiProviderInfo.DefaultEndpoint(newValue);
        AiModelName = AiProviderInfo.DefaultModel(newValue);
        RefreshModelSuggestions();

        ConnectionState = "idle";
        ConnectionMessage = "";

        if (AiProviderInfo.Is(newValue, AiProviderInfo.Ollama))
            _ = TestConnectionAsync(); // détecte tout de suite Ollama et les modèles installés
    }

    private void RefreshModelSuggestions()
    {
        string[] suggestions = AiProvider switch
        {
            "Claude" => new[] { "claude-sonnet-5-5", "claude-opus-5-5", "claude-haiku-5-5" },
            "OpenAI" => new[] { "gpt-4o", "gpt-4o-mini", "gpt-5", "o3-mini" },
            "Gemini" => new[] { "gemini-2.5-flash", "gemini-2.5-pro", "gemini-2.0-flash" },
            "Ollama" => InstalledModels.ToArray(),
            _ => Array.Empty<string>()
        };

        AvailableModels = new ObservableCollection<string>(suggestions);
    }

    // ───────────────────────── Actions IA ─────────────────────────

    private AiSettings CurrentFormSettings() => new()
    {
        Provider = AiProvider,
        ApiKey = AiApiKey,
        EndpointUrl = AiEndpointUrl,
        ModelName = AiModelName
    };

    [RelayCommand]
    public async Task TestConnectionAsync()
    {
        _testCts?.Cancel();
        var cts = _testCts = new CancellationTokenSource();

        ConnectionState = "testing";
        ConnectionMessage = "Test de la connexion…";

        try
        {
            var status = await _aiAssistant.TestConnectionAsync(CurrentFormSettings(), cts.Token);
            if (cts.IsCancellationRequested) return;

            ConnectionState = status.IsReady ? "ok" : "error";
            ConnectionMessage = status.Message;

            if (IsOllama && status.Models.Count > 0)
            {
                InstalledModels = new ObservableCollection<string>(status.Models);
                RefreshModelSuggestions();
            }
            else if (IsOllama)
            {
                InstalledModels = new ObservableCollection<string>();
            }
        }
        catch (OperationCanceledException)
        {
            // Un autre test a été lancé entre-temps.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                ConnectionState = "error";
                ConnectionMessage = ex.Message;
            }
        }
    }

    [RelayCommand]
    public void UseModel(string? model)
    {
        if (!string.IsNullOrWhiteSpace(model)) AiModelName = model;
    }

    [RelayCommand]
    public void ToggleApiKeyVisibility() => ShowApiKey = !ShowApiKey;

    [RelayCommand]
    public void OpenOllamaDownload() => OpenUrl("https://ollama.com/download");

    [RelayCommand]
    public void OpenOllamaLibrary() => OpenUrl("https://ollama.com/library");

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Aucun navigateur par défaut : rien d'utile à faire.
        }
    }

    public string OsVersion => Environment.OSVersion.ToString();
    public string DotNetVersion => RuntimeInformation.FrameworkDescription;
    public string Architecture => RuntimeInformation.OSArchitecture.ToString();
    public string MachineName => Environment.MachineName;

    public SettingsViewModel(
        ISoftwareStorage storage,
        IDialogService dialogService,
        IAiSoftwareAssistant aiAssistant)
    {
        _storage = storage;
        _dialogService = dialogService;
        _aiAssistant = aiAssistant;
    }

    public async Task LoadSettingsAsync()
    {
        var settings = await _storage.LoadSettingsAsync();

        _isLoading = true;
        try
        {
            AutoCalculateSize = settings.AutoCalculateSizeOnSelection;
            ConfirmSensitiveActions = settings.ConfirmSensitiveActions;
            CheckUpdatesOnStartup = settings.CheckUpdatesOnStartup;
            DefaultExportDir = settings.DefaultExportDirectory;

            AiProvider = string.IsNullOrWhiteSpace(settings.AiProvider) ? "Offline" : settings.AiProvider;
            AiApiKey = settings.AiApiKey;
            AiEndpointUrl = settings.AiEndpointUrl;
            AiModelName = settings.AiModelName;

            VirusTotalApiKey = settings.VirusTotalApiKey;
            VirusTotalConsentGiven = settings.VirusTotalConsentGiven;
            VirusTotalAutoCheck = settings.VirusTotalAutoCheck;
        }
        finally
        {
            _isLoading = false;
        }

        RefreshModelSuggestions();
        _aiAssistant.UpdateSettings(CurrentFormSettings());
        AiSettingsApplied?.Invoke();

        if (IsOllama) _ = TestConnectionAsync();
    }

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        var settings = new AppSettings
        {
            AutoCalculateSizeOnSelection = AutoCalculateSize,
            ConfirmSensitiveActions = ConfirmSensitiveActions,
            CheckUpdatesOnStartup = CheckUpdatesOnStartup,
            DefaultExportDirectory = DefaultExportDir,
            AiProvider = AiProvider,
            AiApiKey = AiApiKey,
            AiEndpointUrl = AiEndpointUrl,
            AiModelName = AiModelName,
            VirusTotalApiKey = VirusTotalApiKey,
            VirusTotalConsentGiven = VirusTotalConsentGiven,
            VirusTotalAutoCheck = VirusTotalAutoCheck
        };

        await _storage.SaveSettingsAsync(settings);

        var ai = CurrentFormSettings();
        _aiAssistant.UpdateSettings(ai);
        AiSettingsApplied?.Invoke();

        if (!AiProviderInfo.IsOffline(ai.Provider) && !AiProviderInfo.IsOnlineConfigured(ai))
        {
            _dialogService.ShowMessage("Paramètres enregistrés",
                $"Il manque la clé d'API {ai.Provider} : l'assistant utilisera le moteur hors-ligne tant qu'elle n'est pas renseignée.");
            return;
        }

        _dialogService.ShowMessage("Paramètres enregistrés", "Vos préférences ont été sauvegardées avec succès.");
    }
}
