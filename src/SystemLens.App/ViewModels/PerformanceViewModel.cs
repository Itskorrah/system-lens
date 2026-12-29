using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Connection;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.ViewModels;

/// <summary>One line in a list of facts. It stays the same object, so that a list can change every second without being drawn anew.</summary>
public sealed partial class LiveFact(string label) : ObservableObject
{
    public string Label { get; } = label;

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    public override string ToString() => $"{Label}: {Value}";

    /// <summary>What has no value is left out, and never shown as zero.</summary>
    public static void Fill(ObservableCollection<LiveFact> into, IEnumerable<(string Label, string? Value)> facts)
    {
        (string Label, string? Value)[] known = [.. facts.Where(f => !string.IsNullOrEmpty(f.Value))];
        if (!known.Select(f => f.Label).SequenceEqual(into.Select(f => f.Label)))
        {
            into.Clear();
            foreach ((string label, _) in known)
            {
                into.Add(new LiveFact(label));
            }
        }

        for (int i = 0; i < known.Length; i++)
        {
            into[i].Value = known[i].Value!;
        }
    }
}

public sealed partial class PartChart(string label) : ObservableObject
{
    public string Label { get; } = label;

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    public partial ChartData? Chart { get; set; }
}

/// <summary>The processor, the memory, or one drive, adapter or graphics card.</summary>
public sealed partial class PerformancePart(string id, string title, string topicId) : ObservableObject
{
    /// <summary>What a screen reader calls it.</summary>
    public override string ToString() => $"{Title}, {Value}";

    public string Id { get; } = id;
    public string TopicId { get; } = topicId;

    [ObservableProperty]
    public partial string Title { get; set; } = title;

    [ObservableProperty]
    public partial string? Device { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; } = "";

    /// <summary>The first chart is the large one, and the small one in the list.</summary>
    public PartChart Main { get; init; } = new("");
    public ObservableCollection<PartChart> More { get; } = [];
    public ObservableCollection<PartChart> Cores { get; } = [];
    public ObservableCollection<LiveFact> Facts { get; } = [];

    internal PartChart Chart(string label)
    {
        PartChart? chart = More.FirstOrDefault(c => c.Label == label);
        if (chart is null)
        {
            More.Add(chart = new PartChart(label));
        }

        return chart;
    }
}

