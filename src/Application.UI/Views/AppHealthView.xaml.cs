using System.Windows;
using System.Windows.Controls;
using Application.UI.ViewModels;

namespace Application.UI.Views;

public partial class AppHealthView : UserControl
{
    public AppHealthView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AppHealthViewModel vm && vm.SoftwareFootprints.Count == 0 && !vm.IsLoading)
        {
            await vm.LoadAllAsync();
        }
    }

    private void OnSelectTab0(object sender, RoutedEventArgs e)
    {
        if (DataContext is AppHealthViewModel vm)
            vm.SelectedTabIndex = 0;
    }

    private void OnSelectTab1(object sender, RoutedEventArgs e)
    {
        if (DataContext is AppHealthViewModel vm)
            vm.SelectedTabIndex = 1;
    }

    private void OnSelectTab2(object sender, RoutedEventArgs e)
    {
        if (DataContext is AppHealthViewModel vm)
            vm.SelectedTabIndex = 2;
    }
}
