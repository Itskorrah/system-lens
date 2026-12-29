using System.Windows.Media;

namespace SystemLens.App.Theme;

/// <summary>A colour as hue from 0 to 360, strength from 0 to 1 and brightness from 0 to 1, which is what the sliders show.</summary>
public static class Hsv
{
    public static (double Hue, double Strength, double Brightness) Of(Color color)
    {
        (double r, double g, double b) = (color.R / 255.0, color.G / 255.0, color.B / 255.0);
        double most = Math.Max(r, Math.Max(g, b));
        double range = most - Math.Min(r, Math.Min(g, b));
        double hue = range == 0 ? 0
            : most == r ? (g - b) / range
            : most == g ? ((b - r) / range) + 2
            : ((r - g) / range) + 4;
        return (((hue * 60) + 360) % 360, most == 0 ? 0 : range / most, most);
    }

    public static Color Color(double hue, double strength, double brightness)
    {
        byte Part(double offset)
        {
            double at = (offset + (hue / 60)) % 6;
            return (byte)Math.Round(255 * brightness * (1 - (strength * Math.Clamp(Math.Min(at, 4 - at), 0, 1))));
        }

        return System.Windows.Media.Color.FromRgb(Part(5), Part(3), Part(1));
    }
}
