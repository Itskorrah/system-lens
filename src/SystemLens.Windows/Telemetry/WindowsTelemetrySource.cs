using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using SystemLens.Core.Gaming;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Telemetry;

/// <summary>Reads the whole machine with a handful of system calls and no per-process handles. Not thread-safe.</summary>
public sealed class WindowsTelemetrySource : ITelemetrySource
{
    private readonly CounterQuery _counters = new();
    private readonly Dictionary<(int Id, long Created), (long Cpu, long Io)> _previousProcesses = [];
    private Dictionary<(long Id, long Created), long> _previousThreads = [];
    private long _previousThreadTimestamp;
    private readonly Dictionary<(long Id, long Created), long> _threadTotals = [];
    private double _threadSeconds;
    private readonly CoreLoad _cores = new();
    private readonly CoreLoad _busiestCore = new(); // Its own, because each one answers for the time since it was last asked.
    private NetworkTrace? _network;
    private bool _hasAskedForNetwork;
    private Dictionary<int, long>? _previousTraffic;
    private (long Idle, long Total)? _previousCpu;
    private Dictionary<ulong, (long Received, long Sent)>? _previousNetwork;
    private long _previousTimestamp;
    private long _previousProcessTimestamp;
    // Pinned, because the names Windows returns are pointers into this buffer.
    private byte[] _processBuffer = GC.AllocateUninitializedArray<byte>(1 << 20, pinned: true);

    public SystemSample Read(bool includeProcesses)
    {
        long timestamp = Stopwatch.GetTimestamp();
        double? seconds = _previousTimestamp == 0 ? null : Stopwatch.GetElapsedTime(_previousTimestamp, timestamp).TotalSeconds;
        _previousTimestamp = timestamp;

        _counters.Collect();
        (double? gpu, Dictionary<int, double> gpuByProcess) = _counters.Gpu();
        (double? received, double? sent) = ReadNetwork(seconds);
        return new SystemSample
        {
            At = DateTimeOffset.UtcNow,
            CpuPercent = ReadCpu(),
            Memory = ReadMemory(),
            DiskActivePercent = _counters.DiskIdle() is { } idle ? Math.Clamp(100 - idle, 0, 100) : null,
            DiskReadBytesPerSecond = _counters.DiskRead(),
            DiskWriteBytesPerSecond = _counters.DiskWrite(),
            NetworkReceiveBytesPerSecond = received,
            NetworkSendBytesPerSecond = sent,
            GpuPercent = gpu,
            BusiestCorePercent = _busiestCore.Read() is { Length: > 0 } cores ? cores.Max() : null,
            CpuSpeedPercent = _counters.ProcessorSpeed(),
            DiskMilliseconds = _counters.DiskMilliseconds(),
            GpuMemoryBytes = _counters.CardMemory(),
            Processes = includeProcesses ? ReadProcesses(gpuByProcess) : [],
        };
    }

    /// <summary>
    /// The two busiest threads of these processes as a share of one processor thread, taken from the list that the last Read
    /// with processes fetched. Null the first time, or when none of them runs. No process is opened.
    /// </summary>
    internal unsafe (double? Busiest, double? Second) BusiestThreads(IReadOnlySet<int> processes)
    {
        // Offsets follow the 64-bit SYSTEM_PROCESS_INFORMATION, which is followed by one SYSTEM_THREAD_INFORMATION for each thread.
        const int header = 256;
        const int thread = 80;
        double seconds = _previousThreadTimestamp == 0 ? 0 : Stopwatch.GetElapsedTime(_previousThreadTimestamp, _previousProcessTimestamp).TotalSeconds;
        _previousThreadTimestamp = _previousProcessTimestamp;
        var now = new Dictionary<(long, long), long>();
        long most = -1;
        long second = -1;
        fixed (byte* start = _processBuffer)
        {
            for (byte* p = start; ; p += *(uint*)p)
            {
                if (processes.Contains((int)*(long*)(p + 80)))
                {
                    uint count = *(uint*)(p + 4);
                    for (byte* t = p + header; count > 0; count--, t += thread)
                    {
                        (long, long) id = (*(long*)(t + 48), *(long*)(t + 16));
                        long busy = *(long*)t + *(long*)(t + 8);
                        now[id] = busy;
                        if (_previousThreads.TryGetValue(id, out long before))
                        {
                            long done = busy - before;
                            second = Math.Max(second, Math.Min(most, done));
                            most = Math.Max(most, done);
                            if (done > 0)
                            {
                                _threadTotals[id] = _threadTotals.GetValueOrDefault(id) + done;
                            }
                        }
                    }
                }

                if (*(uint*)p == 0)
                {
                    break;
                }
            }
        }

        _previousThreads = now;
        _threadSeconds += seconds;
        double? Share(long busy) => seconds > 0 && busy >= 0 ? Math.Clamp(100.0 * busy / (seconds * TimeSpan.TicksPerSecond), 0, 100) : null;
        return (Share(most), Share(second));
    }

