using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>The name servers of one adapter, and the proxy of this account, as described in netioapi.h and wininet.h.</summary>
internal static unsafe partial class NameServerNative
{
    private const ulong ForV6 = 1;
    private const ulong Servers = 2;
    private const int NotSupported = 50;
    private const int BadParameter = 87;

    /// <summary>What is stored, or null when Windows does not know the adapter.</summary>
    public static (string Servers, string ForWiFi, bool IsEncrypted)? Read(Guid adapter, bool v6)
    {
        foreach (uint version in (uint[])[3, 1]) // Encryption exists since Windows 11.
        {
            var settings = new Settings { Version = version, Flags = v6 ? ForV6 : 0 };
            int error = GetInterfaceDnsSettings(adapter, &settings);
            if (error == 0)
            {
                try
                {
                    return (new string(settings.NameServer), new string(settings.ProfileNameServer), settings.PropertyCount > 0 || settings.ProfilePropertyCount > 0);
                }
                finally
                {
                    FreeInterfaceDnsSettings(&settings);
                }
            }

            if (error is not (BadParameter or NotSupported))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>An empty text means that the network decides.</summary>
    public static void Write(Guid adapter, bool v6, string servers)
    {
        fixed (char* text = servers)
        {
            var settings = new Settings { Version = 1, Flags = Servers | (v6 ? ForV6 : 0), NameServer = text };
            int error = SetInterfaceDnsSettings(adapter, &settings);
            if (error != 0)
            {
                throw new Win32Exception(error);
            }
        }
    }

    /// <summary>Which ways to a proxy this account uses. Null when Windows does not say.</summary>
    public static uint? ReadProxyFlags()
    {
        var option = new Option { Name = PerConnectionFlags };
        var list = new OptionList { Size = (uint)sizeof(OptionList), Count = 1, Options = &option };
        uint size = list.Size;
        return InternetQueryOption(0, PerConnection, &list, &size) != 0 ? (uint)option.Value : null;
    }

    /// <summary>Changes only which ways are used. The addresses of a proxy stay stored.</summary>
    public static void WriteProxyFlags(uint flags)
    {
        var option = new Option { Name = PerConnectionFlags, Value = flags };
        var list = new OptionList { Size = (uint)sizeof(OptionList), Count = 1, Options = &option };
        if (InternetSetOption(0, PerConnection, &list, list.Size) == 0)
        {
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        }

        _ = InternetSetOption(0, SettingsChanged, null, 0); // Programs that run already look again.
        _ = InternetSetOption(0, Refresh, null, 0);
    }

    public const uint Direct = 1;
    public const uint NamedProxy = 2;
    public const uint Script = 4;
    public const uint FindsItself = 8;
    private const uint PerConnectionFlags = 1;
    private const uint PerConnection = 75;
    private const uint SettingsChanged = 39;
    private const uint Refresh = 37;

    /// <summary>DNS_INTERFACE_SETTINGS3. Version 1 uses the part up to the servers for Wi-Fi.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Settings
    {
        public uint Version;
        public ulong Flags;
        public char* Domain;
        public char* NameServer;
        public char* SearchList;
        public uint RegistrationEnabled;
        public uint RegisterAdapterName;
        public uint EnableLlmnr;
        public uint QueryAdapterName;
        public char* ProfileNameServer;
        public uint DisableUnconstrainedQueries;
        public char* SupplementalSearchList;
        public uint PropertyCount;
        public void* Properties;
        public uint ProfilePropertyCount;
        public void* ProfileProperties;
    }

    /// <summary>INTERNET_PER_CONN_OPTIONW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Option
    {
        public uint Name;
        public ulong Value;
    }

    /// <summary>INTERNET_PER_CONN_OPTION_LISTW</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct OptionList
    {
        public uint Size;
        public char* Connection;
        public uint Count;
        public uint Error;
        public Option* Options;
    }

    [LibraryImport("iphlpapi")]
    private static partial int GetInterfaceDnsSettings(Guid adapter, Settings* settings);

    [LibraryImport("iphlpapi")]
    private static partial int SetInterfaceDnsSettings(Guid adapter, Settings* settings);

    [LibraryImport("iphlpapi")]
    private static partial void FreeInterfaceDnsSettings(Settings* settings);

    [LibraryImport("wininet", EntryPoint = "InternetQueryOptionW", SetLastError = true)]
    private static partial int InternetQueryOption(nint handle, uint option, void* buffer, uint* size);

    [LibraryImport("wininet", EntryPoint = "InternetSetOptionW", SetLastError = true)]
    private static partial int InternetSetOption(nint handle, uint option, void* buffer, uint size);
}
