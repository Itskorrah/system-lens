using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Win32;
using SystemLens.Core.Connection;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Connection;

/// <summary>Reads and sets the name servers of an adapter, and asks servers for one name to see whether they answer.</summary>
public sealed class NameServers : INameServers
{
    private const string Policies = @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient";
    private const int Port = 53;

    public bool HasAdminRights => Environment.IsPrivilegedProcess;

    public bool IsManaged
    {
        get
        {
            using RegistryKey? policy = Registry.LocalMachine.OpenSubKey(Policies);
            return policy?.GetValue("NameServer") is string { Length: > 0 };
        }
    }

    public bool HasRules
    {
        get
        {
            using RegistryKey? policy = Registry.LocalMachine.OpenSubKey(Policies + @"\DnsPolicyConfig");
            using RegistryKey? local = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig");
            return policy?.SubKeyCount > 0 || local?.SubKeyCount > 0;
        }
    }

    public NameServerSetup? Read(string adapterId) =>
        Guid.TryParse(adapterId, out Guid id) && NameServerNative.Read(id, v6: false) is { } v4
            ? NameServerNative.Read(id, v6: true) is var v6 && v6 is { } both
                ? new NameServerSetup(v4.Servers, both.Servers) { HasOwnForWiFi = v4.ForWiFi.Length + both.ForWiFi.Length > 0, IsEncrypted = v4.IsEncrypted || both.IsEncrypted }
                : null
            : null;

    /// <summary>Both kinds change or none: a failure with the second puts the first back.</summary>
    public void Write(string adapterId, NameServerSetup setup)
    {
        NameServerSetup before = Read(adapterId) ?? throw new InvalidOperationException("Windows no longer has this adapter.");
        var id = Guid.Parse(adapterId);
        try
        {
            NameServerNative.Write(id, v6: false, setup.V4);
            try
            {
                NameServerNative.Write(id, v6: true, setup.V6);
            }
            catch (Win32Exception)
            {
                NameServerNative.Write(id, v6: false, before.V4);
                throw;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            throw new UnauthorizedAccessException(NameServerStepHandler.NeedsRights, ex);
        }
    }

    public bool? Answers(string adapterId, NameServerSetup servers, CancellationToken cancellation)
    {
        NetworkInterface? adapter = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(a => Guid.TryParse(a.Id, out Guid id) && id == Guid.Parse(adapterId));
        if (adapter is not { OperationalStatus: OperationalStatus.Up })
        {
            return null;
        }

        // Windows needs a moment to take the change over, and the first question can get lost.
        for (int i = 0; i < 4; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            UnicastIPAddressInformation[] own = [.. adapter.GetIPProperties().UnicastAddresses];
            IPAddress? v4 = own.Select(a => a.Address).FirstOrDefault(ConnectionProbe.LeadsOutV4), v6 = own.Select(a => a.Address).FirstOrDefault(ConnectionProbe.LeadsOutV6);
            if (v4 is null && v6 is null)
            {
                return null;
            }

            IEnumerable<(IPAddress From, IPAddress Server)> ways = servers.IsAutomatic
                ? adapter.GetIPProperties().DnsAddresses.Where(a => !IPAddress.IsLoopback(a)).Select(a => (From: a.AddressFamily == AddressFamily.InterNetwork ? v4 : v6, Server: a)).Where(w => w.From is not null).Select(w => (w.From!, w.Server))
                : (v4 is null ? [] : NameServerSetup.Addresses(servers.V4).Select(a => (v4, IPAddress.Parse(a)))).Concat(v6 is null ? [] : NameServerSetup.Addresses(servers.V6).Select(a => (v6, IPAddress.Parse(a))));
            if (ways.Any(w => Ask(w.From, w.Server)))
            {
                return true;
            }

            cancellation.WaitHandle.WaitOne(500);
        }

        return false;
    }

    /// <summary>Asks one server for the address of Microsoft's test page. The question leaves through this adapter.</summary>
    internal static bool Ask(IPAddress from, IPAddress server)
    {
        try
        {
            using var socket = new Socket(server.AddressFamily, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 1500, SendTimeout = 1500 };
            socket.Bind(new IPEndPoint(from, 0));
            socket.Connect(server, Port);
            ushort number = (ushort)Random.Shared.Next(1, ushort.MaxValue);
            _ = socket.Send(Question(number, ConnectionCheck.PageV4));
            byte[] answer = new byte[1500];
            return IsAnswer(answer.AsSpan(0, socket.Receive(answer)), number);
        }
        catch (SocketException)
        {
            return false;
        }
    }

    /// <summary>A question for an IPv4 address, as RFC 1035 writes it.</summary>
    internal static byte[] Question(ushort number, string name)
    {
        var bytes = new List<byte>([(byte)(number >> 8), (byte)number, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0]);
        foreach (string label in name.Split('.'))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }

        bytes.AddRange([0, 0, 1, 0, 1]);
        return [.. bytes];
    }

    /// <summary>The answer to this question, without an error and with at least one record.</summary>
    internal static bool IsAnswer(ReadOnlySpan<byte> answer, ushort number) =>
        answer.Length > 12 && BinaryPrimitives.ReadUInt16BigEndian(answer) == number && (answer[2] & 0x80) != 0 && (answer[3] & 0x0F) == 0 && BinaryPrimitives.ReadUInt16BigEndian(answer[6..]) > 0;
}
