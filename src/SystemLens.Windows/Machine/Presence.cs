using System.Runtime.InteropServices;

namespace SystemLens.Windows.Machine;

/// <summary>
/// How the window and the automatic recorder of one account notice each other: by a name that exists as long as one of them
/// holds it. Windows lets go of it even after a crash.
/// </summary>
public static partial class Presence
{
    private const int AnyProgram = -1;
    private const int AlreadyExists = 183;

    public const string Background = @"Local\SystemLens.Background";
    public const string RecordingByHand = @"Local\SystemLens.RecordingByHand";
    public const string Window = @"Local\SystemLens.Window";

    /// <summary>
    /// This account may use the name, with administrator rights or without. Otherwise a normal copy could not reach a window
    /// that has them. All that can be done with it is to wake the holder.
    /// </summary>
    private static string Access
    {
        get
        {
            using var user = System.Security.Principal.WindowsIdentity.GetCurrent();
            return $"D:(A;;GA;;;{user.User})(A;;GA;;;SY)(A;;GA;;;BA)S:(ML;;NW;;;ME)";
        }
    }

    /// <summary>Null when somebody else holds the name.</summary>
    public static EventWaitHandle? Claim(string name)
    {
        try
        {
            return Create(name);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            // A copy with administrator rights holds it.
        }

        return null;
    }

    private static unsafe EventWaitHandle? Create(string name)
    {
        if (ConvertStringSecurityDescriptorToSecurityDescriptorW(Access, 1, out nint rights, 0) == 0)
        {
            return null;
        }

        try
        {
            var attributes = new SecurityAttributes { Size = sizeof(SecurityAttributes), Descriptor = rights };
            nint made = CreateEventW(&attributes, 0, 0, name);
            int state = Marshal.GetLastPInvokeError();
            if (made == 0)
            {
                return null;
            }

            var handle = new EventWaitHandle(false, EventResetMode.AutoReset) { SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(made, ownsHandle: true) };
            if (state != AlreadyExists)
            {
                return handle;
            }

            handle.Dispose();
            return null;
        }
        finally
        {
            LocalFree(rights);
        }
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

    private struct SecurityAttributes
    {
        public int Size;
        public nint Descriptor;
        public int Inherit;
    }

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial nint CreateEventW(SecurityAttributes* attributes, int manual, int isSet, string name);

    [LibraryImport("advapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ConvertStringSecurityDescriptorToSecurityDescriptorW(string text, int revision, out nint descriptor, nint size);

    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint LocalFree(nint memory);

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
