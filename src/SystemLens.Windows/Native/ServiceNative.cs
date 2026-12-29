using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>The service manager of Windows, as described in winsvc.h. Layouts are the 64-bit ones.</summary>
internal static unsafe partial class ServiceNative
{
    public const uint Connect = 0x0001;
    public const uint Enumerate = 0x0004;
    public const uint QueryConfig = 0x0001;
    public const uint ChangeConfig = 0x0002;
    public const uint QueryStatus = 0x0004;
    public const uint MayStart = 0x0010;
    public const uint MayStop = 0x0020;
    public const uint ControlStop = 1;
    public const uint AllWin32 = 0x30;
    public const uint AnyState = 3;
    public const uint AcceptsStop = 1;
    public const uint PerUser = 0x40;
    public const uint PerUserCopy = 0x80;
    public const uint Description = 1;
    public const uint DelayedStart = 3;
    public const int MoreData = 234;
    public const int NoSuchService = 1060;
    public const int AlreadyRunning = 1056;
    public const int NotRunning = 1062;

    [LibraryImport("advapi32", EntryPoint = "OpenSCManagerW", SetLastError = true)]
    public static partial nint OpenManager(nint machine, nint database, uint access);

    [LibraryImport("advapi32", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint Open(nint manager, string name, uint access);

    [LibraryImport("advapi32", EntryPoint = "CloseServiceHandle")]
    public static partial int Close(nint handle);

    [LibraryImport("advapi32", EntryPoint = "EnumServicesStatusExW", SetLastError = true)]
    public static partial int List(nint manager, int level, uint types, uint states, byte* into, uint size, out uint needed, out uint count, ref uint resume, nint group);

    [LibraryImport("advapi32", EntryPoint = "QueryServiceStatusEx", SetLastError = true)]
    public static partial int Status(nint service, int level, StatusOfProcess* status, uint size, out uint needed);

    [LibraryImport("advapi32", EntryPoint = "QueryServiceConfigW", SetLastError = true)]
    public static partial int Config(nint service, byte* into, uint size, out uint needed);

    [LibraryImport("advapi32", EntryPoint = "QueryServiceConfig2W", SetLastError = true)]
    public static partial int MoreConfig(nint service, uint what, byte* into, uint size, out uint needed);

    [LibraryImport("advapi32", EntryPoint = "ChangeServiceConfigW", SetLastError = true)]
    public static partial int Change(nint service, uint type, uint start, uint onError, nint path, nint group, nint tag, nint needs, nint account, nint password, nint name);

    [LibraryImport("advapi32", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)]
    public static partial int ChangeMore(nint service, uint what, void* value);

    [LibraryImport("advapi32", EntryPoint = "StartServiceW", SetLastError = true)]
    public static partial int Start(nint service, uint count, nint arguments);

    [LibraryImport("advapi32", EntryPoint = "ControlService", SetLastError = true)]
    public static partial int Control(nint service, uint control, uint* status);

    /// <summary>SERVICE_STATUS_PROCESS</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct StatusOfProcess
    {
        public uint Type;
        public uint State;
        public uint Accepts;
        public uint ExitCode;
        public uint OwnExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint Flags;
    }

    /// <summary>ENUM_SERVICE_STATUS_PROCESSW</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Listed
    {
        public char* Name;
        public char* DisplayName;
        public StatusOfProcess Status;
    }

    /// <summary>QUERY_SERVICE_CONFIGW</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Configuration
    {
        public uint Type;
        public uint StartType;
        public uint ErrorControl;
        public char* Path;
        public char* Group;
        public uint Tag;
        public char* Needs;
        public char* Account;
        public char* DisplayName;
    }
}
