using System.Globalization;

namespace SystemLens.Core.Formatting;

/// <summary>Human-readable formatting. Sizes use binary units with the labels Windows itself uses.</summary>
public static class Format
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Bytes(long bytes, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        double value = Math.Abs((double)bytes);
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        // Rounding can carry a value to 1024 of the smaller unit, which reads as a mistake.
        if (unit > 0 && unit < Units.Length - 1 && Math.Round(value) >= 1024)
        {
            value /= 1024;
            unit++;
        }

        string pattern = unit == 0 || value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00";
        string sign = bytes < 0 ? "-" : "";
        return sign + value.ToString(pattern, culture) + " " + Units[unit];
    }

    public static string Rate(double bytesPerSecond, CultureInfo? culture = null) =>
        Bytes((long)Math.Max(0, bytesPerSecond), culture) + "/s";

    public static string Percent(double percent, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return percent is > 0 and < 1
            ? "<1%"
            : Math.Round(percent).ToString("0", culture) + "%";
    }

    public static string Count(long count, CultureInfo? culture = null) =>
        count.ToString("N0", culture ?? CultureInfo.CurrentCulture);

    public static string Plural(long count, string one, string many) =>
        Count(count) + " " + (count == 1 ? one : many);

    public static string Duration(TimeSpan span)
    {
        if (span.TotalDays >= 1)
        {
            return Plural((long)span.TotalDays, "day", "days") + (span.Hours > 0 ? " " + Plural(span.Hours, "hour", "hours") : "");
        }

        if (span.TotalHours >= 1)
        {
            return Plural((long)span.TotalHours, "hour", "hours") + (span.Minutes > 0 ? " " + span.Minutes + " min" : "");
        }

        return span.TotalMinutes >= 1
            ? (int)span.TotalMinutes + " min"
            : Plural((long)Math.Max(0, span.TotalSeconds), "second", "seconds");
    }

    public static string Ago(DateTimeOffset then, DateTimeOffset now)
    {
        TimeSpan span = now - then;
        return span.TotalSeconds < 45 ? "just now"
            : span.TotalHours < 1 ? Math.Max(1, (int)span.TotalMinutes) + " min ago"
            : span.TotalDays < 1 ? Plural((long)span.TotalHours, "hour", "hours") + " ago"
            : span.TotalDays < 30 ? Plural((long)span.TotalDays, "day", "days") + " ago"
            : then.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture);
    }
}
