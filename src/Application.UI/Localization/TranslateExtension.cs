using System.Windows.Data;
using System.Windows.Markup;
using Application.Core.Localization;

namespace Application.UI.Localization;

/// <summary>
/// Extension de balisage WPF dynamique pour l'internationalisation : {loc:Tr MaCle}.
/// Se met à jour automatiquement lorsque LocalizationManager.Instance.SetLanguage() est appelé.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public string? StringFormat { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = LocalizationManager.Instance,
            Mode = BindingMode.OneWay,
            FallbackValue = Key
        };

        if (!string.IsNullOrEmpty(StringFormat))
        {
            binding.StringFormat = StringFormat;
        }

        return binding.ProvideValue(serviceProvider);
    }
}
