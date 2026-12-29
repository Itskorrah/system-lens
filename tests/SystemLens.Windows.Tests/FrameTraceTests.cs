using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>A trace session of its own for a few seconds, which leaves nothing behind. So these also run on a developer's PC.</summary>
public partial class FrameTraceTests
{
    /// <summary>Uses a copy of the test's own access token in which the two groups are switched off. No account is changed.</summary>
    [Fact]
    public void Without_the_right_Windows_refuses_and_the_reason_is_given()
    {
        using var self = WindowsIdentity.GetCurrent(TokenAccessLevels.MaximumAllowed);
        using SafeAccessTokenHandle normal = WithoutGroups(self.AccessToken, WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.BuiltinPerformanceLoggingUsersSid);
        WindowsIdentity.RunImpersonated(normal, () =>
        {
            Assert.False(FrameTrace.HasRight());
            LiveTraceException refused = Assert.Throws<LiveTraceException>(() => FrameTrace.Start([Environment.ProcessId], Stopwatch.GetTimestamp()));
            Assert.Equal((5, FrameTrace.NeedsRight), (refused.Code, refused.Message));
        });
    }

    private static SafeAccessTokenHandle WithoutGroups(SafeAccessTokenHandle token, params WellKnownSidType[] groups)
    {
        const int mayActAsUser = 2;
        const int impersonationToken = 2;
        byte[][] ids = [.. groups.Select(g => new SecurityIdentifier(g, null)).Select(s => { byte[] bytes = new byte[s.BinaryLength]; s.GetBinaryForm(bytes, 0); return bytes; })];
        GCHandle[] pinned = [.. ids.Select(b => GCHandle.Alloc(b, GCHandleType.Pinned))];
        try
        {
            SidAndAttributes[] off = [.. pinned.Select(p => new SidAndAttributes { Sid = p.AddrOfPinnedObject() })];
            Assert.True(CreateRestrictedToken(token, 0, off.Length, off, 0, 0, 0, 0, out SafeAccessTokenHandle restricted));
            using (restricted)
            {
                Assert.True(DuplicateTokenEx(restricted, 0x0200_0000, 0, mayActAsUser, impersonationToken, out SafeAccessTokenHandle usable));
                return usable;
            }
        }
        finally
        {
            Array.ForEach(pinned, p => p.Free());
        }
    }

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateRestrictedToken(SafeAccessTokenHandle token, uint flags, int offCount, [In] SidAndAttributes[] off, int privilegeCount, nint privileges, int limitCount, nint limits, out SafeAccessTokenHandle made);

