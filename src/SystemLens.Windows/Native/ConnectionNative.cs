using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Questions about the network that .NET does not answer. None of them changes anything.</summary>
internal static unsafe partial class ConnectionNative
{
    private const int AddressSize = 28;
    private const int RouteSize = 104;
    private const int NeighbourSize = 88;
    private const int InterfaceSize = 1352;

    /// <summary>The adapter that would carry something to this address. Looks only into the tables of this PC and sends nothing.</summary>
    public static Guid? AdapterFor(IPAddress destination)
    {
        byte* to = stackalloc byte[AddressSize];
        byte* from = stackalloc byte[AddressSize];
        byte* route = stackalloc byte[RouteSize];
        Write(destination, to);
        return GetBestRoute2(null, 0, null, to, 0, route, from) == 0 ? Row(*(ulong*)route) is { } row ? row.Id : null : null;
    }

    /// <summary>Whether the adapter is a piece of hardware. Null when Windows does not know the adapter.</summary>
    public static bool? IsHardware(Guid adapter) => ConvertInterfaceGuidToLuid(in adapter, out ulong luid) == 0 ? Row(luid)?.IsHardware : null;

    private static (Guid Id, bool IsHardware)? Row(ulong luid)
    {
        byte* row = stackalloc byte[InterfaceSize];
        new Span<byte>(row, InterfaceSize).Clear();
        *(ulong*)row = luid;
        return GetIfEntry2(row) == 0 ? (*(Guid*)(row + 12), (row[1152] & 1) != 0) : null;
    }

    /// <summary>What Windows remembers of a neighbour in the local network: there, not there, or null when it is not sure.</summary>
    public static bool? IsNeighbour(IPAddress address, Guid adapter)
    {
        const int unreachable = 0;
        const int incomplete = 1;
        const int reachable = 5;
        if (ConvertInterfaceGuidToLuid(in adapter, out ulong luid) != 0)
        {
            return null;
        }

        byte* row = stackalloc byte[NeighbourSize];
        new Span<byte>(row, NeighbourSize).Clear();
        Write(address, row);
        *(ulong*)(row + 32) = luid;
        return GetIpNetEntry2(row) != 0 ? null : *(int*)(row + 76) switch
        {
            reachable => true,
            unreachable or incomplete => false,
            _ => null,
        };
    }

    private static void Write(IPAddress address, byte* target)
    {
        var all = new Span<byte>(target, AddressSize);
        all.Clear();
        bool isV4 = address.AddressFamily == AddressFamily.InterNetwork;
        BinaryPrimitives.WriteUInt16LittleEndian(all, isV4 ? (ushort)2 : (ushort)23);
        address.TryWriteBytes(all[(isV4 ? 4 : 8)..], out _);
        if (!isV4)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(all[24..], (uint)address.ScopeId);
        }
    }

    /// <summary>Asks the name server and waits for it, which can take over ten seconds.</summary>
    /// <returns>The error code of Windows, or 0 with the addresses.</returns>
    public static (int Error, IReadOnlyList<IPAddress> Addresses) LookUp(string name, bool v6)
    {
        const uint notFromMemory = 0x8 | 0x40; // Neither the cache nor the hosts file.
        const uint onlyTheNameServer = 0x80 | 0x800 | 0x1000; // Not the neighbours, and not with an ending added.
        ushort type = v6 ? (ushort)28 : (ushort)1;
        int error = DnsQuery(name, type, notFromMemory | onlyTheNameServer, 0, out byte* records, 0);
        try
        {
            var addresses = new List<IPAddress>();
            for (byte* record = records; error == 0 && record is not null; record = *(byte**)record)
            {
                if (*(ushort*)(record + 16) == type)
                {
                    addresses.Add(new IPAddress(new ReadOnlySpan<byte>(record + 32, v6 ? 16 : 4)));
                }
            }

            return (error, addresses);
        }
        finally
        {
            const int recordList = 1;
            DnsFree(records, recordList);
        }
    }

    /// <summary>The proxy settings of this account. Null when Windows does not give them.</summary>
    public static (bool IsAutomatic, string? Script, string? Proxy, string? Bypass)? ReadProxy()
    {
        if (!WinHttpGetIEProxyConfigForCurrentUser(out UserProxy found))
        {
            const int fileNotFound = 2; // Nothing was ever set.
            return Marshal.GetLastPInvokeError() == fileNotFound ? (false, null, null, null) : null;
        }

        string? script = Take(found.Script);
        string? proxy = Take(found.Proxy);
        return (found.IsAutomatic != 0, script, proxy, Take(found.Bypass));
    }

    /// <summary>Reads the script and asks it for the proxy of one address. An empty text means none, null means that it did not work.</summary>
    public static string? AskScript(string script, string address)
    {
        const uint withoutProxy = 1;
        const uint named = 3;
        const uint useScript = 2;
        nint session = WinHttpOpen(null, withoutProxy, null, null, 0);
        nint text = Marshal.StringToHGlobalUni(script);
        try
        {
            var options = new AutoProxy { Flags = useScript, Script = text };
            if (session == 0 || !WinHttpGetProxyForUrl(session, address, in options, out ProxyAnswer answer))
            {
                return null;
            }

            string? proxy = Take(answer.Proxy);
            _ = Take(answer.Bypass);
            return answer.Access == named ? proxy ?? "" : "";
        }
        finally
        {
            Marshal.FreeHGlobal(text);
            if (session != 0)
            {
                WinHttpCloseHandle(session);
            }
        }
    }

    private static string? Take(nint text)
    {
        string? value = Marshal.PtrToStringUni(text);
        if (text != 0)
        {
            GlobalFree(text);
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UserProxy
    {
        public int IsAutomatic;
        public nint Script;
        public nint Proxy;
        public nint Bypass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AutoProxy
    {
        public uint Flags;
        public uint DetectFlags;
        public nint Script;
        public nint Reserved;
        public uint ReservedToo;
        public int SignInIfAsked;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProxyAnswer
    {
        public uint Access;
        public nint Proxy;
        public nint Bypass;
    }

    [LibraryImport("iphlpapi")]
    private static partial uint GetBestRoute2(ulong* luid, uint index, byte* source, byte* destination, uint options, byte* route, byte* bestSource);

    [LibraryImport("iphlpapi")]
    private static partial uint GetIfEntry2(byte* row);

    [LibraryImport("iphlpapi")]
    private static partial uint GetIpNetEntry2(byte* row);

    [LibraryImport("iphlpapi")]
    private static partial uint ConvertInterfaceGuidToLuid(in Guid id, out ulong luid);

    [LibraryImport("dnsapi", EntryPoint = "DnsQuery_W", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int DnsQuery(string name, ushort type, uint options, nint extra, out byte* records, nint reserved);

    [LibraryImport("dnsapi")]
    private static partial void DnsFree(byte* data, int type);

    [LibraryImport("kernel32")]
    private static partial nint GlobalFree(nint memory);

    [LibraryImport("winhttp", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpGetIEProxyConfigForCurrentUser(out UserProxy proxy);

    [LibraryImport("winhttp", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint WinHttpOpen(string? agent, uint access, string? proxy, string? bypass, uint flags);

    [LibraryImport("winhttp", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpGetProxyForUrl(nint session, string address, in AutoProxy options, out ProxyAnswer answer);

    [LibraryImport("winhttp")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WinHttpCloseHandle(nint handle);
}
