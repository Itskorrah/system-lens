using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SystemLens.Core.Connection;
using SystemLens.Core.Experiments;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Native;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Experiments;

/// <summary>Makes the runs of an experiment. It changes no setting, and the one file it writes deletes itself when it is closed.</summary>
public sealed class TrialRunner(IConnectionProbe connection) : ITrialRunner
{
    private static readonly Dictionary<Guid, string> PowerModes = new()
    {
        [Guid.Empty] = "Balanced",
        [new("961cc777-2547-4f9d-8174-7d86181b8a7a")] = "Best power efficiency",
        [new("3af9b8d9-7c97-431d-ad78-34a8bfea439f")] = "Better performance",
        [new("ded574b5-45a0-4f42-8737-46345c09c238")] = "Best performance",
    };

    public async Task<TrialConditions> ReadConditionsAsync(CancellationToken cancellation)
    {
        using var telemetry = new WindowsTelemetrySource();
        _ = telemetry.Read(false);
        await Task.Delay(1000, cancellation).ConfigureAwait(false);
        double? busy = telemetry.Read(false).CpuPercent;
        bool? battery = SettingsNative.GetSystemPowerStatus(out SettingsNative.PowerStatus power) && power.AcLine is 0 or 1 ? power.AcLine == 0 : null;
        string? mode = TrialNative.PowerGetEffectiveOverlayScheme(out Guid scheme) == 0 ? PowerModes.GetValueOrDefault(scheme) : null;
        return new TrialConditions(battery, mode, busy, TimeSpan.FromMilliseconds(TrialNative.GetTickCount64()));
    }

    public Task<IReadOnlyDictionary<string, double>> RunAsync(TrialKind kind, string? target, IProgress<TrialProgress> progress, CancellationToken cancellation) => kind switch
    {
        TrialKind.Quiet => QuietAsync(progress, cancellation),
        TrialKind.AppStart => AppStartAsync(target ?? throw new TrialException("No app was named."), progress, cancellation),
        TrialKind.Processor => Task.Run<IReadOnlyDictionary<string, double>>(() => Processor(progress, cancellation), cancellation),
        TrialKind.Drive => Task.Run<IReadOnlyDictionary<string, double>>(() => Drive(target ?? throw new TrialException("No drive was named."), progress, cancellation), cancellation),
        TrialKind.Connection => ConnectionAsync(progress, cancellation),
        TrialKind.Battery => BatteryAsync(progress, cancellation),
        _ => throw new TrialException("This is timed by hand."),
    };

    private static async Task<IReadOnlyDictionary<string, double>> QuietAsync(IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        const int seconds = 90, settle = 5;
        using var telemetry = new WindowsTelemetrySource();
        _ = telemetry.Read(false);
        for (int i = 0; i < settle; i++)
        {
            progress.Report(new TrialProgress(null, $"Hands off. It starts in {settle - i} seconds."));
            await Task.Delay(1000, cancellation).ConfigureAwait(false);
        }

        uint input = LastInput();
        _ = telemetry.Read(false);
        var samples = new List<SystemSample>(seconds);
        for (int i = 0; i < seconds; i++)
        {
            progress.Report(new TrialProgress((double)i / seconds, $"Watching the quiet PC, {seconds - i} seconds left"));
            await Task.Delay(1000, cancellation).ConfigureAwait(false);
            samples.Add(telemetry.Read(false));
            if (LastInput() != input)
            {
                throw new TrialException("The mouse or the keyboard was used, so this run does not count.");
            }
        }

        var values = new Dictionary<string, double> { ["memory"] = samples.Average(s => (double)s.Memory.InUseBytes) };
        Add(values, "cpu", samples.Average(s => s.CpuPercent));
        Add(values, "disk", samples.Average(s => s.DiskReadBytesPerSecond + s.DiskWriteBytesPerSecond));
        Add(values, "network", samples.Average(s => s.NetworkReceiveBytesPerSecond + s.NetworkSendBytesPerSecond));
        return values;
    }

    private static void Add(Dictionary<string, double> values, string key, double? value)
    {
        if (value is { } known)
        {
            values[key] = known;
        }
    }

    private static unsafe uint LastInput()
    {
        var info = new TrialNative.LastInput { Size = (uint)sizeof(TrialNative.LastInput) };
        return TrialNative.GetLastInputInfo(ref info) ? info.Tick : 0;
    }

