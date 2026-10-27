using System.Collections.ObjectModel;
using Application.Core.Models;
using Application.Core.Services;
using Application.Core.Services.Llm;
using Application.UI.Services;
using Application.Uninstaller;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Application.UI.ViewModels;

public partial class AiAssistantViewModel : ObservableObject
{
    private readonly IAiSoftwareAssistant _aiAssistant;
    private readonly IDialogService _dialogService;
    private readonly UninstallExecutor _executor;

    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _chatCts;
    private List<InstalledSoftware> _allSoftware = new();

    /// <summary>Demandé quand l'utilisateur veut ouvrir les paramètres de l'IA (la fenêtre principale navigue).</summary>
    public event Action? OpenSettingsRequested;

    // ───── Liste et sélection ─────

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _softwareList = new();

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private bool _isPickerOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSoftware))]
    private InstalledSoftware? _selectedSoftware;

    public bool HasSoftware => SelectedSoftware is not null;

    // ───── Analyse ─────

    [ObservableProperty]
    private SoftwareAiAnalysis? _currentAnalysis;

    [ObservableProperty]
    private bool _isAnalyzing;

    /// <summary>Si le modèle configuré n'a pas répondu : pourquoi (bandeau d'avertissement).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string _warningText = "";

    public bool HasWarning => !string.IsNullOrWhiteSpace(WarningText);

    // ───── Conversation ─────

    public ObservableCollection<ChatMessageViewModel> Messages { get; } = new();

    [ObservableProperty]
    private string _currentQuestion = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSend))]
    private bool _isResponding;

    public bool CanSend => !IsResponding;

    [ObservableProperty]
    private string _statusText = "";

    // ───── Voyant de connexion ─────

    /// <summary>« online » (modèle actif), « offline » (moteur intégré) ou « fallback » (le modèle a échoué).</summary>
    [ObservableProperty]
    private string _providerState = "offline";

    [ObservableProperty]
    private string _providerLabel = "Moteur hors-ligne";

    public ObservableCollection<string> SuggestedPrompts { get; } = new()
    {
        "À quoi sert cette application ?",
        "Puis-je la désinstaller sans risque ?",
        "Quel est son impact sur le démarrage et la RAM ?",
        "Comment libérer de la place avec ce logiciel ?",
        "Quelles sont les meilleures alternatives ?"
    };

    public AiAssistantViewModel(
        IAiSoftwareAssistant aiAssistant,
        IDialogService dialogService,
        UninstallExecutor executor)
    {
        _aiAssistant = aiAssistant;
        _dialogService = dialogService;
        _executor = executor;
        RefreshProviderBadge();
    }

    // ───────────────────────── Liste des logiciels ─────────────────────────

    public void LoadSoftware(IEnumerable<InstalledSoftware> software)
    {
        _allSoftware = software.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        ApplyFilter();

        // On conserve la sélection si le logiciel existe toujours après un nouveau scan.
        if (SelectedSoftware is not null)
        {
            var again = _allSoftware.FirstOrDefault(s => s.Id == SelectedSoftware.Id);
            if (again is null) ResetSelection();
        }
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        string q = SearchText.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _allSoftware
            : _allSoftware.Where(s =>
                s.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                (s.Publisher?.Contains(q, StringComparison.CurrentCultureIgnoreCase) ?? false)).ToList();

        SoftwareList = new ObservableCollection<InstalledSoftware>(filtered);
    }

    private void ResetSelection()
    {
        _analysisCts?.Cancel();
        _chatCts?.Cancel();
        SelectedSoftware = null;
        CurrentAnalysis = null;
        Messages.Clear();
        WarningText = "";
        StatusText = "";
    }

    // ───────────────────────── Sélection et analyse ─────────────────────────

    // Choisir un logiciel (liste déroulante, ou « Demander à l'IA » depuis la liste principale) lance l'analyse.
    partial void OnSelectedSoftwareChanged(InstalledSoftware? value)
    {
        IsPickerOpen = false;
        if (value is not null) _ = AnalyzeAsync(value);
    }

    [RelayCommand]
    public Task SelectSoftware(InstalledSoftware? software)
    {
        if (software is null) return Task.CompletedTask;

        if (SelectedSoftware is not null && SelectedSoftware.Id == software.Id)
            return CurrentAnalysis is null ? AnalyzeAsync(software) : Task.CompletedTask;

        SelectedSoftware = software; // déclenche OnSelectedSoftwareChanged
        return Task.CompletedTask;
    }

    [RelayCommand]
    public async Task ReanalyzeAsync()
    {
        if (SelectedSoftware is not null) await AnalyzeAsync(SelectedSoftware);
    }

    private async Task AnalyzeAsync(InstalledSoftware software)
    {
        _analysisCts?.Cancel();
        _chatCts?.Cancel();
        var cts = _analysisCts = new CancellationTokenSource();

        CurrentAnalysis = null;
        WarningText = "";
        Messages.Clear();
        IsResponding = false;
        IsAnalyzing = true;
        StatusText = $"Analyse de {software.Name}…";

        try
        {
            var analysis = await _aiAssistant.AnalyzeSoftwareAsync(software, cts.Token);
            if (cts.IsCancellationRequested) return;

            CurrentAnalysis = analysis;
            WarningText = analysis.FallbackReason is { Length: > 0 } reason
                ? $"L'IA n'a pas pu répondre : {reason} Le moteur hors-ligne a pris le relais."
                : "";

            RefreshProviderBadge();

            Messages.Add(new ChatMessageViewModel
            {
                IsAssistant = true,
                Source = analysis.Source,
                Text = $"Voici mon analyse de **{software.Name}**. {analysis.Summary}\n\n" +
                       $"- **Désinstallation :** {analysis.UninstallAdvice}\n\n" +
                       "Posez-moi une question ou choisissez une suggestion ci-dessous."
            });

            StatusText = "";
        }
        catch (OperationCanceledException)
        {
            // Un autre logiciel a été choisi entre-temps : rien à afficher.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested) StatusText = $"Erreur lors de l'analyse : {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_analysisCts, cts)) IsAnalyzing = false;
        }
    }

    // ───────────────────────── Conversation ─────────────────────────

    [RelayCommand]
    public async Task SendQuestionAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentQuestion) || SelectedSoftware is null || IsResponding || IsAnalyzing) return;

        string question = CurrentQuestion.Trim();
        CurrentQuestion = "";

        // L'historique envoyé au modèle s'arrête avant la nouvelle question.
        var history = Messages.Where(m => !m.IsError && !string.IsNullOrWhiteSpace(m.Text)).Select(m => m.ToModel()).ToList();

        Messages.Add(new ChatMessageViewModel { IsAssistant = false, Text = question });

        var reply = new ChatMessageViewModel { IsAssistant = true, IsStreaming = true };
        Messages.Add(reply);

        var cts = _chatCts = new CancellationTokenSource();
        IsResponding = true;
        StatusText = "";

        try
        {
            await foreach (var chunk in _aiAssistant.StreamAnswerAsync(SelectedSoftware, question, history, cts.Token))
            {
                reply.Text = chunk.ReplaceAll ? chunk.Text : reply.Text + chunk.Text;

                if (chunk.Run is { } run)
                {
                    reply.Source = run.Label;
                    ApplyRun(run);
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (string.IsNullOrWhiteSpace(reply.Text))
            {
                Messages.Remove(reply);
            }
            else
            {
                reply.Text += "\n\n*Réponse interrompue.*";
            }
        }
        catch (Exception ex)
        {
            reply.IsError = true;
            reply.Text = $"Impossible d'obtenir une réponse : {ex.Message}";
        }
        finally
        {
            reply.IsStreaming = false;
            if (ReferenceEquals(_chatCts, cts)) IsResponding = false;
        }
    }

    [RelayCommand]
    public void StopResponse() => _chatCts?.Cancel();

    [RelayCommand]
    public async Task AskSuggestedPromptAsync(string? prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return;
        CurrentQuestion = prompt;
        await SendQuestionAsync();
    }

    [RelayCommand]
    public void ClearChat()
    {
        _chatCts?.Cancel();
        Messages.Clear();
        IsResponding = false;

        if (CurrentAnalysis is not null && SelectedSoftware is not null)
        {
            Messages.Add(new ChatMessageViewModel
            {
                IsAssistant = true,
                Source = CurrentAnalysis.Source,
                Text = $"Conversation réinitialisée pour **{SelectedSoftware.Name}**.\n\n{CurrentAnalysis.Summary}"
            });
        }
    }

    [RelayCommand]
    public void CopyMessage(ChatMessageViewModel? message)
    {
        if (message is null || string.IsNullOrEmpty(message.Text)) return;
        try
        {
            System.Windows.Clipboard.SetText(message.Text);
            StatusText = "Message copié dans le presse-papiers.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            StatusText = "Le presse-papiers est occupé, réessayez.";
        }
    }

    [RelayCommand]
    public void OpenSettings() => OpenSettingsRequested?.Invoke();

    [RelayCommand]
    public void TogglePicker() => IsPickerOpen = !IsPickerOpen;

    // ───────────────────────── Voyant de connexion ─────────────────────────

    private void ApplyRun(AiRunInfo run)
    {
        if (run.UsedModel)
        {
            ProviderState = run.FallbackReason is null ? "online" : "fallback";
            ProviderLabel = run.Label;
        }
        else
        {
            ProviderState = run.FallbackReason is null ? "offline" : "fallback";
            ProviderLabel = run.FallbackReason is null ? "Moteur hors-ligne" : "IA injoignable · hors-ligne";
        }

        if (run.UsedModel && run.FallbackReason is null)
            WarningText = "";
        else if (!run.UsedModel && run.FallbackReason is { Length: > 0 } reason)
            WarningText = $"L'IA n'a pas pu répondre : {reason} Le moteur hors-ligne a pris le relais.";
    }

    /// <summary>Appelé après un changement de configuration : met à jour le voyant sans lancer de requête.</summary>
    public void RefreshProviderBadge()
    {
        var s = _aiAssistant.CurrentSettings;
        if (AiProviderInfo.IsOnlineConfigured(s))
        {
            ProviderState = "online";
            ProviderLabel = string.IsNullOrWhiteSpace(s.ModelName) ? s.Provider : $"{s.Provider} · {s.ModelName}";
        }
        else
        {
            ProviderState = "offline";
            ProviderLabel = AiProviderInfo.IsOffline(s.Provider) ? "Moteur hors-ligne" : $"{s.Provider} · clé manquante";
        }
    }
}