    [LibraryImport("advapi32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, nint attributes, int level, int type, out SafeAccessTokenHandle made);

    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes
    {
        public nint Sid;
        public uint Attributes;
    }

    [Fact]
    public void Every_frame_that_is_handed_over_is_seen_once_and_at_the_right_time()
    {
        if (!FrameTrace.HasRight())
        {
            Assert.Equal(FrameTrace.NeedsRight, Assert.Throws<LiveTraceException>(() => FrameTrace.Start([Environment.ProcessId], Stopwatch.GetTimestamp())).Message);
            return;
        }

        using var one = new Presenter();
        using var other = new Presenter();
        long start = Stopwatch.GetTimestamp();
        using FrameTrace trace = FrameTrace.Start([Environment.ProcessId], start);
        WaitUntilHeard(trace);
        double from = Stopwatch.GetElapsedTime(start).TotalSeconds;
        double Now() => (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
        var handedOver = new List<(double Before, double After)>();
        for (int i = 0; i < 200; i++)
        {
            if (i % 10 == 0)
            {
                one.Present(flags: Presenter.OnlyTest); // A question, not a frame.
                Assert.True(other.Present(1) >= 0);
            }

            double before = Now();
            Assert.True(one.Present() >= 0);
            handedOver.Add((before, Now()));
            Thread.Sleep(i == 100 ? 120 : 4);
        }

        (IReadOnlyList<Frame> frames, long lost) = trace.Stop();
        Assert.Equal(0, lost);
        Frame[][] surfaces = [.. frames.Where(f => f.Source == FrameSource.Dxgi && f.At >= from).GroupBy(f => f.Surface).Select(g => g.ToArray()).OrderByDescending(g => g.Length)];
        Assert.Equal([200, 20], surfaces.Select(s => s.Length));
        Assert.All(surfaces[0], f => Assert.Equal((Environment.ProcessId, (byte)0), (f.ProcessId, f.SyncInterval!.Value)));
        Assert.All(surfaces[1], f => Assert.Equal((byte)1, f.SyncInterval!.Value));
        // The window is far outside the screen, so nothing is asked about what was seen, only that nothing impossible is said.
        Assert.All(surfaces[0], f => Assert.InRange(f.CallMilliseconds!.Value, 0, 5000));
        Assert.All(surfaces[0], f => Assert.True(f.DelayMilliseconds is null || f.Fate == FrameFate.Shown));
        for (int i = 0; i < 200; i++)
        {
            // Both sides use the same clock, so no allowance is needed, however busy the machine is.
            Assert.InRange(surfaces[0][i].At, handedOver[i].Before, handedOver[i].After);
        }
    }

    [Fact]
    public void Frames_above_the_limit_are_reported_as_missing()
    {
        Assert.SkipUnless(FrameTrace.HasRight(), FrameTrace.NeedsRight);

        using FrameTrace trace = FrameTrace.Start([Environment.ProcessId], Stopwatch.GetTimestamp(), most: 3);
        WaitUntilHeard(trace);
        using var presenter = new Presenter();
        for (int i = 0; i < 20; i++)
        {
            Assert.True(presenter.Present() >= 0);
        }

        (IReadOnlyList<Frame> frames, long lost) = trace.Stop();
        Assert.Equal(3, frames.Count);
        Assert.InRange(lost, 17, long.MaxValue);
    }

    [Fact]
    public async Task Readings_that_were_missed_are_not_made_up_for()
    {
        int looks = 0;
        var app = new RunningApp("test.exe", [Environment.ProcessId], 0);
        using IRecording recording = GameRecorder.Start(app, () =>
        {
            if (++looks == 6)
            {
                Thread.Sleep(3200); // As when the PC is overloaded, or sleeps.
            }

            return 0;
        });
        await Task.Delay(7000, TestContext.Current.CancellationToken);
        LoadReading[] load = [.. recording.Stop().Load];
        Assert.InRange(load.Length, 3, 6);
        Assert.All(load.Zip(load.Skip(1)), pair => Assert.True(pair.Second.At - pair.First.At >= 0.5, $"Only {pair.Second.At - pair.First.At:0.000} s apart."));
        Assert.All(load.Skip(1), l => Assert.NotNull(l.ProcessorPercent));
    }

    [Fact]
    public async Task A_recording_counts_only_time_in_front_and_reads_the_load()
    {
        using var presenter = new Presenter();
        long start = Stopwatch.GetTimestamp();
        double Seconds() => Stopwatch.GetElapsedTime(start).TotalSeconds;

        // The pause lasts for four looks and not for a time, because looks come late on a busy machine and could miss it.
        int away = 0;
        nint Front()
        {
            if (Seconds() < 4 || Volatile.Read(ref away) == 4)
            {
                return presenter.Window;
            }

            Interlocked.Increment(ref away);
            return 0;
        }

        var app = new RunningApp("test.exe", [Environment.ProcessId], 0);
        using IRecording recording = GameRecorder.Start(app, Front);
        while (Seconds() < 9 || Volatile.Read(ref away) < 4)
        {
            presenter.Present();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        RecordingProgress progress = recording.Progress;
        double whole = Seconds();
        RawSession raw = recording.Stop();
        Assert.False(progress.AppHasEnded);
        Assert.InRange(progress.InFrontSeconds, 5, whole - 0.5);
        Assert.Equal(2, raw.InFront.Count);
        Assert.InRange(raw.Load.Count, 5, (int)whole + 1);
        Assert.Null(raw.Load[0].ProcessorPercent); // A rate needs two readings, and the first has only one.
        Assert.All(raw.Load.Skip(1), l => Assert.InRange(l.ProcessorPercent!.Value, 0, 100));
        Assert.All(raw.Load.Skip(1), l => Assert.InRange(l.BusiestThreadPercent!.Value, 0, 100));
        Assert.All(raw.Load, l => Assert.InRange(l.MemoryAvailableBytes!.Value, 1, l.MemoryTotalBytes!.Value));
        Assert.Equal(FrameTrace.HasRight(), raw.Frames is not null);
        Assert.Equal(FrameTrace.HasRight() ? null : FrameTrace.NeedsRight, raw.FramesProblem);

        LoadDetail[] details = [.. raw.Load.Skip(1).Select(l => l.Detail!)];
        Assert.All(details, d => Assert.InRange(d.AppMemoryMegabytes!.Value, 1, 64_000));
        Assert.All(details, d => Assert.InRange(d.AppProcessorPercent!.Value, 0, 100));
        Assert.All(details, d => Assert.True(d.BusiestCorePercent is null or (>= 0 and <= 100)));
        Assert.All(details, d => Assert.True(d.Temperature is null or (> 0 and < 130)));
        SessionContext context = raw.Context!;
        Assert.InRange(context.WindowWidth!.Value, 1, 4000);
        Assert.InRange(context.DisplayWidth!.Value, 300, 16_000);
        Assert.False(context.FillsScreen);
        Assert.Equal(Environment.ProcessorCount, context.Cores?.Count ?? Environment.ProcessorCount);
        Assert.NotEmpty(context.Threads!);
        Assert.NotEmpty(context.GameVersion!); // Of the test program itself.
        Assert.Null(context.GraphicsCard is null ? null : context.DriverVersion); // Nobody told the recorder about the machine.

        GameSession session = SessionBuilder.Build(raw);
        Assert.InRange(session.CountedSeconds, 2, whole - 3);
        Assert.Equal(FrameTrace.HasRight(), session.Frames is not null);
    }

    [Fact]
    public async Task A_recording_ends_by_itself_when_the_app_is_gone()
    {
        const int nobody = 0x7FFF_FFF0; // Process IDs are never this high.
        using IRecording recording = GameRecorder.Start(new RunningApp("gone.exe", [nobody], 0), () => 0);
        for (int i = 0; i < 200 && !recording.Progress.AppHasEnded; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(recording.Progress.AppHasEnded);
        Assert.Empty(recording.Stop().InFront);
    }

    /// <summary>Windows tells a running app in the background that its events are wanted, so the first ones may be missed.</summary>
    private static void WaitUntilHeard(FrameTrace trace)
    {
        using var first = new Presenter();
        for (int i = 0; i < 1000 && trace.Count == 0; i++)
        {
            Assert.True(first.Present() >= 0);
            Thread.Sleep(10);
        }

        Assert.NotEqual(0, trace.Count);
    }

    [Fact]
    public void Nothing_is_left_when_a_recording_ends()
    {
        Assert.SkipUnless(FrameTrace.HasRight(), FrameTrace.NeedsRight);

        string mine = "SystemLens frames " + Environment.ProcessId + ".";
        int before = FrameTrace.Sessions().Count(s => s.StartsWith(mine, StringComparison.Ordinal));
        using (FrameTrace.Start([Environment.ProcessId], Stopwatch.GetTimestamp()))
        {
            Assert.Equal(before + 1, FrameTrace.Sessions().Count(s => s.StartsWith(mine, StringComparison.Ordinal)));
        }

        Assert.Equal(before, FrameTrace.Sessions().Count(s => s.StartsWith(mine, StringComparison.Ordinal)));
    }
}
