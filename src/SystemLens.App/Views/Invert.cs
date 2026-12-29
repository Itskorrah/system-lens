using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SystemLens.App.Views;

public sealed class Invert : IValueConverter
{
    public static Invert Instance { get; } = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is false;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is true ? false : DependencyProperty.UnsetValue;
}
