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
                PushVtKeyToBox(vm);
            }
        };

        ApiKeyBox.PasswordChanged += OnApiKeyChanged;
        VtKeyBox.PasswordChanged += OnVtKeyChanged;
    }

    private void OnVtKeyChanged(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_syncing || DataContext is not SettingsViewModel vm) return;
        _syncing = true;
        vm.VirusTotalApiKey = VtKeyBox.Password;
        _syncing = false;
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
        if (sender is not SettingsViewModel vm) return;
        if (e.PropertyName == nameof(SettingsViewModel.AiApiKey))
            PushKeyToBox(vm);
        else if (e.PropertyName == nameof(SettingsViewModel.VirusTotalApiKey))
            PushVtKeyToBox(vm);
    }

    private void PushKeyToBox(SettingsViewModel vm)
    {
        if (_syncing || ApiKeyBox.Password == vm.AiApiKey) return;

        _syncing = true;
        ApiKeyBox.Password = vm.AiApiKey ?? "";
        _syncing = false;
    }

    private void PushVtKeyToBox(SettingsViewModel vm)
    {
        if (_syncing || VtKeyBox.Password == vm.VirusTotalApiKey) return;

        _syncing = true;
        VtKeyBox.Password = vm.VirusTotalApiKey ?? "";
        _syncing = false;
    }
}
