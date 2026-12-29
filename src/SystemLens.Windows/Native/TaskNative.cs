using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Closing windows and ending processes.</summary>
internal static unsafe partial class TaskNative
{
    private const uint Terminate = 0x0001;
    private const uint QueryLimited = 0x1000;
    private const uint Close = 0x0010;
    private const int AccessDenied = 5;
    private const int InvalidParameter = 87;

    /// <summary>Ends it when it still is the same process. The check and the end use one handle, so nothing can slip in between.</summary>
    public static void End(int id, long startedAt)
    {
        nint process = OpenProcess(Terminate | QueryLimited, 0, (uint)id);
        if (process == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == InvalidParameter)
            {
                return; // Gone already.
            }

            throw Failure(error);
        }

        try
        {
            long created;
            long exited;
            long kernel;
            long user;
            if (GetProcessTimes(process, &created, &exited, &kernel, &user) == 0)
            {
                throw Failure(Marshal.GetLastPInvokeError());
            }

            // Code 1, as Task Manager gives. Windows starts the desktop again only after such an end.
            if (created == startedAt && exited == 0 && TerminateProcess(process, 1) == 0)
            {
                int error = Marshal.GetLastPInvokeError();
                if (GetProcessTimes(process, &created, &exited, &kernel, &user) == 0 || exited == 0)
                {
                    throw Failure(error);
                }
            }
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>Windows stops with a blue screen when such a process ends. Null when it does not say.</summary>
    public static bool? IsCritical(int id)
    {
        nint process = OpenProcess(QueryLimited, 0, (uint)id);
        if (process == 0)
        {
            return null;
        }

        try
        {
            int critical;
            return IsProcessCritical(process, &critical) == 0 ? null : critical != 0;
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>False when Windows does not pass it on, as to a program with higher rights.</summary>
    public static bool AskToClose(nint window) => PostMessage(window, Close, 0, 0) != 0;

    public static bool Hangs(nint window) => IsHungAppWindow(window) != 0;

    public static nint ShellWindow() => GetShellWindow();

    private static Exception Failure(int error) => error == AccessDenied ? new UnauthorizedAccessException() : new Win32Exception(error);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint OpenProcess(uint access, int inherit, uint id);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int TerminateProcess(nint process, uint code);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int GetProcessTimes(nint process, long* created, long* exited, long* kernel, long* user);

    [LibraryImport("kernel32")]
    private static partial int IsProcessCritical(nint process, int* critical);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("user32", EntryPoint = "PostMessageW")]
    private static partial int PostMessage(nint window, uint message, nint first, nint second);

    [LibraryImport("user32")]
    private static partial int IsHungAppWindow(nint window);

    [LibraryImport("user32")]
    private static partial nint GetShellWindow();
}
