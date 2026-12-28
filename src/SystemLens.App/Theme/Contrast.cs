using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Theme;

/// <summary>The colours of a Windows contrast theme, which the user chose or made.</summary>
public sealed record ContrastColors(Color Window, Color Text, Color Highlight, Color OnHighlight, Color Link)
{
    /// <summary>Null when no contrast theme is on.</summary>
    public static ContrastColors? OfWindows() => !SystemParameters.HighContrast ? null
        : new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor, SystemColors.HotTrackColor);

    /// <summary>The four that come with Windows 11, for tests and drawings.</summary>
    internal static readonly IReadOnlyDictionary<string, ContrastColors> Known = new Dictionary<string, ContrastColors>
    {
        ["aquatic"] = new(Rgb(0x202020), Rgb(0xFFFFFF), Rgb(0x8EE3F0), Rgb(0x263B50), Rgb(0x75E9FC)),
        ["desert"] = new(Rgb(0xFFFAEF), Rgb(0x3D3D3D), Rgb(0x903909), Rgb(0xFFF5E3), Rgb(0x1C5E75)),
        ["dusk"] = new(Rgb(0x2D3236), Rgb(0xFFFFFF), Rgb(0xA1BFDE), Rgb(0x212D3B), Rgb(0x70EBDE)),
        ["night-sky"] = new(Rgb(0x000000), Rgb(0xFFFFFF), Rgb(0xD6B4FD), Rgb(0x2B2B2B), Rgb(0x8080FF)),
    };

    public bool IsDark => (Window.R * 0.299) + (Window.G * 0.587) + (Window.B * 0.114) < 128;

    /// <summary>
    /// Puts them in place of SystemLens' own colours. All text gets the text colour, every edge can be seen, and what is
    /// selected has an outline. Only the file kinds in the storage map keep their colours.
    /// </summary>
    public void PutInto(ResourceDictionary theme)
    {
        Set(theme, Window, "Window", "Surface", "Raised", "Note", "OnAttention");
        Set(theme, Text, "Ink", "InkMuted", "InkFaint", "Line", "ButtonLine", "ControlLine", "Measure", "Attention", "Opportunity", "Done");
        Set(theme, Highlight, "Accent", "SelectedLine");
        Set(theme, OnHighlight, "OnAccent");
        Set(theme, Link, "AccentInk");
        Set(theme, Mix(Text, 0.12), "Hover", "AccentSoft");
        Set(theme, Mix(Text, 0.25), "Track"); // The empty part of a bar must not look like the full one.
        theme["Faded"] = 0.7;
    }

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private Color Mix(Color color, double amount)
    {
        byte Channel(byte a, byte b) => (byte)((a * amount) + (b * (1 - amount)));
        return Color.FromRgb(Channel(color.R, Window.R), Channel(color.G, Window.G), Channel(color.B, Window.B));
    }

    private static void Set(ResourceDictionary theme, Color color, params string[] keys)
    {
        foreach (string key in keys)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            theme[key] = brush;
        }
    }
}
