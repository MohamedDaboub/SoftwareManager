using System.ComponentModel;
using System.Windows.Controls;
using Application.UI.ViewModels;

namespace Application.UI.Views;

public partial class SettingsView : UserControl
{
    private bool _syncing;

    public SettingsView()
    {
        InitializeComponent();

        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SettingsViewModel old) old.PropertyChanged -= OnViewModelChanged;
            if (e.NewValue is SettingsViewModel vm)
            {
                vm.PropertyChanged += OnViewModelChanged;
                PushKeyToBox(vm);
            }
        };
    }

    // PasswordBox.Password n'est pas une propriété de dépendance : on synchronise à la main, dans les deux sens.
    private void OnApiKeyChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_syncing || DataContext is not SettingsViewModel vm) return;

        _syncing = true;
        vm.AiApiKey = ApiKeyBox.Password;
        _syncing = false;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.AiApiKey) && sender is SettingsViewModel vm)
            PushKeyToBox(vm);
    }

    private void PushKeyToBox(SettingsViewModel vm)
    {
        if (_syncing || ApiKeyBox.Password == vm.AiApiKey) return;

        _syncing = true;
        ApiKeyBox.Password = vm.AiApiKey ?? "";
        _syncing = false;
    }
}
