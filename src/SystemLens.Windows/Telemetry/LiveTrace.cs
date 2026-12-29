using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Principal;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Telemetry;

/// <summary>Windows does not hand over what it records. The message is for the user.</summary>
public sealed class LiveTraceException(string message, int code) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// A live trace session of SystemLens, which exists only while this object does. It listens to what Windows itself writes.
/// Nothing is loaded into another app, and no process is opened.
/// </summary>
public abstract unsafe class LiveTrace : IDisposable
{
    private const string Prefix = "SystemLens ";
    private const int NameBytes = 1024;
    private readonly string _what;
    private readonly string _name;
    private readonly ulong _session;
    private GCHandle _self;
    private ulong _reader = TraceNative.InvalidTrace;
    private Thread? _thread;
    private bool _stopped;

    /// <param name="what">What it is about, in one word. It is part of the name of the session and of what the user reads.</param>
    private protected LiveTrace(string what, uint bufferKilobytes)
    {
        _what = what;
        _name = $"{Prefix}{what} {Environment.ProcessId.ToString(CultureInfo.InvariantCulture)}.{Guid.NewGuid().ToString("N")[..8]}";
        RemoveLeftovers();
        _session = StartSession(_name, what, bufferKilobytes);
        _self = GCHandle.Alloc(this);
    }

    /// <summary>How many records Windows dropped. Known after the end of the session.</summary>
    private protected long Lost { get; private set; }

    /// <summary>Whether this account has the right. Windows decides again when a trace starts.</summary>
    public static bool HasRight()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator)
            || principal.IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinPerformanceLoggingUsersSid, null));
    }

    internal static string NeedsRightFor(string what) => $"Windows shows {what} only to administrators and to members of its group “Performance Log Users”. This account is neither.";

    /// <summary>Called on the thread that reads.</summary>
    private protected abstract void Read(TraceNative.EventRecord* record);

    public void Dispose()
    {
        EndSession();
        if (_self.IsAllocated && _thread is not { IsAlive: true }) // A reader that hangs may still use it.
        {
            _self.Free();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>A session outlives a program that crashed. This ends those that a gone SystemLens left behind, and no others.</summary>
    internal static int RemoveLeftovers()
    {
        int removed = 0;
        foreach (string name in Sessions())
        {
            if (name.StartsWith(Prefix, StringComparison.Ordinal)
                && int.TryParse(name[(name.LastIndexOf(' ') + 1)..].Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int process)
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

    private static ulong StartSession(string name, string what, uint bufferKilobytes)
    {
        ulong session = 0;
        int result = WithProperties(properties =>
        {
            properties->Mode = TraceNative.RealTime;
            properties->BufferKilobytes = bufferKilobytes;
            properties->MinimumBuffers = (uint)Math.Max(16, Environment.ProcessorCount * 2);
            properties->MaximumBuffers = properties->MinimumBuffers * 4;
            properties->FlushSeconds = 1;
            return TraceNative.StartTrace(out session, name, properties);
        });
        return result switch
        {
            0 => session,
            TraceNative.AccessDenied => throw new LiveTraceException(NeedsRightFor(what), result),
            TraceNative.NoSystemResources => throw new LiveTraceException("Windows already runs as many recordings of this kind as it allows. Close other tools that measure performance and try again.", result),
            _ => throw new LiveTraceException($"Windows did not start the recording of {what}. " + new Win32Exception(result).Message, result),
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
    private protected void Enable(Guid provider, ulong keyword, ushort[] events, HashSet<int> processes)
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
            throw new LiveTraceException(result == TraceNative.AccessDenied ? NeedsRightFor(_what) : $"Windows did not turn on the recording of {_what}. " + new Win32Exception(result).Message, result);
        }
    }

    private protected void Listen()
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
            throw new LiveTraceException(code == TraceNative.AccessDenied ? NeedsRightFor(_what) : $"Windows did not hand over the recorded {_what}. " + new Win32Exception(code).Message, code);
        }

        ulong opened = _reader;
        _thread = new Thread(() =>
        {
            ulong reader = opened;
            _ = TraceNative.ProcessTrace(&reader, 1, null, null);
        })
        { IsBackground = true, Name = "Trace" };
        _thread.Start();
    }

    private protected void EndSession()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        WithProperties(properties =>
        {
            int result = TraceNative.ControlTrace(_session, null, properties, TraceNative.ControlStop);
            Lost = properties->EventsLost + properties->RealTimeBuffersLost;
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
        if (GCHandle.FromIntPtr(record->Context).Target is LiveTrace trace)
        {
            trace.Read(record);
        }
    }
}
