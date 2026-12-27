using System.Globalization;
using SystemLens.Core.Changes;

namespace SystemLens.App.ViewModels;

internal static class When
{
    /// <summary>A spelled month avoids the 3/4 or 4/3 question. The time follows the regional format.</summary>
    public static string Text(DateTimeOffset at) =>
        at.LocalDateTime.ToString("d MMM yyyy, ", CultureInfo.CurrentCulture) + at.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);

    /// <summary>For lists of the last weeks, where the year is clear.</summary>
    public static string Short(DateTimeOffset at) => Day(at) + ", " + Time(at);

    public static string Short(ChangeTime when) => when.Precision switch
    {
        TimePrecision.Exact => Short(when.To),
        TimePrecision.Day => Day(when.From),
        _ when when.From.LocalDateTime.Date == when.To.LocalDateTime.Date => Day(when.From),
        _ => Day(when.From) + " to " + Day(when.To),
    };

    public static string Long(ChangeTime when) => when.Precision switch
    {
        TimePrecision.Exact => when.From == when.To ? Text(when.To) : $"From {Text(when.From)} to {Text(when.To)}",
        TimePrecision.Day => when.From.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture) + ". Windows keeps only the date.",
        _ => $"Between {Text(when.From)} and {Text(when.To)}. SystemLens saw the difference between two looks.",
    };

    private static string Day(DateTimeOffset at) => at.LocalDateTime.ToString("d MMM", CultureInfo.CurrentCulture);

    private static string Time(DateTimeOffset at) => at.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
}
