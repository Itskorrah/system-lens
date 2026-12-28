using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Reads properties of devices from the configuration manager, the part of Windows behind Device Manager.</summary>
internal static partial class DeviceNative
{
    private const int Success = 0;
    private const int TooSmall = 0x1A;
    private const uint AlsoNotConnected = 1;
    private const uint OnlyConnected = 0x100;
    private const uint HasProblem = 0x400;
    private const uint HasPrivateProblem = 0x8000;
    private const uint TextType = 0x12;
    private const uint TimeType = 0x10;

    private static readonly Guid Device = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly Guid Driver = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
    private static readonly Guid Bus = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2");
    private static readonly Guid History = new("83da6326-97a6-4088-9453-a1923f573b29");

    public static readonly PropertyKey Description = new(Device, 2);
    public static readonly PropertyKey ReportedName = new(Bus, 4);
    public static readonly PropertyKey ClassName = new(Device, 9);
    public static readonly PropertyKey Manufacturer = new(Device, 13);
    public static readonly PropertyKey FriendlyName = new(Device, 14);
    public static readonly PropertyKey DriverDate = new(Driver, 2);
    public static readonly PropertyKey DriverVersion = new(Driver, 3);
    public static readonly PropertyKey DriverPackage = new(Driver, 5);
    public static readonly PropertyKey DriverProvider = new(Driver, 9);
    public static readonly PropertyKey InstalledAt = new(History, 100);
    public static readonly PropertyKey FirstInstalledAt = new(History, 101);

    /// <summary>The IDs of all devices, or only of those that are connected now. Null when Windows does not answer.</summary>
    public static IReadOnlyList<string>? Devices(bool onlyConnected = false)
    {
        uint flags = onlyConnected ? OnlyConnected : 0;
        // A device can appear between asking for the size and asking for the list.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (CM_Get_Device_ID_List_Size(out uint length, null, flags) != Success)
            {
                return null;
            }

            char[] list = new char[length];
            int result = CM_Get_Device_ID_List(null, list, length, flags);
            if (result == Success)
            {
                return new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            }

            if (result != TooSmall)
            {
                return null;
            }
        }

        return null;
    }

    public static uint? Open(string id) => CM_Locate_DevNode(out uint device, id, AlsoNotConnected) == Success ? device : null;

    /// <summary>The code that Device Manager shows, 0 for none, or null when Windows does not say.</summary>
    public static int? Problem(uint device) =>
        CM_Get_DevNode_Status(out uint status, out uint problem, device, 0) != Success || (status & HasPrivateProblem) != 0 ? null
        : (status & HasProblem) != 0 ? (int)problem : 0;

    public static string? Text(uint device, PropertyKey key) =>
        Read(device, key, TextType) is { } value && MemoryMarshal.Cast<byte, char>(value).TrimEnd('\0').ToString() is { Length: > 0 } text ? text : null;

    public static DateTimeOffset? Time(uint device, PropertyKey key) =>
        Read(device, key, TimeType) is { Length: 8 } value && BitConverter.ToInt64(value) is > 0 and < 2650467743999999999 and var time ? DateTimeOffset.FromFileTime(time).ToUniversalTime() : null;

    private static byte[]? Read(uint device, PropertyKey key, uint wanted)
    {
        uint size = 0;
        if (CM_Get_DevNode_Property(device, key, out _, null, ref size, 0) != TooSmall)
        {
            return null;
        }

        byte[] value = new byte[size];
        return CM_Get_DevNode_Property(device, key, out uint type, value, ref size, 0) == Success && type == wanted ? value[..(int)size] : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct PropertyKey(Guid group, uint id)
    {
        public readonly Guid Group = group;
        public readonly uint Id = id;
    }

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Get_Device_ID_List_SizeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Get_Device_ID_List_Size(out uint length, string? filter, uint flags);

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Get_Device_ID_ListW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Get_Device_ID_List(string? filter, [Out] char[] list, uint length, uint flags);

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Locate_DevNodeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Locate_DevNode(out uint device, string id, uint flags);

    [LibraryImport("cfgmgr32")]
    private static partial int CM_Get_DevNode_Status(out uint status, out uint problem, uint device, uint flags);

    [LibraryImport("cfgmgr32", EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static partial int CM_Get_DevNode_Property(uint device, in PropertyKey key, out uint type, [Out] byte[]? value, ref uint size, uint flags);
}
