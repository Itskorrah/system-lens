using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Changes;

/// <summary>What one source gave. A source that could not be read has no items, which is not the same as an empty list.</summary>
/// <param name="Since">The oldest moment that the source still covers. Null when it keeps only the latest change of each thing.</param>
/// <param name="Problem">Why it could not be read, or null.</param>
public sealed record Reading<T>(IReadOnlyList<T>? Items, DateTimeOffset? Since = null, string? Problem = null)
{
    public IReadOnlyList<T> OrEmpty => Items ?? [];

    /// <summary>The user turned it off, so it stands still.</summary>
    public bool IsOff { get; init; }
}

public static class Reading
{
    public static Reading<T> Missing<T>(string problem) => new(null, null, problem);

    public static Reading<T> Off<T>(IReadOnlyList<T>? earlier, DateTimeOffset? since, string problem) => new(earlier, since, problem) { IsOff = true };
}

/// <param name="FromStore">The Microsoft Store delivered it. Its title is then a product ID and a package name.</param>
public sealed record UpdateRecord(DateTimeOffset At, string Title, bool FromStore);

public enum InstallerAct { Installed, Removed, Patched }

/// <summary>One finished job of Windows Installer, the service behind .msi files.</summary>
public sealed record InstallerRecord(DateTimeOffset At, InstallerAct Act, string Name, string? Version);

/// <summary>A device with a driver that did not come with Windows.</summary>
/// <param name="Package">The name Windows gave the driver package, such as "oem12.inf".</param>
/// <param name="FirstInstalledAt">When the device was set up here for the first time.</param>
public sealed record DriverRecord(string Device, string Package, string? Version, DateTimeOffset InstalledAt, DateTimeOffset? FirstInstalledAt);

/// <param name="BySoftware">False when Windows took the time from the hardware clock, as it does after sleep.</param>
public sealed record ClockRecord(DateTimeOffset Before, DateTimeOffset After, bool BySoftware);

/// <summary>What Windows itself recorded.</summary>
public sealed record WindowsRecords
{
    public required Reading<UpdateRecord> Updates { get; init; }
    public required Reading<InstallerRecord> Installers { get; init; }
    public required Reading<InstalledApp> Apps { get; init; }
    public required Reading<DriverRecord> Drivers { get; init; }
    public required Reading<ClockRecord> Clock { get; init; }
    public required Reading<StabilityEvent> AppFailures { get; init; }
    public required Reading<StabilityEvent> Shutdowns { get; init; }

    /// <summary>When this Windows was installed, or last upgraded to a new version.</summary>
    public DateTimeOffset? WindowsSetUpAt { get; init; }
}

/// <summary>What SystemLens itself recorded.</summary>
public sealed record OwnRecords
{
    public required Reading<ActionRun> Runs { get; init; }
    public required Reading<MinuteRecord> Minutes { get; init; }
    public required Reading<NoticedChange> Noticed { get; init; }
}
