using System.Diagnostics;
using System.Runtime.CompilerServices;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Native;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Gaming;

/// <summary>
/// Listens to the events that Windows itself writes when an app hands over a frame. It uses a live trace session of its own,
/// which exists only while this object does. Nothing is loaded into the app, and its process is never opened.
/// </summary>
public sealed unsafe class FrameTrace : LiveTrace
{
    public static readonly string NeedsRight = NeedsRightFor("frames");
    private const int MostFrames = 3_000_000;
    private const uint TestOnly = 1;
    private const uint AllowsTearing = 0x200;

    // The IDs and fields come from the manifests of these providers, which every Windows PC holds.
    private static readonly Guid Dxgi = new("ca11c036-0102-4a2d-a6ad-f03cfed5d3c9");
    private static readonly Guid Direct3D9 = new("783aca0a-790e-4d7f-8451-aa850511c6b9");
    private static readonly Guid GraphicsKernel = new("802ec45a-1e99-4b83-9920-87c98277ba9d");
    private static readonly Guid WindowManager = new("8c416c79-d49b-4f01-a467-e56d3aa8234c");
    private static readonly ushort[] DxgiEvents = [42, 43, 55, 56];
    private static readonly ushort[] Direct3D9Events = [1, 2];
    private static readonly ushort[] KernelEvents = [184, ScreenWatch.NewPicture, ScreenWatch.NewPictureOfPlanes, ScreenWatch.Flip, ScreenWatch.FlipOfPlanes];
    private static readonly ushort[] WindowManagerEvents = [ScreenWatch.TokenMade, ScreenWatch.TokenChanged];

    private readonly HashSet<int> _processes;
    private readonly Dictionary<(uint Thread, FrameSource Source), Call> _handedOver = [];
    private readonly FrameList _frames = new();
    private readonly ScreenWatch _screen;
    private readonly Lock _gate = new();
    private readonly long _start;
    private readonly int _most;
    private long _leftOut;

    /// <summary>A frame while the app is still inside the call that hands it over.</summary>
    private readonly record struct Call(Frame Frame, ScreenWatch.Token? Token);

    private FrameTrace(IEnumerable<int> processes, long start, int most)
        : base("frames", 64)
    {
        _most = most;
        _screen = new ScreenWatch(Settle);
        _processes = [.. processes];
        _start = start;
        try
        {
            Enable(Dxgi, 0x2, DxgiEvents, _processes);
            Enable(Direct3D9, 0x2, Direct3D9Events, _processes);
            Enable(GraphicsKernel, 0x0800_0001, KernelEvents, []); // Windows cannot limit this one to a process.
            try
            {
                Enable(WindowManager, 0x1000, WindowManagerEvents, []);
            }
            catch (LiveTraceException)
            {
                // Frame rates do not need it. What reached the screen is then unknown.
            }

            Listen();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <param name="processes">The processes to listen to. None means every process.</param>
    /// <param name="start">The Stopwatch timestamp that counts as zero.</param>
    public static FrameTrace Start(IEnumerable<int> processes, long start) => new(processes, start, MostFrames);

    /// <param name="most">How many frames are kept. Tests use a small number.</param>
    internal static FrameTrace Start(IEnumerable<int> processes, long start, int most) => new(processes, start, most);

    /// <summary>The number of the display with the app, as Windows counts them. It is needed to tell when a frame was seen.</summary>
    public int Display { set => _screen.Display = value; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _frames.Count;
            }
        }
    }

    /// <summary>Ends the session and returns what arrived, with the number of records that are missing: dropped by Windows, or above the limit here.</summary>
    public (IReadOnlyList<Frame> Frames, long Lost) Stop()
    {
        EndSession();
        lock (_gate)
        {
            // Processors write into buffers of their own, so records can arrive slightly out of order.
            Frame[] frames = _frames.ToArray();
            Array.Sort(frames, (a, b) => a.At.CompareTo(b.At));
            return (frames, Lost + _leftOut);
        }
    }

