using System.Runtime.InteropServices;

namespace SystemLens.Windows.Machine;

/// <summary>
/// How the window and the automatic recorder of one account notice each other: by a name that exists as long as one of them
/// holds it. Windows lets go of it even after a crash.
/// </summary>
public static partial class Presence
{
    private const int AnyProgram = -1;

    public const string Background = @"Local\SystemLens.Background";
    public const string RecordingByHand = @"Local\SystemLens.RecordingByHand";
    public const string Window = @"Local\SystemLens.Window";

    /// <summary>Null when somebody else holds the name.</summary>
    public static EventWaitHandle? Claim(string name)
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, name, out bool isNew);
            if (isNew)
            {
                return handle;
            }

            handle.Dispose();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // A copy with administrator rights holds it.
        }

        return null;
    }

    public static bool Exists(string name)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? found))
            {
                found.Dispose();
                return true;
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Asks the window that is open already to come to the front. This program may do that because the user just started it, so it passes the right on.</summary>
    public static bool ShowWindow()
    {
        AllowSetForegroundWindow(AnyProgram);
        return Signal(Window);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);

    /// <summary>Wakes whoever holds the name. False when nobody does or it cannot be reached.</summary>
    public static bool Signal(string name)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? found))
            {
                using (found)
                {
                    return found.Set();
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Then the caller says it in words.
        }

        return false;
    }
}
