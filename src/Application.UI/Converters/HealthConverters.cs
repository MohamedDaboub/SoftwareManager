using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Application.UI.Converters;

public sealed class ScoreToBrushConverter : IValueConverter
{
    public bool Background { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not int score)
            return System.Windows.Application.Current?.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray;
        string key;

        if (score >= 90)
            key = Background ? "SuccessSoftBrush" : "SuccessBrush";
        else if (score >= 75)
            key = Background ? "AccentSoftBrush" : "PrimaryAccentBrush";
        else if (score >= 60)
            key = Background ? "WarningSoftBrush" : "WarningBrush";
        else
            key = Background ? "DangerSoftBrush" : "DangerBrush";

        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