    private protected override void Read(TraceNative.EventRecord* record)
    {
        double at = (record->TimeStamp - _start) / (double)Stopwatch.Frequency;
        if (record->Provider == WindowManager && record->Id == ScreenWatch.TokenChanged)
        {
            _screen.Changed(record, at); // Written by the window manager, for every app.
            return;
        }

        if (record->Provider == GraphicsKernel && record->Id is ScreenWatch.NewPicture or ScreenWatch.NewPictureOfPlanes)
        {
            _screen.Drew(record, at);
            return;
        }

        if (record->Provider == GraphicsKernel && record->Id is ScreenWatch.Flip or ScreenWatch.FlipOfPlanes)
        {
            _screen.Flipped(record);
            return;
        }

        int process = (int)record->ProcessId;
        if (_processes.Count > 0 && !_processes.Contains(process))
        {
            return;
        }

        int pointer = (record->Flags & TraceNative.HeaderIs32Bit) != 0 ? 4 : 8;
        if (record->Provider == Dxgi)
        {
            ReadCall(record, FrameSource.Dxgi, record->Id is 42 or 55, at, process, pointer);
        }
        else if (record->Provider == WindowManager)
        {
            (uint, FrameSource) call = (record->ThreadId, FrameSource.Dxgi);
            if (_handedOver.TryGetValue(call, out Call open) && open.Token is null)
            {
                _handedOver[call] = open with { Token = _screen.Made(record, open.Frame.At, open.Frame.SyncInterval ?? 0, open.Frame.MayTear) };
            }
        }
        else if (record->Provider == Direct3D9)
        {
            ReadCall(record, FrameSource.Direct3D9, record->Id == 1, at, process, pointer);
        }
        else if (record->Provider == GraphicsKernel && record->Id == 184 && record->DataLength >= pointer + 20)
        {
            // Context, window, output, flip interval, flags, result.
            uint result = Unsafe.ReadUnaligned<uint>(record->Data + pointer + 16);
            if (result < 0x8000_0000)
            {
                Add(new Frame(at, process, Pointer(record->Data + 4, pointer), FrameSource.GraphicsKernel, null));
            }
        }
    }

    /// <summary>An app calls Windows to hand over a frame, and Windows answers. Only the answer tells whether it took the frame.</summary>
    private void ReadCall(TraceNative.EventRecord* record, FrameSource source, bool isStart, double at, int process, int pointer)
    {
        (uint, FrameSource) call = (record->ThreadId, source);
        if (isStart)
        {
            bool hasSync = source == FrameSource.Dxgi && record->DataLength >= pointer + 8;
            if (record->DataLength < pointer + 4 || (source == FrameSource.Dxgi && (Unsafe.ReadUnaligned<uint>(record->Data + pointer) & TestOnly) != 0))
            {
                _handedOver.Remove(call); // The app only asked whether it could hand over a frame.
                return;
            }

            uint sync = hasSync ? Unsafe.ReadUnaligned<uint>(record->Data + pointer + 4) : 0;
            uint flags = source == FrameSource.Dxgi ? Unsafe.ReadUnaligned<uint>(record->Data + pointer) : 0;
            _handedOver[call] = new Call(new Frame(at, process, Pointer(record->Data, pointer), source, hasSync ? (byte)Math.Min(sync, 4) : null) { MayTear = (flags & AllowsTearing) != 0 }, null);
        }
        else if (_handedOver.Remove(call, out Call done) && record->DataLength >= 4 && Unsafe.ReadUnaligned<uint>(record->Data) < 0x8000_0000)
        {
            int index = Add(done.Frame with { CallMilliseconds = (at - done.Frame.At) * 1000 });
            if (index >= 0 && done.Token is { } token)
            {
                _screen.Placed(token, index);
            }
        }
    }

    private void Settle(int index, FrameFate fate, ScreenPath path, double? delay)
    {
        lock (_gate)
        {
            _frames[index] = _frames[index] with { Fate = fate, Path = path, DelayMilliseconds = delay };
        }
    }

    /// <summary>Where the frame went in the list, or below zero.</summary>
    private int Add(Frame frame)
    {
        if (frame.At < 0)
        {
            return -1;
        }

        lock (_gate)
        {
            if (_frames.Count < _most)
            {
                return _frames.Add(frame);
            }

            _leftOut++;
            return -1;
        }
    }

    private static ulong Pointer(byte* data, int size) => size == 4 ? Unsafe.ReadUnaligned<uint>(data) : Unsafe.ReadUnaligned<ulong>(data);
}
