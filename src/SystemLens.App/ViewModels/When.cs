using System.Globalization;

namespace SystemLens.App.ViewModels;

internal static class When
{
    /// <summary>A spelled month avoids the 3/4 or 4/3 question. The time follows the regional format.</summary>
    public static string Text(DateTimeOffset at) =>
        at.LocalDateTime.ToString("d MMM yyyy, ", CultureInfo.CurrentCulture) + at.LocalDateTime.ToString("t", CultureInfo.CurrentCulture);
}
