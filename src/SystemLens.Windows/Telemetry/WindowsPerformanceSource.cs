using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using SystemLens.Core.Gaming;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Telemetry;

/// <summary>Reads each drive, network adapter and graphics card by itself. More work than the overall readings, so only while somebody looks.</summary>
public sealed class WindowsPerformanceSource : IPerformanceSource
{
    /// <summary>Windows draws with this where no graphics card does. It is a program and not a card.</summary>
    private const string SoftwareCard = "Microsoft Basic Render Driver";
    private readonly CounterSet _counters = new();
    private readonly CoreLoad _cores = new();
    private readonly Dictionary<string, GraphicsSensors?> _cards = [];
    private readonly nint _pace;
    private readonly nint _usualFrequency;
    private readonly nint _idle;
    private readonly nint _read;
    private readonly nint _written;
    private readonly nint _duration;
    private readonly nint _engines;
    private readonly nint _dedicated;
    private readonly nint _shared;
    private Dictionary<string, (long Received, long Sent)> _traffic = [];
    private Dictionary<string, string[]> _addresses = [];
    private readonly Lock _gate = new();
    private bool _isClosed;
    private long _trafficAt;
    private long _addressesAt;

    public WindowsPerformanceSource()
    {
        _pace = _counters.Add(@"\Processor Information(_Total)\% Processor Performance");
        _usualFrequency = _counters.Add(@"\Processor Information(_Total)\Processor Frequency");
        _idle = _counters.Add(@"\PhysicalDisk(*)\% Idle Time");
        _read = _counters.Add(@"\PhysicalDisk(*)\Disk Read Bytes/sec");
        _written = _counters.Add(@"\PhysicalDisk(*)\Disk Write Bytes/sec");
        _duration = _counters.Add(@"\PhysicalDisk(*)\Avg. Disk sec/Transfer");
        _engines = _counters.Add(@"\GPU Engine(*)\Utilization Percentage");
        _dedicated = _counters.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _shared = _counters.Add(@"\GPU Adapter Memory(*)\Shared Usage");
    }

    public PerformanceReading Read()
    {
        // SystemLens may close in the middle of a reading.
        lock (_gate)
        {
            return _isClosed ? new PerformanceReading { At = DateTimeOffset.UtcNow } : ReadAll();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isClosed = true;
            _counters.Dispose();
            foreach (GraphicsSensors? card in _cards.Values)
            {
                card?.Dispose();
            }

            _cards.Clear();
        }
    }

    private PerformanceReading ReadAll()
    {
        _counters.Collect();
        var info = new Kernel32.PerformanceInformation { Size = (uint)Marshal.SizeOf<Kernel32.PerformanceInformation>() };
        bool hasInfo = Kernel32.GetPerformanceInfo(ref info, info.Size);
        return new PerformanceReading
        {
            At = DateTimeOffset.UtcNow,
            Cores = _cores.Read() ?? [],
            Megahertz = CounterSet.Value(_pace) is > 0 and var pace && CounterSet.Value(_usualFrequency) is > 0 and var usual ? usual * pace / 100 : null,
            Processes = hasInfo ? (int)info.ProcessCount : null,
            Threads = hasInfo ? (int)info.ThreadCount : null,
            Handles = hasInfo ? (int)info.HandleCount : null,
            PagedPoolBytes = hasInfo ? (long)(info.KernelPaged * info.PageSize) : null,
            NonpagedPoolBytes = hasInfo ? (long)(info.KernelNonpaged * info.PageSize) : null,
            Drives = ReadDrives(),
            Adapters = ReadAdapters(),
            Cards = ReadCards(),
        };
    }

