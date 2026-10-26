using System.Collections.ObjectModel;
using Application.Core.Models;
using Application.Core.Services;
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

    [ObservableProperty]
    private ObservableCollection<InstalledSoftware> _softwareList = new();

    [ObservableProperty]
    private InstalledSoftware? _selectedSoftware;

    [ObservableProperty]
    private SoftwareAiAnalysis? _currentAnalysis;

    [ObservableProperty]
    private ObservableCollection<AiChatMessage> _chatMessages = new();

    [ObservableProperty]
    private string _currentQuestion = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "Sélectionnez un logiciel pour démarrer l'analyse de l'Agent IA.";

    public ObservableCollection<string> SuggestedPrompts { get; } = new()
    {
        "💡 À quoi sert exactement cette application ?",
        "🛡️ Est-ce sans danger de la désinstaller ?",
        "⚡ Quel est son impact sur le démarrage et la RAM ?",
        "🧹 Comment nettoyer ses caches et libérer de la place ?",
        "🔄 Quelles sont les meilleures alternatives ?"
    };

    public AiAssistantViewModel(
        IAiSoftwareAssistant aiAssistant,
        IDialogService dialogService,
        UninstallExecutor executor)
    {
        _aiAssistant = aiAssistant;
        _dialogService = dialogService;
        _executor = executor;
    }

    public void LoadSoftware(IEnumerable<InstalledSoftware> software)
    {
        SoftwareList.Clear();
        foreach (var s in software.OrderBy(x => x.Name))
        {
            SoftwareList.Add(s);
        }

        if (SelectedSoftware == null && SoftwareList.Count > 0)
        {
            _ = SelectSoftware(SoftwareList[0]);
        }
    }

    [RelayCommand]
    public async Task SelectSoftware(InstalledSoftware? software)
    {
        if (software == null) return;
        SelectedSoftware = software;
        IsBusy = true;
        StatusText = $"L'Agent IA analyse {software.Name}…";

        try
        {
            CurrentAnalysis = await _aiAssistant.AnalyzeSoftwareAsync(software);
            ChatMessages.Clear();

            ChatMessages.Add(new AiChatMessage
            {
                Sender = "Assistant IA",
                Message = $"Bonjour ! J'ai analysé **{software.Name}** ({software.Publisher ?? "Éditeur inconnu"}).\n\n" +
                          $"• **Rôle :** {CurrentAnalysis.Summary}\n" +
                          $"• **Statut de désinstallation :** {CurrentAnalysis.SafetyBadgeText}\n" +
                          $"• **Conseil :** {CurrentAnalysis.UninstallAdvice}\n\n" +
                          $"N'hésitez pas à me poser une question ou à cliquer sur une suggestion ci-dessous.",
                IsAssistant = true
            });

            StatusText = $"Analyse de {software.Name} terminée.";
        }
        catch (Exception ex)
        {
            StatusText = $"Erreur lors de l'analyse : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SendQuestionAsync()
    {
        if (string.IsNullOrWhiteSpace(CurrentQuestion) || SelectedSoftware == null || IsBusy) return;

        string question = CurrentQuestion.Trim();
        CurrentQuestion = "";

        ChatMessages.Add(new AiChatMessage
        {
            Sender = "Vous",
            Message = question,
            IsAssistant = false
        });

        IsBusy = true;
        StatusText = "L'Agent IA réfléchit…";

        try
        {
            var answer = await _aiAssistant.AskQuestionAsync(SelectedSoftware, question, ChatMessages.ToList());
            ChatMessages.Add(new AiChatMessage
            {
                Sender = "Assistant IA",
                Message = answer,
                IsAssistant = true
            });
            StatusText = "Réponse formulée.";
        }
        catch (Exception ex)
        {
            ChatMessages.Add(new AiChatMessage
            {
                Sender = "Assistant IA",
                Message = $"⚠️ Erreur lors de la réponse : {ex.Message}",
                IsAssistant = true
            });
            StatusText = "Erreur.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task AskSuggestedPromptAsync(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt)) return;
        CurrentQuestion = prompt;
        await SendQuestionAsync();
    }

    [RelayCommand]
    public void ClearChat()
    {
        ChatMessages.Clear();
        if (CurrentAnalysis != null && SelectedSoftware != null)
        {
            ChatMessages.Add(new AiChatMessage
            {
                Sender = "Assistant IA",
                Message = $"Conversation réinitialisée pour **{SelectedSoftware.Name}**.\n\n{CurrentAnalysis.Summary}",
                IsAssistant = true
            });
        }
    }
}
