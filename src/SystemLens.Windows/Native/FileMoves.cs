using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace SystemLens.Windows.Native;

/// <summary>Moving and copying files, with paths of any length. Nothing here replaces an existing item.</summary>
internal static partial class Kernel32
{
    private const uint GenericRead = 0x8000_0000;
    private const uint Delete = 0x0001_0000;
    private const uint ShareReadAndDelete = 0x5;
    private const uint ShareReadAndWrite = 0x3;
    private const uint MoveWriteThrough = 0x8;
    private const uint CopyFailIfExists = 0x1;
    private const uint ProgressContinue = 0;
    private const uint ProgressCancel = 1;
    private const uint DriveRemote = 4;
    private const int ErrorSharingViolation = 32;
    private const int ErrorRequestAborted = 1235;

    [LibraryImport("kernel32", EntryPoint = "MoveFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string from, string to, uint flags);

    [LibraryImport("kernel32", EntryPoint = "CopyFileExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CopyFileEx(string from, string to, delegate* unmanaged<long, long, long, long, uint, uint, nint, nint, nint, uint> progress, nint data, nint cancel, uint flags);

    [LibraryImport("kernel32", EntryPoint = "GetVolumePathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetVolumePathName(string path, char* volume, uint length);

    [LibraryImport("kernel32", EntryPoint = "GetVolumeInformationW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetVolumeInformation(string root, char* label, uint labelLength, uint* serial, uint* longestName, uint* flags, char* fileSystem, uint fileSystemLength);

    [LibraryImport("kernel32", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(string folder, out long available, out long total, out long free);

    [LibraryImport("kernel32", EntryPoint = "GetDiskFreeSpaceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpace(string root, out uint sectorsPerCluster, out uint bytesPerSector, out uint freeClusters, out uint totalClusters);

    [LibraryImport("kernel32", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathName(SafeFileHandle file, char* path, uint length, uint flags);

    [LibraryImport("kernel32", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveType(string root);

    /// <summary>Works within one drive only. Windows is not allowed to turn it into a copy.</summary>
    public static void Move(string from, string to)
    {
        if (!MoveFileEx(LongPath(from), LongPath(to), MoveWriteThrough))
        {
            throw Failure(Marshal.GetLastPInvokeError());
        }
    }

    /// <summary>Opens a file so that nobody can write to it, and proves that it may be deleted later.</summary>
    public static SafeFileHandle HoldForMove(string path)
    {
        SafeFileHandle handle = CreateFile(LongPath(path), GenericRead | Delete, ShareReadAndDelete, 0, OpenExisting, 0, 0);
        return handle.IsInvalid ? throw Failure(Marshal.GetLastPInvokeError()) : handle;
    }

    /// <summary>Opens a file or folder without letting anyone delete, move or rename it.</summary>
    public static SafeFileHandle HoldInPlace(string path)
    {
        // Reading data and listing a folder are the same right.
        SafeFileHandle handle = CreateFile(LongPath(path), FileListDirectory, ShareReadAndWrite, 0, OpenExisting, BackupSemantics, 0);
        return handle.IsInvalid ? throw Failure(Marshal.GetLastPInvokeError()) : handle;
    }

    /// <summary>Copies content, attributes and alternate streams. Windows removes the partial copy when this is cancelled.</summary>
    public static unsafe void Copy(string from, string to, Action<long> progress, CancellationToken cancellation)
    {
        GCHandle state = GCHandle.Alloc(new CopyState(progress, cancellation));
        try
        {
            if (!CopyFileEx(LongPath(from), LongPath(to), &OnCopyProgress, GCHandle.ToIntPtr(state), 0, CopyFailIfExists))
            {
                int error = Marshal.GetLastPInvokeError();
                throw error == ErrorRequestAborted && cancellation.IsCancellationRequested ? new OperationCanceledException(cancellation) : Failure(error);
            }
        }
        finally
        {
            state.Free();
        }
    }

    /// <summary>The root of the drive, or the folder a drive is mounted in.</summary>
    public static unsafe string VolumeOf(string path)
    {
        char* volume = stackalloc char[1024];
        return GetVolumePathName(path, volume, 1024) ? new string(volume) : throw Failure(Marshal.GetLastPInvokeError());
    }

    public static unsafe string FileSystemOf(string path)
    {
        char* name = stackalloc char[64];
        return GetVolumeInformation(VolumeOf(path), null, 0, null, null, null, name, 64) ? new string(name) : throw Failure(Marshal.GetLastPInvokeError());
    }

    /// <summary>Where a folder really is, with its long names and without links or stand-in drive letters.</summary>
    public static unsafe string RealPath(string folder)
    {
        const int length = 32_768;
        using SafeFileHandle handle = CreateFile(LongPath(folder), 0, ShareAll, 0, OpenExisting, BackupSemantics, 0);
        char[] text = new char[length];
        fixed (char* path = text)
        {
            uint written = handle.IsInvalid ? 0 : GetFinalPathName(handle, path, length, 0);
            string real = written is > 0 and < length ? new string(path, 0, (int)written) : throw Failure(Marshal.GetLastPInvokeError());
            return real.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + real[8..] : real.StartsWith(@"\\?\", StringComparison.Ordinal) ? real[4..] : real;
        }
    }

    /// <summary>What this user may still write, which a quota can make smaller than the free space.</summary>
    public static long FreeBytes(string folder) =>
        GetDiskFreeSpaceEx(VolumeOf(folder), out long available, out _, out _) ? available : throw Failure(Marshal.GetLastPInvokeError());

    public static long ClusterBytes(string folder) =>
        GetDiskFreeSpace(VolumeOf(folder), out uint sectors, out uint bytes, out _, out _) ? Math.Max(1, (long)sectors * bytes) : 4096;

    public static bool IsNetworkDrive(string path) => GetDriveType(Path.GetPathRoot(path)!) == DriveRemote;

    private static string LongPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;

    private static Exception Failure(int error) => error switch
    {
        ErrorSharingViolation => new IOException("Another program is using it, or something inside it. Close that program and try again."),
        ErrorAccessDenied => new UnauthorizedAccessException("Windows did not allow it. Another program may be using something inside it, or your account may not change it."),
        _ => new IOException(Marshal.GetPInvokeErrorMessage(error), unchecked((int)0x8007_0000) | error),
    };

    [UnmanagedCallersOnly]
    private static uint OnCopyProgress(long total, long copied, long streamTotal, long streamCopied, uint stream, uint reason, nint from, nint to, nint data)
    {
        var state = (CopyState)GCHandle.FromIntPtr(data).Target!;
        if (state.Cancellation.IsCancellationRequested)
        {
            return ProgressCancel;
        }

#pragma warning disable CA1031 // An exception must not cross into Windows. A lost progress message is harmless.
        try
        {
            state.Progress(copied);
        }
        catch (Exception)
        {
        }
#pragma warning restore CA1031
        return ProgressContinue;
    }

    private sealed record CopyState(Action<long> Progress, CancellationToken Cancellation);
}
