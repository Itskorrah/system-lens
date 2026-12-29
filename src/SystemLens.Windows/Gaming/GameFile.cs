using System.Diagnostics;

namespace SystemLens.Windows.Gaming;

/// <summary>Reads what the program file of a game says about itself.</summary>
internal static class GameFile
{
    /// <summary>The version that the makers wrote into the file. Null when there is none.</summary>
    public static string? VersionOf(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            string text = (info.ProductVersion ?? info.FileVersion ?? "").Trim();
            return text.Length is > 0 and <= 60 && text.Any(char.IsAsciiDigit) && text.Any(c => c is >= '1' and <= '9') ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
