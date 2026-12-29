using System.Runtime.InteropServices;
using System.Security.Principal;
using SystemLens.Core.Telemetry;

namespace SystemLens.Windows.Native;

/// <summary>Asks one process what it was started with. Reads nothing of its memory.</summary>
internal static unsafe partial class ProcessNative
{
    private const uint QueryLimited = 0x1000;
    private const uint TokenQuery = 0x0008;
    private const int TokenUser = 1;
    private const int TokenElevation = 20;
    private const int CommandLineInformation = 60;
    private const int LengthMismatch = unchecked((int)0xC0000004);

    /// <summary>Null when it is gone. When Windows does not open it, every value is null.</summary>
    public static ProcessDetails? Read(int id, long startedAt)
    {
        nint process = OpenProcess(QueryLimited, 0, (uint)id);
        if (process == 0)
        {
            return Marshal.GetLastPInvokeError() == 87 ? null : new ProcessDetails(null, null, null, null, null, null, null, null);
        }

        try
        {
            long created;
            long exited;
            long kernel;
            long user;
            bool hasTimes = GetProcessTimes(process, &created, &exited, &kernel, &user) != 0;
            if (hasTimes && (created != startedAt || exited != 0))
            {
                return null; // The number was given to another process, or it has just ended.
            }

            long* transfers = stackalloc long[6]; // IO_COUNTERS: reads, writes, others, and the bytes of each.
            bool hasTransfers = GetProcessIoCounters(process, transfers) != 0;
            (string? account, bool? isElevated) = ReadToken(process);
            return new ProcessDetails(CommandLine(process), account, isElevated, Architecture(process), Priority(process),
                hasTimes ? TimeSpan.FromTicks(kernel + user) : null, hasTransfers ? transfers[3] : null, hasTransfers ? transfers[4] : null);
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    private static ProcessPriority? Priority(nint process) => GetPriorityClass(process) switch
    {
        0x40 => ProcessPriority.Idle,
        0x4000 => ProcessPriority.BelowNormal,
        0x20 => ProcessPriority.Normal,
        0x8000 => ProcessPriority.AboveNormal,
        0x80 => ProcessPriority.High,
        0x100 => ProcessPriority.Realtime,
        _ => null,
    };

    private static string? Architecture(nint process)
    {
        ushort program;
        ushort windows;
        if (IsWow64Process2(process, &program, &windows) == 0)
        {
            return null;
        }

        return (program != 0 ? program : windows) switch { 0x014C => "x86 (32-bit)", 0x8664 => "x64", 0xAA64 => "Arm64", 0x01C4 => "Arm (32-bit)", _ => null };
    }

    private static string? CommandLine(nint process)
    {
        uint needed = 0;
        if (NtQueryInformationProcess(process, CommandLineInformation, null, 0, &needed) != LengthMismatch || needed == 0)
        {
            return null;
        }

        byte[] buffer = new byte[needed];
        fixed (byte* start = buffer)
        {
            // A UNICODE_STRING, with the text right behind it.
            return NtQueryInformationProcess(process, CommandLineInformation, start, needed, &needed) == 0 && *(ushort*)start > 0
                ? new string(*(char**)(start + 8), 0, *(ushort*)start / sizeof(char)).Trim() : null;
        }
    }

    private static (string? Account, bool? IsElevated) ReadToken(nint process)
    {
        nint token;
        if (OpenProcessToken(process, TokenQuery, &token) == 0)
        {
            return (null, null);
        }

        try
        {
            uint length;
            uint elevated;
            bool? isElevated = GetTokenInformation(token, TokenElevation, &elevated, sizeof(uint), &length) != 0 ? elevated != 0 : null;
            byte* user = stackalloc byte[256]; // A pointer to the identity, its attributes and the identity itself, which has at most 68 bytes.
            return (GetTokenInformation(token, TokenUser, user, 256, &length) != 0 ? NameOf(new SecurityIdentifier(*(nint*)user)) : null, isElevated);
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    private static string NameOf(SecurityIdentifier account)
    {
        try
        {
            return account.Translate(typeof(NTAccount)).Value;
        }
        catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
        {
            return account.Value; // The account was removed, or its server cannot be reached.
        }
    }

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint OpenProcess(uint access, int inherit, uint id);

    [LibraryImport("kernel32")]
    private static partial int GetProcessTimes(nint process, long* created, long* exited, long* kernel, long* user);

    [LibraryImport("kernel32")]
    private static partial int GetProcessIoCounters(nint process, long* counters);

    [LibraryImport("kernel32")]
    private static partial uint GetPriorityClass(nint process);

    [LibraryImport("kernel32")]
    private static partial int IsWow64Process2(nint process, ushort* program, ushort* windows);

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);

    [LibraryImport("advapi32")]
    private static partial int OpenProcessToken(nint process, uint access, nint* token);

    [LibraryImport("advapi32")]
    private static partial int GetTokenInformation(nint token, int type, void* data, uint size, uint* length);

    [LibraryImport("ntdll")]
    private static partial int NtQueryInformationProcess(nint process, int type, byte* data, uint size, uint* length);
}