    private List<DriveLoad> ReadDrives()
    {
        Dictionary<string, double> idle = _counters.ByName(_idle);
        Dictionary<string, double> read = _counters.ByName(_read);
        Dictionary<string, double> written = _counters.ByName(_written);
        Dictionary<string, double> duration = _counters.ByName(_duration);
        static double? Of(Dictionary<string, double> values, string name) => values.TryGetValue(name, out double value) ? value : null;
        var drives = new List<DriveLoad>();
        foreach (string name in idle.Keys.Union(read.Keys))
        {
            if (DriveLoad.Parse(name) is { } drive)
            {
                drives.Add(new DriveLoad(drive.Number, drive.Letters, Of(idle, name) is { } rest ? Math.Clamp(100 - rest, 0, 100) : null, Of(read, name), Of(written, name),
                    Of(duration, name) is > 0 and var seconds ? seconds * 1000 : null)); // Without a request there is no time for one.
            }
        }

        return [.. drives.OrderBy(d => d.Number)];
    }

    private List<AdapterLoad> ReadAdapters()
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = _trafficAt == 0 ? 0 : Stopwatch.GetElapsedTime(_trafficAt, now).TotalSeconds;
        _trafficAt = now;
        IReadOnlyList<NetworkCounters.Adapter> adapters = NetworkCounters.Adapters();
        if (_addressesAt == 0 || Stopwatch.GetElapsedTime(_addressesAt, now) > TimeSpan.FromSeconds(15) || adapters.Any(a => !_traffic.ContainsKey(a.Id)))
        {
            _addressesAt = now;
            _addresses = ReadAddresses();
        }

        // One that reconnects brings its whole total since Windows started, which is not new traffic.
        var loads = adapters.Select(a => new AdapterLoad(a.Id, a.Name, a.Device, a.Kind, a.BitsPerSecond,
            seconds > 0 && _traffic.TryGetValue(a.Id, out (long Received, long Sent) before) ? Math.Max(0, a.Received - before.Received) / seconds : null,
            seconds > 0 && _traffic.TryGetValue(a.Id, out before) ? Math.Max(0, a.Sent - before.Sent) / seconds : null)
        { Addresses = _addresses.GetValueOrDefault(a.Name) ?? [] }).ToList();
        _traffic = adapters.ToDictionary(a => a.Id, a => (a.Received, a.Sent));
        return loads;
    }

    private static Dictionary<string, string[]> ReadAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().GroupBy(i => i.Name).ToDictionary(g => g.Key, g => g.First().GetIPProperties().UnicastAddresses
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork || !a.Address.IsIPv6LinkLocal).OrderBy(a => a.Address.AddressFamily).Select(a => a.Address.ToString()).ToArray());
        }
        catch (NetworkInformationException)
        {
            return []; // An adapter went away while Windows listed it.
        }
    }

    private List<CardLoad> ReadCards()
    {
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> engines = CardLoad.ByCard(_counters.ByName(_engines));
        Dictionary<string, double> dedicated = _counters.ByName(_dedicated);
        Dictionary<string, double> shared = _counters.ByName(_shared);
        static long? Of(Dictionary<string, double> values, string card) => values.Where(v => v.Key.StartsWith(card, StringComparison.OrdinalIgnoreCase)).Select(v => (long?)v.Value).FirstOrDefault();
        // A card that no program uses has no counters of its own. When no card has any, Windows does not say how busy they are.
        IReadOnlyDictionary<string, double> none = engines.Count == 0 ? new Dictionary<string, double>() : new Dictionary<string, double> { ["3D"] = 0 };
        var cards = new List<CardLoad>();
        foreach (string id in dedicated.Keys.Select(n => n.Split("_phys_")[0]).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!_cards.TryGetValue(id, out GraphicsSensors? sensors))
            {
                sensors = _cards[id] = GraphicsSensors.Open(id);
            }

            if (sensors is null || sensors.Name == SoftwareCard)
            {
                continue;
            }

            LoadDetail more = sensors.Read(new LoadDetail());
            cards.Add(new CardLoad(id, sensors.Name ?? "Graphics card", engines.GetValueOrDefault(id) ?? none, Of(dedicated, id), Of(shared, id))
            {
                Megahertz = more.GraphicsMegahertz,
                MemoryMegahertz = more.GraphicsMemoryMegahertz,
                Temperature = more.Temperature,
                Watts = more.Watts,
                FanRpm = more.FanRpm,
            });
        }

        return [.. cards.OrderByDescending(c => c.DedicatedBytes)];
    }
}
