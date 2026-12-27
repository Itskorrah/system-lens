using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Services;

/// <summary>Slow facts shared by several pages, loaded once and refreshed on request. Lives on the interface thread.</summary>
public sealed class SystemState(AppServices services)
{
    public event EventHandler? Changed;

    public MachineProfile? Profile { get; private set; }
    public IReadOnlyList<StabilityEvent>? Stability { get; private set; }
    public IReadOnlyList<StartupEntry> Startup { get; private set; } = [];
    public bool RestartPending { get; private set; }
    public DateTimeOffset? LoadedAt { get; private set; }
    public ScanResult? LastScan { get; private set; }

    public async Task RefreshAsync()
    {
        Task<MachineProfile> profile = Task.Run(services.Machine.ReadProfile);
        Task<IReadOnlyList<StabilityEvent>?> stability = Task.Run(services.Machine.ReadStability);
        Task<(IReadOnlyList<StartupEntry>, bool)> startup = Task.Run(() => (services.Machine.ReadStartup(), services.Machine.IsRestartPending()));
        Profile = await profile;
        Stability = await stability;
        (Startup, RestartPending) = await startup;
        LoadedAt = DateTimeOffset.Now;
        if (services.Monitor.IsRecording && !services.IsDemo)
        {
            foreach (VolumeInfo volume in Profile.Volumes)
            {
                services.History.AddVolume(new VolumeRecord(DateOnly.FromDateTime(DateTime.Now), volume.Root, volume.TotalBytes, volume.FreeBytes));
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task RefreshStartupAsync()
    {
        Startup = await Task.Run(services.Machine.ReadStartup);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetScan(ScanResult scan) => LastScan = scan;

    public IReadOnlyList<Finding> Diagnose()
    {
        if (Profile is null)
        {
            return [];
        }

        string? system = Profile.Volumes.FirstOrDefault(v => v.IsSystem)?.Root;
        return services.Diagnostics.Evaluate(new SystemFacts
        {
            Now = DateTimeOffset.Now,
            Machine = Profile,
            Recent = services.Monitor.Samples.Snapshot(),
            Stability = Stability,
            Startup = Startup,
            SystemVolumeHistory = system is null ? [] : services.History.Volumes(system),
            RestartPending = RestartPending,
        });
    }

    /// <summary>Values for the "On this PC" part of explanations. Anything unknown is left out.</summary>
    public IReadOnlyDictionary<string, string> LiveValues()
    {
        var values = new Dictionary<string, string>();
        void Set(string key, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                values[key] = value;
            }
        }

        if (Profile is { } profile)
        {
            Set(Core.Knowledge.LiveValues.CpuName, profile.Processor?.Name);
            Set(Core.Knowledge.LiveValues.CpuThreads, profile.Processor?.LogicalProcessors.ToString());
            Set(Core.Knowledge.LiveValues.GpuName, profile.Graphics.MaxBy(g => g.DedicatedMemoryBytes ?? 0)?.Name);
            Set(Core.Knowledge.LiveValues.WindowsVersion, Describe(profile.OperatingSystem));
            Set(Core.Knowledge.LiveValues.Uptime, Format.Duration(DateTimeOffset.Now - profile.OperatingSystem.BootedAt));
            if (profile.Volumes.FirstOrDefault(v => v.IsSystem) is { } drive)
            {
                Set(Core.Knowledge.LiveValues.DriveFree, Format.Bytes(drive.FreeBytes));
                Set(Core.Knowledge.LiveValues.DriveTotal, Format.Bytes(drive.TotalBytes));
            }
        }

        if (LoadedAt is not null)
        {
            Set(Core.Knowledge.LiveValues.StartupOn, Format.Count(Startup.Count(s => s.IsEnabled)));
            Set(Core.Knowledge.LiveValues.StartupTotal, Format.Count(Startup.Count));
        }

        if (services.Monitor.Samples.Latest is { } sample)
        {
            Set(Core.Knowledge.LiveValues.CpuPercent, sample.CpuPercent is { } cpu ? Format.Percent(cpu) : null);
            Set(Core.Knowledge.LiveValues.GpuPercent, sample.GpuPercent is { } gpu ? Format.Percent(gpu) : null);
            Set(Core.Knowledge.LiveValues.DiskActive, sample.DiskActivePercent is { } disk ? Format.Percent(disk) : null);
            Set(Core.Knowledge.LiveValues.MemoryTotal, Format.Bytes(sample.Memory.TotalBytes));
            Set(Core.Knowledge.LiveValues.MemoryInUse, Format.Bytes(sample.Memory.InUseBytes));
            Set(Core.Knowledge.LiveValues.MemoryAvailable, Format.Bytes(sample.Memory.AvailableBytes));
            Set(Core.Knowledge.LiveValues.MemoryCached, Format.Bytes(sample.Memory.CachedBytes));
            Set(Core.Knowledge.LiveValues.MemoryCommitted, Format.Bytes(sample.Memory.CommittedBytes));
            Set(Core.Knowledge.LiveValues.MemoryLimit, Format.Bytes(sample.Memory.CommitLimitBytes));
        }

        IReadOnlyList<ProcessGroup> groups = ProcessGroups.ByName(services.Monitor.Processes);
        if (groups.Count > 0)
        {
            ProcessGroup busiest = groups.MaxBy(g => g.CpuPercent)!;
            Set(Core.Knowledge.LiveValues.CpuTop, busiest.CpuPercent >= 1 ? busiest.Name : null);
            Set(Core.Knowledge.LiveValues.MemoryTop, groups.MaxBy(g => g.MemoryBytes)!.Name);
        }

        if (LastScan is { WasCancelled: false } scan)
        {
            Set(Core.Knowledge.LiveValues.ScanExtraLinks, scan.ExtraHardLinkBytes > 0 ? Format.Bytes(scan.ExtraHardLinkBytes) : null);
            Set(Core.Knowledge.LiveValues.ScanOnlineOnly, scan.OnlineOnlyBytes > 0 ? Format.Bytes(scan.OnlineOnlyBytes) : null);
        }

        return values;
    }

    public static string Describe(OperatingSystemInfo os) =>
        $"{os.Name} {os.DisplayVersion}".TrimEnd() + $", build {os.Build}.{os.Revision}";
}
