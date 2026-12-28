using SystemLens.Core.Devices;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Services;

/// <summary>Slow facts shared by several pages, read again when the user comes back to the window. Lives on the interface thread.</summary>
public sealed class SystemState(AppServices services)
{
    private Task? _refresh;

    public event EventHandler? Changed;

    public MachineProfile? Profile { get; private set; }
    public IReadOnlyList<StabilityEvent>? Stability { get; private set; }
    public IReadOnlyList<StartupEntry> Startup { get; private set; } = [];
    public bool RestartPending { get; private set; }

    /// <summary>The devices that are connected. Null when Windows did not give the list.</summary>
    public IReadOnlyList<DeviceInfo>? Devices { get; private set; }
    public DateTimeOffset? LoadedAt { get; private set; }
    public ScanResult? LastScan { get; private set; }

    /// <summary>What the last refresh could not read, with the reason. Earlier values are kept.</summary>
    public IReadOnlyList<string> Problems { get; private set; } = [];

    /// <summary>One refresh at a time. Asking during one waits for that one.</summary>
    public Task RefreshAsync() => _refresh is { IsCompleted: false } running ? running : _refresh = ReadAllAsync();

    public Task RefreshIfOlderAsync(TimeSpan age) =>
        LoadedAt is { } at && DateTimeOffset.Now - at < age ? Task.CompletedTask : RefreshAsync();

    private async Task ReadAllAsync()
    {
        var problems = new List<string>();

        // One part that fails must not hide the others or end the app.
        async Task Read<T>(string what, Func<T> read, Action<T> keep)
        {
            try
            {
                keep(await Task.Run(read));
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
            {
                problems.Add($"{what} could not be read. {ex.Message}");
            }
        }

        await Task.WhenAll(
            Read("The hardware", services.Machine.ReadProfile, p => Profile = p),
            Read("The event log", services.Machine.ReadStability, s => Stability = s),
            Read("Startup apps", services.Machine.ReadStartup, s => Startup = s),
            Read("The devices", services.Machine.ReadDevices, d => Devices = d),
            Read("Whether a restart is waiting", services.Machine.IsRestartPending, r => RestartPending = r));
        if (Profile is { } profile && services.Monitor.IsRecording && !services.IsDemo)
        {
            await Read("The free space history", () =>
            {
                foreach (VolumeInfo volume in profile.Volumes)
                {
                    services.History.AddVolume(new VolumeRecord(DateOnly.FromDateTime(DateTime.Now), volume.Root, volume.TotalBytes, volume.FreeBytes));
                }

                return true;
            }, _ => { });
        }

        Problems = problems;
        LoadedAt = DateTimeOffset.Now;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The quick part alone, for right after a startup app was changed.</summary>
    public async Task RefreshStartupAsync()
    {
        try
        {
            Startup = await Task.Run(services.Machine.ReadStartup);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Problems = ["Startup apps could not be read. " + ex.Message];
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetScan(ScanResult scan) => LastScan = scan;

    public IReadOnlyList<Finding> Diagnose() => Facts() is { } facts ? services.Diagnostics.Evaluate(facts) : [];

    public (int Checked, IReadOnlyList<string> Missing) Coverage() => Facts() is { } facts ? services.Diagnostics.Coverage(facts) : (0, []);

    private SystemFacts? Facts()
    {
        if (Profile is null)
        {
            return null;
        }

        string? system = Profile.Volumes.FirstOrDefault(v => v.IsSystem)?.Root;
        return new SystemFacts
        {
            Now = DateTimeOffset.Now,
            Machine = Profile,
            Recent = services.Monitor.Samples.Snapshot(),
            Stability = Stability,
            Startup = Startup,
            SystemVolumeHistory = system is null ? [] : services.History.Volumes(system),
            RestartPending = RestartPending,
            Devices = Devices,
        };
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
            Set(Core.Knowledge.LiveValues.MemoryCompressed, groups.FirstOrDefault(g => g.Name == "Memory Compression") is { } compressed ? Format.Bytes(compressed.MemoryBytes) : null);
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
