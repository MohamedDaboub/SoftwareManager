using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Application.Analysis.Startup;
using Application.Core.Localization;

namespace Application.UI.Converters;

public sealed class StartupImpactToBrushConverter : IValueConverter
{
    public bool Background { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var impact = value is StartupImpact i ? i : StartupImpact.Unknown;
        string key = impact switch
        {
            StartupImpact.High => Background ? "DangerSoftBrush" : "DangerBrush",
            StartupImpact.Medium => Background ? "WarningSoftBrush" : "WarningBrush",
            StartupImpact.Low => Background ? "SuccessSoftBrush" : "SuccessBrush",
            _ => Background ? "InputBgBrush" : "TextMutedBrush"
        };

        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StartupImpactToLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var impact = value is StartupImpact i ? i : StartupImpact.Unknown;
        return impact switch
        {
            StartupImpact.High => Loc.Get("Conv_ImpactHigh"),
            StartupImpact.Medium => Loc.Get("Conv_ImpactMedium"),
            StartupImpact.Low => Loc.Get("Conv_ImpactLow"),
            _ => Loc.Get("Conv_NotEvaluated")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ServiceStatusToBrushConverter : IValueConverter
{
    public bool Background { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is ServiceStatus s ? s : ServiceStatus.Unknown;
        string key = status switch
        {
            ServiceStatus.Running => Background ? "SuccessSoftBrush" : "SuccessBrush",
            ServiceStatus.Paused => Background ? "WarningSoftBrush" : "WarningBrush",
            _ => Background ? "InputBgBrush" : "TextMutedBrush"
        };

        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ServiceStatusToLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is ServiceStatus s ? s : ServiceStatus.Unknown;
        return status switch
        {
            ServiceStatus.Running => Loc.Get("Conv_Running"),
            ServiceStatus.Paused => Loc.Get("Conv_Paused"),
            ServiceStatus.Stopped => Loc.Get("Conv_Stopped"),
            _ => Loc.Get("Conv_Unknown")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ServiceStartupTypeToLabelConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var type = value is ServiceStartupType st ? st : ServiceStartupType.Unknown;
        return type switch
        {
            ServiceStartupType.Automatic => Loc.Get("Conv_Auto"),
            ServiceStartupType.Manual => Loc.Get("Conv_Manual"),
            ServiceStartupType.Disabled => Loc.Get("Conv_Disabled"),
            _ => Loc.Get("Conv_Unknown")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class IntEqualsConverter : IValueConverter
{
    public static readonly IntEqualsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is int intVal && parameter is string paramStr && int.TryParse(paramStr, out int targetInt))
        {
            if (targetType == typeof(Visibility))
                return intVal == targetInt ? Visibility.Visible : Visibility.Collapsed;

            return intVal == targetInt;
        }
        return targetType == typeof(Visibility) ? Visibility.Collapsed : false;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ServiceActionLabelConverter : IValueConverter
{
    public static readonly ServiceActionLabelConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is ServiceStatus s ? s : ServiceStatus.Unknown;
        return status == ServiceStatus.Running ? Loc.Get("Conv_Stop") : Loc.Get("Conv_Start");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
