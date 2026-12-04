using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Application.Core.Localization;
using Application.Core.Services;

namespace Application.UI.Converters;

/// <summary>Niveau de risque de désinstallation → libellé court, couleur et fond doux (badges de l'assistant IA).</summary>
public sealed class SafetyLevelConverter : IValueConverter
{
    public enum Mode { Label, Foreground, Background, Icon }

    public Mode Output { get; set; } = Mode.Label;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var level = value is UninstallSafetyLevel l ? l : UninstallSafetyLevel.ReviewNeeded;

        return Output switch
        {
            Mode.Label => level switch
            {
                UninstallSafetyLevel.SafeToUninstall => Loc.Get("Conv_Safe_SafeToUninstall"),
                UninstallSafetyLevel.ReviewNeeded => Loc.Get("Conv_Cat_NeedsReview"),
                UninstallSafetyLevel.SharedDependency => Loc.Get("Conv_Safe_SharedDependency"),
                UninstallSafetyLevel.CriticalComponent => Loc.Get("Conv_Safe_CriticalComponent"),
                _ => Loc.Get("Conv_Cat_Unknown")
            },
            Mode.Foreground => Pick(level, soft: false),
            Mode.Background => Pick(level, soft: true),
            _ => level
        };
    }

    private static Brush Pick(UninstallSafetyLevel level, bool soft)
    {
        string key = level switch
        {
            UninstallSafetyLevel.SafeToUninstall => soft ? "SuccessSoftBrush" : "SuccessBrush",
            UninstallSafetyLevel.ReviewNeeded => soft ? "WarningSoftBrush" : "WarningBrush",
            UninstallSafetyLevel.SharedDependency => soft ? "OrangeSoftBrush" : "OrangeBrush",
            _ => soft ? "DangerSoftBrush" : "DangerBrush"
        };

        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>État de la connexion IA (online / offline / fallback / error) → couleur du voyant.</summary>
public sealed class AiStateToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        string key = (value as string) switch
        {
            "online" or "ok" => "SuccessBrush",
            "fallback" or "testing" => "WarningBrush",
            "error" => "DangerBrush",
            _ => "TextMutedBrush"
        };

        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Vrai si la chaîne liée est égale au paramètre (sert à afficher/masquer selon le fournisseur ou l'état).</summary>
public sealed class StringEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool equal = string.Equals(value?.ToString(), parameter as string, StringComparison.OrdinalIgnoreCase);
        return targetType == typeof(Visibility) ? (equal ? Visibility.Visible : Visibility.Collapsed) : equal;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