    /// <summary>The average load of the busiest threads since the first look, busiest first.</summary>
    internal IReadOnlyList<double> ThreadShares(int most) => _threadSeconds <= 0 ? []
        : [.. _threadTotals.Values.OrderDescending().Take(most).Select(t => Math.Round(Math.Min(100, 100.0 * t / (_threadSeconds * TimeSpan.TicksPerSecond)), 1))];

    /// <summary>How busy each logical processor was since the last call. Null the first time.</summary>
    internal double[]? Cores() => _cores.Read();

    /// <summary>Readings that only a recording needs.</summary>
    internal void AlsoReadGameDetails() => _counters.AddGameDetails();

    internal double? PagesReadPerSecond() => _counters.PagesRead();

    /// <summary>The graphics card that these processes used most at the last Read, by the name it has in the counters.</summary>
    internal string? CardOf(IReadOnlySet<int> processes) => _counters.CardOf(processes);

    /// <summary>What the counters add to a reading. The caller fills in the rest.</summary>
    internal LoadDetail Details(IReadOnlySet<int> processes, string? card) => _counters.Details(processes, card);

    /// <summary>Starts only when it is wanted, because Windows then writes a line for every packet. Refused once, it does not ask again.</summary>
    public void MeasureNetwork(bool isWanted)
    {
        if (isWanted && !_hasAskedForNetwork)
        {
            _hasAskedForNetwork = true;
            _network = NetworkTrace.TryStart();
        }
        else if (!isWanted && _network is not null)
        {
            _network.Dispose();
            (_network, _previousTraffic, _hasAskedForNetwork) = (null, null, false);
        }
    }

    public void Dispose()
    {
        _network?.Dispose();
        _counters.Dispose();
    }

    private double? ReadCpu()
    {
        if (!Kernel32.GetSystemTimes(out long idle, out long kernel, out long user))
        {
            return null;
        }

        long total = kernel + user; // Kernel time already includes idle time.
        (long Idle, long Total)? previous = _previousCpu;
        _previousCpu = (idle, total);
        return previous is { } p && total > p.Total
            ? Math.Clamp(100.0 * (1 - ((idle - p.Idle) / (double)(total - p.Total))), 0, 100)
            : null;
    }

    private static MemoryReading ReadMemory()
    {
        var info = new Kernel32.PerformanceInformation { Size = (uint)Marshal.SizeOf<Kernel32.PerformanceInformation>() };
        if (!Kernel32.GetPerformanceInfo(ref info, info.Size))
        {
            throw new Win32Exception();
        }

        long page = (long)info.PageSize;
        return new MemoryReading((long)info.PhysicalTotal * page, (long)info.PhysicalAvailable * page, (long)info.CommitTotal * page, (long)info.CommitLimit * page, (long)info.SystemCache * page);
    }

    private (double? Received, double? Sent) ReadNetwork(double? seconds)
    {
        if (NetworkCounters.Read() is not { } now)
        {
            _previousNetwork = null;
            return (null, null);
        }

        Dictionary<ulong, (long Received, long Sent)>? previous = _previousNetwork;
        _previousNetwork = now;
        return previous is not null && seconds is > 0 ? NetworkCounters.Rate(previous, now, seconds.Value) : (null, null);
    }

