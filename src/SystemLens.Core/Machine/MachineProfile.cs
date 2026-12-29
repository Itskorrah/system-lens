namespace SystemLens.Core.Machine;

/// <summary>Slow-changing facts about the PC. Null means Windows did not report the value.</summary>
public sealed record MachineProfile
{
    public required OperatingSystemInfo OperatingSystem { get; init; }
    public ProcessorInfo? Processor { get; init; }
    public IReadOnlyList<MemoryModule> MemoryModules { get; init; } = [];
    public int? MemorySlots { get; init; }
    public long TotalMemoryBytes { get; init; }
    public IReadOnlyList<GraphicsAdapter> Graphics { get; init; } = [];
    public IReadOnlyList<DisplayInfo> Displays { get; init; } = [];
    public IReadOnlyList<PhysicalDrive> Drives { get; init; } = [];
    public IReadOnlyList<VolumeInfo> Volumes { get; init; } = [];
    public string? Motherboard { get; init; }
    public string? Firmware { get; init; }
    public string? SystemModel { get; init; }
    public BatteryInfo? Battery { get; init; }

    /// <summary>Sections that could not be read, with the reason. Shown to the user instead of silently omitted.</summary>
    public IReadOnlyList<string> Unavailable { get; init; } = [];
}

public sealed record OperatingSystemInfo(string Name, string DisplayVersion, int Build, int Revision, string Architecture, DateTimeOffset? InstalledAt, DateTimeOffset BootedAt);

public sealed record ProcessorInfo(string Name, int Cores, int LogicalProcessors, int? BaseMegahertz)
{
    public long? SecondCacheBytes { get; init; }
    public long? ThirdCacheBytes { get; init; }

    /// <summary>It can run virtual machines and is allowed to.</summary>
    public bool? IsVirtualizationOn { get; init; }
}

public sealed record MemoryModule(string Slot, long CapacityBytes, int? RatedMegatransfers, int? ConfiguredMegatransfers, string? Manufacturer);

public sealed record GraphicsAdapter(string Name, long? DedicatedMemoryBytes, string? DriverVersion, DateTimeOffset? DriverDate);

public sealed record DisplayInfo(string Name, int Width, int Height, int RefreshHertz, int HighestRefreshHertzAtResolution, bool IsPrimary);

public enum DriveMedia { Unknown, HardDisk, SolidState }

public enum DriveHealth { Unknown, Healthy, Warning, Unhealthy }

public sealed record PhysicalDrive(string Model, DriveMedia Media, string Bus, long SizeBytes, DriveHealth Health, string Id = "")
{
    /// <summary>As Windows counts the drives, from 0.</summary>
    public int? Number { get; init; }
}

public sealed record VolumeInfo(string Root, string Label, string FileSystem, long TotalBytes, long FreeBytes, bool IsSystem)
{
    public bool IsRemovable { get; init; }

    /// <summary>What to call the drive everywhere. Many drives have no label, the Windows drive among them.</summary>
    public string DisplayName => (Label.Length > 0 ? Label : IsSystem ? "Windows" : IsRemovable ? "Removable drive" : "Drive") + $" ({Root.TrimEnd('\\')})";
    public long UsedBytes => TotalBytes - FreeBytes;
    public double FreePercent => TotalBytes > 0 ? 100.0 * FreeBytes / TotalBytes : 0;
}

public sealed record BatteryInfo(int? ChargePercent, bool OnMains, long? DesignCapacityMilliwattHours, long? FullCapacityMilliwattHours)
{
    public double? HealthPercent => DesignCapacityMilliwattHours is > 0 && FullCapacityMilliwattHours is > 0
        ? 100.0 * FullCapacityMilliwattHours / DesignCapacityMilliwattHours
        : null;
}

public enum StabilityKind { UnexpectedShutdown, SystemCrash, AppCrash, AppHang }

public sealed record StabilityEvent(DateTimeOffset At, StabilityKind Kind, string? AppName, string? Detail)
{
    /// <summary>Where the program is, to find the app it belongs to. Not shown, because it can hold a user name.</summary>
    public string? AppPath { get; init; }
}

public enum StartupSource { UserRegistry, MachineRegistry, MachineRegistry32, UserFolder, MachineFolder }

/// <param name="ApprovalValue">Exact bytes of the Windows on/off record, or null when Windows has none for this entry.</param>
public sealed record StartupEntry(string Name, string Command, string? ExecutablePath, string? Publisher, StartupSource Source, byte[]? ApprovalValue)
{
    public bool IsEnabled => StartupApproval.IsEnabled(ApprovalValue);
    public bool RequiresAdmin => Source is StartupSource.MachineRegistry or StartupSource.MachineRegistry32 or StartupSource.MachineFolder;
    public bool? TargetExists { get; init; }
}

/// <summary>
/// The 12-byte value Task Manager and Settings use to switch a startup entry off without deleting it.
/// The format is undocumented. The lowest bit of the first byte is set when the entry is off, and the
/// last eight bytes hold the time it was switched off.
/// </summary>
public static class StartupApproval
{
    public const int Length = 12;

    public static bool IsEnabled(byte[]? value) => value is not { Length: > 0 } || (value[0] & 1) == 0;

    public static byte[] Enabled() => [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static byte[] Disabled(DateTimeOffset at)
    {
        byte[] value = [3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        BitConverter.TryWriteBytes(value.AsSpan(4), at.ToFileTime());
        return value;
    }
}

public enum AppKind { Desktop, Store }

public sealed record InstalledApp(string Id, string Name, string? Publisher, string? Version, long? SizeBytes, DateOnly? InstalledOn, AppKind Kind, string? InstallLocation, bool IsSystemComponent)
{
    /// <summary>The moment, where Windows keeps more than a date. That is only so for Store apps, and an update replaces it.</summary>
    public DateTimeOffset? InstalledAt { get; init; }

    /// <summary>
    /// Names the entry that uninstalls it: the family name of a Store app, or for a desktop app "machine", "machine32" or "user",
    /// a backslash and the name of its registry key. Null when unknown.
    /// </summary>
    public string? Entry { get; init; }
}
