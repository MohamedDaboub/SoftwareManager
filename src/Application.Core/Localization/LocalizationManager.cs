using System.ComponentModel;
using System.Globalization;
using System.Resources;

namespace Application.Core.Localization;

/// <summary>
/// Gestionnaire centralisé d'internationalisation (FR / EN) basé sur ResourceManager (.resx).
/// Émet PropertyChanged("Item[]") lors du changement de langue pour actualiser dynamiquement toute l'interface WPF.
/// </summary>
public sealed class LocalizationManager : INotifyPropertyChanged
{
    public static LocalizationManager Instance { get; } = new();

    private readonly ResourceManager _resourceManager =
        new("Application.Core.Localization.Strings", typeof(LocalizationManager).Assembly);

    private CultureInfo _currentCulture = CultureInfo.GetCultureInfo("fr");
    private bool _cultureApplied;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string>? LanguageChanged;

    private LocalizationManager()
    {
    }

    public CultureInfo CurrentCulture => _currentCulture;

    public string CurrentLanguage => _currentCulture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase)
        ? "en"
        : "fr";

    public string this[string key] => Get(key);

    public void SetLanguage(string? languageCode)
    {
        string normalized = NormalizeLanguageCode(languageCode);
        var target = CultureInfo.GetCultureInfo(normalized);
        bool sameLanguage = _currentCulture.TwoLetterISOLanguageName.Equals(target.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase);

        if (_cultureApplied && sameLanguage && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals(normalized, StringComparison.OrdinalIgnoreCase))
            return;

        _cultureApplied = true;
        _currentCulture = target;
        CultureInfo.CurrentUICulture = target;

        if (sameLanguage)
            return;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        LanguageChanged?.Invoke(normalized);
    }

    public string Get(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return string.Empty;
        try
        {
            string? val = _resourceManager.GetString(key, _currentCulture);
            return string.IsNullOrEmpty(val) ? key : val;
        }
        catch
        {
            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        string template = Get(key);
        try
        {
            return string.Format(_currentCulture, template, args);
        }
        catch
        {
            return template;
        }
    }

    public static string NormalizeLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "fr";
        string c = code.Trim().ToLowerInvariant();
        if (c.StartsWith("en", StringComparison.Ordinal)) return "en";
        if (c.StartsWith("fr", StringComparison.Ordinal)) return "fr";
        if (c == "auto")
        {
            return CultureInfo.InstalledUICulture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? "en"
                : "fr";
        }
        return "fr";
    }
}

public static class Loc
{
    public static string Get(string key) => LocalizationManager.Instance.Get(key);
    public static string Format(string key, params object[] args) => LocalizationManager.Instance.Format(key, args);
}
