using System.Runtime.InteropServices;

namespace SystemLens.Windows.Actions;

/// <summary>The window with the properties of a file, as File Explorer shows it.</summary>
public static unsafe partial class FileProperties
{
    private const uint File = 2;

    public static bool Show(string path) => SHObjectProperties(0, File, path, null) != 0;

    [LibraryImport("shell32", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHObjectProperties(nint owner, uint kind, string name, string? page);
}

/// <summary>The picture of a program file.</summary>
public static unsafe partial class ProgramIcon
{
    private const uint Icon = 0x100;

    /// <summary>Zero when it has none. The caller gives it back with <see cref="Release"/>.</summary>
    public static nint Of(string path)
    {
        var info = new FileInfo();
        return SHGetFileInfo(path, 0, &info, (uint)sizeof(FileInfo), Icon) == 0 ? 0 : info.Icon;
    }

    public static void Release(nint icon) => _ = DestroyIcon(icon);

    [LibraryImport("shell32", EntryPoint = "SHGetFileInfoW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint SHGetFileInfo(string path, uint attributes, FileInfo* info, uint size, uint what);

    [LibraryImport("user32")]
    private static partial int DestroyIcon(nint icon);

    /// <summary>SHFILEINFOW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        public fixed char DisplayName[260];
        public fixed char TypeName[80];
    }
}
