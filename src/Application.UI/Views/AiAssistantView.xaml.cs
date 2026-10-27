using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Application.Core.Models;
using Application.UI.ViewModels;

namespace Application.UI.Views;

public partial class AiAssistantView : UserControl
{
    private bool _stickToBottom = true;

    public AiAssistantView()
    {
        InitializeComponent();

        // La conversation reste calée en bas pendant que la réponse s'écrit, sauf si l'utilisateur remonte lire.
        MessagesScroll.ScrollChanged += (_, e) =>
        {
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0)
                _stickToBottom = MessagesScroll.VerticalOffset >= MessagesScroll.ScrollableHeight - 8;
            else if (_stickToBottom)
                MessagesScroll.ScrollToEnd();
        };

        // Les zones de texte (RichTextBox, TextBox) avalent la molette : on la redirige vers la conversation.
        MessagesScroll.PreviewMouseWheel += (_, e) =>
        {
            MessagesScroll.ScrollToVerticalOffset(MessagesScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };

        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is AiAssistantViewModel old) old.Messages.CollectionChanged -= OnMessagesChanged;
            if (e.NewValue is AiAssistantViewModel vm) vm.Messages.CollectionChanged += OnMessagesChanged;
        };

        PickerPopup.Opened += (_, _) =>
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                PickerSearch.SelectAll();
                PickerSearch.Focus();
                Keyboard.Focus(PickerSearch);
            });
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            _stickToBottom = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, MessagesScroll.ScrollToEnd);
        }
    }

    // Entrée envoie la question ; Maj+Entrée insère un saut de ligne.
    private void OnQuestionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            if (DataContext is AiAssistantViewModel vm && vm.SendQuestionCommand.CanExecute(null))
                vm.SendQuestionCommand.Execute(null);

            e.Handled = true;
        }
    }

    private void OnSoftwareItemClick(object sender, MouseButtonEventArgs e) => Choose(sender);

    private void OnSoftwareItemKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            Choose(sender);
            e.Handled = true;
        }
    }

    private void Choose(object sender)
    {
        if (sender is ListBoxItem { DataContext: InstalledSoftware software } && DataContext is AiAssistantViewModel vm)
            _ = vm.SelectSoftware(software);
    }
}
