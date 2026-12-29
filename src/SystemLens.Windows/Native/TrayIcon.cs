using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <param name="Id">Zero makes a line between entries.</param>
public sealed record TrayEntry(int Id, string Text, bool IsEnabled = true);

/// <summary>What the icon beside the clock shows and does. Called on the thread that runs the icon.</summary>
public interface ITrayOwner
{
    string Tip { get; }
    IReadOnlyList<TrayEntry> Menu();
    void Choose(int id);

    /// <summary>A click on the icon itself or on a notification.</summary>
    void Open();

    /// <summary>The user signs out or the PC shuts down. Windows waits a few seconds.</summary>
    void SessionEnds();
}

/// <summary>An icon beside the clock with a menu, made with Windows' own calls so that a program without a window needs no interface library.</summary>
public sealed unsafe partial class TrayIcon : IDisposable
{
    private const uint FromIcon = 0x8001;
    private const uint Changed = 0x8002;
    private const uint Told = 0x8003;
    private const uint WmDestroy = 0x2;
    private const uint WmClose = 0x10;
    private const uint WmQueryEndSession = 0x11;
    private const uint WmEndSession = 0x16;
    private const uint WmTimer = 0x113;
    private const uint WmContextMenu = 0x7B;
    private const uint Selected = 0x400;
    private const uint SelectedByKey = 0x401;
    private const uint NotificationClicked = 0x405;
    private const uint FlagMessage = 1;
    private const uint FlagIcon = 2;
    private const uint FlagTip = 4;
    private const uint FlagInfo = 0x10;
    private const uint FlagShowTip = 0x80;
    private const uint Version4 = 4;
    private const string ClassName = "SystemLens.Tray";
    private static TrayIcon? s_current;
    private readonly ITrayOwner _owner;
    private readonly uint _taskbarCreated;
    private readonly nint _window;
    private readonly nint _icon;
    private bool _isShown;
    private (string Title, string Text)? _told;

    public TrayIcon(ITrayOwner owner)
    {
        _owner = owner;
        s_current = this;
        nint module = GetModuleHandle(0);
        fixed (char* name = ClassName)
        {
            var type = new WindowClass { Size = (uint)sizeof(WindowClass), Procedure = &OnMessage, Module = module, Name = name };
            if (RegisterClassEx(&type) == 0)
            {
                throw new Win32Exception();
            }
        }

        // An ordinary window that is never shown. A message-only window would miss what Windows tells every window.
        _window = CreateWindowEx(0, ClassName, "SystemLens", 0, 0, 0, 0, 0, 0, 0, module, 0);
        if (_window == 0)
        {
            throw new Win32Exception();
        }

        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        const nint own = 32512; // The icon of the program file, and in Windows itself the one for any program.
        int size = GetSystemMetrics(49);
        _icon = LoadImage(module, own, 1, size, size, 0) is not 0 and var loaded ? loaded : LoadImage(0, own, 1, 0, 0, 0x8040);
        Show();
    }

    /// <summary>Handles messages until <see cref="Quit"/>.</summary>
    public void Run()
    {
        Message message;
        while (GetMessage(&message, 0, 0, 0) > 0)
        {
            _ = TranslateMessage(&message);
            _ = DispatchMessage(&message);
        }
    }

    /// <summary>From any thread: the tip has changed.</summary>
    public void Refresh() => _ = PostMessage(_window, Changed, 0, 0);

    /// <summary>From any thread: shows a notification.</summary>
    public void Tell(string title, string text)
    {
        _told = (title, text);
        _ = PostMessage(_window, Told, 0, 0);
    }

    /// <summary>From any thread: removes the icon and ends <see cref="Run"/>.</summary>
    public void Quit() => _ = PostMessage(_window, WmClose, 0, 0);

    public void Dispose()
    {
        Hide();
        s_current = null;
    }

    private void Show()
    {
        NotifyData data = Data(FlagMessage | FlagIcon | FlagTip | FlagShowTip);
        _isShown = ShellNotifyIcon(0, &data) != 0;
        if (_isShown)
        {
            data.Version = Version4;
            _ = ShellNotifyIcon(4, &data);
        }
        else
        {
            _ = SetTimer(_window, 1, 5000, 0); // Just after sign-in the taskbar may not be there yet.
        }
    }

    private void Hide()
    {
        if (_isShown)
        {
            NotifyData data = Data(0);
            _ = ShellNotifyIcon(2, &data);
            _isShown = false;
        }
    }

    private NotifyData Data(uint flags)
    {
        var data = new NotifyData { Size = (uint)sizeof(NotifyData), Window = _window, Id = 1, Flags = flags, CallbackMessage = FromIcon, Icon = _icon };
        Copy(_owner.Tip, new Span<char>(data.Tip, 128));
        return data;
    }

    private static void Copy(string text, Span<char> to)
    {
        text.AsSpan(0, Math.Min(text.Length, to.Length - 1)).CopyTo(to);
        to[Math.Min(text.Length, to.Length - 1)] = '\0';
    }

