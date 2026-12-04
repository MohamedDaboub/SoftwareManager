using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Application.Core.Localization;
using Application.Core.Services;
using Application.Core.Services.Llm;
using Application.Core.Updates;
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
    private readonly IAppUpdateService? _appUpdateService;

    private readonly Dictionary<string, string> _keysByProvider = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _testCts;
    private bool _isLoading;

    /// <summary>Levé après chargement ou enregistrement : la configuration IA active a changé.</summary>
    public event Action? AiSettingsApplied;

    // ───────────────────────── Langue & Mises à jour applicatives ─────────────────────────
    [ObservableProperty]
    private string _language = "fr";

    partial void OnLanguageChanged(string value)
    {
        LocalizationManager.Instance.SetLanguage(value);
        OnPropertyChanged(nameof(ProviderHint));
    }

    public IReadOnlyList<string> AvailableLanguages { get; } = new[] { "fr", "en" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNightlyChannel))]
    private string _updateChannel = "Stable";

    public IReadOnlyList<string> AvailableUpdateChannels { get; } = new[] { "Stable", "Nightly" };

    public bool IsNightlyChannel => string.Equals(UpdateChannel, "Nightly", StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLightMode), nameof(ThemeIndex))]
    private bool _darkMode = true;

    public bool IsLightMode => !DarkMode;

    public int ThemeIndex
    {
        get => DarkMode ? 0 : 1;
        set => DarkMode = value == 0;
    }

    partial void OnDarkModeChanged(bool value) => ThemeManagerService.ApplyTheme(value);

    [RelayCommand]
    public async Task ToggleThemeAsync()
    {
        DarkMode = !DarkMode;
        if (_isLoading) return;

        try
        {
            var current = await _storage.LoadSettingsAsync();
            current.DarkMode = DarkMode;
            await _storage.SaveSettingsAsync(current);
        }
        catch { }
    }

    [ObservableProperty]
    private bool _autoCheckAppUpdates = true;

    [ObservableProperty]
    private bool _isCheckingAppUpdates;

    [ObservableProperty]
    private bool _isDownloadingAppUpdate;

    [ObservableProperty]
    private double _appUpdateDownloadProgress;

    [ObservableProperty]
    private bool _appUpdateAvailable;

    [ObservableProperty]
    private AppReleaseInfo? _latestAppRelease;

    [ObservableProperty]
    private string _appUpdateStatusMessage = "";

    public string AppVersionDisplay =>
        $"v{AppVersionHelper.CurrentVersion}" + (AppVersionHelper.IsNightlyBuild ? " (Nightly)" : "");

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
        "Ollama" => Loc.Get("Vm_ProviderHint_Ollama"),
        "Claude" => Loc.Get("Vm_ProviderHint_Claude"),
        "OpenAI" => Loc.Get("Vm_ProviderHint_OpenAI"),
        "Gemini" => Loc.Get("Vm_ProviderHint_Gemini"),
        _ => Loc.Get("Vm_ProviderHint_Offline")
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
            "Claude" => new[] { "claude-sonnet-4-5", "claude-opus-4-5", "claude-haiku-4-5" },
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
        IAiSoftwareAssistant aiAssistant,
        IAppUpdateService? appUpdateService = null)
    {
        _storage = storage;
        _dialogService = dialogService;
        _aiAssistant = aiAssistant;
        _appUpdateService = appUpdateService;
    }

    public async Task LoadSettingsAsync()
    {
        var settings = await _storage.LoadSettingsAsync();

        _isLoading = true;
        try
        {
            Language = string.IsNullOrWhiteSpace(settings.Language) ? "fr" : settings.Language;
            UpdateChannel = string.IsNullOrWhiteSpace(settings.UpdateChannel) ? "Stable" : settings.UpdateChannel;
            AutoCheckAppUpdates = settings.AutoCheckAppUpdates;
            DarkMode = settings.DarkMode;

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
        if (AutoCheckAppUpdates && _appUpdateService != null) _ = CheckAppUpdatesSilentAsync();
    }

    [RelayCommand]
    public async Task SaveSettingsAsync()
    {
        var settings = new AppSettings
        {
            Language = Language,
            UpdateChannel = UpdateChannel,
            AutoCheckAppUpdates = AutoCheckAppUpdates,
            DarkMode = DarkMode,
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
            _dialogService.ShowMessage(Loc.Get("Vm_SettingsSavedTitle"),
                Loc.Format("Vm_SettingsSavedMissingKey", ai.Provider));
            return;
        }

        _dialogService.ShowMessage(Loc.Get("Vm_SettingsSavedTitle"), Loc.Get("Vm_SettingsSavedBody"));
    }

    public Task CheckAppUpdatesSilentAsync() => CheckAppUpdatesInternalAsync(showErrorDialog: false);

    [RelayCommand]
    public Task CheckAppUpdatesAsync() => CheckAppUpdatesInternalAsync(showErrorDialog: true);

    private async Task CheckAppUpdatesInternalAsync(bool showErrorDialog)
    {
        if (_appUpdateService == null || IsCheckingAppUpdates) return;

        IsCheckingAppUpdates = true;
        AppUpdateStatusMessage = IsNightlyChannel
            ? Loc.Get("Vm_UpdateCheckingNightly")
            : Loc.Get("Vm_UpdateCheckingStable");

        try
        {
            var channel = AppVersionHelper.ParseChannel(UpdateChannel);
            var result = await _appUpdateService.CheckForUpdatesAsync(channel);

            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                AppUpdateAvailable = false;
                LatestAppRelease = null;
                AppUpdateStatusMessage = $"GitHub Releases ({result.ErrorMessage})";
                if (showErrorDialog)
                    _dialogService.ShowMessage(Loc.Get("Vm_UpdateTitle"), AppUpdateStatusMessage, isError: true);
                return;
            }

            LatestAppRelease = result.LatestRelease;
            AppUpdateAvailable = result.UpdateAvailable;

            if (result.UpdateAvailable && result.LatestRelease != null)
            {
                string kindLabel = result.LatestRelease.IsNightly ? "Nightly" : "Stable";
                AppUpdateStatusMessage = Loc.Format("Vm_UpdateAvailable", kindLabel, result.LatestRelease.TagName);
            }
            else if (result.LatestRelease != null)
            {
                AppUpdateStatusMessage = Loc.Format("Vm_UpdateUpToDate", AppVersionDisplay);
            }
            else
            {
                AppUpdateStatusMessage = Loc.Format("Vm_UpdateNoneFound", UpdateChannel, AppVersionDisplay);
            }
        }
        catch (Exception ex)
        {
            AppUpdateStatusMessage = $"Erreur de vérification : {ex.Message}";
        }
        finally
        {
            IsCheckingAppUpdates = false;
        }
    }

    [RelayCommand]
    public async Task InstallAppUpdateAsync()
    {
        if (_appUpdateService == null || LatestAppRelease == null || IsDownloadingAppUpdate) return;

        if (string.IsNullOrWhiteSpace(LatestAppRelease.DownloadUrl))
        {
            OpenUrl(LatestAppRelease.HtmlUrl);
            return;
        }

        IsDownloadingAppUpdate = true;
        AppUpdateDownloadProgress = 0;
        AppUpdateStatusMessage = $"Téléchargement de {LatestAppRelease.AssetFileName}…";

        try
        {
            var progress = new Progress<double>(p => AppUpdateDownloadProgress = p);
            string? filePath = await _appUpdateService.DownloadAndVerifyUpdateAsync(LatestAppRelease, progress);

            if (string.IsNullOrWhiteSpace(filePath))
            {
                AppUpdateStatusMessage = "Échec du téléchargement de la mise à jour.";
                return;
            }

            if (_appUpdateService.TryLaunchDownloadedUpdate(filePath, out string msg))
            {
                AppUpdateStatusMessage = msg;
                if (filePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    System.Windows.Application.Current?.Shutdown();
                }
            }
            else
            {
                AppUpdateStatusMessage = msg;
            }
        }
        catch (Exception ex)
        {
            AppUpdateStatusMessage = $"Erreur lors du téléchargement : {ex.Message}";
            _dialogService.ShowMessage("Mise à jour", AppUpdateStatusMessage, isError: true);
        }
        finally
        {
            IsDownloadingAppUpdate = false;
        }
    }

    [RelayCommand]
    public void OpenAppReleasePage()
    {
        string url = LatestAppRelease?.HtmlUrl
            ?? $"https://github.com/{AppVersionHelper.GitHubOwner}/{AppVersionHelper.GitHubRepo}/releases";
        OpenUrl(url);
    }
}
