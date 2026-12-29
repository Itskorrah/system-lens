namespace SystemLens.Core.Gaming;

/// <summary>Why the graphics card ran slower than it could. Only the maker's own library says so.</summary>
[Flags]
public enum Slowdown
{
    None = 0,

    /// <summary>It reached the power it may draw. That is usual for a card at full load.</summary>
    Power = 1,
    Heat = 2,

    /// <summary>It reached the current that its parts may carry.</summary>
    Current = 4,
    Other = 8,
}

/// <summary>What else was read in one second of a recording. Null always means that there was no reading, never zero.</summary>
public sealed record LoadDetail
{
    // The graphics card that the app uses.
    public double? GraphicsMegahertz { get; init; }
    public double? GraphicsMemoryMegahertz { get; init; }
    public double? Temperature { get; init; }

    /// <summary>The hottest place of the chip.</summary>
    public double? HotSpot { get; init; }
    public double? MemoryTemperature { get; init; }
    public double? FanRpm { get; init; }
    public double? FanPercent { get; init; }
    public double? Watts { get; init; }

    /// <summary>Share of the power that the card may draw.</summary>
    public double? PowerPercent { get; init; }
    public Slowdown? Slowdown { get; init; }
    public double? VideoMemoryMegabytes { get; init; }

    /// <summary>Main memory that the graphics card uses because it needs it or because its own is full.</summary>
    public double? SharedMemoryMegabytes { get; init; }
    public double? AppVideoMemoryMegabytes { get; init; }
    public double? AppSharedMemoryMegabytes { get; init; }

    // The processor.
    public double? AppProcessorPercent { get; init; }
    public double? ProcessorMegahertz { get; init; }
    public double? BusiestCorePercent { get; init; }

    /// <summary>How many logical processors were at least 90% busy.</summary>
    public int? BusyCores { get; init; }
    public double? SecondThreadPercent { get; init; }

    // Memory, drives and network.
    public double? AppMemoryMegabytes { get; init; }
    public double? AvailableMegabytes { get; init; }
    public double? CommitPercent { get; init; }
    public double? DiskActivePercent { get; init; }
    public double? DiskReadMegabytes { get; init; }
    public double? DiskWriteMegabytes { get; init; }

    /// <summary>How long one read took on average.</summary>
    public double? DiskReadMilliseconds { get; init; }
    public double? AppDiskMegabytes { get; init; }
    public double? ReceivedKilobytes { get; init; }
    public double? SentKilobytes { get; init; }

    /// <summary>With no more digits than matter, which halves the size in the history file.</summary>
    internal LoadDetail Rounded()
    {
        static double? To(double? value, int digits) => value is { } v ? Math.Round(v, digits) : null;
        return this with
        {
            GraphicsMegahertz = To(GraphicsMegahertz, 0),
            GraphicsMemoryMegahertz = To(GraphicsMemoryMegahertz, 0),
            Temperature = To(Temperature, 0),
            HotSpot = To(HotSpot, 0),
            MemoryTemperature = To(MemoryTemperature, 0),
            FanRpm = To(FanRpm, 0),
            FanPercent = To(FanPercent, 0),
            Watts = To(Watts, 0),
            PowerPercent = To(PowerPercent, 0),
            VideoMemoryMegabytes = To(VideoMemoryMegabytes, 0),
            SharedMemoryMegabytes = To(SharedMemoryMegabytes, 0),
            AppVideoMemoryMegabytes = To(AppVideoMemoryMegabytes, 0),
            AppSharedMemoryMegabytes = To(AppSharedMemoryMegabytes, 0),
            AppProcessorPercent = To(AppProcessorPercent, 1),
            ProcessorMegahertz = To(ProcessorMegahertz, 0),
            BusiestCorePercent = To(BusiestCorePercent, 0),
            SecondThreadPercent = To(SecondThreadPercent, 0),
            AppMemoryMegabytes = To(AppMemoryMegabytes, 0),
            AvailableMegabytes = To(AvailableMegabytes, 0),
            CommitPercent = To(CommitPercent, 0),
            DiskActivePercent = To(DiskActivePercent, 0),
            DiskReadMegabytes = To(DiskReadMegabytes, 1),
            DiskWriteMegabytes = To(DiskWriteMegabytes, 1),
            DiskReadMilliseconds = To(DiskReadMilliseconds, 1),
            AppDiskMegabytes = To(AppDiskMegabytes, 1),
            ReceivedKilobytes = To(ReceivedKilobytes, 0),
            SentKilobytes = To(SentKilobytes, 0),
        };
    }
}

/// <summary>What the PC gives its power to, as Windows reports it.</summary>
public enum PowerMode { BatterySaver, BetterBattery, Balanced, HighPerformance, BestPerformance, GameMode, MixedReality }

/// <summary>How the PC and the game were set up during a session. Null means that it could not be read.</summary>
public sealed record SessionContext
{
    public int? WindowWidth { get; init; }
    public int? WindowHeight { get; init; }
    public int? DisplayWidth { get; init; }
    public int? DisplayHeight { get; init; }

    /// <summary>The window covers the whole display.</summary>
    public bool? FillsScreen { get; init; }
    public bool? Hdr { get; init; }
    public string? GraphicsCard { get; init; }
    public string? DriverVersion { get; init; }

    /// <summary>From the program file of the game. Many games never change it.</summary>
    public string? GameVersion { get; init; }

    /// <summary>The number that the launcher gives to this state of the game. It changes with every update.</summary>
    public string? GameBuild { get; init; }

    /// <summary>Such as "25H2 (26200.1234)".</summary>
    public string? Windows { get; init; }
    public PowerMode? PowerMode { get; init; }
    public bool? OnMains { get; init; }
    public int? BatteryAtStart { get; init; }
    public int? BatteryAtEnd { get; init; }

    /// <summary>Whether Game Mode is on in Windows Settings.</summary>
    public bool? GameMode { get; init; }

    /// <summary>The average load of each logical processor.</summary>
    public IReadOnlyList<double>? Cores { get; init; }

    /// <summary>The average load of the game's busiest threads over the whole session, busiest first.</summary>
    public IReadOnlyList<double>? Threads { get; init; }
}
