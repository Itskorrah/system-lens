using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>Event Tracing for Windows, as described in evntrace.h, evntprov.h and evntcons.h. Layouts are the 64-bit ones.</summary>
internal static partial class TraceNative
{
    public const int NoSystemResources = 1450;
    public const int AccessDenied = 5;
    public const uint ProviderHeaderOnly = 0x0002_0000;
    public const uint RealTime = 0x0000_0100;
    public const uint ClockIsPerformanceCounter = 1;
    public const uint ProcessRealTime = 0x0000_0100;
    public const uint ProcessRawTimestamp = 0x0000_1000;
    public const uint ProcessEventRecord = 0x1000_0000;
    public const uint ControlQuery = 0;
    public const uint ControlStop = 1;
    public const uint EnableProvider = 1;
    public const uint ParametersVersion2 = 2;
    public const uint FilterProcessIds = 0x8000_0004;
    public const uint FilterEventIds = 0x8000_0200;
    public const int MostProcessIds = 8;
    public const ushort HeaderIs32Bit = 0x0020;
    public const ulong InvalidTrace = ulong.MaxValue;

    [LibraryImport("advapi32", EntryPoint = "StartTraceW", StringMarshalling = StringMarshalling.Utf16)]
    public static unsafe partial int StartTrace(out ulong session, string name, SessionProperties* properties);

    [LibraryImport("advapi32", EntryPoint = "ControlTraceW", StringMarshalling = StringMarshalling.Utf16)]
    public static unsafe partial int ControlTrace(ulong session, string? name, SessionProperties* properties, uint control);

    [LibraryImport("advapi32")]
    public static unsafe partial int EnableTraceEx2(ulong session, Guid* provider, uint control, byte level, ulong anyKeyword, ulong allKeywords, uint timeout, EnableParameters* parameters);

    [LibraryImport("advapi32", EntryPoint = "QueryAllTracesW")]
    public static unsafe partial int QueryAllTraces(SessionProperties** sessions, uint size, out uint count);

    [LibraryImport("advapi32", EntryPoint = "OpenTraceW", SetLastError = true)]
    public static unsafe partial ulong OpenTrace(LogFile* source);

    [LibraryImport("advapi32")]
    public static unsafe partial int ProcessTrace(ulong* traces, uint count, long* from, long* to);

    [LibraryImport("advapi32")]
    public static partial int CloseTrace(ulong trace);

    /// <summary>EVENT_TRACE_PROPERTIES, 120 bytes. The name of the session follows it in memory.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SessionProperties
    {
        public uint Size;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Id;
        public uint ClientContext;
        public uint Flags;
        public uint BufferKilobytes;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint Mode;
        public uint FlushSeconds;
        public uint EnableFlags;
        public int AgeLimit;
        public uint Buffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public nint LoggerThread;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }

    /// <summary>ENABLE_TRACE_PARAMETERS</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct EnableParameters
    {
        public uint Version;
        public uint EnableProperty;
        public uint ControlFlags;
        public Guid Source;
        public Filter* Filters;
        public uint FilterCount;
    }

    /// <summary>EVENT_FILTER_DESCRIPTOR</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Filter
    {
        public ulong Data;
        public uint Size;
        public uint Type;
    }

    /// <summary>EVENT_TRACE_LOGFILEW. Only the fields that a live trace needs have a name.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 448)]
    public unsafe struct LogFile
    {
        [FieldOffset(8)] public char* LoggerName;
        [FieldOffset(28)] public uint ProcessTraceMode;
        [FieldOffset(424)] public delegate* unmanaged<EventRecord*, void> OnEvent;
        [FieldOffset(440)] public nint Context;
    }

    /// <summary>EVENT_RECORD with its EVENT_HEADER</summary>
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    public unsafe struct EventRecord
    {
        [FieldOffset(4)] public ushort Flags;
        [FieldOffset(8)] public uint ThreadId;
        [FieldOffset(12)] public uint ProcessId;
        [FieldOffset(16)] public long TimeStamp;
        [FieldOffset(24)] public Guid Provider;
        [FieldOffset(40)] public ushort Id;
        [FieldOffset(42)] public byte Version;
        [FieldOffset(86)] public ushort DataLength;
        [FieldOffset(96)] public byte* Data;
        [FieldOffset(104)] public nint Context;
    }
}
