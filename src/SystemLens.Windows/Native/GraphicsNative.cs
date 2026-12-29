using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SystemLens.Windows.Native;

/// <summary>What Windows itself knows about a graphics card, as described in d3dkmthk.h. Task Manager shows the same readings.</summary>
internal static unsafe partial class GraphicsNative
{
    public const int RegistryInfo = 8;
    public const int AdapterAddress = 6;
    public const int EngineReadings = 61;
    public const int AdapterReadings = 62;

    [LibraryImport("gdi32")]
    public static partial int D3DKMTOpenAdapterFromLuid(OpenAdapter* adapter);

    [LibraryImport("gdi32")]
    public static partial int D3DKMTCloseAdapter(uint* adapter);

    [LibraryImport("gdi32")]
    private static partial int D3DKMTQueryAdapterInfo(Question* question);

    public static bool Ask<T>(uint adapter, int type, T* answer)
        where T : unmanaged
    {
        var question = new Question { Adapter = adapter, Type = type, Data = answer, Size = (uint)sizeof(T) };
        return D3DKMTQueryAdapterInfo(&question) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenAdapter
    {
        public uint LuidLow;
        public int LuidHigh;
        public uint Adapter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Question
    {
        public uint Adapter;
        public int Type;
        public void* Data;
        public uint Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Address
    {
        public uint Bus;
        public uint Device;
        public uint Function;
    }

    /// <summary>D3DKMT_ADAPTERREGISTRYINFO</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Names
    {
        public fixed char Adapter[260];
        public fixed char Bios[260];
        public fixed char Dac[260];
        public fixed char Chip[260];
    }

    /// <summary>D3DKMT_ADAPTER_PERFDATA. Frequencies are in hertz, power in tenths of a percent and temperature in tenths of a degree.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AdapterData
    {
        public uint Index;
        public ulong MemoryFrequency;
        public ulong MaximumMemoryFrequency;
        public ulong MaximumMemoryFrequencyOverclocked;
        public ulong MemoryBandwidth;
        public ulong BusBandwidth;
        public uint FanRpm;
        public uint Power;
        public uint Temperature;
        public byte PowerStateOverride;
    }

    /// <summary>D3DKMT_NODE_PERFDATA</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct EngineData
    {
        public uint Engine;
        public uint Index;
        public ulong Frequency;
        public ulong MaximumFrequency;
        public ulong MaximumFrequencyOverclocked;
        public uint Voltage;
        public uint MaximumVoltage;
        public uint MaximumVoltageOverclocked;
        public ulong Latency;
    }
}

/// <summary>
/// The library of a graphics driver, loaded only from Windows' own System32 folder, where nobody but an administrator can
/// put a file. It is asked for readings and never told to change anything.
/// </summary>
internal abstract unsafe class DriverLibrary : IDisposable
{
    private readonly nint _library;

    protected DriverLibrary(nint library) => _library = library;

    protected static nint Load(string name)
    {
        string path = Path.Combine(Environment.SystemDirectory, name);
        return File.Exists(path) && NativeLibrary.TryLoad(path, out nint library) ? library : 0;
    }

    protected nint Function(string name) => NativeLibrary.TryGetExport(_library, name, out nint address) ? address : 0;

    public void Dispose()
    {
        if (_library != 0)
        {
            Close();
            NativeLibrary.Free(_library);
        }

        GC.SuppressFinalize(this);
    }

    protected abstract void Close();
}

/// <summary>AMD Display Library, "atiadlxx.dll". Names and layouts are from adl_structures.h and adl_defines.h.</summary>
internal sealed unsafe class AmdLibrary : DriverLibrary
{
    private const int Amd = 1002; // The library writes the hexadecimal vendor ID as a decimal number.
    private const int InfoSize = 1572;
    private const int Sensors = 256;
    private readonly nint _context;
    private readonly int _adapter = -1;
    private readonly delegate* unmanaged[Cdecl]<nint, int, int*, int> _read;

    private AmdLibrary(nint library, GraphicsNative.Address address)
        : base(library)
    {
        var create = (delegate* unmanaged[Cdecl]<delegate* unmanaged[Stdcall]<int, void*>, int, nint*, int>)Function("ADL2_Main_Control_Create");
        var count = (delegate* unmanaged[Cdecl]<nint, int*, int>)Function("ADL2_Adapter_NumberOfAdapters_Get");
        var list = (delegate* unmanaged[Cdecl]<nint, byte*, int, int>)Function("ADL2_Adapter_AdapterInfo_Get");
        _read = (delegate* unmanaged[Cdecl]<nint, int, int*, int>)Function("ADL2_New_QueryPMLogData_Get");
        nint context;
        if (create == null || count == null || list == null || _read == null || create(&Allocate, 1, &context) != 0)
        {
            return;
        }

        _context = context;
        int adapters;
        if (count(context, &adapters) != 0 || adapters is <= 0 or > 256)
        {
            return;
        }

        byte[] infos = new byte[adapters * InfoSize];
        fixed (byte* start = infos)
        {
            if (list(context, start, infos.Length) != 0)
            {
                return;
            }

            for (int i = 0; i < adapters; i++)
            {
                // Size, index, 256 bytes of ID, bus, device, function, vendor.
                byte* info = start + (i * InfoSize);
                if (*(int*)(info + 264) == address.Bus && *(int*)(info + 268) == address.Device && *(int*)(info + 276) == Amd)
                {
                    _adapter = *(int*)(info + 4);
                    break;
                }
            }
        }
    }

    public static AmdLibrary? Open(GraphicsNative.Address address)
    {
        nint library = Load("atiadlxx.dll");
        if (library == 0)
        {
            return null;
        }

        var opened = new AmdLibrary(library, address);
        if (opened._adapter >= 0 && opened.Read() is not null)
        {
            return opened;
        }

        opened.Dispose();
        return null;
    }

    /// <summary>A sensor that this card does not have is null. Zero is a real answer, for example of a fan that stands still.</summary>
    public Func<int, int?>? Read()
    {
        int[] answer = new int[1 + (Sensors * 2)];
        fixed (int* start = answer)
        {
            return _read(_context, _adapter, start) == 0 ? sensor => answer[1 + (sensor * 2)] != 0 ? answer[2 + (sensor * 2)] : null : null;
        }
    }

    protected override void Close()
    {
        var destroy = (delegate* unmanaged[Cdecl]<nint, int>)Function("ADL2_Main_Control_Destroy");
        if (_context != 0 && destroy != null)
        {
            _ = destroy(_context);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void* Allocate(int size)
    {
        try
        {
            return NativeMemory.Alloc((nuint)size);
        }
        catch (OutOfMemoryException)
        {
            return null; // An exception must not cross into the library.
        }
    }
}

/// <summary>NVIDIA Management Library, "nvml.dll". Names and numbers are from nvml.h.</summary>
internal sealed unsafe class NvidiaLibrary : DriverLibrary
{
    public const int GraphicsClock = 0;
    public const int MemoryClock = 2;
    private readonly nint _device;
    private readonly bool _isOpen;
    private readonly delegate* unmanaged[Cdecl]<nint, int, uint*, int> _clock;
    private readonly delegate* unmanaged[Cdecl]<nint, int, uint*, int> _temperature;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _fan;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _power;
    private readonly delegate* unmanaged[Cdecl]<nint, uint*, int> _powerLimit;
    private readonly delegate* unmanaged[Cdecl]<nint, ulong*, int> _reasons;

    private NvidiaLibrary(nint library, GraphicsNative.Address address)
        : base(library)
    {
        var start = (delegate* unmanaged[Cdecl]<int>)Function("nvmlInit_v2");
        var find = (delegate* unmanaged[Cdecl]<byte*, nint*, int>)Function("nvmlDeviceGetHandleByPciBusId_v2");
        _clock = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)Function("nvmlDeviceGetClockInfo");
        _temperature = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)Function("nvmlDeviceGetTemperature");
        _fan = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Function("nvmlDeviceGetFanSpeed");
        _power = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Function("nvmlDeviceGetPowerUsage");
        _powerLimit = (delegate* unmanaged[Cdecl]<nint, uint*, int>)Function("nvmlDeviceGetEnforcedPowerLimit");
        _reasons = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)Function("nvmlDeviceGetCurrentClocksEventReasons");
        if (_reasons == null)
        {
            _reasons = (delegate* unmanaged[Cdecl]<nint, ulong*, int>)Function("nvmlDeviceGetCurrentClocksThrottleReasons"); // Its name before driver 535.
        }

        if (start == null || find == null || start() != 0)
        {
            return;
        }

        _isOpen = true;
        nint device;
        fixed (byte* name = System.Text.Encoding.ASCII.GetBytes(FormattableString.Invariant($"00000000:{address.Bus:X2}:{address.Device:X2}.{address.Function}\0")))
        {
            _device = find(name, &device) == 0 ? device : 0;
        }
    }

    public static NvidiaLibrary? Open(GraphicsNative.Address address)
    {
        nint library = Load("nvml.dll");
        if (library == 0)
        {
            return null;
        }

        var opened = new NvidiaLibrary(library, address);
        if (opened._device != 0)
        {
            return opened;
        }

        opened.Dispose();
        return null;
    }

    public uint? Clock(int which) => Ask(_clock, which);

    public uint? Temperature() => Ask(_temperature, 0);

    public uint? FanPercent() => Ask(_fan);

    public uint? Milliwatts() => Ask(_power);

    public uint? MostMilliwatts() => Ask(_powerLimit);

    public ulong? SlowdownReasons()
    {
        ulong reasons;
        return _reasons != null && _reasons(_device, &reasons) == 0 ? reasons : null;
    }

    protected override void Close()
    {
        var stop = (delegate* unmanaged[Cdecl]<int>)Function("nvmlShutdown");
        if (_isOpen && stop != null)
        {
            _ = stop();
        }
    }

    private uint? Ask(delegate* unmanaged[Cdecl]<nint, int, uint*, int> question, int which)
    {
        uint answer;
        return question != null && question(_device, which, &answer) == 0 ? answer : null;
    }

    private uint? Ask(delegate* unmanaged[Cdecl]<nint, uint*, int> question)
    {
        uint answer;
        return question != null && question(_device, &answer) == 0 ? answer : null;
    }
}