    private unsafe List<ProcessReading> ReadProcesses(Dictionary<int, double> gpuByProcess)
    {
        long timestamp = Stopwatch.GetTimestamp();
        double seconds = _previousProcessTimestamp == 0 ? 0 : Stopwatch.GetElapsedTime(_previousProcessTimestamp, timestamp).TotalSeconds;
        _previousProcessTimestamp = timestamp;
        FillProcessBuffer();

        var processes = new List<ProcessReading>(400);
        var current = new Dictionary<(int, long), (long Cpu, long Io)>(400);
        Dictionary<int, long>? traffic = _network?.Totals();
        double? Network(int id) => traffic is null || _previousTraffic is not { } earlier || seconds <= 0 ? null : (traffic.GetValueOrDefault(id) - earlier.GetValueOrDefault(id)) / seconds;
        double cpuCapacity = seconds * TimeSpan.TicksPerSecond * Environment.ProcessorCount;
        fixed (byte* start = _processBuffer)
        {
            // Offsets follow the 64-bit SYSTEM_PROCESS_INFORMATION. The app ships only for x64 and Arm64.
            for (byte* p = start; ; p += *(uint*)p)
            {
                int id = (int)*(long*)(p + 80);
                long created = *(long*)(p + 32);
                long cpu = *(long*)(p + 40) + *(long*)(p + 48);
                long io = *(long*)(p + 232) + *(long*)(p + 240);
                current[(id, created)] = (cpu, io);
                double cpuPercent = 0;
                double ioRate = 0;
                if (seconds > 0 && _previousProcesses.TryGetValue((id, created), out (long Cpu, long Io) before))
                {
                    cpuPercent = Math.Clamp(100.0 * (cpu - before.Cpu) / cpuCapacity, 0, 100);
                    ioRate = Math.Max(0, io - before.Io) / seconds;
                }

                processes.Add(new ProcessReading(
                    id,
                    (int)*(long*)(p + 88),
                    ProcessName(id, p),
                    created > 0 ? DateTimeOffset.FromFileTime(created) : null,
                    cpuPercent,
                    *(long*)(p + 8),
                    *(long*)(p + 200),
                    ioRate,
                    gpuByProcess.GetValueOrDefault(id),
                    (int)*(uint*)(p + 4),
                    (int)*(uint*)(p + 96))
                { NetworkBytesPerSecond = Network(id), SessionId = (int)*(uint*)(p + 100), ProcessorTicks = cpu, IoBytes = io });

                if (*(uint*)p == 0)
                {
                    break;
                }
            }
        }

        _previousTraffic = traffic;
        _previousProcesses.Clear();
        foreach (((int, long) key, (long, long) value) in current)
        {
            _previousProcesses[key] = value;
        }

        return processes;
    }

    private static unsafe string ProcessName(int id, byte* process)
    {
        ushort bytes = *(ushort*)(process + 56);
        char* name = *(char**)(process + 64);
        return id == 0 ? "Idle"
            : name is null || bytes == 0 ? "System process " + id.ToString(CultureInfo.InvariantCulture)
            : new string(name, 0, bytes / sizeof(char));
    }

    private unsafe void FillProcessBuffer()
    {
        while (true)
        {
            uint needed;
            int status;
            fixed (byte* buffer = _processBuffer)
            {
                status = Ntdll.NtQuerySystemInformation(Ntdll.SystemProcessInformation, buffer, (uint)_processBuffer.Length, out needed);
            }

            if (status == 0)
            {
                return;
            }

            if (status != Ntdll.StatusInfoLengthMismatch)
            {
                throw new InvalidOperationException("Windows did not return the process list (0x" + status.ToString("X8", CultureInfo.InvariantCulture) + ").");
            }

            _processBuffer = GC.AllocateUninitializedArray<byte>((int)needed + (256 * 1024), pinned: true);
        }
    }
}

internal static class NetworkCounters
{
    private const int RowSize = 1352;
    private const byte HardwareInterface = 1;

    /// <summary>Counts only adapters present both times. One that reconnects brings its whole total since start-up, which is not new traffic.</summary>
    internal static (double Received, double Sent) Rate(Dictionary<ulong, (long Received, long Sent)> before, Dictionary<ulong, (long Received, long Sent)> now, double seconds)
    {
        double received = 0;
        double sent = 0;
        foreach ((ulong adapter, (long Received, long Sent) count) in now)
        {
            if (before.TryGetValue(adapter, out (long Received, long Sent) earlier))
            {
                received += Math.Max(0, count.Received - earlier.Received);
                sent += Math.Max(0, count.Sent - earlier.Sent);
            }
        }

        return (received / seconds, sent / seconds);
    }