/// <summary>Every part of the PC by itself. It is read only while somebody looks.</summary>
public sealed partial class PerformanceViewModel(AppServices services, SystemState state) : ObservableObject
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    private readonly List<PerformanceReading> _readings = [];
    private bool _isReading;

    public ObservableCollection<PerformancePart> Parts { get; } = [];

    [ObservableProperty]
    public partial PerformancePart? Selected { get; set; }

    /// <summary>Set when a reading failed, so that old numbers are never taken for new ones.</summary>
    [ObservableProperty]
    public partial string? Failure { get; private set; }

    /// <summary>What to select once it is known.</summary>
    private string? _wanted;

    public void Open(string kind)
    {
        _wanted = kind;
        SelectWanted();
    }

    private void SelectWanted()
    {
        if (_wanted is { } kind && Parts.Count > 0)
        {
            Selected = Parts.FirstOrDefault(p => p.Id.StartsWith(kind, StringComparison.Ordinal)) ?? Selected;
            _wanted = null;
        }
    }

    public async Task ReadAsync()
    {
        if (_isReading)
        {
            return; // The next second asks again.
        }

        _isReading = true;
        try
        {
            bool isFirst = _readings.Count == 0;
            (IReadOnlyList<PerformanceReading> before, PerformanceReading now) = await Task.Run(() => (isFirst ? services.Performance.Value.Before() : [], services.Performance.Value.Read()));
            _readings.AddRange(before);
            _readings.Add(now);
            _readings.RemoveAll(r => r.At < now.At - Window - TimeSpan.FromSeconds(5));
            Failure = null;
            Show(now);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Failure = "These readings stopped. " + ex.Message;
        }
        finally
        {
            _isReading = false;
        }
    }

    private void Show(PerformanceReading now)
    {
        MachineProfile? profile = state.Profile;
        IReadOnlyList<SystemSample> samples = services.Monitor.Samples.Snapshot();
        SystemSample? sample = samples.Count > 0 ? samples[^1] : null;
        var parts = new List<PerformancePart> { Processor(now, samples, sample, profile), Memory(now, samples, sample, profile) };
        parts.AddRange(now.Drives.Select(d => Drive(now, d, profile)));
        parts.AddRange(now.Adapters.Select(a => Adapter(now, a)));
        parts.AddRange(now.Cards.Select((c, i) => Card(now, c, now.Cards.Count > 1 ? " " + (i + 1).ToString(CultureInfo.CurrentCulture) : "", profile)));
        for (int i = 0; i < parts.Count; i++)
        {
            int at = Parts.IndexOf(parts[i]);
            if (at < 0)
            {
                Parts.Insert(i, parts[i]);
            }
            else if (at != i)
            {
                Parts.Move(at, i);
            }
        }

        while (Parts.Count > parts.Count)
        {
            Parts.RemoveAt(Parts.Count - 1); // Unplugged or switched off.
        }

        SelectWanted();
        Selected ??= Parts[0];
    }

    private PerformancePart Part(string id, string title, string topic, string main) => Parts.FirstOrDefault(p => p.Id == id) ?? new PerformancePart(id, title, topic) { Main = new PartChart(main) };

    private PerformancePart Processor(PerformanceReading now, IReadOnlyList<SystemSample> samples, SystemSample? sample, MachineProfile? profile)
    {
        PerformancePart part = Part("processor", "Processor", "cpu", "In use, of all processor threads");
        ProcessorInfo? processor = profile?.Processor;
        part.Device = processor?.Name;
        part.Main.Chart = Line(samples, s => s.CpuPercent);
        part.Main.Value = Percent(sample?.CpuPercent);
        part.Value = Join(Percent(sample?.CpuPercent), Gigahertz(now.Megahertz));
        while (part.Cores.Count > now.Cores.Count && now.Cores.Count > 0)
        {
            part.Cores.RemoveAt(part.Cores.Count - 1);
        }

        for (int i = 0; i < now.Cores.Count; i++)
        {
            if (part.Cores.Count == i)
            {
                part.Cores.Add(new PartChart("Thread " + (i + 1).ToString(CultureInfo.CurrentCulture)));
            }

            int core = i;
            part.Cores[i].Value = Format.Percent(now.Cores[i]);
            part.Cores[i].Chart = Line(now.At, r => core < r.Cores.Count ? r.Cores[core] : null, 100, ValueKind.Percent);
        }

        LiveFact.Fill(part.Facts,
        [
            ("Speed now", Gigahertz(now.Megahertz)),
            ("Base speed", Gigahertz(processor?.BaseMegahertz)),
            ("Cores", processor is null ? null : Format.Count(processor.Cores)),
            ("Processor threads", processor is null ? null : Format.Count(processor.LogicalProcessors)),
            ("Processes", Count(now.Processes)),
            ("Threads of programs", Count(now.Threads)),
            ("Handles", Count(now.Handles)),
            ("On for", profile is null ? null : Format.Duration(DateTimeOffset.Now - profile.OperatingSystem.BootedAt)),
            ("Virtualization", processor?.IsVirtualizationOn switch { true => "On", false => "Off", null => null }),
            ("Level 2 cache", Bytes(processor?.SecondCacheBytes)),
            ("Level 3 cache", Bytes(processor?.ThirdCacheBytes)),
        ]);
        return part;
    }

    private PerformancePart Memory(PerformanceReading now, IReadOnlyList<SystemSample> samples, SystemSample? sample, MachineProfile? profile)
    {
        PerformancePart part = Part("memory", "Memory", "memory", "In use");
        if (sample is null)
        {
            return part;
        }

        MemoryReading memory = sample.Memory;
        MemoryModule[] modules = [.. profile?.MemoryModules ?? []];
        long installed = modules.Sum(m => m.CapacityBytes);
        part.Device = modules.Length == 0 ? null : string.Join(", ", modules.GroupBy(m => m.CapacityBytes).Select(g => $"{Format.Count(g.Count())} × {Format.Bytes(g.Key)}"));
        part.Main.Chart = Line(samples, s => s.Memory.InUsePercent);
        part.Main.Value = Format.Percent(memory.InUsePercent);
        part.Value = $"{Format.Bytes(memory.InUseBytes)} of {Format.Bytes(memory.TotalBytes)}";
        LiveFact.Fill(part.Facts,
        [
            ("In use", Format.Bytes(memory.InUseBytes)),
            ("Available", Format.Bytes(memory.AvailableBytes)),
            ("Promised to programs", $"{Format.Bytes(memory.CommittedBytes)} of {Format.Bytes(memory.CommitLimitBytes)}"),
            ("Kept for quick reopening", Format.Bytes(memory.CachedBytes)),
            ("Packed together", Bytes(services.Monitor.Processes.FirstOrDefault(p => p.Name == "Memory Compression")?.PrivateWorkingSetBytes)),
            ("Windows, can be moved to disk", Bytes(now.PagedPoolBytes)),
            ("Windows, always in memory", Bytes(now.NonpagedPoolBytes)),
            ("Speed", modules.Select(m => m.ConfiguredMegatransfers).Max() is { } speed ? Format.Count(speed) + " MT/s" : null),
            ("Slots in use", profile?.MemorySlots is { } slots && modules.Length > 0 ? $"{Format.Count(modules.Length)} of {Format.Count(slots)}" : null),
            ("Kept by the hardware", installed > memory.TotalBytes ? Format.Bytes(installed - memory.TotalBytes) : null),
        ]);
        return part;
    }

    private PerformancePart Drive(PerformanceReading now, DriveLoad drive, MachineProfile? profile)
    {
        PerformancePart part = Part("drive" + drive.Number, "", "disk-activity", "Time it was busy");
        PhysicalDrive? known = profile?.Drives.FirstOrDefault(d => d.Number == drive.Number);
        VolumeInfo[] volumes = [.. profile?.Volumes.Where(v => drive.Letters.Contains(v.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) ?? []];
        part.Title = drive.Letters.Length > 0 ? "Disk " + drive.Letters : "Disk " + drive.Number.ToString(CultureInfo.CurrentCulture);
        part.Device = known?.Model;
        DriveLoad? Of(PerformanceReading r) => r.Drives.FirstOrDefault(d => d.Number == drive.Number);
        part.Main.Chart = Line(now.At, r => Of(r)?.ActivePercent, 100, ValueKind.Percent);
        part.Main.Value = part.Value = Percent(drive.ActivePercent);
        Set(part.Chart("Reading"), now.At, drive.ReadBytesPerSecond, r => Of(r)?.ReadBytesPerSecond);
        Set(part.Chart("Writing"), now.At, drive.WriteBytesPerSecond, r => Of(r)?.WriteBytesPerSecond);
        LiveFact.Fill(part.Facts,
        [
            ("Average answer time", now.Drives.Count == 0 ? null : drive.Milliseconds is { } ms ? ms.ToString(ms < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " ms" : "Nothing to do"),
            ("Kind", known is null ? null : Join(known.Media switch { DriveMedia.SolidState => "Solid state", DriveMedia.HardDisk => "Hard disk", _ => null }, known.Bus)),
            ("Size", Bytes(known?.SizeBytes)),
            ("Free", volumes.Length == 0 ? null : Format.Bytes(volumes.Sum(v => v.FreeBytes))),
            ("Windows is on it", volumes.Length == 0 ? null : volumes.Any(v => v.IsSystem) ? "Yes" : "No"),
            ("Health", known?.Health switch { DriveHealth.Healthy => "Healthy", DriveHealth.Warning => "Warning", DriveHealth.Unhealthy => "Unhealthy", _ => null }),
        ]);
        return part;
    }

    private PerformancePart Adapter(PerformanceReading now, AdapterLoad adapter)
    {
        PerformancePart part = Part("adapter" + adapter.Id, adapter.Name, "network-activity", "Receiving");
        part.Device = adapter.Device;
        AdapterLoad? Of(PerformanceReading r) => r.Adapters.FirstOrDefault(a => a.Id == adapter.Id);
        Set(part.Main, now.At, adapter.ReceivedBytesPerSecond, r => Of(r)?.ReceivedBytesPerSecond);
        Set(part.Chart("Sending"), now.At, adapter.SentBytesPerSecond, r => Of(r)?.SentBytesPerSecond);
        part.Value = Rate(adapter.ReceivedBytesPerSecond + adapter.SentBytesPerSecond);
        LiveFact.Fill(part.Facts,
        [
            ("Kind", adapter.Kind switch { AdapterKind.Ethernet => "Cable", AdapterKind.WiFi => "Wi-Fi", AdapterKind.Mobile => "Mobile network", _ => "Another kind" }),
            ("Speed of the link", adapter.BitsPerSecond is { } bits ? ConnectionReport.Speed(bits) : null),
            ("Address", string.Join(Environment.NewLine, adapter.Addresses.Take(3))),
        ]);
        return part;
    }

    private PerformancePart Card(PerformanceReading now, CardLoad card, string number, MachineProfile? profile)
    {
        PerformancePart part = Part("card" + card.Id, "", "gpu", "Busiest engine");
        GraphicsAdapter? known = profile?.Graphics.FirstOrDefault(g => g.Name == card.Name);
        part.Title = "Graphics" + number;
        part.Device = card.Name;
        CardLoad? Of(PerformanceReading r) => r.Cards.FirstOrDefault(c => c.Id == card.Id);
        part.Main.Chart = Line(now.At, r => Of(r)?.BusyPercent, 100, ValueKind.Percent);
        part.Main.Value = Format.Percent(card.BusyPercent);
        part.Value = Join(Format.Percent(card.BusyPercent), Degrees(card.Temperature));

        // Many cards list engines that never do anything. One that was busy once stays, so that nothing jumps.
        foreach (string engine in card.Engines.Where(e => EngineNames.IsUsual(e.Key) || e.Value >= 1 || part.More.Any(m => m.Label == EngineNames.Of(e.Key))).Select(e => e.Key).OrderByDescending(EngineNames.IsUsual).ThenBy(e => e, StringComparer.Ordinal))
        {
            PartChart chart = part.Chart(EngineNames.Of(engine));
            chart.Value = Format.Percent(card.Engines[engine]);
            chart.Chart = Line(now.At, r => Of(r)?.Engines.TryGetValue(engine, out double busy) == true ? busy : null, 100, ValueKind.Percent);
        }

        LiveFact.Fill(part.Facts,
        [
            ("Its own memory in use", card.DedicatedBytes is not { } own ? null : known?.DedicatedMemoryBytes is { } all ? $"{Format.Bytes(own)} of {Format.Bytes(all)}" : Format.Bytes(own)),
            ("Main memory in use", Bytes(card.SharedBytes)),
            ("Temperature", Degrees(card.Temperature)),
            ("Speed", card.Megahertz is { } mhz ? Format.Count((long)mhz) + " MHz" : null),
            ("Speed of its memory", card.MemoryMegahertz is { } memory ? Format.Count((long)memory) + " MHz" : null),
            ("Power", card.Watts is { } watts ? Format.Count((long)Math.Round(watts)) + " W" : null),
            ("Fan", card.FanRpm is { } fan ? Format.Count((long)fan) + " turns a minute" : null),
            ("Driver", known?.DriverVersion),
            ("Driver from", known?.DriverDate?.LocalDateTime.ToString("d", CultureInfo.CurrentCulture)),
        ]);
        return part;
    }

    private void Set(PartChart chart, DateTimeOffset at, double? value, Func<PerformanceReading, double?> read)
    {
        chart.Value = Rate(value);
        chart.Chart = Line(at, read, null, ValueKind.Rate);
    }

    private ChartData Line(DateTimeOffset at, Func<PerformanceReading, double?> read, double? maximum, ValueKind kind) =>
        new([.. _readings.Where(r => r.At >= at - Window).Select(r => new ChartPoint(r.At, read(r)))], at - Window, at, TimeSpan.FromSeconds(5), maximum, kind);

    private static ChartData? Line(IReadOnlyList<SystemSample> samples, Func<SystemSample, double?> read)
    {
        if (samples.Count == 0)
        {
            return null;
        }

        DateTimeOffset at = samples[^1].At;
        return new([.. samples.Where(s => s.At >= at - Window).Select(s => new ChartPoint(s.At, read(s)))], at - Window, at, TimeSpan.FromSeconds(12), 100, ValueKind.Percent);
    }

    private static string Percent(double? value) => value is { } v ? Format.Percent(v) : "Not known yet";
    private static string Rate(double? value) => value is { } v ? Format.Rate(v) : "Not known yet";
    private static string? Bytes(long? value) => value is { } v ? Format.Bytes(v) : null;
    private static string? Count(int? value) => value is { } v ? Format.Count(v) : null;
    private static string? Degrees(double? value) => value is { } v ? v.ToString("0", CultureInfo.CurrentCulture) + " °C" : null;
    private static string? Gigahertz(double? megahertz) => megahertz is { } v ? (v / 1000).ToString("0.00", CultureInfo.CurrentCulture) + " GHz" : null;
    private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrEmpty(p)));
}
