using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.Windows.Actions;

/// <summary>Reads and sets the priority, the efficiency mode and the processors of one process. Its memory is never opened.</summary>
public sealed unsafe partial class WindowsTuner : IProcessTuner
{
    private const uint QueryLimited = 0x1000;
    private const uint SetInformation = 0x0200;
    private const int PowerThrottling = 4;
    private const uint ExecutionSpeed = 1;
    private const int NotAllowed = 5;
    private const int NoSuchProcess = 87;

    private static readonly (uint Class, ProcessPriority Priority)[] Classes =
        [(0x40, ProcessPriority.Idle), (0x4000, ProcessPriority.BelowNormal), (0x20, ProcessPriority.Normal), (0x8000, ProcessPriority.AboveNormal), (0x80, ProcessPriority.High), (0x100, ProcessPriority.Realtime)];

    /// <summary>A PC with more than 64 threads has them in groups, which one choice cannot cover.</summary>
    public int Processors { get; } = CountProcessors();

    public long? Get(RunningProcess process, TuneKind kind)
    {
        nint handle = Open(process, QueryLimited);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            switch (kind)
            {
                case TuneKind.Priority:
                    uint priority = GetPriorityClass(handle);
                    return Classes.Where(c => c.Class == priority).Select(c => (long?)c.Priority).FirstOrDefault();
                case TuneKind.Efficiency:
                    var state = new Throttling { Version = 1 };
                    return GetProcessInformation(handle, PowerThrottling, &state, (uint)sizeof(Throttling)) == 0 ? null : (state.Control & ExecutionSpeed) == 0 ? 0 : (state.State & ExecutionSpeed) != 0 ? 1 : 2;
                default:
                    nuint mask;
                    nuint all;
                    return GetProcessAffinityMask(handle, &mask, &all) == 0 || mask == 0 ? null : (long)mask;
            }
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    public bool MayChange(RunningProcess process)
    {
        nint handle = Open(process, QueryLimited | SetInformation);
        if (handle != 0)
        {
            _ = CloseHandle(handle);
        }

        return handle != 0;
    }

    public void Set(RunningProcess process, TuneKind kind, long value)
    {
        nint handle = Open(process, QueryLimited | SetInformation);
        if (handle == 0)
        {
            if (Marshal.GetLastPInvokeError() == NotAllowed)
            {
                throw new UnauthorizedAccessException();
            }

            return; // It has ended meanwhile.
        }

        try
        {
            int done;
            switch (kind)
            {
                case TuneKind.Priority:
                    done = SetPriorityClass(handle, Classes.First(c => (long)c.Priority == value).Class);
                    break;
                case TuneKind.Efficiency:
                    // Without a control bit Windows decides by itself again, as it does for every new process.
                    var state = new Throttling { Version = 1, Control = value != 0 ? ExecutionSpeed : 0, State = value == 1 ? ExecutionSpeed : 0 };
                    done = SetProcessInformation(handle, PowerThrottling, &state, (uint)sizeof(Throttling));
                    break;
                default:
                    done = SetProcessAffinityMask(handle, (nuint)value);
                    break;
            }

            if (done == 0)
            {
                throw Marshal.GetLastPInvokeError() is var error && error == NotAllowed ? new UnauthorizedAccessException() : new Win32Exception(error);
            }
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    /// <summary>Zero when Windows refuses, when it has ended, and when its number belongs to another process now.</summary>
    private static nint Open(RunningProcess process, uint access)
    {
        nint handle = OpenProcess(access, 0, (uint)process.Id);
        if (handle == 0)
        {
            return 0;
        }

        long created;
        long exited;
        long kernel;
        long user;
        if (GetProcessTimes(handle, &created, &exited, &kernel, &user) != 0 && created == process.StartedAt && exited == 0)
        {
            return handle;
        }

        _ = CloseHandle(handle);
        Marshal.SetLastPInvokeError(NoSuchProcess);
        return 0;
    }

    private static int CountProcessors()
    {
        nuint mine;
        nuint all;
        return GetActiveProcessorGroupCount() == 1 && GetProcessAffinityMask(-1, &mine, &all) != 0 && (all & (all + 1)) == 0 ? BitOperations.PopCount(all) : 0;
    }

    /// <summary>PROCESS_POWER_THROTTLING_STATE</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Throttling
    {
        public uint Version;
        public uint Control;
        public uint State;
    }

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint OpenProcess(uint access, int inherit, uint id);

    [LibraryImport("kernel32")]
    private static partial int GetProcessTimes(nint process, long* created, long* exited, long* kernel, long* user);

    [LibraryImport("kernel32")]
    private static partial uint GetPriorityClass(nint process);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int SetPriorityClass(nint process, uint priority);

    [LibraryImport("kernel32")]
    private static partial int GetProcessInformation(nint process, int kind, void* data, uint size);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int SetProcessInformation(nint process, int kind, void* data, uint size);

    [LibraryImport("kernel32")]
    private static partial int GetProcessAffinityMask(nint process, nuint* mask, nuint* all);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial int SetProcessAffinityMask(nint process, nuint mask);

    [LibraryImport("kernel32")]
    private static partial ushort GetActiveProcessorGroupCount();

    [LibraryImport("kernel32")]
    private static partial int CloseHandle(nint handle);
}