    /// <summary>Byte totals of each connected physical adapter by its permanent id. Offsets follow MIB_IF_ROW2.</summary>
    public static unsafe Dictionary<ulong, (long Received, long Sent)>? Read()
    {
        if (IpHelper.GetIfTable2(out byte* table) != 0)
        {
            return null;
        }

        try
        {
            uint count = *(uint*)table;
            var totals = new Dictionary<ulong, (long, long)>();
            for (uint i = 0; i < count; i++)
            {
                byte* row = table + 8 + (i * RowSize);
                bool isUp = *(uint*)(row + 1156) == 1;
                if (isUp && (row[1152] & HardwareInterface) != 0)
                {
                    totals[*(ulong*)row] = (*(long*)(row + 1208), *(long*)(row + 1280));
                }
            }

            return totals;
        }
        finally
        {
            IpHelper.FreeMibTable(table);
        }
    }

    /// <param name="Id">Permanent, so that one adapter can be followed.</param>
    internal sealed record Adapter(string Id, string Name, string Device, AdapterKind Kind, long? BitsPerSecond, long Received, long Sent);

    /// <summary>Each connected physical adapter by itself.</summary>
    public static unsafe IReadOnlyList<Adapter> Adapters()
    {
        if (IpHelper.GetIfTable2(out byte* table) != 0)
        {
            return [];
        }

        try
        {
            uint count = *(uint*)table;
            var adapters = new List<Adapter>();
            for (uint i = 0; i < count; i++)
            {
                byte* row = table + 8 + (i * RowSize);
                if (*(uint*)(row + 1156) != 1 || (row[1152] & HardwareInterface) == 0)
                {
                    continue;
                }

                AdapterKind kind = *(uint*)(row + 1128) switch { 6 => AdapterKind.Ethernet, 71 => AdapterKind.WiFi, 243 or 244 => AdapterKind.Mobile, _ => AdapterKind.Other };
                ulong speed = *(ulong*)(row + 1200);
                adapters.Add(new Adapter((*(ulong*)row).ToString("X", CultureInfo.InvariantCulture), new string((char*)(row + 28)), new string((char*)(row + 542)), kind,
                    speed is > 0 and < long.MaxValue ? (long)speed : null, *(long*)(row + 1208), *(long*)(row + 1280))); // Windows fills in ones when it does not know the speed.
            }

            return adapters;
        }
        finally
        {
            IpHelper.FreeMibTable(table);
        }
    }
}

/// <summary>How busy each logical processor is.</summary>
internal sealed class CoreLoad
{
    private byte[]? _previous;

    /// <summary>Since the last call. Null the first time.</summary>
    public unsafe double[]? Read()
    {
        // SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION: idle, kernel with idle in it, user, and more that is not needed.
        const int size = 48;
        byte[] now = new byte[Environment.ProcessorCount * size];
        uint length;
        fixed (byte* start = now)
        {
            if (Ntdll.NtQuerySystemInformation(Ntdll.SystemProcessorPerformanceInformation, start, (uint)now.Length, out length) != 0)
            {
                return null;
            }
        }

        byte[]? before = _previous;
        _previous = now;
        if (before is null)
        {
            return null;
        }

        long Since(int core, int field) => BitConverter.ToInt64(now, (core * size) + field) - BitConverter.ToInt64(before, (core * size) + field);
        return [.. Enumerable.Range(0, (int)length / size).Select(core => Since(core, 8) + Since(core, 16) is > 0 and var total ? Math.Clamp(100 - (100.0 * Since(core, 0) / total), 0, 100) : 0)];
    }
}

/// <summary>Windows performance counters, added by their English names so they work in every display language.</summary>
internal class CounterSet : IDisposable
{
    private readonly nint _query;

    public CounterSet() => _ = Pdh.OpenQuery(0, 0, out _query);

    protected byte[] Buffer { get; private set; } = new byte[128 * 1024];

    public void Collect()
    {
        if (_query != 0)
        {
            _ = Pdh.Collect(_query);
        }
    }

