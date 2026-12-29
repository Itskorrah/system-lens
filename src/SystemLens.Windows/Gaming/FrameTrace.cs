using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Gaming;

/// <summary>Frames cannot be read. The message is for the user.</summary>
public sealed class FrameTraceException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// Listens to the events that Windows itself writes when an app hands over a frame. It uses a live trace session of its own,
/// which exists only while this object does. Nothing is loaded into the app, and its process is never opened.
/// </summary>
public sealed unsafe class FrameTrace : IDisposable
{
    public const string NeedsRight = "Windows shows frames only to administrators and to members of its group “Performance Log Users”. This account is neither.";
    private const string SessionName = "SystemLens frames ";
    private const int MostFrames = 3_000_000;
    private const int NameBytes = 1024;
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
    private readonly string _name;
    private readonly ulong _session;
    private GCHandle _self;
    private ulong _reader = TraceNative.InvalidTrace;
    private Thread? _thread;
    private readonly int _most;
    private long _lost;
    private long _leftOut;
    private bool _stopped;

    /// <summary>A frame while the app is still inside the call that hands it over.</summary>
    private readonly record struct Call(Frame Frame, ScreenWatch.Token? Token);

    private FrameTrace(IEnumerable<int> processes, long start, int most)
    {
        _most = most;
        _screen = new ScreenWatch(Settle);
        _processes = [.. processes];
        _start = start;
        _name = SessionName + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "." + Guid.NewGuid().ToString("N")[..8];
        RemoveLeftovers();
        _session = StartSession(_name);
        _self = GCHandle.Alloc(this);
        try
        {
            Enable(Dxgi, 0x2, DxgiEvents, _processes);
            Enable(Direct3D9, 0x2, Direct3D9Events, _processes);
            Enable(GraphicsKernel, 0x0800_0001, KernelEvents, []); // Windows cannot limit this one to a process.
            try
            {
                Enable(WindowManager, 0x1000, WindowManagerEvents, []);
            }
            catch (FrameTraceException)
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

    /// <summary>Whether this account has the right. Windows decides again when a trace starts.</summary>
    public static bool HasRight()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator)
            || principal.IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null));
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
            return (frames, _lost + _leftOut);
        }
    }

    public void Dispose()
    {
        EndSession();
        if (_self.IsAllocated && _thread is not { IsAlive: true }) // A reader that hangs may still use it.
        {
            _self.Free();
        }
    }

    /// <summary>A session outlives a program that crashed. This ends those that a gone SystemLens left behind, and no others.</summary>
    internal static int RemoveLeftovers()
    {
        int removed = 0;
        foreach (string name in Sessions())
        {
            if (name.StartsWith(SessionName, StringComparison.Ordinal)
                && int.TryParse(name[SessionName.Length..].Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int process)
                && !IsRunning(process))
            {
                WithProperties((properties) => TraceNative.ControlTrace(0, name, properties, TraceNative.ControlStop));
                removed++;
            }
        }

        return removed;
    }

    internal static IReadOnlyList<string> Sessions()
    {
        const int most = 128; // Windows runs at most 64, unless an administrator raised the limit.
        int size = sizeof(TraceNative.SessionProperties) + (2 * NameBytes);
        byte* memory = (byte*)NativeMemory.AllocZeroed(most, (nuint)size);
        try
        {
            TraceNative.SessionProperties** list = stackalloc TraceNative.SessionProperties*[most];
            for (int i = 0; i < most; i++)
            {
                list[i] = (TraceNative.SessionProperties*)(memory + (i * size));
                Prepare(list[i], size);
            }

            if (TraceNative.QueryAllTraces(list, most, out uint count) != 0)
            {
                return [];
            }

            var names = new List<string>();
            for (int i = 0; i < Math.Min(count, most); i++)
            {
                names.Add(new string((char*)((byte*)list[i] + list[i]->LoggerNameOffset)));
            }

            return names;
        }
        finally
        {
            NativeMemory.Free(memory);
        }
    }

    private static bool IsRunning(int process)
    {
        try
        {
            using Process found = Process.GetProcessById(process);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static ulong StartSession(string name)
    {
        ulong session = 0;
        int result = WithProperties(properties =>
        {
            properties->Mode = TraceNative.RealTime;
            properties->BufferKilobytes = 64;
            properties->MinimumBuffers = (uint)Math.Max(16, Environment.ProcessorCount * 2);
            properties->MaximumBuffers = properties->MinimumBuffers * 4;
            properties->FlushSeconds = 1;
            return TraceNative.StartTrace(out session, name, properties);
        });
        return result switch
        {
            0 => session,
            TraceNative.AccessDenied => throw new FrameTraceException(NeedsRight, result),
            TraceNative.NoSystemResources => throw new FrameTraceException("Windows already runs as many recordings of this kind as it allows. Close other tools that measure performance and try again.", result),
            _ => throw new FrameTraceException("Windows did not start the recording of frames. " + new Win32Exception(result).Message, result),
        };
    }

    private delegate int UseProperties(TraceNative.SessionProperties* properties);

    private static int WithProperties(UseProperties use)
    {
        int size = sizeof(TraceNative.SessionProperties) + (2 * NameBytes);
        byte* memory = stackalloc byte[size];
        var properties = (TraceNative.SessionProperties*)memory;
        Prepare(properties, size);
        return use(properties);
    }

    private static void Prepare(TraceNative.SessionProperties* properties, int size)
    {
        NativeMemory.Clear(properties, (nuint)size);
        properties->Size = (uint)size;
        properties->Flags = TraceNative.ProviderHeaderOnly;
        properties->ClientContext = TraceNative.ClockIsPerformanceCounter;
        properties->LoggerNameOffset = (uint)sizeof(TraceNative.SessionProperties);
        properties->LogFileNameOffset = (uint)sizeof(TraceNative.SessionProperties) + NameBytes;
    }

    /// <summary>Asks for a few events only, and where Windows can, only from the recorded app. That keeps the cost low for everything else.</summary>
    private void Enable(Guid provider, ulong keyword, ushort[] events, HashSet<int> processes)
    {
        byte* wanted = stackalloc byte[4 + (events.Length * sizeof(ushort))];
        wanted[0] = 1; // Only these, not all but these.
        wanted[1] = 0;
        *(ushort*)(wanted + 2) = (ushort)events.Length;
        for (int i = 0; i < events.Length; i++)
        {
            ((ushort*)(wanted + 4))[i] = events[i];
        }

        uint* ids = stackalloc uint[TraceNative.MostProcessIds];
        TraceNative.Filter* filters = stackalloc TraceNative.Filter[2];
        filters[0] = new TraceNative.Filter { Data = (ulong)wanted, Size = (uint)(4 + (events.Length * sizeof(ushort))), Type = TraceNative.FilterEventIds };
        var parameters = new TraceNative.EnableParameters { Version = TraceNative.ParametersVersion2, Filters = filters, FilterCount = 1 };
        if (processes.Count is > 0 and <= TraceNative.MostProcessIds)
        {
            int i = 0;
            foreach (int process in processes)
            {
                ids[i++] = (uint)process;
            }

            filters[1] = new TraceNative.Filter { Data = (ulong)ids, Size = (uint)(processes.Count * sizeof(uint)), Type = TraceNative.FilterProcessIds };
            parameters.FilterCount = 2;
        }

        int result = TraceNative.EnableTraceEx2(_session, &provider, TraceNative.EnableProvider, 5, keyword, 0, 0, &parameters);
        if (result != 0)
        {
            throw new FrameTraceException(result == TraceNative.AccessDenied ? NeedsRight : "Windows did not turn on the recording of frames. " + new Win32Exception(result).Message, result);
        }
    }

    private void Listen()
    {
        fixed (char* name = _name)
        {
            var source = new TraceNative.LogFile
            {
                LoggerName = name,
                ProcessTraceMode = TraceNative.ProcessRealTime | TraceNative.ProcessEventRecord | TraceNative.ProcessRawTimestamp,
                OnEvent = &OnEvent,
                Context = GCHandle.ToIntPtr(_self),
            };
            _reader = TraceNative.OpenTrace(&source);
        }

        if (_reader == TraceNative.InvalidTrace)
        {
            int code = Marshal.GetLastPInvokeError();
            throw new FrameTraceException(code == TraceNative.AccessDenied ? NeedsRight : "Windows did not hand over the recorded frames. " + new Win32Exception(code).Message, code);
        }

        ulong opened = _reader;
        _thread = new Thread(() =>
        {
            ulong reader = opened;
            _ = TraceNative.ProcessTrace(&reader, 1, null, null);
        })
        { IsBackground = true, Name = "Frames" };
        _thread.Start();
    }

    private void EndSession()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        WithProperties(properties =>
        {
            int result = TraceNative.ControlTrace(_session, null, properties, TraceNative.ControlStop);
            _lost = properties->EventsLost + properties->RealTimeBuffersLost;
            return result;
        });

        // Ending the session hands over what is still in its buffers, and then the reading thread ends by itself.
        if (_thread is { } thread && !thread.Join(TimeSpan.FromSeconds(5)))
        {
            _ = TraceNative.CloseTrace(_reader);
            thread.Join(TimeSpan.FromSeconds(5));
            _reader = TraceNative.InvalidTrace;
        }

        if (_reader != TraceNative.InvalidTrace)
        {
            _ = TraceNative.CloseTrace(_reader);
            _reader = TraceNative.InvalidTrace;
        }
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(TraceNative.EventRecord* record)
    {
        if (GCHandle.FromIntPtr(record->Context).Target is FrameTrace trace)
        {
            trace.Read(record);
        }
    }

    private void Read(TraceNative.EventRecord* record)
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
