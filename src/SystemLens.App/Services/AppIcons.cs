using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SystemLens.App.Services;

/// <summary>The icons of the apps on the page Get apps. They are inside SystemLens, so showing them needs no internet. Each is read once, when it is first shown.</summary>
internal static class AppIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource?> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="id">The name of the app in the WinGet catalogue.</param>
    /// <returns>Null for an app without a good icon. Its card then shows the sign of its category.</returns>
    public static ImageSource? Of(string id) => Known.GetOrAdd(id, Read);

    private static BitmapImage? Read(string id)
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"apps/{id}.png");
        if (stream is null)
        {
            return null;
        }

        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad; // The stream is closed right after.
        picture.StreamSource = stream;
        picture.EndInit();
        picture.Freeze();
        return picture;
    }
}
