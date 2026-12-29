using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Switches on a right that the program already has and that Windows keeps off until it is asked for. It cannot get a new one.</summary>
internal static partial class Privilege
{
    private const uint AdjustAndQuery = 0x0028;
    private const uint Enabled = 2;

    public static unsafe void Enable(string name)
    {
        if (OpenProcessToken(-1, AdjustAndQuery, out nint token) == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        try
        {
            var wanted = new One { Count = 1, Attributes = Enabled };
            if (LookupPrivilegeValue(null, name, &wanted.Id) == 0 || AdjustTokenPrivileges(token, 0, &wanted, 0, 0, 0) == 0 || Marshal.GetLastPInvokeError() != 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct One
    {
        public uint Count;
        public long Id;
        public uint Attributes;
    }

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("advapi32", SetLastError = true)]
    private static partial int OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32", EntryPoint = "LookupPrivilegeValueW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int LookupPrivilegeValue(string? system, string name, long* id);

    [LibraryImport("advapi32", SetLastError = true)]
    private static unsafe partial int AdjustTokenPrivileges(nint token, int disableAll, One* wanted, uint size, nint before, nint needed);
}
