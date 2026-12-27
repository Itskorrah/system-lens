namespace SystemLens.Windows.Actions;

internal static class Links
{
    /// <summary>A link anywhere along the path means the item is really somewhere else, outside what the guard checked.</summary>
    public static string? Find(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            // LinkTarget is set for symbolic links and junctions, but not for OneDrive folders.
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (info.Exists && info.LinkTarget is not null)
            {
                return "The path goes through a link (" + current + "), so SystemLens will not move it.";
            }
        }

        return null;
    }
}
