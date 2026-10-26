using System.Globalization;
using System.Windows.Data;

namespace Application.UI.Converters;

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "Taille inconnue";

        long bytes;
        if (value is long l) bytes = l;
        else if (value is int i) bytes = i;
        else if (long.TryParse(value.ToString(), out var parsed)) bytes = parsed;
        else return "Taille inconnue";

        if (bytes <= 0) return "Taille inconnue";

        string[] units = { "o", "Ko", "Mo", "Go", "To" };
        double d = bytes;
        int unitIndex = 0;

        while (d >= 1024 && unitIndex < units.Length - 1)
        {
            d /= 1024;
            unitIndex++;
        }

        return $"{d:0.##} {units[unitIndex]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
