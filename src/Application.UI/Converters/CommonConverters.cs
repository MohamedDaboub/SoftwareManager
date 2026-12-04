using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Application.Analysis.Cleanup;
using Application.Core.Localization;
using Application.Core.Models;

namespace Application.UI.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool b = value switch
        {
            bool flag => flag,
            int count => count > 0,
            long countLong => countLong > 0,
            System.Collections.ICollection col => col.Count > 0,
            _ => false
        };
        bool invert = Invert || (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase));
        if (invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MarkdownCleanConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string s)
        {
            // Nettoie les balises markdown comme **texte** -> texte
            return s.Replace("**", "").Replace("###", "").Replace("##", "");
        }
        return value ?? "";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Inverse un booléen (true -> false, false -> true). Indispensable pour les propriétés IsEnabled.
/// </summary>
public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !(value is bool b && b);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        !(value is bool b && b);
}

/// <summary>
/// Retourne Visible lorsque la chaîne est nulle ou vide (utile pour les filigranes/placeholders).
/// </summary>
public sealed class StringEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isNullOrEmpty = value switch
        {
            null => true,
            _ when ReferenceEquals(value, System.Windows.DependencyProperty.UnsetValue) => true,
            string s => string.IsNullOrWhiteSpace(s),
            int count => count == 0,
            long countLong => countLong == 0,
            System.Collections.ICollection col => col.Count == 0,
            _ => false
        };

        bool invert = Invert || (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase));
        if (invert)
        {
            isNullOrEmpty = !isNullOrEmpty;
        }

        return isNullOrEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CategoryToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is CleanupCategory cat)
        {
            string key = cat switch
            {
                CleanupCategory.LikelyUnneeded => "SuccessBrush",
                CleanupCategory.NeedsReview => "WarningBrush",
                CleanupCategory.PotentiallyRequired => "PrimaryAccentBrush",
                CleanupCategory.ProtectedSystem => "TextMutedBrush",
                _ => "TextMutedBrush"
            };
            if (System.Windows.Application.Current?.TryFindResource(key) is Brush themeBrush)
                return themeBrush;

            return cat switch
            {
                CleanupCategory.LikelyUnneeded => new SolidColorBrush(Color.FromRgb(16, 185, 129)),
                CleanupCategory.NeedsReview => new SolidColorBrush(Color.FromRgb(245, 158, 11)),
                CleanupCategory.PotentiallyRequired => new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                CleanupCategory.ProtectedSystem => new SolidColorBrush(Color.FromRgb(156, 163, 175)),
                _ => new SolidColorBrush(Colors.Gray)
            };
        }
        return System.Windows.Application.Current?.TryFindResource("TextMutedBrush") as Brush ?? new SolidColorBrush(Colors.Gray);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CategoryToBadgeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is CleanupCategory cat)
        {
            return cat switch
            {
                CleanupCategory.LikelyUnneeded => Loc.Get("Conv_Cat_LikelyUnneeded"),
                CleanupCategory.NeedsReview => Loc.Get("Conv_Cat_NeedsReview"),
                CleanupCategory.PotentiallyRequired => Loc.Get("Conv_Cat_PotentiallyRequired"),
                CleanupCategory.ProtectedSystem => Loc.Get("Conv_Cat_ProtectedSystem"),
                _ => Loc.Get("Conv_Cat_Unknown")
            };
        }
        return "";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ConfidenceToBadgeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is DetectionConfidence conf)
        {
            return conf switch
            {
                DetectionConfidence.High => Loc.Get("Conv_ConfHigh"),
                DetectionConfidence.Medium => Loc.Get("Conv_ConfMedium"),
                DetectionConfidence.Low => Loc.Get("Conv_ConfLow"),
                _ => ""
            };
        }
        return "";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MeasuredToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isMeasured = value is bool b && b;
        string key = isMeasured ? "SuccessBrush" : "TextPrimaryBrush";
        return System.Windows.Application.Current?.TryFindResource(key) as Brush
               ?? (isMeasured ? new SolidColorBrush(Color.FromRgb(16, 185, 129)) : new SolidColorBrush(Color.FromRgb(148, 163, 184)));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MeasuredToBadgeBgConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isMeasured = value is bool b && b;
        string key = isMeasured ? "SuccessSoftBrush" : "SurfaceElevatedBrush";
        return System.Windows.Application.Current?.TryFindResource(key) as Brush
               ?? (isMeasured ? new SolidColorBrush(Color.FromArgb(45, 16, 185, 129)) : new SolidColorBrush(Color.FromArgb(40, 148, 163, 184)));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class MeasuredToBadgeFgConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isMeasured = value is bool b && b;
        string key = isMeasured ? "SuccessBrush" : "TextSecondaryBrush";
        return System.Windows.Application.Current?.TryFindResource(key) as Brush
               ?? (isMeasured ? new SolidColorBrush(Color.FromRgb(16, 185, 129)) : new SolidColorBrush(Color.FromRgb(100, 116, 139)));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
