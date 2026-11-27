using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using Application.Analysis.Packages;
using Application.UI.Converters;
using Xunit;

namespace Application.Tests;

public class ConverterTests
{
    [Theory]
    [InlineData(true, Visibility.Visible)]
    [InlineData(false, Visibility.Collapsed)]
    public void BoolToVisibilityConverter_ConvertsBoolean(bool input, Visibility expected)
    {
        var converter = new BoolToVisibilityConverter();
        var result = converter.Convert(input, typeof(Visibility), null, CultureInfo.InvariantCulture);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(40, Visibility.Visible)]
    [InlineData(1, Visibility.Visible)]
    [InlineData(0, Visibility.Collapsed)]
    [InlineData(-1, Visibility.Collapsed)]
    public void BoolToVisibilityConverter_ConvertsInteger(int input, Visibility expected)
    {
        var converter = new BoolToVisibilityConverter();
        var result = converter.Convert(input, typeof(Visibility), null, CultureInfo.InvariantCulture);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void BoolToVisibilityConverter_WithInvertParameter_InvertsCorrectly()
    {
        var converter = new BoolToVisibilityConverter();
        // 40 items -> normal is Visible -> inverted is Collapsed
        var resultNonZero = converter.Convert(40, typeof(Visibility), "invert", CultureInfo.InvariantCulture);
        Assert.Equal(Visibility.Collapsed, resultNonZero);

        // 0 items -> normal is Collapsed -> inverted is Visible
        var resultZero = converter.Convert(0, typeof(Visibility), "invert", CultureInfo.InvariantCulture);
        Assert.Equal(Visibility.Visible, resultZero);
    }

    [Fact]
    public void NullToVisibilityConverter_HandlesNullAndObjects()
    {
        var converter = new NullToVisibilityConverter();

        Assert.Equal(Visibility.Collapsed, converter.Convert(null, typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, converter.Convert("", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, converter.Convert("   ", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, converter.Convert("valid text", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, converter.Convert(new object(), typeof(Visibility), null, CultureInfo.InvariantCulture));

        // Invert
        Assert.Equal(Visibility.Visible, converter.Convert(null, typeof(Visibility), "invert", CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, converter.Convert(new object(), typeof(Visibility), "invert", CultureInfo.InvariantCulture));
    }

    [Fact]
    public void PackageUpdateItem_RaisesPropertyChanged_WhenSelectedChanges()
    {
        var item = new PackageUpdateItem
        {
            SoftwareName = "VLC",
            PackageId = "VideoLAN.VLC",
            ManagerKind = PackageManagerKind.WinGet,
            InstalledVersion = "3.0.18",
            AvailableVersion = "3.0.21",
            Source = "winget"
        };

        var changedProps = new List<string>();
        item.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null) changedProps.Add(e.PropertyName);
        };

        item.IsSelected = false;
        Assert.Contains("IsSelected", changedProps);

        item.StatusText = "Installation en cours...";
        Assert.Contains("StatusText", changedProps);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void InvertBoolConverter_InvertsCorrectly(bool input, bool expected)
    {
        var converter = new InvertBoolConverter();
        Assert.Equal(expected, converter.Convert(input, typeof(bool), null, CultureInfo.InvariantCulture));
        Assert.Equal(expected, converter.ConvertBack(input, typeof(bool), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void StringEmptyToVisibilityConverter_HandlesNullEmptyAndText()
    {
        var converter = new StringEmptyToVisibilityConverter();
        Assert.Equal(Visibility.Visible, converter.Convert(null, typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, converter.Convert("", typeof(Visibility), null, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, converter.Convert("search", typeof(Visibility), null, CultureInfo.InvariantCulture));
    }
}
