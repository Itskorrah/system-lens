using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using SystemLens.Core.Storage;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Storage;

/// <summary>
/// Lists a folder with sizes, link tags and file ids in one documented call, so no file is ever opened.
/// File systems without extended file ids fall back to a listing without ids.
/// </summary>
public sealed class WindowsDirectoryReader : IDirectoryReader
{
    private const int BufferSize = 64 * 1024;

    [ThreadStatic]
    private static byte[]? s_buffer;

    public void Read(string path, List<RawEntry> entries)
    {
        using SafeFileHandle handle = Kernel32.CreateFile(
            LongPath(path), Kernel32.FileListDirectory, Kernel32.ShareAll, 0, Kernel32.OpenExisting, Kernel32.BackupSemantics, 0);
        if (handle.IsInvalid)
        {
            throw Failure(Marshal.GetLastPInvokeError());
        }

        if (!TryRead(handle, entries, withIds: true, out int error) && error is Kernel32.ErrorInvalidParameter or Kernel32.ErrorNotSupported)
        {
            entries.Clear();
            TryRead(handle, entries, withIds: false, out error);
        }

        if (error != 0)
        {
            throw Failure(error);
        }
    }

    private static unsafe bool TryRead(SafeFileHandle handle, List<RawEntry> entries, bool withIds, out int error)
    {
        byte[] buffer = s_buffer ??= GC.AllocateUninitializedArray<byte>(BufferSize);
        int infoClass = withIds ? Kernel32.FileIdExtdDirectoryRestartInfo : Kernel32.FileFullDirectoryRestartInfo;
        fixed (byte* start = buffer)
        {
            while (Kernel32.GetFileInformationByHandleEx(handle, infoClass, start, BufferSize))
            {
                Parse(start, withIds, entries);
                infoClass = withIds ? Kernel32.FileIdExtdDirectoryInfo : Kernel32.FileFullDirectoryInfo;
            }
        }

        error = Marshal.GetLastPInvokeError();
        if (error is Kernel32.ErrorNoMoreFiles or Kernel32.ErrorFileNotFound)
        {
            error = 0; // An empty volume root reports "file not found".
        }

        return error == 0;
    }

    /// <summary>Offsets follow FILE_ID_EXTD_DIR_INFO and FILE_FULL_DIR_INFO, which agree up to EaSize.</summary>
    private static unsafe void Parse(byte* entry, bool withIds, List<RawEntry> entries)
    {
        while (true)
        {
            uint next = *(uint*)entry;
            var attributes = (FileAttributes)(*(uint*)(entry + 56));
            int nameBytes = (int)*(uint*)(entry + 60);
            var name = new ReadOnlySpan<char>(entry + (withIds ? 88 : 68), nameBytes / sizeof(char));
            if (name is not ("." or ".."))
            {
                bool isReparse = (attributes & FileAttributes.ReparsePoint) != 0;
                uint tag = !isReparse ? 0 : *(uint*)(entry + (withIds ? 68 : 64));
                ulong id = withIds ? FoldId(*(ulong*)(entry + 72), *(ulong*)(entry + 80)) : 0;
                entries.Add(new RawEntry(
                    name.ToString(),
                    (attributes & FileAttributes.Directory) != 0,
                    attributes,
                    tag,
                    *(long*)(entry + 40),
                    *(long*)(entry + 48),
                    FileTimeToUtcTicks(*(long*)(entry + 24)),
                    id,
                    FileTimeToUtcTicks(Math.Max(Math.Max(*(long*)(entry + 8), *(long*)(entry + 24)), *(long*)(entry + 32)))));
            }

            if (next == 0)
            {
                return;
            }

            entry += next;
        }
    }

    /// <summary>NTFS ids fit in the low half. ReFS uses all 128 bits, so the halves are mixed instead of cut.</summary>
    private static ulong FoldId(ulong low, ulong high) => high == 0 ? low : (high * 0x9E37_79B9_7F4A_7C15) ^ low;