    /// <summary>Only watches. The user starts the app, so that everything Windows does for it is part of the time.</summary>
    private static async Task<IReadOnlyDictionary<string, double>> AppStartAsync(string program, IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        string name = Path.GetFileNameWithoutExtension(program);
        if (Running(name).Count > 0)
        {
            throw new TrialException($"{program} still runs. Close it completely first, also beside the clock.");
        }

        progress.Report(new TrialProgress(null, $"Start {program} now, the way you always do."));
        var waiting = Stopwatch.StartNew();
        IReadOnlyList<(int Id, DateTime Started)> found;
        while ((found = Running(name)).Count == 0)
        {
            if (waiting.Elapsed > TimeSpan.FromMinutes(2))
            {
                throw new TrialException($"{program} did not start within two minutes.");
            }

            await Task.Delay(40, cancellation).ConfigureAwait(false);
        }

        DateTime started = found.Min(p => p.Started);
        progress.Report(new TrialProgress(null, $"{program} started. Waiting for its window."));
        while (DateTime.Now - started < TimeSpan.FromMinutes(2))
        {
            HashSet<int> ids = [.. Running(name).Select(p => p.Id)]; // An app can hand over to another process of the same program.
            if (WindowNative.All().Any(w => ids.Contains(WindowNative.OwnerOf(w)) && Answers(w)))
            {
                return new Dictionary<string, double> { ["start"] = (DateTime.Now - started).TotalSeconds };
            }

            await Task.Delay(15, cancellation).ConfigureAwait(false);
        }

        throw new TrialException($"{program} showed no window within two minutes.");
    }

