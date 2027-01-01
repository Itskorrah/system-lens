using System.Globalization;
using System.Text.Json;
using SystemLens.Core.Devices;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Services;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Recovery;

public enum SnapshotArea { Settings, Startup, Apps, Services, Drivers, Hardware, Windows, Storage }

/// <summary>One fact of a snapshot.</summary>
/// <param name="Key">Names the same thing in every snapshot.</param>
/// <param name="Value">As people read it.</param>
/// <param name="Number">What a setting held, when SystemLens could set it again.</param>
public sealed record SnapshotItem(SnapshotArea Area, string Key, string Name, string Value, int? Number = null);

/// <summary>How this PC was set up at one moment. It describes, and holds no files, so it is not a backup.</summary>
/// <param name="Areas">What could be read. Something outside of it is unknown, and not missing.</param>
public sealed record Snapshot(long Id, DateTimeOffset At, string Name, IReadOnlyList<SnapshotArea> Areas, IReadOnlyList<SnapshotItem> Items)
{
    public const int LongestName = 60;

    public string Write() => JsonSerializer.Serialize(this);

    public static Snapshot? Read(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<Snapshot>(text) is { Name: not null, Areas: not null, Items: not null } found && found.Items.All(i => i is { Key: not null, Name: not null, Value: not null }) ? found : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>What is read for a snapshot. Null where Windows did not give it.</summary>
public sealed record SnapshotFacts
{
    public IReadOnlyList<SettingState>? Settings { get; init; }
    public IReadOnlyList<StartupEntry>? Startup { get; init; }
    public IReadOnlyList<InstalledApp>? Apps { get; init; }
    public IReadOnlyList<ServiceEntry>? Services { get; init; }
    public IReadOnlyList<DeviceInfo>? Devices { get; init; }
    public MachineProfile? Profile { get; init; }

    public Snapshot Take(string name, DateTimeOffset at)
    {
        var areas = new List<SnapshotArea>();
        var items = new List<SnapshotItem>();
        void Add<T>(SnapshotArea area, IEnumerable<T>? source, Func<T, SnapshotItem?> item)
        {
            if (source is not null)
            {
                areas.Add(area);
                items.AddRange(source.Select(item).OfType<SnapshotItem>().DistinctBy(i => i.Key, StringComparer.OrdinalIgnoreCase));
            }
        }

        Add(SnapshotArea.Settings, Settings, s => s.Current is { } current ? new SnapshotItem(SnapshotArea.Settings, s.Setting.Id, s.Setting.Name, current.Name, current.Data) : null);
        Add(SnapshotArea.Startup, Startup, e => new SnapshotItem(SnapshotArea.Startup, StartupKey(e), e.Name, e.IsEnabled ? "On" : "Off", e.IsEnabled ? 1 : 0));
        Add(SnapshotArea.Apps, Apps?.Where(a => !a.IsSystemComponent), a => new SnapshotItem(SnapshotArea.Apps, a.Kind + "|" + a.Name, a.Name, a.Version is { Length: > 0 } version ? version : "Installed"));
        Add(SnapshotArea.Services, Services, s => new SnapshotItem(SnapshotArea.Services, s.BaseName, s.DisplayName, Describe(s.Start)));
        Add(SnapshotArea.Drivers, Devices?.Where(d => d is { IsWindowsDriver: false, DriverVersion: not null }), d => new SnapshotItem(SnapshotArea.Drivers, d.Name, d.Name, d.DriverVersion!));
        if (Profile is { } p)
        {
            areas.AddRange([SnapshotArea.Hardware, SnapshotArea.Windows, SnapshotArea.Storage]);
            items.AddRange(Hardware(p));
            items.Add(new SnapshotItem(SnapshotArea.Windows, "version", "Windows", string.Create(CultureInfo.InvariantCulture, $"{p.OperatingSystem.Name} {p.OperatingSystem.DisplayVersion}, build {p.OperatingSystem.Build}.{p.OperatingSystem.Revision}")));
            items.AddRange(p.Volumes.Where(v => !v.IsRemovable).Select(v => new SnapshotItem(SnapshotArea.Storage, v.Root, v.DisplayName, $"{Format.Bytes(v.FreeBytes)} free of {Format.Bytes(v.TotalBytes)}")));
        }

        return new Snapshot(0, at, name.Trim() is { Length: > 0 } given ? given[..Math.Min(given.Length, Snapshot.LongestName)] : "Snapshot", areas, items);
    }

    public static string StartupKey(StartupEntry entry) => entry.Source + "|" + entry.Name;

    private static IEnumerable<SnapshotItem> Hardware(MachineProfile p)
    {
        static SnapshotItem Item(string key, string name, string value) => new(SnapshotArea.Hardware, key, name, value);
        if (p.Processor is { } cpu)
        {
            yield return Item("processor", "Processor", cpu.Name);
        }

        yield return Item("memory", "Memory", string.Join(" + ", p.MemoryModules.Select(m => Format.Bytes(m.CapacityBytes))) is { Length: > 0 } modules ? modules : Format.Bytes(p.TotalMemoryBytes));
        foreach ((GraphicsAdapter card, int i) in p.Graphics.Select((g, i) => (g, i)))
        {
            yield return Item("graphics" + i, "Graphics", card.Name);
        }

        foreach (PhysicalDrive drive in p.Drives)
        {
            yield return Item("drive|" + drive.Model, "Drive", $"{drive.Model}, {Format.Bytes(drive.SizeBytes)}");
        }

        if (p.Motherboard is { } board)
        {
            yield return Item("board", "Motherboard", board);
        }

        if (p.Firmware is { } firmware)
        {
            yield return Item("firmware", "Firmware", firmware);
        }
    }

    private static string Describe(ServiceStart start) => start switch
    {
        ServiceStart.Automatic => "Starts with Windows",
        ServiceStart.AutomaticLater => "Starts with Windows, a little later",
        ServiceStart.WhenNeeded => "Starts when needed",
        ServiceStart.Disabled => "Switched off",
        _ => "Not known",
    };
}

public enum DifferenceKind { Changed, Added, Gone }

/// <summary>One fact that is no longer as it was.</summary>
/// <param name="CanPutBack">SystemLens can set it again, after the usual review.</param>
/// <param name="WhyNot">Why it cannot, and what to do instead.</param>
public sealed record SnapshotDifference(SnapshotArea Area, string Key, string Name, DifferenceKind Kind, string Then, string Now, int? Number, bool CanPutBack, string? WhyNot)
{
    public override string ToString() => $"{Name}, {Then} then, {Now} now";
}

/// <param name="Unknown">What only one of the two holds, so nothing can be said about it.</param>
public sealed record SnapshotComparison(IReadOnlyList<SnapshotDifference> Differences, IReadOnlyList<SnapshotArea> Unknown, int Same)
{
    public static SnapshotComparison Of(Snapshot then, Snapshot now)
    {
        SnapshotArea[] both = [.. then.Areas.Intersect(now.Areas)];
        var differences = new List<SnapshotDifference>();
        int same = 0;
        foreach (SnapshotArea area in both)
        {
            Dictionary<string, SnapshotItem> before = Items(then, area), after = Items(now, area);
            foreach ((string key, SnapshotItem was) in before)
            {
                if (!after.TryGetValue(key, out SnapshotItem? item))
                {
                    // A setting that cannot be read today is unknown, and not gone.
                    if (area != SnapshotArea.Settings)
                    {
                        differences.Add(Make(area, was, DifferenceKind.Gone, was.Value, "Not here"));
                    }
                }
                else if (item.Value == was.Value && item.Number == was.Number)
                {
                    same++;
                }
                else
                {
                    differences.Add(Make(area, was, DifferenceKind.Changed, was.Value, item.Value));
                }
            }

            if (area != SnapshotArea.Settings)
            {
                differences.AddRange(after.Where(a => !before.ContainsKey(a.Key)).Select(a => Make(area, a.Value, DifferenceKind.Added, "Not here", a.Value.Value)));
            }
        }

        return new SnapshotComparison(
            [.. differences.OrderByDescending(d => d.CanPutBack).ThenBy(d => d.Area).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)],
            [.. then.Areas.Union(now.Areas).Except(both)],
            same);
    }

    private static Dictionary<string, SnapshotItem> Items(Snapshot snapshot, SnapshotArea area) =>
        snapshot.Items.Where(i => i.Area == area).DistinctBy(i => i.Key, StringComparer.OrdinalIgnoreCase).ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);

