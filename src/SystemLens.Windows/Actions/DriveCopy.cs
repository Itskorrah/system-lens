using System.Buffers;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using SystemLens.Core.Formatting;
using SystemLens.Windows.Native;
using ItemFile = SystemLens.Windows.Actions.MoveStepHandler.ItemFile;

namespace SystemLens.Windows.Actions;

/// <summary>
/// One move to another drive. Until the finished copy has its real name, any problem removes the copy and leaves
/// the original untouched. A power cut at any point leaves at least one complete version on disk.
/// </summary>
internal sealed class DriveCopy(MoveStepHandler.Item item, string from, string to, IProgress<string> activity, CancellationToken cancellation)
{
    private const int BlockBytes = 1 << 20;
    private const FileAttributes Kept = FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System | FileAttributes.NotContentIndexed;

    private readonly string _unfinished = Path.Combine(Path.GetDirectoryName(to)!, "SystemLens unfinished copy " + Guid.NewGuid().ToString("N")[..8]);
    private readonly long _total = item.Files.Sum(f => f.Bytes);
    private readonly Stopwatch _sinceReport = new();
    private long _done;

    private bool IsFolder => item.Folders.Count > 0;

    /// <summary>Makes a complete, compared copy under its real name. Throws after removing the copy when anything goes wrong.</summary>
    public void Run()
    {
        try
        {
            foreach (string folder in item.Folders)
            {
                Directory.CreateDirectory(Inside(_unfinished, folder));
            }

            foreach (ItemFile file in item.Files)
            {
                Copy(file, Inside(from, file.Name), Inside(_unfinished, file.Name));
            }

            // Children first, because adding a child changes the time of its folder.
            foreach (string folder in item.Folders.Reverse())
            {
                var original = new DirectoryInfo(Inside(from, folder));
                var copy = new DirectoryInfo(Inside(_unfinished, folder));
                copy.CreationTimeUtc = original.CreationTimeUtc;
                copy.LastWriteTimeUtc = original.LastWriteTimeUtc;
                copy.Attributes |= original.Attributes & Kept;
            }

            cancellation.ThrowIfCancellationRequested();
            Kernel32.Move(_unfinished, to);
        }
        catch (Exception failure)
        {
            if (RemoveUnfinished() is { } problem)
            {
                throw new IOException($"{failure.Message} The original was not changed. The unfinished copy could not be removed: {_unfinished} ({problem})", failure);
            }

            throw;
        }
    }

    /// <summary>Removes exactly the files that were copied and are still the same. Anything else stays and is reported.</summary>
    public string? RemoveOriginal()
    {
        activity.Report("Removing the original");
        int kept = 0;
        string? reason = null;
        foreach (ItemFile file in item.Files)
        {
            var original = new FileInfo(Inside(from, file.Name));
            try
            {
                if (!original.Exists)
                {
                    continue;
                }

                if (original.Length != file.Bytes || original.LastWriteTimeUtc.Ticks != file.WrittenTicks)
                {
                    throw new IOException("A file changed after it was copied.");
                }

                Remove(original);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                kept++;
                reason ??= ex.Message;
            }
        }

        foreach (string folder in item.Folders.Reverse())
        {
            try
            {
                Remove(new DirectoryInfo(Inside(from, folder)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Expected when a file stayed. Otherwise something new arrived in the folder, or it is in use.
                reason ??= ex.Message;
            }
        }

        return !Path.Exists(from) ? null
            : (kept > 0 ? $"The copy is complete, but {Format.Plural(kept, "file", "files")} could not be removed from {from}. " : $"The copy is complete, but {from} could not be removed. ") + reason;
    }

    private static string Inside(string root, string name) => name.Length == 0 ? root : Path.Combine(root, name);

    private void Copy(ItemFile file, string source, string copy)
    {
        cancellation.ThrowIfCancellationRequested();

        // Asking for the right to delete shows a locked file now, while nothing has changed. Not sharing the right
        // to write keeps the content still until it has been compared.
        using SafeFileHandle hold = Kernel32.HoldForMove(source);
        long start = _done;
        Kernel32.Copy(source, copy, copied => Say("Copying", start + copied), cancellation);

        var target = new FileInfo(copy);
        FileAttributes attributes = target.Attributes;
        target.Attributes = FileAttributes.Normal; // A read-only copy could not be flushed.
        using (var original = new FileStream(source, Options(FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
        using (var written = new FileStream(copy, Options(FileAccess.ReadWrite, FileShare.None)))
        {
            written.Flush(flushToDisk: true);
            if (original.Length != file.Bytes || !SameContent(original, written, start))
            {
                throw new IOException($"The copy of {Path.GetFileName(source)} does not match the original.");
            }
        }

        target.CreationTimeUtc = File.GetCreationTimeUtc(source);
        target.LastWriteTimeUtc = new DateTime(file.WrittenTicks, DateTimeKind.Utc);
        target.Attributes = attributes;
        _done = start + file.Bytes;

        static FileStreamOptions Options(FileAccess access, FileShare share) =>
            new() { Mode = FileMode.Open, Access = access, Share = share, Options = FileOptions.SequentialScan, BufferSize = 0 };
    }

    private bool SameContent(FileStream original, FileStream copy, long start)
    {
        if (original.Length != copy.Length)
        {
            return false;
        }

        byte[] first = ArrayPool<byte>.Shared.Rent(BlockBytes);
        byte[] second = ArrayPool<byte>.Shared.Rent(BlockBytes);
        try
        {
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                int read = original.ReadAtLeast(first.AsSpan(0, BlockBytes), BlockBytes, throwOnEndOfStream: false);
                int other = copy.ReadAtLeast(second.AsSpan(0, BlockBytes), BlockBytes, throwOnEndOfStream: false);
                if (read != other || !first.AsSpan(0, read).SequenceEqual(second.AsSpan(0, other)))
                {
                    return false;
                }

                if (read < BlockBytes)
                {
                    return true;
                }

                Say("Comparing the copy", start + original.Position);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(first);
            ArrayPool<byte>.Shared.Return(second);
        }
    }

    private void Say(string what, long done)
    {
        if (!_sinceReport.IsRunning || _sinceReport.ElapsedMilliseconds > 200)
        {
            _sinceReport.Restart();
            activity.Report($"{what}, {Format.Bytes(done)} of {Format.Bytes(_total)}");
        }
    }

    /// <summary>The name is new and random, so everything under it was made here.</summary>
    private string? RemoveUnfinished()
    {
        try
        {
            if (File.Exists(_unfinished))
            {
                Remove(new FileInfo(_unfinished));
            }
            else if (IsFolder && Directory.Exists(_unfinished))
            {
                var root = new DirectoryInfo(_unfinished);
                foreach (FileSystemInfo entry in root.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
                {
                    entry.Attributes = FileAttributes.Normal;
                }

                root.Attributes = FileAttributes.Normal;
                root.Delete(recursive: true);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>Windows refuses to delete a read-only item, so the mark is taken off first and put back when that fails.</summary>
    private static void Remove(FileSystemInfo info)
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
