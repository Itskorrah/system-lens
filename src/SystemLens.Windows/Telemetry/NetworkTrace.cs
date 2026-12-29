using System.Runtime.CompilerServices;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Telemetry;

/// <summary>Adds up what each process sends and receives, from what Windows itself writes about every packet it hands over.</summary>
internal sealed unsafe class NetworkTrace : LiveTrace
{
    private const ulong Sessions4And6 = 0x30;

    // {7DD42A49-…} is Microsoft-Windows-Kernel-Network. Sent and received, for each of TCP and UDP over IPv4 and IPv6.
    private static readonly Guid KernelNetwork = new("7dd42a49-5329-4832-8dfd-43d979153a88");
    private static readonly ushort[] Events = [10, 11, 26, 27, 42, 43, 58, 59];
    private readonly Lock _gate = new();
    private readonly Dictionary<int, long> _bytes = [];

    private readonly bool _countsInside;

    private NetworkTrace(bool countsInside)
        : base("network", 64)
    {
        _countsInside = countsInside;
        try
        {
            Enable(KernelNetwork, Sessions4And6, Events, []);
            Listen();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Null without administrator rights. The group that may see frames is not enough for this one.</summary>
    /// <param name="countsInside">Also counts what stays inside this PC. For tests, which send nothing out.</param>
    public static NetworkTrace? TryStart(bool countsInside = false)
    {
        try
        {
            return Environment.IsPrivilegedProcess ? new NetworkTrace(countsInside) : null;
        }
        catch (LiveTraceException)
        {
            return null;
        }
    }

    /// <summary>What each process has moved since the start, by its number.</summary>
    public Dictionary<int, long> Totals()
    {
        lock (_gate)
        {
            return new Dictionary<int, long>(_bytes);
        }
    }

    private protected override void Read(TraceNative.EventRecord* record)
    {
        // The process, the size, and then the address there and the address here.
        bool isNew = record->Id is 26 or 27 or 58 or 59;
        if (record->Provider != KernelNetwork || record->DataLength < (isNew ? 40 : 16))
        {
            return;
        }

        int process = (int)Unsafe.ReadUnaligned<uint>(record->Data);
        uint size = Unsafe.ReadUnaligned<uint>(record->Data + 4);
        if (!_countsInside && StaysHere(new ReadOnlySpan<byte>(record->Data + 8, isNew ? 16 : 4), new ReadOnlySpan<byte>(record->Data + (isNew ? 24 : 12), isNew ? 16 : 4)))
        {
            return;
        }

        lock (_gate)
        {
            _bytes[process] = _bytes.GetValueOrDefault(process) + size;
        }
    }

    /// <summary>Programs also talk to each other inside the PC in this way. That is no use of the network.</summary>
    internal static bool StaysHere(ReadOnlySpan<byte> there, ReadOnlySpan<byte> here) =>
        there.SequenceEqual(here) || (there.Length == 4 ? there[0] == 127 : there[..15].IndexOfAnyExcept((byte)0) < 0 && there[15] == 1);
}