    /// <summary>What Windows has a value for, by the name of the instance.</summary>
    public unsafe Dictionary<string, double> ByName(nint counter)
    {
        var values = new Dictionary<string, double>();
        if (Fill(counter, out uint count))
        {
            fixed (byte* start = Buffer)
            {
                var items = (Pdh.CounterItem*)start;
                for (uint i = 0; i < count; i++)
                {
                    if (items[i].Value.Status <= 1)
                    {
                        string name = new(items[i].Name);
                        values[name] = values.GetValueOrDefault(name) + items[i].Value.Value;
                    }
                }
            }
        }

        return values;
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = Pdh.CloseQuery(_query);
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>Fetches the values of a counter that has one for each engine or adapter.</summary>
    protected unsafe bool Fill(nint counter, out uint count)
    {
        count = 0;
        if (counter == 0)
        {
            return false;
        }

        uint bytes = (uint)Buffer.Length;
        uint status;
        fixed (byte* start = Buffer)
        {
            status = Pdh.GetArray(counter, Pdh.FormatDouble | Pdh.NoCap100, ref bytes, out count, start);
        }

        if (status == Pdh.MoreData)
        {
            Buffer = new byte[bytes + (32 * 1024)];
            bytes = (uint)Buffer.Length;
            fixed (byte* start = Buffer)
            {
                status = Pdh.GetArray(counter, Pdh.FormatDouble | Pdh.NoCap100, ref bytes, out count, start);
            }
        }

        return status == 0;
    }

    public nint Add(string path) => _query != 0 && Pdh.AddEnglishCounter(_query, path, 0, out nint counter) == 0 ? counter : 0;

    public static double? Value(nint counter) =>
        counter != 0 && Pdh.GetValue(counter, Pdh.FormatDouble, 0, out Pdh.CounterValue value) == 0 && value.Status <= 1 ? value.Value : null;
}

/// <summary>The counters behind the overall readings and behind a game recording.</summary>
internal sealed class CounterQuery : CounterSet
{
    private readonly nint _diskIdle;
    private readonly nint _diskRead;
    private readonly nint _diskWrite;
    private readonly nint _gpu;
    private readonly nint _diskTime;
    private readonly nint _diskCount;
    private readonly nint _speed;
    private readonly nint _cardMemory;
    private nint _pagesRead;
    private nint _videoMemory;
    private nint _sharedMemory;
    private nint _appVideoMemory;
    private nint _appSharedMemory;
    private nint _processorPace;
    private nint _processorFrequency;
    private nint _diskReadTime;
    private readonly Dictionary<int, (double Percent, string Card)> _cards = [];

    public CounterQuery()
    {
        _diskIdle = Add(@"\PhysicalDisk(_Total)\% Idle Time");
        _diskRead = Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
        _diskWrite = Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
        _gpu = Add(@"\GPU Engine(*)\Utilization Percentage");
        _diskTime = Add(@"\PhysicalDisk(_Total)\Avg. Disk sec/Transfer");
        _diskCount = Add(@"\PhysicalDisk(_Total)\Disk Transfers/sec");
        _speed = Add(@"\Processor Information(_Total)\% Processor Performance");
        _cardMemory = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
    }

    public double? DiskIdle() => Value(_diskIdle);
    public double? DiskRead() => Value(_diskRead);
    public double? DiskWrite() => Value(_diskWrite);
    public double? PagesRead() => Value(_pagesRead);
    public double? ProcessorSpeed() => Value(_speed) is > 0 and var speed ? speed : null;

    /// <summary>Without a request there is no time for one.</summary>
    public double? DiskMilliseconds() => Value(_diskCount) > 0 ? Value(_diskTime) * 1000 : null;

    public long? CardMemory() => ByName(_cardMemory) is { Count: > 0 } cards ? (long)cards.Values.Sum() : null;

    public void AddGameDetails()
    {
        _pagesRead = Add(@"\Memory\Pages Input/sec");
        _videoMemory = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        _sharedMemory = Add(@"\GPU Adapter Memory(*)\Shared Usage");
        _appVideoMemory = Add(@"\GPU Process Memory(*)\Dedicated Usage");
        _appSharedMemory = Add(@"\GPU Process Memory(*)\Shared Usage");
        _processorPace = Add(@"\Processor Information(_Total)\% Processor Performance");
        _processorFrequency = Add(@"\Processor Information(_Total)\Processor Frequency");
        _diskReadTime = Add(@"\PhysicalDisk(_Total)\Avg. Disk sec/Read");
    }

