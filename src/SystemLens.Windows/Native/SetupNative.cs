using System.Runtime.InteropServices;
using SystemLens.Core.Gaming;

namespace SystemLens.Windows.Native;

/// <summary>A window and the display that shows most of it.</summary>
/// <param name="Source">The number that Windows gives the display on its graphics card. Null when it does not say.</param>
/// <param name="Hdr">Null when Windows does not say.</param>
internal sealed record WindowPlace(int Width, int Height, int DisplayWidth, int DisplayHeight, bool FillsDisplay, string Device)
{
    public int? Source { get; init; }
    public bool? Hdr { get; init; }
}

/// <summary>How displays are set up, from the documented DisplayConfig functions.</summary>
internal static unsafe partial class SetupNative
{
    private const uint OnlyActive = 2;
    private const int SourceName = 1;
    private const int ColorInfo = 9;
    private const int ColorInfoOfWindows11 = 15;
    private const int PathSize = 72;
    private const int ModeSize = 64;

    /// <summary>Adds what only the display set-up knows: which number the display has and whether it shows HDR.</summary>
    public static WindowPlace WithDisplay(WindowPlace place)
    {
        if (GetDisplayConfigBufferSizes(OnlyActive, out uint paths, out uint modes) != 0 || paths is 0 or > 64 || modes > 256)
        {
            return place;
        }

        byte* path = stackalloc byte[(int)paths * PathSize];
        byte* mode = stackalloc byte[(int)modes * ModeSize];
        if (QueryDisplayConfig(OnlyActive, &paths, path, &modes, mode, 0) != 0)
        {
            return place;
        }

        // The source has an adapter and a number, and the target with the same two fields follows after 20 bytes.
        byte* name = stackalloc byte[84];
        for (uint i = 0; i < paths; i++, path += PathSize)
        {
            if (Ask(name, SourceName, 84, path) && new string((char*)(name + 20)) == place.Device)
            {
                return place with { Source = *(int*)(path + 8), Hdr = ReadHdr(path + 20) };
            }
        }

        return place;
    }

    private static bool? ReadHdr(byte* target)
    {
        // The older question also says yes to wide colours without HDR, so the newer one goes first. Windows 10 does not know it.
        byte* answer = stackalloc byte[36];
        return Ask(answer, ColorInfoOfWindows11, 36, target) ? *(int*)(answer + 32) == 2
            : Ask(answer, ColorInfo, 32, target) ? (*(uint*)(answer + 20) & 2) != 0
            : null;
    }

    private static bool Ask(byte* answer, int question, int size, byte* adapterAndNumber)
    {
        NativeMemory.Clear(answer, (nuint)size);
        *(int*)answer = question;
        *(int*)(answer + 4) = size;
        *(long*)(answer + 8) = *(long*)adapterAndNumber;
        *(int*)(answer + 16) = *(int*)(adapterAndNumber + 8);
        return DisplayConfigGetDeviceInfo(answer) == 0;
    }

    [LibraryImport("user32")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);

    [LibraryImport("user32")]
    private static partial int QueryDisplayConfig(uint flags, uint* paths, byte* path, uint* modes, byte* mode, nint topology);

    [LibraryImport("user32")]
    private static partial int DisplayConfigGetDeviceInfo(byte* request);
}

/// <summary>Which power mode Windows works with right now. It tells every change, so nothing has to be asked again.</summary>
internal sealed unsafe partial class PowerModeWatch : IDisposable
{
    private const uint WithGameMode = 2;
    private nint _registration;
    private GCHandle _self;
    private volatile int _mode = -1;

    public PowerModeWatch()
    {
        _self = GCHandle.Alloc(this);
        if (PowerRegisterForEffectivePowerModeNotifications(WithGameMode, &OnChange, GCHandle.ToIntPtr(_self), out _registration) != 0)
        {
            _registration = 0;
        }
    }

    public PowerMode? Mode => Enum.IsDefined((PowerMode)_mode) ? (PowerMode)_mode : null;

    public void Dispose()
    {
        if (_registration != 0)
        {
            _ = PowerUnregisterFromEffectivePowerModeNotifications(_registration); // Waits for a call that is under way.
            _registration = 0;
        }

        if (_self.IsAllocated)
        {
            _self.Free();
        }
    }

    [UnmanagedCallersOnly]
    private static void OnChange(int mode, nint context)
    {
        if (GCHandle.FromIntPtr(context).Target is PowerModeWatch watch)
        {
            watch._mode = mode;
        }
    }

    [LibraryImport("powrprof")]
    private static partial int PowerRegisterForEffectivePowerModeNotifications(uint version, delegate* unmanaged<int, nint, void> onChange, nint context, out nint registration);

    [LibraryImport("powrprof")]
    private static partial int PowerUnregisterFromEffectivePowerModeNotifications(nint registration);
}
