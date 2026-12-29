using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>The part of Windows that looks after its own features and files, as described in dismapi.h. The structures there have no gaps.</summary>
internal static unsafe partial class DismNative
{
    /// <summary>DISM_ONLINE_IMAGE: the Windows that runs.</summary>
    public const string ThisWindows = "DISM_{53BFAE52-B167-4E2F-A258-0A37B57FF845}";
    public const int RestartNeeded = 3010;
    public const int UnknownFeature = unchecked((int)0x800F080C);
    public const int Cancelled = unchecked((int)0x800704C7);
    public const int Aborted = unchecked((int)0x80004004);

    [LibraryImport("dismapi", EntryPoint = "DismInitialize", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int Initialize(int logLevel, string? logFile, string? scratch);

    [LibraryImport("dismapi", EntryPoint = "DismShutdown")]
    public static partial int Shutdown();

    [LibraryImport("dismapi", EntryPoint = "DismOpenSession", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int Open(string image, string? windowsFolder, string? systemDrive, out uint session);

    [LibraryImport("dismapi", EntryPoint = "DismCloseSession")]
    public static partial int Close(uint session);

    [LibraryImport("dismapi", EntryPoint = "DismDelete")]
    public static partial int Free(void* data);

    [LibraryImport("dismapi", EntryPoint = "DismGetFeatureInfo", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int FeatureInfo(uint session, string feature, string? package, int packageIdentifier, out Feature* info);

    [LibraryImport("dismapi", EntryPoint = "DismEnableFeature", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int Enable(uint session, string feature, string? package, int packageIdentifier, int limitAccess, nint sources, uint sourceCount, int withParents, nint cancel, delegate* unmanaged<uint, uint, nint, void> progress, nint user);

    [LibraryImport("dismapi", EntryPoint = "DismDisableFeature", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int Disable(uint session, string feature, string? package, int removeFiles, nint cancel, delegate* unmanaged<uint, uint, nint, void> progress, nint user);

    [LibraryImport("dismapi", EntryPoint = "DismCheckImageHealth")]
    public static partial int Check(uint session, int scan, nint cancel, delegate* unmanaged<uint, uint, nint, void> progress, nint user, out int health);

    [LibraryImport("dismapi", EntryPoint = "DismRestoreImageHealth")]
    public static partial int Restore(uint session, nint sources, uint sourceCount, int limitAccess, nint cancel, delegate* unmanaged<uint, uint, nint, void> progress, nint user);

    /// <summary>The beginning of DismFeatureInfo.</summary>
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct Feature
    {
        public char* Name;
        public int State;
    }
}