    private void ShowMenu(int x, int y)
    {
        nint menu = CreatePopupMenu();
        foreach (TrayEntry entry in _owner.Menu())
        {
            _ = AppendMenu(menu, entry.Id == 0 ? 0x800u : entry.IsEnabled ? 0u : 1u, (nuint)entry.Id, entry.Text);
        }

        _ = SetForegroundWindow(_window); // Without this the menu would stay open after a click elsewhere.
        int chosen = TrackPopupMenu(menu, 0x0100 | 0x0080 | 0x0020, x, y, 0, _window, 0);
        _ = PostMessage(_window, 0, 0, 0);
        _ = DestroyMenu(menu);
        if (chosen != 0)
        {
            _owner.Choose(chosen);
        }
    }

    [UnmanagedCallersOnly]
    private static nint OnMessage(nint window, uint message, nuint wide, nint low) =>
        s_current is { } icon && icon.Handle(message, wide, low) is { } answer ? answer : DefWindowProc(window, message, wide, low);

    /// <summary>Null leaves the message to Windows.</summary>
    private nint? Handle(uint message, nuint wide, nint low)
    {
        if (message == _taskbarCreated && message != 0)
        {
            Show();
            return 0;
        }

        switch (message)
        {
            case FromIcon:
                uint what = (uint)low & 0xFFFF;
                if (what == WmContextMenu)
                {
                    ShowMenu((short)(wide & 0xFFFF), (short)((wide >> 16) & 0xFFFF));
                }
                else if (what is Selected or SelectedByKey or NotificationClicked)
                {
                    _owner.Open();
                }

                return 0;
            case Changed when _isShown:
                NotifyData tip = Data(FlagTip | FlagShowTip);
                _ = ShellNotifyIcon(1, &tip);
                return 0;
            case Told when _told is { } told && _isShown:
                NotifyData info = Data(FlagInfo);
                Copy(told.Title, new Span<char>(info.InfoTitle, 64));
                Copy(told.Text, new Span<char>(info.Info, 256));
                info.InfoFlags = 0x10; // Without a sound, because somebody may be playing.
                _ = ShellNotifyIcon(1, &info);
                return 0;
            case WmTimer:
                _ = KillTimer(_window, 1);
                if (!_isShown)
                {
                    Show();
                }

                return 0;
            case WmQueryEndSession:
                return 1;
            case WmEndSession when wide != 0:
                _owner.SessionEnds();
                return 0;
            case WmClose:
                Hide();
                _ = DestroyWindow(_window);
                return 0;
            case WmDestroy:
                PostQuitMessage(0);
                return 0;
            default:
                return null;
        }
    }

    [LibraryImport("shell32", EntryPoint = "Shell_NotifyIconW")]
    private static partial int ShellNotifyIcon(uint message, NotifyData* data);

    [LibraryImport("user32", EntryPoint = "RegisterClassExW", SetLastError = true)]
    private static partial ushort RegisterClassEx(WindowClass* type);

    [LibraryImport("user32", EntryPoint = "CreateWindowExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateWindowEx(uint extended, string type, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint module, nint parameter);

    [LibraryImport("user32")]
    private static partial int DestroyWindow(nint window);

    [LibraryImport("user32", EntryPoint = "DefWindowProcW")]
    private static partial nint DefWindowProc(nint window, uint message, nuint wide, nint low);

    [LibraryImport("user32", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(Message* message, nint window, uint first, uint last);

    [LibraryImport("user32")]
    private static partial int TranslateMessage(Message* message);

    [LibraryImport("user32", EntryPoint = "DispatchMessageW")]
    private static partial nint DispatchMessage(Message* message);

    [LibraryImport("user32", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nuint wide, nint low);

    [LibraryImport("user32")]
    private static partial void PostQuitMessage(int code);

    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32", EntryPoint = "LoadImageW")]
    private static partial nint LoadImage(nint module, nint name, uint type, int width, int height, uint options);

    [LibraryImport("user32")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AppendMenu(nint menu, uint flags, nuint id, string text);

    [LibraryImport("user32")]
    private static partial int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint window, nint area);

    [LibraryImport("user32")]
    private static partial int DestroyMenu(nint menu);

    [LibraryImport("user32")]
    private static partial int SetForegroundWindow(nint window);

    [LibraryImport("user32")]
    private static partial nuint SetTimer(nint window, nuint id, uint milliseconds, nint procedure);

    [LibraryImport("user32")]
    private static partial int KillTimer(nint window, nuint id);

    [LibraryImport("kernel32", EntryPoint = "GetModuleHandleW")]
    private static partial nint GetModuleHandle(nint name);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint Wide;
        public nint Low;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    /// <summary>WNDCLASSEXW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged<nint, uint, nuint, nint, nint> Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public nint Module;
        public nint Icon;
        public nint Cursor;
        public nint Background;
        public char* Menu;
        public char* Name;
        public nint SmallIcon;
    }

    /// <summary>NOTIFYICONDATAW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        public fixed char Tip[128];
        public uint State;
        public uint StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }
}
