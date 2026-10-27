using Application.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Application.UI.ViewModels;

/// <summary>Un message de la conversation. Observable : son texte grandit pendant que l'IA répond en flux.</summary>
public partial class ChatMessageViewModel : ObservableObject
{
    public bool IsAssistant { get; init; }
    public DateTime Timestamp { get; init; } = DateTime.Now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTyping))]
    private string _text = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTyping))]
    private bool _isStreaming;

    [ObservableProperty]
    private bool _isError;

    /// <summary>Qui a rédigé la réponse : « Ollama · llama3.2 » ou « Moteur hors-ligne ».</summary>
    [ObservableProperty]
    private string? _source;

    /// <summary>Vrai tant que l'assistant n'a pas encore émis son premier mot.</summary>
    public bool ShowTyping => IsAssistant && IsStreaming && string.IsNullOrEmpty(Text);

    public AiChatMessage ToModel() => new()
    {
        Sender = IsAssistant ? "Assistant IA" : "Vous",
        Message = Text,
        IsAssistant = IsAssistant,
        IsError = IsError,
        Timestamp = Timestamp,
        Source = Source
    };
}
