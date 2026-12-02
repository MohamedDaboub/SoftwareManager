using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Application.UI.ViewModels;

namespace Application.UI.Views;

public sealed class TabToVisConverter : IValueConverter
{
    public static readonly TabToVisConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is MainNavigationTab currentTab && parameter is string targetTabStr)
        {
            if (Enum.TryParse<MainNavigationTab>(targetTabStr, out var targetTab))
            {
                return currentTab == targetTab ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    public MainWindow() : this(null!)
    {
    }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        if (viewModel != null)
        {
            DataContext = viewModel;

            Loaded += async (_, _) =>
            {
                // Charger les paramètres et lancer l'analyse initiale automatiquement
                await viewModel.SettingsVm.LoadSettingsAsync();
                await viewModel.ScanAllCommand.ExecuteAsync(null);
                if (viewModel.SettingsVm.CheckUpdatesOnStartup)
                {
                    _ = viewModel.PackageStoreVm.CheckForUpdatesAsync();
                }
            };
        }
    }
}
