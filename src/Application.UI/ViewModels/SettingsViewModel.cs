using System.Runtime.InteropServices;
using Application.Core.Services;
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

    [ObservableProperty]
    private bool _autoCalculateSize;

    [ObservableProperty]
    private bool _confirmSensitiveActions;

    [ObservableProperty]
    private bool _checkUpdatesOnStartup;

    [ObservableProperty]
    private string _defaultExportDir = "";

    // Assistant IA
    [ObservableProperty]
    private string _aiProvider = "Offline";

    [ObservableProperty]
    private string _aiApiKey = "";

    [ObservableProperty]
    private string _aiEndpointUrl = "";

    [ObservableProperty]
    private string _aiModelName = "";

    [ObservableProperty]
    private System.Collections.ObjectModel.ObservableCollection<string> _availableModels = new();

    public IReadOnlyList<string> AiProviders { get; } = new[]
    {
        "Offline",
        "Gemini",
        "Claude",
        "OpenAI",
        "Ollama"
    };

    partial void OnAiProviderChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        AvailableModels.Clear();

        switch (value)
        {
            case "Claude":
                AvailableModels.Add("claude-sonnet-5-5");
                AvailableModels.Add("claude-opus-5-5");
                AvailableModels.Add("claude-haiku-5-5");
                AvailableModels.Add("claude-fable-5-1");
                AvailableModels.Add("claude-3-7-sonnet-latest");
                AvailableModels.Add("claude-3-5-sonnet-latest");

                if (string.IsNullOrWhiteSpace(AiModelName) || !AiModelName.StartsWith("claude")) 
                    AiModelName = "claude-sonnet-5-5";
                if (string.IsNullOrWhiteSpace(AiEndpointUrl)) 
                    AiEndpointUrl = "https://api.anthropic.com/v1/messages";
                break;

            case "Gemini":
                AvailableModels.Add("gemini-2.5-flash");
                AvailableModels.Add("gemini-2.5-pro");
                AvailableModels.Add("gemini-2.0-flash");

                if (string.IsNullOrWhiteSpace(AiModelName) || !AiModelName.StartsWith("gemini")) 
                    AiModelName = "gemini-2.5-flash";
                if (string.IsNullOrWhiteSpace(AiEndpointUrl)) 
                    AiEndpointUrl = "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions";
                break;

            case "OpenAI":
                AvailableModels.Add("gpt-4o");
                AvailableModels.Add("gpt-5");
                AvailableModels.Add("gpt-4.5-preview");
                AvailableModels.Add("o3-mini");
                AvailableModels.Add("o1");
                AvailableModels.Add("gpt-4o-mini");

                if (string.IsNullOrWhiteSpace(AiModelName) || (!AiModelName.StartsWith("gpt") && !AiModelName.StartsWith("o"))) 
                    AiModelName = "gpt-4o";
                if (string.IsNullOrWhiteSpace(AiEndpointUrl)) 
                    AiEndpointUrl = "https://api.openai.com/v1/chat/completions";
                break;

            case "Ollama":
                AvailableModels.Add("llama3.3");
                AvailableModels.Add("deepseek-r1");
                AvailableModels.Add("llama3.2");
                AvailableModels.Add("qwen2.5");
                AvailableModels.Add("mistral");
                AvailableModels.Add("phi4");

                if (string.IsNullOrWhiteSpace(AiModelName)) 
                    AiModelName = "llama3.3";
                if (string.IsNullOrWhiteSpace(AiEndpointUrl)) 
                    AiEndpointUrl = "http://localhost:11434/v1/chat/completions";
                break;

            case "Offline":
                AiEndpointUrl = "";
                AiModelName = "";
                break;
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
        AutoCalculateSize = settings.AutoCalculateSizeOnSelection;
        ConfirmSensitiveActions = settings.ConfirmSensitiveActions;
        CheckUpdatesOnStartup = settings.CheckUpdatesOnStartup;
        DefaultExportDir = settings.DefaultExportDirectory;

        AiProvider = string.IsNullOrWhiteSpace(settings.AiProvider) ? "Offline" : settings.AiProvider;
        AiApiKey = settings.AiApiKey;
        AiEndpointUrl = settings.AiEndpointUrl;
        AiModelName = settings.AiModelName;

        _aiAssistant.UpdateSettings(new AiSettings
        {
            Provider = AiProvider,
            ApiKey = AiApiKey,
            EndpointUrl = AiEndpointUrl,
            ModelName = AiModelName
        });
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
            AiModelName = AiModelName
        };

        await _storage.SaveSettingsAsync(settings);

        _aiAssistant.UpdateSettings(new AiSettings
        {
            Provider = AiProvider,
            ApiKey = AiApiKey,
            EndpointUrl = AiEndpointUrl,
            ModelName = AiModelName
        });

        _dialogService.ShowMessage("Paramètres enregistrés", "Vos préférences ont été sauvegardées avec succès.");
    }
}
