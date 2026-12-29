using System.Runtime.InteropServices;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Tests;

/// <summary>Plays events in the order in which Windows wrote them on a real PC, with made-up numbers.</summary>
public sealed unsafe class ScreenWatchTests
{
    private const uint Completed = 2;
    private const uint Taken = 3;
    private const uint Confirmed = 4;
    private const uint Retired = 5;
    private const uint LetGo = 6;
    private readonly Dictionary<int, (FrameFate Fate, ScreenPath Path, double? Delay)> _outcomes = [];
    private readonly ScreenWatch _watch;
    private int _placed;

    public ScreenWatchTests() => _watch = new ScreenWatch((index, fate, path, delay) => _outcomes[index] = (fate, path, delay)) { Display = 1 };

    [Fact]
    public void A_frame_that_Windows_puts_together_with_others_is_seen_with_the_picture_after_the_next_flip()
    {
        Make(1, 0.000);
        Change(1, Completed, 0.002);
        Change(1, Taken, 0.006);
        Flip(0.0065);
        Assert.Empty(_outcomes);
        Picture(0.0100);
        Change(1, Confirmed, 0.0101);
        Change(1, Retired, 0.03);
        Assert.Equal((FrameFate.Shown, ScreenPath.Composed), (_outcomes[0].Fate, _outcomes[0].Path));
        Assert.Equal(10, _outcomes[0].Delay!.Value, 0.001);
    }

    [Fact]
    public void Of_several_frames_in_one_picture_only_the_newest_is_seen()
    {
        Flip(0);
        Make(1, 0.001);
        Make(2, 0.003);
        Make(3, 0.005);
        Change(1, Taken, 0.006);
        Change(2, LetGo, 0.006);
        Change(3, Taken, 0.0061);
        Flip(0.007);
        Picture(0.010);
        Assert.Equal([FrameFate.Dropped, FrameFate.Dropped, FrameFate.Shown], _outcomes.OrderBy(o => o.Key).Select(o => o.Value.Fate));
        Assert.Null(_outcomes[1].Delay);
        Assert.Equal(5, _outcomes[2].Delay!.Value, 0.001);
    }

    [Fact]
    public void Frames_that_wait_for_the_display_are_seen_one_after_another()
    {
        Make(1, 0.001, sync: 1);
        Change(1, Taken, 0.002, isDirect: true);
        Make(2, 0.003, sync: 1);
        Change(2, Taken, 0.004, isDirect: true);
        Picture(0.010);
        Picture(0.010006, isOtherReport: true); // The same picture, reported in the other way.
        Assert.Single(_outcomes);
        Picture(0.020);
        Assert.Equal([9, 17], _outcomes.OrderBy(o => o.Key).Select(o => Math.Round(o.Value.Delay!.Value, 3)));
        Assert.All(_outcomes.Values, o => Assert.Equal((FrameFate.Shown, ScreenPath.Direct), (o.Fate, o.Path)));
    }

    [Fact]
    public void Without_waiting_a_newer_frame_replaces_the_one_before_and_a_tearing_one_is_seen_at_once()
    {
        Make(1, 0.001);
        Change(1, Taken, 0.002, isDirect: true);
        Make(2, 0.003);
        Change(2, Taken, 0.004, isDirect: true);
        Picture(0.010);
        Make(3, 0.011, mayTear: true);
        Change(3, Taken, 0.0125, isDirect: true);
        Assert.Equal([FrameFate.Dropped, FrameFate.Shown, FrameFate.Shown], _outcomes.OrderBy(o => o.Key).Select(o => o.Value.Fate));
        Assert.Equal(1.5, _outcomes[2].Delay!.Value, 0.001);
    }

    [Fact]
    public void Nothing_is_claimed_for_another_display_another_graphics_card_or_an_unknown_version()
    {
        Make(1, 0.001, sync: 1);
        Change(1, Taken, 0.002, isDirect: true);
        Picture(0.010, display: 0);
        Assert.Empty(_outcomes);
        Picture(0.020, adapter: 5);
        Assert.Equal(FrameFate.Shown, _outcomes[0].Fate);

        Make(2, 0.021, sync: 1);
        Change(2, Taken, 0.022, isDirect: true);
        Picture(0.030, adapter: 6); // It could belong to the display of either card.
        Assert.Equal((FrameFate.Unknown, null), (_outcomes[1].Fate, _outcomes[1].Delay));

        byte[] made = MadeData(9);
        fixed (byte* data = made)
        {
            var newer = new TraceNative.EventRecord { Id = ScreenWatch.TokenMade, Version = 2, DataLength = (ushort)made.Length, Data = data };
            Assert.Null(_watch.Made(&newer, 0, 0, false));
            var old = new TraceNative.EventRecord { Id = ScreenWatch.TokenMade, Version = 1, DataLength = (ushort)made.Length, Data = data, Flags = TraceNative.HeaderIs32Bit };
            Assert.Null(_watch.Made(&old, 0, 0, false));
        }
    }

