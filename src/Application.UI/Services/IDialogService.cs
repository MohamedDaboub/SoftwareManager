using System.Windows;
using Application.Uninstaller;
using Microsoft.Win32;

namespace Application.UI.Services;

public interface IDialogService : IConfirmationService
{
    void ShowMessage(string title, string message, bool isError = false);
    bool ShowConfirmation(string title, string message);
    string? ShowSaveFileDialog(string title, string defaultFileName, string filter);
    string? ShowOpenFileDialog(string title, string filter);
}

public sealed class WpfDialogService : IDialogService
{
    public void ShowMessage(string title, string message, bool isError = false)
    {
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            MessageBox.Show(
                System.Windows.Application.Current.MainWindow,
                message,
                title,
                MessageBoxButton.OK,
                isError ? MessageBoxImage.Error : MessageBoxImage.Information);
        });
    }

    public bool ShowConfirmation(string title, string message)
    {
        return System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            var result = MessageBox.Show(
                System.Windows.Application.Current.MainWindow,
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            return result == MessageBoxResult.Yes;
        }) ?? false;
    }

    public string? ShowSaveFileDialog(string title, string defaultFileName, string filter)
    {
        return System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            var dlg = new SaveFileDialog
            {
                Title = title,
                FileName = defaultFileName,
                Filter = filter
            };
            return dlg.ShowDialog() == true ? dlg.FileName : null;
        });
    }

    public string? ShowOpenFileDialog(string title, string filter)
    {
        return System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            var dlg = new OpenFileDialog
            {
                Title = title,
                Filter = filter
            };
            return dlg.ShowDialog() == true ? dlg.FileName : null;
        });
    }

    public Task<bool> ConfirmAsync(UninstallOperation operation, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            return System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                var prompt = $"Êtes-vous certain de vouloir désinstaller :\n\n" +
                             $"• Logiciel : {operation.DisplayName}\n" +
                             $"• Éditeur : {operation.Publisher ?? "Inconnu"}\n" +
                             $"• Opération : {operation.Summary}\n\n" +
                             $"Le désinstalleur officiel va être exécuté. Souhaitez-vous continuer ?";

                var result = MessageBox.Show(
                    System.Windows.Application.Current.MainWindow,
                    prompt,
                    "Confirmation de désinstallation",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                return result == MessageBoxResult.Yes;
            }) ?? false;
        }, ct);
    }
}
