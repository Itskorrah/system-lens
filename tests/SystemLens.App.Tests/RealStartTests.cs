using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Automation;
using SystemLens.Windows.Tests;

namespace SystemLens.App.Tests;

/// <summary>
/// Starts the real program and uses it the way a person does, through what Windows tells a screen reader.
/// It opens the history of the account and changes real files, so it runs only on machines that are thrown away.
/// </summary>
public sealed partial class RealStartTests : IDisposable
{
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "SystemLens.exe");
    private static readonly string DataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SystemLens");
    private readonly List<Process> _started = [];
    private readonly string _folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "systemlens-trial-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        foreach (Process process in _started)
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit();
            }

            process.Dispose();
        }

        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [DisposableMachineFact]
    public void Windows_waits_when_it_wants_to_close_during_a_move_and_no_file_is_lost()
    {
        string home = Directory.CreateDirectory(_folder).FullName;
        using var drive = new DiskImage(home, "fs=exfat", 1500);
        string source = Directory.CreateDirectory(Path.Combine(drive.Root, "Holiday")).FullName;
        var random = new Random(3);
        byte[] piece = new byte[4 << 20];
        random.NextBytes(piece);
        for (int i = 0; i < 300; i++)
        {
            File.WriteAllBytes(Path.Combine(source, $"film {i:000}.bin"), piece);
        }

        Process app = Start();
        Choose(app, "Storage");
        Press(app, "Scan " + drive.Root);
        Element(app, e => e.Current.ControlType == ControlType.DataItem && Text(e).Contains("Holiday"), "the folder in the table").GetCurrentPattern<SelectionItemPattern>(SelectionItemPattern.Pattern).Select();
        Press(app, "Move");
        Element(app, e => e.Current.ControlType == ControlType.Edit && e.Current.IsKeyboardFocusable && e.Current.AutomationId == "Entry", "the place to move to").GetCurrentPattern<ValuePattern>(ValuePattern.Pattern).SetValue(home);
        Press(app, "Review");
        Named(app, "How to undo it");
        Press(app, "Move");
        Named(app, "Stop");

        // Restart Manager asks as signing out does: with WM_QUERYENDSESSION, and with WM_ENDSESSION if nobody objects.
        Assert.NotEqual(0u, AskToEnd(app));
        Assert.False(app.HasExited);
        Element(app, e => e.Current.Name.StartsWith("Windows wanted to close while a change was running.", StringComparison.Ordinal), "the notice");
        // By its id: the window has a "Close" of its own, which is there before the change has stopped.
        Answer(app, "CloseButton");

        // Whatever was finished by then, every film is in exactly one place, whole.
        string arrived = Path.Combine(home, "Holiday");
        string where = Directory.Exists(arrived) ? arrived : source;
        Assert.NotEqual(Directory.Exists(arrived), Directory.Exists(source));
        string[] films = Directory.GetFiles(where);
        Assert.Equal(300, films.Length);
        Assert.All(films, f => Assert.True(File.ReadAllBytes(f).AsSpan().SequenceEqual(piece), f));
        Assert.Equal(source, where); // It was stopped, so nothing has moved.

        // With no change running, nothing holds Windows up.
        Assert.Equal(0u, AskToEnd(app));
        Assert.True(app.WaitForExit(20000));

        app = Start();
        Choose(app, "History");
        Element(app, e => e.Current.Name.Contains("Holiday", StringComparison.Ordinal), "the change in History");
        Named(app, "Stopped");
    }

    [DisposableMachineFact]
    public void A_damaged_history_is_kept_and_only_replaced_after_a_yes()
    {
        Directory.CreateDirectory(DataFolder);
        string file = Path.Combine(DataFolder, "history.db");
        foreach (string part in new[] { "-wal", "-shm" })
        {
            File.Delete(file + part);
        }

        byte[] damaged = [.. Enumerable.Repeat((byte)'x', 5000)];
        File.WriteAllBytes(file, damaged);
        string[] before = Directory.GetFiles(DataFolder, "damaged history*");

        Process app = Start();
        AutomationElement question = Element(app, e => e.Current.Name.StartsWith("The history file is damaged", StringComparison.Ordinal), "the question");
        Assert.Contains("SystemLens cannot undo those changes", question.Current.Name);
        Answer(app, "7"); // No
        Element(app, e => e.Current.Name.StartsWith("SystemLens could not open its history file.", StringComparison.Ordinal), "the reason it closes");
        Answer(app, "2"); // OK
        Assert.True(app.WaitForExit(20000));
        Assert.Equal(damaged, File.ReadAllBytes(file));
        Assert.Equal(before, Directory.GetFiles(DataFolder, "damaged history*"));

        app = Start();
        Element(app, e => e.Current.Name.StartsWith("The history file is damaged", StringComparison.Ordinal), "the question");
        Answer(app, "6"); // Yes
        Choose(app, "History");
        Element(app, e => e.Current.Name.StartsWith("SystemLens has not changed anything yet.", StringComparison.Ordinal), "the empty history");
        Assert.Equal(damaged, File.ReadAllBytes(Assert.Single(Directory.GetFiles(DataFolder, "damaged history*").Except(before))));
    }

    [DisposableMachineFact]
    public void A_second_copy_with_fewer_rights_shows_the_one_that_is_open()
    {
        using (WindowsIdentity me = WindowsIdentity.GetCurrent())
        {
            Assert.True(new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator), "This trial needs a first copy with administrator rights.");
        }

        Process first = Start();
        Named(first, "Overview");
        var window = (WindowPattern)Element(first, e => e.Current.ControlType == ControlType.Window, "the window").GetCurrentPattern(WindowPattern.Pattern);
        window.SetWindowVisualState(WindowVisualState.Minimized);
        Until(() => window.Current.WindowVisualState == WindowVisualState.Minimized, "the minimised window");
        Process second = Keep(StartWithFewerRights(Program));
        nint handle = second.Handle;
        Until(() => window.Current.WindowVisualState == WindowVisualState.Normal, "the first window to come back", () => "On screen: " + string.Join(" | ", All(second).Select(Text)));
        Assert.True(second.WaitForExit(20000));
        Assert.True(GetExitCodeProcess(handle, out uint ended)); // Process gives the code only for what it started itself.
        Assert.Equal(0u, ended);
        Assert.False(first.HasExited);
    }

    [DisposableMachineFact]
    public void Another_persons_administrator_account_is_named_before_anything_changes()
    {
        const string name = "systemlens-trial";
        string password = Guid.NewGuid().ToString("N")[..12] + "aA1!";
        string shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "systemlens-trial");
        Run("net.exe", "user", name, password, "/add", "/y");
        try
        {
            string administrators = ((NTAccount)new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Translate(typeof(NTAccount))).Value.Split('\\')[1];
            Run("net.exe", "localgroup", administrators, name, "/add");
            Copy(AppContext.BaseDirectory, shared);
            var secret = new System.Security.SecureString();
            Array.ForEach(password.ToCharArray(), secret.AppendChar);
            Process app = Keep(Process.Start(new ProcessStartInfo(Path.Combine(shared, "SystemLens.exe")) { UserName = name, Domain = Environment.MachineName, Password = secret, LoadUserProfile = true, UseShellExecute = false, WorkingDirectory = shared })!);
            AutomationElement notice = Element(app, e => e.Current.Name.StartsWith("SystemLens runs as ", StringComparison.Ordinal), "the notice");
            Assert.StartsWith($"SystemLens runs as {name}, but {Environment.UserName} is signed in to Windows.", notice.Current.Name);
            app.Kill();
            app.WaitForExit();
        }
        finally
        {
            Run("net.exe", "user", name, "/delete");
        }
    }

    [DisposableMachineFact]
    public void Turning_a_contrast_theme_on_and_off_changes_the_open_window()
    {
        Process app = Start();
        Choose(app, "Settings");
        const string line = "A contrast theme is on in Windows.";
        Assert.DoesNotContain(All(app), e => Text(e).StartsWith(line, StringComparison.Ordinal));
        SetContrast(true);
        try
        {
            Element(app, e => e.Current.Name.StartsWith(line, StringComparison.Ordinal), "the line about the contrast theme");
            Until(() => ColorInside(app) == GetSysColor(5), "the window in the colour of the contrast theme"); // COLOR_WINDOW
        }
        finally
        {
            SetContrast(false);
        }

        Until(() => ColorInside(app) is 0xFFFFFF or 0x110F0F, "the window in SystemLens' own colour"); // Blue comes first in these numbers.
        Assert.DoesNotContain(All(app), e => Text(e).StartsWith(line, StringComparison.Ordinal));
    }

    private Process Start() => Keep(Process.Start(new ProcessStartInfo(Program) { UseShellExecute = false })!);

    private Process Keep(Process process)
    {
        _started.Add(process);
        return process;
    }

    private static void Choose(Process app, string page) =>
        Element(app, e => e.Current.ControlType == ControlType.ListItem && e.Current.Name == page, page).GetCurrentPattern<SelectionItemPattern>(SelectionItemPattern.Pattern).Select();

    /// <summary>While a dialog is open, the buttons of the page behind it are off, so a name is enough.</summary>
    private static void Press(Process app, string button) =>
        Element(app, e => e.Current.ControlType == ControlType.Button && e.Current.Name == button && e.Current.IsEnabled && !e.Current.IsOffscreen, "the button " + button)
            .GetCurrentPattern<InvokePattern>(InvokePattern.Pattern).Invoke();

    private static void Answer(Process app, string id) =>
        Element(app, e => e.Current.ControlType == ControlType.Button && e.Current.AutomationId == id, "the answer").GetCurrentPattern<InvokePattern>(InvokePattern.Pattern).Invoke();

    private static AutomationElement Named(Process app, string name) => Element(app, e => e.Current.Name == name, name);

    private static AutomationElement Element(Process app, Func<AutomationElement, bool> wanted, string what)
    {
        AutomationElement? found = null;
        Until(() => (found = All(app).FirstOrDefault(e => Try(() => wanted(e)))) is not null, what, () => app.HasExited ? "The program has ended with " + app.ExitCode : "On screen: " + string.Join(" | ", All(app).Select(Text).Where(t => t.Length > 0).Distinct().Take(120)));
        return found!;
    }

    /// <summary>Everything in the windows of one program, dialogs of Windows included.</summary>
    private static List<AutomationElement> All(Process app)
    {
        var found = new List<AutomationElement>();
        Try(() =>
        {
            foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, app.Id)))
            {
                found.Add(window);
                found.AddRange(window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>());
            }

            return true;
        });
        return found;
    }

    private static string Text(AutomationElement element)
    {
        string text = "";
        Try(() => (text = element.Current.Name) is not null);
        return text;
    }

    /// <summary>What is on screen can be gone a moment later.</summary>
    private static bool Try(Func<bool> look)
    {
        try
        {
            return look();
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException)
        {
            return false;
        }
    }

    private static void Until(Func<bool> condition, string what, Func<string>? otherwise = null)
    {
        var clock = Stopwatch.StartNew();
        while (!Try(condition))
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(40))
            {
                Assert.Fail($"Waited for {what}. {otherwise?.Invoke()}");
            }

            Thread.Sleep(50);
        }
    }

    private static void Run(string program, params string[] arguments)
    {
        using Process process = Process.Start(new ProcessStartInfo(program, arguments) { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{program} {arguments[0]} ended with {process.ExitCode}.");
    }

    private static void Copy(string from, string to)
    {
        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    /// <summary>Zero when the program closed, and an error number when it asked Windows to wait.</summary>
    private static unsafe uint AskToEnd(Process app)
    {
        char* key = stackalloc char[33];
        Assert.Equal(0u, RmStartSession(out uint session, 0, key));
        try
        {
            GetProcessTimes(app.Handle, out long created, out _, out _, out _);
            var target = new UniqueProcess { Id = (uint)app.Id, Low = (uint)created, High = (uint)(created >> 32) };
            Assert.Equal(0u, RmRegisterResources(session, 0, 0, 1, &target, 0, 0));
            return RmShutdown(session, 0, 0);
        }
        finally
        {
            _ = RmEndSession(session);
        }
    }

    /// <summary>What a double click starts on a PC with user account control: the same person without the administrator rights.</summary>
    private static unsafe Process StartWithFewerRights(string program)
    {
        const uint luaToken = 4;
        const int integrityLevel = 25;
        const uint everything = 0xF01FF;
        Assert.True(OpenProcessToken(Process.GetCurrentProcess().Handle, everything, out nint mine));
        Assert.True(CreateRestrictedToken(mine, luaToken, 0, 0, 0, 0, 0, 0, out nint less), "CreateRestrictedToken " + Marshal.GetLastPInvokeError());
        byte[] medium = new byte[SecurityIdentifier.MaxBinaryLength];
        new SecurityIdentifier("S-1-16-8192").GetBinaryForm(medium, 0);
        fixed (byte* sid = medium)
        {
            var label = new SidAndAttributes { Sid = (nint)sid, Attributes = 0x20 };
            Assert.True(SetTokenInformation(less, integrityLevel, &label, sizeof(SidAndAttributes)), "SetTokenInformation " + Marshal.GetLastPInvokeError());
        }

        using (var identity = new WindowsIdentity(less))
        {
            Assert.False(new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator));
        }

        var start = new StartupInfo { Size = sizeof(StartupInfo) };
        Assert.True(CreateProcessWithTokenW(less, 0, program, null, 0, 0, null, ref start, out ProcessInformation made), "CreateProcessWithTokenW " + Marshal.GetLastPInvokeError());
        return Process.GetProcessById(made.ProcessId);
    }

    private static unsafe void SetContrast(bool on)
    {
        var contrast = new HighContrast { Size = sizeof(HighContrast), Flags = on ? 1 : 0 };
        Assert.True(SystemParametersInfoW(0x0043, sizeof(HighContrast), &contrast, 3), "SystemParametersInfo " + Marshal.GetLastPInvokeError());
    }

    /// <summary>The colour of an empty place at the lower right of the page, as the window itself draws it.</summary>
    private static int ColorInside(Process app)
    {
        app.Refresh();
        nint window = app.MainWindowHandle;
        GetClientRect(window, out Rect area);
        nint screen = GetDC(0);
        nint memory = CreateCompatibleDC(screen);
        nint bitmap = CreateCompatibleBitmap(screen, area.Right, area.Bottom);
        nint old = SelectObject(memory, bitmap);
        try
        {
            PrintWindow(window, memory, 3); // Only the client area, and also what the graphics card draws.
            return GetPixel(memory, area.Right - 40, area.Bottom / 2);
        }
        finally
        {
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            _ = ReleaseDC(0, screen);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public uint Id;
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public nint Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast
    {
        public int Size;
        public int Flags;
        public nint Scheme;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public int ProcessId;
        public int ThreadId;
    }

    /// <summary>Only its size matters here.</summary>
    [StructLayout(LayoutKind.Sequential, Size = 104)]
    private struct StartupInfo
    {
        public int Size;
    }

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial uint RmStartSession(out uint session, int flags, char* key);

    [LibraryImport("rstrtmgr.dll")]
    private static unsafe partial uint RmRegisterResources(uint session, uint files, nint fileNames, uint applications, UniqueProcess* processes, uint services, nint serviceNames);

    [LibraryImport("rstrtmgr.dll")]
    private static partial uint RmShutdown(uint session, uint flags, nint progress);

    [LibraryImport("rstrtmgr.dll")]
    private static partial uint RmEndSession(uint session);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long created, out long ended, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(nint process, out uint code);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(nint token, uint flags, int disabled, nint toDisable, int privileges, nint toDelete, int restricted, nint toRestrict, out nint made);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetTokenInformation(nint token, int kind, void* data, int size);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcessWithTokenW(nint token, uint logon, string program, string? commandLine, uint flags, nint environment, string? folder, ref StartupInfo start, out ProcessInformation made);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SystemParametersInfoW(uint action, int size, void* data, uint report);

    [LibraryImport("user32.dll")]
    private static partial int GetSysColor(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out Rect area);

    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint screen);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(nint window, nint target, uint flags);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint screen);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleBitmap(nint screen, int width, int height);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint target, nint thing);

    [LibraryImport("gdi32.dll")]
    private static partial int GetPixel(nint target, int x, int y);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint thing);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint target);
}

internal static class AutomationPatterns
{
    public static T GetCurrentPattern<T>(this AutomationElement element, AutomationPattern pattern)
        where T : BasePattern => (T)element.GetCurrentPattern(pattern);
}