    [Fact]
    public void The_list_of_frames_keeps_every_frame_in_place_while_it_grows()
    {
        var list = new FrameList();
        for (int i = 0; i < 70_000; i++)
        {
            Assert.Equal(i, list.Add(new Frame(i, 1, 1, FrameSource.Dxgi, 0)));
        }

        list[40_000] = list[40_000] with { Fate = FrameFate.Shown };
        Frame[] all = list.ToArray();
        Assert.Equal((70_000, 69_999, FrameFate.Shown, FrameFate.Unknown), (all.Length, all[^1].At, all[40_000].Fate, all[40_001].Fate));
    }

    [Fact]
    public void Sensors_of_AMD_and_NVIDIA_are_read_by_their_documented_numbers_and_the_rest_stays_unknown()
    {
        var windows = new LoadDetail { Temperature = 50, GraphicsMegahertz = 1000, FanRpm = 700 };
        var given = new Dictionary<int, int> { [1] = 2600, [8] = 61, [27] = 78, [14] = 0, [23] = 180, [35] = 0b101 };
        LoadDetail amd = GraphicsSensors.FromAmd(windows, n => given.TryGetValue(n, out int value) ? value : null);
        Assert.Equal((2600, 61, 78, 0, 180, Slowdown.Power | Slowdown.Current), (amd.GraphicsMegahertz, amd.Temperature, amd.HotSpot, amd.FanRpm, amd.Watts, amd.Slowdown));
        Assert.Null(amd.MemoryTemperature);
        LoadDetail nothing = GraphicsSensors.FromAmd(windows, _ => null);
        Assert.Equal((50, 1000, 700, null, null), (nothing.Temperature, nothing.GraphicsMegahertz, nothing.FanRpm, nothing.Watts, nothing.Slowdown));

        Assert.Equal(Slowdown.None, GraphicsSensors.FromNvidia(0));
        Assert.Equal(Slowdown.Power, GraphicsSensors.FromNvidia(0x4)); // Software power cap.
        Assert.Equal(Slowdown.Heat, GraphicsSensors.FromNvidia(0x20)); // Software thermal slowdown.
        Assert.Equal(Slowdown.Heat, GraphicsSensors.FromNvidia(0x48)); // Hardware slowdown, because of heat.
        Assert.Equal(Slowdown.Other, GraphicsSensors.FromNvidia(0x8));
        Assert.Null(GraphicsSensors.Open("not a card"));
    }

    private static byte[] MadeData(uint count)
    {
        byte[] data = new byte[56];
        MemoryMarshal.Write(data.AsSpan(20), (ulong)count);
        MemoryMarshal.Write(data.AsSpan(28), 77UL);
        MemoryMarshal.Write(data.AsSpan(36), 5UL);
        return data;
    }

    private void Make(uint count, double at, uint sync = 0, bool mayTear = false)
    {
        fixed (byte* data = MadeData(count))
        {
            var record = new TraceNative.EventRecord { Id = ScreenWatch.TokenMade, Version = 1, DataLength = 56, Data = data };
            _watch.Placed(_watch.Made(&record, at, sync, mayTear)!, _placed++);
        }
    }

    private void Change(uint count, uint state, double at, bool isDirect = false)
    {
        byte[] bytes = new byte[56];
        MemoryMarshal.Write(bytes.AsSpan(12), count);
        MemoryMarshal.Write(bytes.AsSpan(24), state);
        MemoryMarshal.Write(bytes.AsSpan(28), isDirect ? 1 : 0);
        MemoryMarshal.Write(bytes.AsSpan(36), 77UL);
        MemoryMarshal.Write(bytes.AsSpan(44), 5UL);
        fixed (byte* data = bytes)
        {
            var record = new TraceNative.EventRecord { Id = ScreenWatch.TokenChanged, Version = 1, DataLength = 56, Data = data };
            _watch.Changed(&record, at);
        }
    }

    private void Flip(double at)
    {
        _ = at;
        byte[] bytes = new byte[16];
        MemoryMarshal.Write(bytes.AsSpan(8), 1);
        fixed (byte* data = bytes)
        {
            var record = new TraceNative.EventRecord { Id = ScreenWatch.FlipOfPlanes, DataLength = 16, Data = data };
            _watch.Flipped(&record);
        }
    }

    private void Picture(double at, int display = 1, ulong adapter = 5, bool isOtherReport = false)
    {
        byte[] bytes = new byte[32];
        MemoryMarshal.Write(bytes.AsSpan(0), adapter);
        if (isOtherReport)
        {
            MemoryMarshal.Write(bytes.AsSpan(8), 1); // One plane, so the display follows after its eight bytes.
        }

        MemoryMarshal.Write(bytes.AsSpan(20), display);
        fixed (byte* data = bytes)
        {
            var record = new TraceNative.EventRecord { Id = isOtherReport ? ScreenWatch.NewPictureOfPlanes : ScreenWatch.NewPicture, DataLength = 32, Data = data };
            _watch.Drew(&record, at);
        }
    }
}
