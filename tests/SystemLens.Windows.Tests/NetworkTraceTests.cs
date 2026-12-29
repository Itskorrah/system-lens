using System.Net;
using System.Net.Sockets;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>Moves data inside this PC only, and leaves no trace session behind.</summary>
public class NetworkTraceTests
{
    private const int Size = 4_000_000;

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public async Task Every_byte_is_counted_for_the_process_that_moves_it(string address)
    {
        using NetworkTrace? trace = NetworkTrace.TryStart(countsInside: true);
        if (trace is null)
        {
            Assert.False(Environment.IsPrivilegedProcess);
            Assert.Skip("Windows shows this only to administrators.");
        }

        using NetworkTrace real = NetworkTrace.TryStart()!;
        for (int i = 0; i < 100 && Mine(trace) == 0; i++)
        {
            await MoveAsync(address, 1000); // The first events of a session can be missing.
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        await Task.Delay(1500, TestContext.Current.CancellationToken);
        long before = Mine(trace);
        await MoveAsync(address, Size);
        for (int i = 0; i < 100 && Mine(trace) - before < 2 * Size; i++)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        await Task.Delay(1200, TestContext.Current.CancellationToken);
        Assert.InRange(Mine(trace) - before, 2 * Size, (2 * Size) + 200_000); // Sent once and received once, by the same process.
        Assert.InRange(Mine(real), 0, Size / 4); // What stays inside the PC is no use of the network.
    }

    [Fact]
    public void What_stays_inside_the_PC_is_recognised()
    {
        static bool Stays(string there, string here) => NetworkTrace.StaysHere(IPAddress.Parse(there).GetAddressBytes(), IPAddress.Parse(here).GetAddressBytes());
        Assert.True(Stays("127.0.0.1", "127.0.0.1"));
        Assert.True(Stays("192.168.1.5", "192.168.1.5"));
        Assert.True(Stays("::1", "::1"));
        Assert.False(Stays("192.168.1.1", "192.168.1.5"));
        Assert.False(Stays("2001:db8::1", "2001:db8::2"));
        Assert.False(Stays("::2", "::3"));
    }

    private static long Mine(NetworkTrace trace) => trace.Totals().GetValueOrDefault(Environment.ProcessId);

    private static async Task MoveAsync(string address, int size)
    {
        using var listener = new TcpListener(IPAddress.Parse(address), 0);
        listener.Start();
        using var from = new TcpClient(listener.LocalEndpoint.AddressFamily);
        Task connected = from.ConnectAsync((IPEndPoint)listener.LocalEndpoint, TestContext.Current.CancellationToken).AsTask();
        using TcpClient to = await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
        await connected;
        Task sent = from.GetStream().WriteAsync(new byte[size], TestContext.Current.CancellationToken).AsTask();
        await to.GetStream().ReadExactlyAsync(new byte[size], TestContext.Current.CancellationToken);
        await sent;
    }
}