    private static List<(int Id, DateTime Started)> Running(string name)
    {
        var found = new List<(int, DateTime)>();
        foreach (Process process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    found.Add((process.Id, process.StartTime));
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // It ended meanwhile, or belongs to somebody else. Then it has no window here either.
                }
            }
        }

        return found;
    }

    private static bool Answers(nint window)
    {
        const uint abortIfHung = 2;
        return TrialNative.SendMessageTimeout(window, 0, 0, 0, abortIfHung, 20, out _) != 0;
    }

    private static Dictionary<string, double> Processor(IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        progress.Report(new TrialProgress(0.05, "Working on one thread"));
        double one = Hash(1, TimeSpan.FromSeconds(5), cancellation);
        progress.Report(new TrialProgress(0.55, "Working on all threads"));
        double all = Hash(Environment.ProcessorCount, TimeSpan.FromSeconds(5), cancellation);
        return new Dictionary<string, double> { ["one"] = one, ["all"] = all };
    }

    /// <summary>Works through the same data over and over. It fits into the cache of one core, so the memory plays no part.</summary>
    private static double Hash(int threads, TimeSpan time, CancellationToken cancellation)
    {
        long total = 0;
        long started = Stopwatch.GetTimestamp();
        Thread[] workers = [.. Enumerable.Range(0, threads).Select(seed => new Thread(() =>
        {
            byte[] data = new byte[64 << 10];
            new Random(seed).NextBytes(data);
            Span<byte> result = stackalloc byte[SHA256.HashSizeInBytes];
            long done = 0;
            while (!cancellation.IsCancellationRequested && Stopwatch.GetElapsedTime(started) < time)
            {
                SHA256.HashData(data, result);
                result.CopyTo(data);
                done += data.Length;
            }

            Interlocked.Add(ref total, done);
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal })]; // Below normal, so that the PC stays usable.
        foreach (Thread worker in workers)
        {
            worker.Start();
        }

        foreach (Thread worker in workers)
        {
            worker.Join();
        }

        cancellation.ThrowIfCancellationRequested();
        return total / Stopwatch.GetElapsedTime(started).TotalSeconds;
    }

    private static unsafe Dictionary<string, double> Drive(string root, IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        const long size = 512L << 20;
        const int block = 1 << 20, piece = 4096;
        const FileOptions pastCache = (FileOptions)0x20000000; // FILE_FLAG_NO_BUFFERING
        string system = Path.GetPathRoot(Environment.SystemDirectory)!;
        string folder = root.Equals(system, StringComparison.OrdinalIgnoreCase) ? Path.GetTempPath() : root;
        string file = Path.Combine(folder, $"SystemLens speed test {Guid.NewGuid():N}.tmp");
        void* memory = NativeMemory.AlignedAlloc(block, 4096);
        try
        {
            if (new DriveInfo(root).AvailableFreeSpace < size * 4)
            {
                throw new TrialException("The drive has less than 2 GB free. A test would be slow for that reason alone.");
            }

            var buffer = new Span<byte>(memory, block);
            new Random(7).NextBytes(buffer); // Not zeros, because some drives skip those.
            using Microsoft.Win32.SafeHandles.SafeFileHandle handle = File.OpenHandle(file, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, pastCache | FileOptions.WriteThrough | FileOptions.DeleteOnClose);
            double write = Pass(0, "Writing", 0, 0.4, at => RandomAccess.Write(handle, new ReadOnlySpan<byte>(memory, block), at));
            double read = Pass(0, "Reading", 0.4, 0.7, at => RandomAccess.Read(handle, new Span<byte>(memory, block), at));
            progress.Report(new TrialProgress(0.7, "Asking for small pieces"));
            var places = new Random(11);
            var times = new List<double>();
            long begun = Stopwatch.GetTimestamp();
            while (Stopwatch.GetElapsedTime(begun) < TimeSpan.FromSeconds(4))
            {
                cancellation.ThrowIfCancellationRequested();
                long at = places.NextInt64(size / piece) * piece;
                long started = Stopwatch.GetTimestamp();
                _ = RandomAccess.Read(handle, buffer[..piece], at);
                times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            return new Dictionary<string, double> { ["write"] = write, ["read"] = read, ["random"] = Middle(times) };

            double Pass(long from, string name, double start, double end, Action<long> work)
            {
                long started = Stopwatch.GetTimestamp();
                for (long at = from; at < size; at += block)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (at % (32 * block) == 0)
                    {
                        progress.Report(new TrialProgress(start + ((end - start) * at / size), name));
                    }

                    work(at);
                }

                return size / Stopwatch.GetElapsedTime(started).TotalSeconds;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new TrialException("The test file could not be used on this drive. " + ex.Message);
        }
        finally
        {
            NativeMemory.AlignedFree(memory);
        }
    }

    private async Task<IReadOnlyDictionary<string, double>> ConnectionAsync(IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        const int tries = 30;
        var times = new List<double>();
        for (int i = 0; i < tries; i++)
        {
            progress.Report(new TrialProgress((double)i / tries, $"Attempt {i + 1} of {tries}"));
            if (await connection.ConnectToPageAsync(Family.V4, cancellation).ConfigureAwait(false) is { } time)
            {
                times.Add(time);
            }

            await Task.Delay(250, cancellation).ConfigureAwait(false);
        }

        return times.Count < tries / 2 ? throw new TrialException("Too few answers came. Use the page Connection to find out where it gets stuck.")
            : new Dictionary<string, double>
            {
                ["latency"] = Middle(times),
                ["jitter"] = times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average(),
                ["lost"] = 100.0 * (tries - times.Count) / tries,
            };
    }

    private static async Task<IReadOnlyDictionary<string, double>> BatteryAsync(IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        const int readings = 60;
        var watts = new List<double>();
        for (int i = 0; i < readings; i++)
        {
            progress.Report(new TrialProgress((double)i / readings, $"Watching the battery, {(readings - i) * 5 / 60.0:0.0} minutes left"));
            if (ReadBattery() is not { } battery)
            {
                throw new TrialException("Windows reports no battery.");
            }

            if (battery.AcOnLine != 0)
            {
                throw new TrialException("The charger is connected, so this run does not count.");
            }

            if (battery.Rate < 0)
            {
                watts.Add(-battery.Rate / 1000.0);
            }

            await Task.Delay(5000, cancellation).ConfigureAwait(false);
        }

        return watts.Count < readings / 2 ? throw new TrialException("This battery does not report how much power leaves it.")
            : new Dictionary<string, double> { ["power"] = watts.Average() };
    }

    private static unsafe TrialNative.BatteryState? ReadBattery()
    {
        TrialNative.BatteryState state;
        return SettingsNative.CallNtPowerInformation(TrialNative.SystemBatteryState, null, 0, &state, (uint)sizeof(TrialNative.BatteryState)) == 0 && state.BatteryPresent != 0 ? state : null;
    }

    private static double Middle(List<double> values)
    {
        double[] sorted = [.. values.Order()];
        return sorted[sorted.Length / 2];
    }
}
