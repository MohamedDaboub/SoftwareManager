using System;
using System.IO;
using System.Threading;
using System.Windows;
using Application.UI.ViewModels;
using Xunit;

namespace Application.Tests;

public class MainWindowLoadTests
{
    private static void EnsureApp()
    {
        if (System.Windows.Application.Current == null)
        {
            var app = new Application.UI.App();
            app.InitializeComponent();
        }
    }

    [Theory]
    [InlineData("SoftwareListView")]
    [InlineData("SmartCleanupView")]
    [InlineData("DevToolsView")]
    [InlineData("PackageStoreView")]
    [InlineData("InstallationMonitorView")]
    [InlineData("ResidualsView")]
    [InlineData("DependencyGraphView")]
    [InlineData("SecurityAuditView")]
    [InlineData("DiskOptimizationView")]
    [InlineData("HistoryLogsView")]
    [InlineData("AiAssistantView")]
    [InlineData("StartupAndServicesView")]
    [InlineData("AppHealthView")]
    [InlineData("SettingsView")]
    public void Test_View_Loads(string viewName)
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApp();
                var uri = new Uri($"/Application.UI;component/Views/{viewName}.xaml", UriKind.Relative);
                var view = System.Windows.Application.LoadComponent(uri);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (caught != null)
        {
            var inner = caught;
            while (inner != null)
            {
                Console.WriteLine($"EX ({viewName}): {inner.GetType().FullName} : {inner.Message}");
                inner = inner.InnerException;
            }
            Assert.Fail($"Failed to load {viewName}.xaml: {caught.Message}\n{caught}");
        }
    }

    [Fact]
    public void Test_MainWindow_Loads()
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApp();
                var uri = new Uri("/Application.UI;component/Views/MainWindow.xaml", UriKind.Relative);
                var win = System.Windows.Application.LoadComponent(uri);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (caught != null)
        {
            var inner = caught;
            while (inner != null)
            {
                Console.WriteLine($"EX (MainWindow): {inner.GetType().FullName} : {inner.Message}");
                inner = inner.InnerException;
            }
            Assert.Fail($"Failed to load MainWindow.xaml: {caught.Message}\n{caught}");
        }
    }

    [Fact]
    public void Test_ThemeSwitch_DarkAndLight_LoadsCleanly()
    {
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApp();
                Application.UI.Services.ThemeManagerService.ApplyTheme(darkMode: false);
                Assert.False(Application.UI.Services.ThemeManagerService.CurrentIsDark);
                var lightUri = new Uri("/Application.UI;component/Views/MainWindow.xaml", UriKind.Relative);
                var lightWin = System.Windows.Application.LoadComponent(lightUri);
                Assert.NotNull(lightWin);

                Application.UI.Services.ThemeManagerService.ApplyTheme(darkMode: true);
                Assert.True(Application.UI.Services.ThemeManagerService.CurrentIsDark);
                var darkWin = System.Windows.Application.LoadComponent(lightUri);
                Assert.NotNull(darkWin);
            }
            catch (Exception ex)
            {
                caught = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.Null(caught);
    }
}
