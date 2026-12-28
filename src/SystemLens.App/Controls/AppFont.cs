using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <summary>The text font for controls that draw their own text. Views use TextFont and CodeFont from the styles.</summary>
internal static class AppFont
{
    public static Typeface Text { get; } = new("Segoe UI");
}
