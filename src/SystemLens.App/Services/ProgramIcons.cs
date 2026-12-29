using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SystemLens.Windows.Actions;

namespace SystemLens.App.Services;

/// <summary>Icons of program files, each read once. Safe to ask from any thread.</summary>
internal static class ProgramIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Known = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Of(string path) => Known.GetOrAdd(path, Read);

    private static BitmapSource? Read(string path)
    {
        nint icon = ProgramIcon.Of(path);
        if (icon == 0)
        {
            return null;
        }

        try
        {
            BitmapSource picture = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            picture.Freeze();
            return picture;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            return null;
        }
        finally
        {
            ProgramIcon.Release(icon);
        }
    }
}
