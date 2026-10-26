using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using Application.Core.Models;
using Application.UI.Services;

namespace Application.UI.Converters;

public sealed class SoftwareToIconConverter : IValueConverter
{
    private static IIconExtractorService? _iconExtractor;

    public static void Initialize(IIconExtractorService iconExtractor)
    {
        _iconExtractor = iconExtractor;
    }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is InstalledSoftware software && _iconExtractor != null)
        {
            return _iconExtractor.GetSoftwareIcon(software);
        }
        return null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