    private static SnapshotDifference Make(SnapshotArea area, SnapshotItem item, DifferenceKind kind, string then, string now)
    {
        bool can = kind == DifferenceKind.Changed && item.Number is not null && (area is SnapshotArea.Settings or SnapshotArea.Startup);
        string? why = can ? null : area switch
        {
            SnapshotArea.Startup => "The app itself adds or removes this entry. Use its own settings.",
            SnapshotArea.Apps => kind == DifferenceKind.Gone ? "Install it again under Apps, or from its publisher. Its settings are not part of a snapshot." : kind == DifferenceKind.Added ? "Uninstall it under Apps if you do not want it." : "An older version is best taken from the publisher.",
            SnapshotArea.Services => "SystemLens does not change how services start. Use the Services program of Windows.",
            SnapshotArea.Drivers => "Device Manager can go back to the driver before. Open the device and look for Roll Back Driver.",
            SnapshotArea.Windows => "Windows keeps the version before for a short time, under Settings, System, Recovery.",
            SnapshotArea.Hardware => "This is a part of the PC and not a setting.",
            SnapshotArea.Storage => "Free space changes all the time. Storage shows what uses it.",
            _ => "It cannot be set from here.",
        };
        return new SnapshotDifference(area, item.Key, item.Name, kind, then, now, item.Number, can, why);
    }
}
