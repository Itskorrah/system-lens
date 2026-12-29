using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Which windows there are and whose they are. Titles are never read.</summary>
internal static unsafe partial class WindowNative
{
    private const int Cloaked = 14;
    private const uint NearestMonitor = 2;
    private const string StoreAppFrame = "ApplicationFrameWindow";
    private const string StoreAppContent = "Windows.UI.Core.CoreWindow";

    /// <summary>The processes that have a window on screen or in the taskbar.</summary>
    public static HashSet<int> Owners() => [.. All().Select(OwnerOf)];

    /// <summary>The windows that are on screen or in the taskbar.</summary>
    public static List<nint> All()
    {
        var found = new List<nint>();
        var handle = GCHandle.Alloc(found);
        try
        {
            _ = EnumWindows(&Visit, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return found;
    }

    public static nint Foreground() => GetForegroundWindow();

    /// <summary>The process that a window belongs to. For a Store app that is the app, not the frame Windows draws around it.</summary>
    public static int OwnerOf(nint window)
    {
        if (window == 0)
        {
            return 0;
        }

        char* name = stackalloc char[64];
        int length = GetClassName(window, name, 64);
        if (new ReadOnlySpan<char>(name, length).SequenceEqual(StoreAppFrame) && FindWindowEx(window, 0, StoreAppContent, null) is not 0 and var content)
        {
            window = content;
        }

        _ = GetWindowThreadProcessId(window, out uint process);
        return (int)process;
    }

    /// <summary>The refresh rate of the display that shows most of a window. Null when Windows does not say.</summary>
    public static int? RefreshRate(nint window)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (window == 0 || !GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), &info))
        {
            return null;
        }

        var mode = new User32.DeviceMode { Size = (ushort)Marshal.SizeOf<User32.DeviceMode>() };
        return User32.EnumDisplaySettings(new string(info.Device), User32.CurrentSettings, ref mode) && mode.DisplayFrequency > 1 ? (int)mode.DisplayFrequency : null;
    }

    /// <summary>The size of a window without its frame, and of its display, in real pixels.</summary>
    public static WindowPlace? PlaceOf(nint window)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        Area inside;
        Area outside;
        if (window == 0 || GetClientRect(window, &inside) == 0 || GetWindowRect(window, &outside) == 0 || !GetMonitorInfo(MonitorFromWindow(window, NearestMonitor), &info))
        {
            return null;
        }

        (int left, int top, int right, int bottom) = (info.Areas[0], info.Areas[1], info.Areas[2], info.Areas[3]);
        return new WindowPlace(inside.Right, inside.Bottom, right - left, bottom - top,
            outside.Left <= left && outside.Top <= top && outside.Right >= right && outside.Bottom >= bottom && inside.Right >= right - left && inside.Bottom >= bottom - top, new string(info.Device));
    }

    [UnmanagedCallersOnly]
    private static int Visit(nint window, nint parameter)
    {
        int hidden = 0;
        if (IsWindowVisible(window) != 0 && GetWindow(window, 4) == 0 && (DwmGetWindowAttribute(window, Cloaked, &hidden, sizeof(int)) != 0 || hidden == 0)
            && GCHandle.FromIntPtr(parameter).Target is List<nint> found)
        {
            found.Add(window);
        }

        return 1;
    }

    [LibraryImport("user32")]
    private static partial int EnumWindows(delegate* unmanaged<nint, nint, int> visit, nint parameter);

    [LibraryImport("user32")]
    private static partial int IsWindowVisible(nint window);

    [LibraryImport("user32")]
    private static partial nint GetWindow(nint window, uint relation);

    [LibraryImport("user32")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint process);

    [LibraryImport("user32", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(nint window, char* name, int size);

    [LibraryImport("user32", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string kind, string? title);

    [LibraryImport("user32")]
    private static partial int GetClientRect(nint window, Area* area);

    [LibraryImport("user32")]
    private static partial int GetWindowRect(nint window, Area* area);

    [LibraryImport("user32")]
    private static partial nint MonitorFromWindow(nint window, uint otherwise);

    [LibraryImport("user32", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, MonitorInfo* info);

    [LibraryImport("dwmapi")]
    private static partial int DwmGetWindowAttribute(nint window, int attribute, void* value, int size);

    private struct Area
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>MONITORINFOEXW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size;
        public fixed int Areas[8];
        public uint Flags;
        public fixed char Device[32];
    }
}