    private static long FileTimeToUtcTicks(long fileTime) =>
        fileTime is > 0 and < 2_650_467_743_999_999_999 ? fileTime + 504_911_232_000_000_000 : 0;

    private static string LongPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    private static Exception Failure(int error) => error == Kernel32.ErrorAccessDenied
        ? new UnauthorizedAccessException("Windows did not allow access to this folder.")
        : new IOException(Marshal.GetPInvokeErrorMessage(error), unchecked((int)0x8007_0000) | error);
}

public sealed class SharedFileContent : IFileContent
{
    // Windows attribute bits that .NET does not name. All three mean that reading would fetch the content.
    private const FileAttributes OnlineOnly = FileAttributes.Offline | (FileAttributes)0x0004_0000 | (FileAttributes)0x0040_0000;

    public static bool IsOnlineOnly(FileAttributes attributes) => (attributes & OnlineOnly) != 0;

    /// <summary>The scan already skips online-only files, but a file can become one after the scan.</summary>
    public Stream Open(string path) => IsOnlineOnly(File.GetAttributes(path))
        ? throw new IOException("The content is only online, and reading it would download it.")
        : new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.Open,
            Access = FileAccess.Read,
            Share = FileShare.ReadWrite | FileShare.Delete,
            Options = FileOptions.SequentialScan,
            BufferSize = 0,
        });
}

public static class KnownFolders
{
    /// <summary>Names the cleanup catalog may use in its paths.</summary>
    public static IReadOnlyDictionary<string, string> ForCatalog()
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return PackageCaches.WithToolFolders(new Dictionary<string, string>
        {
            ["LocalAppData"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ["UserProfile"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ["Windows"] = windows,
            ["SystemDrive"] = windows.Length >= 2 ? windows[..2] : "",
        }, Environment.GetEnvironmentVariable);
    }

    /// <summary>Folders that Windows or a profile depends on. Each may not be moved, while what is inside may.</summary>
    public static IReadOnlyList<string> Essential()
    {
        static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
        string profile = Folder(Environment.SpecialFolder.UserProfile);
        string shared = Environment.GetEnvironmentVariable("PUBLIC") ?? "";
        string local = Folder(Environment.SpecialFolder.LocalApplicationData);
        string roaming = Folder(Environment.SpecialFolder.ApplicationData);
        return
        [
            Path.Combine(SystemDrive, "inetpub"), // Windows creates it as part of a security update.
            Path.Combine(SystemDrive, "PerfLogs"),
            profile,
            .. Children(Path.GetDirectoryName(profile)),
            .. Children(shared),
            local,
            Path.Combine(local, "Temp"),
            Path.Combine(local, "Microsoft"),
            Path.Combine(local, "Packages"),
            Path.Combine(local, "Programs"),
            roaming,
            Path.Combine(roaming, "Microsoft"),
            Path.Combine(profile, "AppData", "LocalLow"),
            Folder(Environment.SpecialFolder.DesktopDirectory),
            Folder(Environment.SpecialFolder.MyDocuments),
            Folder(Environment.SpecialFolder.MyPictures),
            Folder(Environment.SpecialFolder.MyMusic),
            Folder(Environment.SpecialFolder.MyVideos),
            Path.Combine(profile, "Downloads"),
            Shell32.KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")) ?? "", // Downloads, which can be relocated.
            Environment.GetEnvironmentVariable("OneDrive") ?? "",
            Environment.GetEnvironmentVariable("OneDriveConsumer") ?? "",
            Environment.GetEnvironmentVariable("OneDriveCommercial") ?? "",
            .. Children(profile).Where(c => Path.GetFileName(c).StartsWith("OneDrive", StringComparison.OrdinalIgnoreCase)),
        ];
    }

    private static string[] Children(string? folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static string SystemDrive => Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
}