    public LoadDetail Details(IReadOnlySet<int> processes, string? card)
    {
        static double? Megabytes(double? bytes) => bytes / (1 << 20);
        double? read = DiskRead();
        return new LoadDetail
        {
            VideoMemoryMegabytes = card is null ? null : Megabytes(Sum(_videoMemory, card, null)),
            SharedMemoryMegabytes = card is null ? null : Megabytes(Sum(_sharedMemory, card, null)),
            AppVideoMemoryMegabytes = card is null ? null : Megabytes(Sum(_appVideoMemory, card, processes)),
            AppSharedMemoryMegabytes = card is null ? null : Megabytes(Sum(_appSharedMemory, card, processes)),
            ProcessorMegahertz = Value(_processorPace) is > 0 and var pace && Value(_processorFrequency) is > 0 and var usual ? usual * pace / 100 : null,
            DiskReadMegabytes = Megabytes(read),
            DiskWriteMegabytes = Megabytes(DiskWrite()),
            DiskReadMilliseconds = read > 0 ? Value(_diskReadTime) * 1000 : null, // Without a read there is no time for one.
            DiskActivePercent = DiskIdle() is { } idle ? Math.Clamp(100 - idle, 0, 100) : null,
        };
    }

    public string? CardOf(IReadOnlySet<int> processes) => _cards.Where(c => processes.Contains(c.Key)).Select(c => c.Value).OrderByDescending(c => c.Percent).FirstOrDefault().Card;

    /// <summary>Adds up a counter for one graphics card, for all apps or only for some. Null when Windows has no value for them.</summary>
    private unsafe double? Sum(nint counter, string card, IReadOnlySet<int>? processes)
    {
        if (!Fill(counter, out uint count))
        {
            return null;
        }

        double? sum = null;
        fixed (byte* start = Buffer)
        {
            var items = (Pdh.CounterItem*)start;
            for (uint i = 0; i < count; i++)
            {
                ReadOnlySpan<char> name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(items[i].Name);
                if (items[i].Value.Status <= 1 && name.Contains(card, StringComparison.OrdinalIgnoreCase)
                    && (processes is null || (TryParseInstance(name.ToString(), out int process, out _) && processes.Contains(process))))
                {
                    sum = (sum ?? 0) + items[i].Value.Value;
                }
            }
        }

        return sum;
    }

    /// <summary>Overall use is the busiest single engine, because engines work side by side.</summary>
    public unsafe (double? Busiest, Dictionary<int, double> ByProcess) Gpu()
    {
        var byProcess = new Dictionary<int, double>();
        _cards.Clear();
        if (!Fill(_gpu, out uint count))
        {
            return (null, byProcess);
        }

        var byEngine = new Dictionary<string, double>();
        fixed (byte* start = Buffer)
        {
            var items = (Pdh.CounterItem*)start;
            for (uint i = 0; i < count; i++)
            {
                double value = items[i].Value.Value;
                if (items[i].Value.Status > 1 || value <= 0 || !TryParseInstance(new string(items[i].Name), out int process, out string engine))
                {
                    continue;
                }

                byEngine[engine] = byEngine.GetValueOrDefault(engine) + value;
                byProcess[process] = Math.Max(byProcess.GetValueOrDefault(process), Math.Min(100, value));
                if (value > _cards.GetValueOrDefault(process).Percent && engine.IndexOf("_phys_", StringComparison.Ordinal) is > 0 and var end)
                {
                    _cards[process] = (value, engine[..end]);
                }
            }
        }

        return (byEngine.Count == 0 ? 0 : Math.Min(100, byEngine.Values.Max()), byProcess);
    }

    /// <summary>Instance names look like "pid_1234_luid_0x0_0xD1F5_phys_0_eng_3_engtype_3D".</summary>
    internal static bool TryParseInstance(string name, out int process, out string engine)
    {
        process = 0;
        engine = "";
        if (!name.StartsWith("pid_", StringComparison.Ordinal))
        {
            return false;
        }

        int end = name.IndexOf('_', 4);
        if (end < 0 || !int.TryParse(name.AsSpan(4, end - 4), NumberStyles.None, CultureInfo.InvariantCulture, out process))
        {
            return false;
        }

        engine = name[(end + 1)..];
        return true;
    }
}
