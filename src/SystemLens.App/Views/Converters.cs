using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace SystemLens.App.Views;

/// <summary>Shows an element only when the value is false or empty.</summary>
public sealed class Hidden : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => NotEmpty.HasContent(value) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Shows an element when there is something to show: true, text, a number above zero, or a list with items.</summary>
public sealed class NotEmpty : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => HasContent(value) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    internal static bool HasContent(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        string text => text.Length > 0,
        int number => number > 0,
        ICollection list => list.Count > 0,
        _ => true,
    };
}

/// <summary>Compares an enum value with the name in the parameter, for tabs and for showing one phase of a page.</summary>
public sealed class Matches : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool match = value?.ToString() == (string?)parameter;
        return targetType == typeof(Visibility) ? match ? Visibility.Visible : Visibility.Collapsed : match;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Enum.Parse(Nullable.GetUnderlyingType(targetType) ?? targetType, (string)parameter!) : Binding.DoNothing;
}

public sealed class BrushFromKey : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string key ? Application.Current.TryFindResource(key) as Brush : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
