using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SystemLens.App.Theme;

/// <summary>
/// The colours and the text size that someone chose. All other colours follow from these three, in the same proportions as
/// in the light and the dark look, so that nobody has to choose thirty.
/// </summary>
/// <param name="TextSize">In percent. What is around the text grows with it.</param>
public sealed record CustomLook(Color Accent, Color Background, Color Text, int TextSize)
{
    /// <summary>What text needs to be easy to read, and what a mark or an edge needs to be seen.</summary>
    public const double Readable = 4.5;
    public const double Visible = 3;

    /// <summary>Below this nothing can be made out, and nobody could find the way back.</summary>
    public const double Lowest = 2;

    public static readonly IReadOnlyList<int> TextSizes = [90, 100, 110, 125, 150];

    /// <summary>The colours of the looks that come with SystemLens.</summary>
    public static readonly CustomLook Dark = new(Rgb(0x606ACC), Rgb(0x0F0F11), Rgb(0xE3E4E6), 100);
    public static readonly CustomLook Light = new(Rgb(0x606ACC), Rgb(0xFFFFFF), Rgb(0x1A1A1D), 100);

    /// <summary>White reads better on it than black.</summary>
    public bool IsDark => Contrast(Background, Colors.White) >= Contrast(Background, Colors.Black);

    /// <summary>What it goes back to.</summary>
    public CustomLook Origin => IsDark ? Dark : Light;

    /// <summary>What is really shown. Text that cannot be read at all becomes black or white.</summary>
    public CustomLook Shown => TextContrast < Lowest ? this with { Text = Best(Background) } : this;

    /// <summary>How well the text can be read where it is hardest, which is on a row under the mouse. 1 is not at all, 21 is best.</summary>
    public double TextContrast => Backs.Min(b => Contrast(Text, b));

    /// <summary>How well a button or a tick in the accent colour stands out.</summary>
    public double AccentContrast => Contrast(Accent, Background);

    private Color Sidebar => Mix(Text, IsDark ? 0.028 : 0.044);
    private Color Raised => IsDark ? Mix(Text, 0.042) : Background;
    private Color Note => Mix(Text, 0.068);
    private Color Hover => Mix(Text, IsDark ? 0.085 : 0.091);
    private Color Soft => Mix(Accent, IsDark ? 0.24 : 0.13);
    private Color[] Backs => [Background, Sidebar, Raised, Note, Hover, Soft];

    /// <summary>Null when it was not written by this version, or changed by hand into something else.</summary>
    public static CustomLook? Read(string? text)
    {
        string[] parts = text?.Split(' ') ?? [];
        return parts.Length == 4 && Code(parts[0]) is { } accent && Code(parts[1]) is { } background && Code(parts[2]) is { } ink
            && int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out int size) && TextSizes.Contains(size) ? new(accent, background, ink, size) : null;
    }

    public string Write() => string.Create(CultureInfo.InvariantCulture, $"{Code(Accent)} {Code(Background)} {Code(Text)} {TextSize}");

    public static string Code(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Reads #RRGGBB and #RGB, with or without the sign. Null for anything else.</summary>
    public static Color? Code(string text)
    {
        string digits = text.Trim().TrimStart('#');
        digits = digits.Length == 3 ? string.Concat(digits.SelectMany(d => new[] { d, d })) : digits;
        return digits.Length == 6 && int.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int value) ? Rgb(value) : null;
    }

    /// <summary>Contrast as the Web Content Accessibility Guidelines measure it, from 1 to 21.</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte value) => value / 255.0 is var v && v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
        }

        (double one, double two) = (Light(a), Light(b));
        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    /// <summary>Puts the colours in place of those of the light or dark look, whichever is closer.</summary>
    public void PutInto(ResourceDictionary theme)
    {
        Set("Surface", Background);
        Set("Window", Sidebar);
        Set("Raised", Raised);
        Set("Note", Note);
        Set("Hover", Hover);
        Set("Line", Mix(Text, 0.118));
        Set("Track", Mix(Text, 0.118));
        Set("ButtonLine", Mix(Text, 0.205));
        Set("ControlLine", Towards(Mix(Text, IsDark ? 0.44 : 0.51), Text, Visible, Background));
        Set("Measure", Mix(Text, 0.85));
        Set("Ink", Text);
        Set("InkMuted", Towards(Mix(Text, 0.74), Text, Readable, Backs));
        Set("InkFaint", Towards(Towards(Mix(Text, IsDark ? 0.6 : 0.67), Text, Readable, Background, Sidebar, Raised, Note), Text, Visible, Backs));
        Set("Accent", Accent);
        Set("OnAccent", Best(Accent));
        Set("AccentSoft", Soft);
        Set("AccentInk", Towards(Accent, Best(Background), Readable, Backs));
        foreach (string key in new[] { "Attention", "Opportunity", "Done" })
        {
            Set(key, Towards(((SolidColorBrush)theme[key]).Color, Best(Background), Readable, Backs));
        }

        Set("OnAttention", Best(((SolidColorBrush)theme["Attention"]).Color));

        void Set(string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            theme[key] = brush;
        }
    }

    /// <summary>Black or white, whichever reads better on it. One of them always reaches 4.5.</summary>
    public static Color Best(Color back) => Contrast(back, Colors.White) >= Contrast(back, Colors.Black) ? Colors.White : Colors.Black;

    /// <summary>Moves a colour only as far as it takes to be seen on all of these. At most it becomes the other one.</summary>
    private static Color Towards(Color color, Color end, double needed, params Color[] backs)
    {
        for (int step = 0; step < 20; step++)
        {
            Color now = Blend(end, color, step / 20.0);
            if (backs.All(b => Contrast(now, b) >= needed))
            {
                return now;
            }
        }

        return end;
    }

    private Color Mix(Color color, double amount) => Blend(color, Background, amount);

    private static Color Blend(Color color, Color with, double amount)
    {
        byte Channel(byte a, byte b) => (byte)Math.Round((a * amount) + (b * (1 - amount)));
        return Color.FromRgb(Channel(color.R, with.R), Channel(color.G, with.G), Channel(color.B, with.B));
    }

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
}
