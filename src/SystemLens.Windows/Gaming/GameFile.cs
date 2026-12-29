using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Gaming;

/// <summary>Finds out about the program file of a game without opening its process. Windows' own management service answers instead.</summary>
internal static class GameFile
{
    /// <summary>Null when Windows does not say, for example because the game runs with administrator rights.</summary>
    public static string? PathOf(int process)
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\cimv2", string.Create(CultureInfo.InvariantCulture, $"SELECT ExecutablePath FROM Win32_Process WHERE ProcessId = {process}"));
            using ManagementObjectCollection found = search.Get();
            foreach (ManagementBaseObject item in found)
            {
                using (item)
                {
                    return item["ExecutablePath"] as string;
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException)
        {
            // Then the version stays unknown.
        }

        return null;
    }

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
