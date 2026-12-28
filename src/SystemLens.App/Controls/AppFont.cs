using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Controls;

/// <summary>The bundled text font for controls that draw their own text. Views use TextFont and CodeFont from the styles.</summary>
internal static class AppFont
{
    public static Typeface Text { get; } = new(
        new FontFamily(new Uri("pack://application:,,,/SystemLens;component/Theme/"), "./Fonts/#Inter, Segoe UI"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
}
