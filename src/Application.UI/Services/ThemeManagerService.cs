using System.Windows;
using MaterialDesignThemes.Wpf;
using Wpf.Ui.Appearance;

namespace Application.UI.Services;

/// <summary>
/// Gère le basculement dynamique entre le thème Sombre et le thème Clair (Dark / Light Mode)
/// sans redémarrage, en synchronisant WPF-UI, MaterialDesign et les ressources DynamicResource.
/// </summary>
public static class ThemeManagerService
{
    private const string DarkPackUri = "pack://application:,,,/Application.UI;component/Themes/ThemeDark.xaml";
    private const string LightPackUri = "pack://application:,,,/Application.UI;component/Themes/ThemeLight.xaml";

    public static bool CurrentIsDark { get; private set; } = true;

    public static void ApplyTheme(bool darkMode)
    {
        CurrentIsDark = darkMode;
        var app = System.Windows.Application.Current;
        if (app == null) return;

        try
        {
            ApplicationThemeManager.Apply(darkMode ? ApplicationTheme.Dark : ApplicationTheme.Light);
        }
        catch { }

        try
        {
            var paletteHelper = new PaletteHelper();
            var theme = paletteHelper.GetTheme();
            theme.SetBaseTheme(darkMode ? BaseTheme.Dark : BaseTheme.Light);
            paletteHelper.SetTheme(theme);
        }
        catch { }

        try
        {
            var merged = app.Resources.MergedDictionaries;
            var targetUri = new Uri(darkMode ? DarkPackUri : LightPackUri, UriKind.Absolute);
            var newDict = new ResourceDictionary { Source = targetUri };

            // Supprimer les anciens dictionnaires de thème et insérer le nouveau juste avant Colors/Styles
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                var src = merged[i].Source?.OriginalString ?? "";
                if (src.Contains("Themes/ThemeDark.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("Themes/ThemeLight.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    merged.RemoveAt(i);
                }
            }

            int insertIndex = merged.Count;
            for (int i = 0; i < merged.Count; i++)
            {
                var src = merged[i].Source?.OriginalString ?? "";
                if (src.Contains("Styles/Colors.xaml", StringComparison.OrdinalIgnoreCase) ||
                    src.Contains("Styles/Styles.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    insertIndex = i;
                    break;
                }
            }

            merged.Insert(insertIndex, newDict);
        }
        catch { }
    }
}
