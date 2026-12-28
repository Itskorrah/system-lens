using ItemFile = SystemLens.Windows.Actions.MoveStepHandler.ItemFile;

namespace SystemLens.Windows.Actions;

/// <summary>Deletes single files and empty folders. Used for the original after a copy, and for deleting for good.</summary>
internal static class Removal
{
    /// <summary>Does nothing when the file is gone already, and throws when it is no longer the one that was listed.</summary>
    public static void RemoveUnchanged(string path, ItemFile listed)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            // On a drive that was pulled out nothing seems to exist. That must not count as deleted.
            RequireFolder(path);
            return;
        }

        if (file.Length != listed.Bytes || file.LastWriteTimeUtc.Ticks != listed.WrittenTicks)
        {
            throw new IOException(Path.GetFileName(path) + " changed in the meantime.");
        }

        Remove(file);
    }

    public static void RequireFolder(string path)
    {
        if (!Directory.Exists(Path.GetDirectoryName(path)))
        {
            throw new IOException("The drive or folder is no longer there.");
        }
    }

    /// <summary>Windows refuses to delete a read-only item, so the mark is taken off first and put back when that fails.</summary>
    public static void Remove(FileSystemInfo info)
    {
        FileAttributes attributes = info.Attributes;
        bool isReadOnly = (attributes & FileAttributes.ReadOnly) != 0;
        if (isReadOnly)
        {
            info.Attributes = attributes & ~FileAttributes.ReadOnly;
        }

        try
        {
            info.Delete(); // For a folder this fails unless it is empty.
        }
        catch when (isReadOnly)
        {
            info.Attributes = attributes;
            throw;
        }
    }
}
