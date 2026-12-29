using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Native;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Gaming;

/// <summary>Looks at the window in front. No process is opened, and titles are never read.</summary>
public sealed class GameWatch : IGameWatch
{
    /// <summary>The program file that a process runs, or null when Windows does not say.</summary>
    public static string? PathOf(int process) => ProgramNative.PathOf(process);

    private readonly GameLibraries _libraries = new(GameCatalog.Load());
    private (int Id, string? Path) _last;

    public ProgramInFront? InFront()
    {
        nint window = WindowNative.Foreground();
        int process = WindowNative.OwnerOf(window);
        if (process == 0)
        {
            return null;
        }

        // The number of a process can be given out again, so a path is only good for as long as the same one stays in front.
        string? path = _last.Id == process ? _last.Path : ProgramNative.PathOf(process);
        _last = (process, path);
        return path is null ? null : new ProgramInFront(process, path, WindowNative.PlaceOf(window)?.FillsDisplay == true);
    }

    public bool IsRunning(ProgramInFront program) => ProgramNative.PathOf(program.Id)?.Equals(program.Path, StringComparison.OrdinalIgnoreCase) == true;

    public IReadOnlyList<int> ProcessesOf(string program) => ProgramNative.ProcessesOf(program);

    public double GraphicsUse(int process)
    {
        using var telemetry = new WindowsTelemetrySource();
        try
        {
            _ = telemetry.Read(includeProcesses: false);
            Thread.Sleep(500); // Load is a difference between two moments.
            SystemSample sample = telemetry.Read(includeProcesses: true);
            return sample.Processes.FirstOrDefault(p => p.Id == process)?.GpuPercent ?? 0;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    public IReadOnlyList<FoundGame> Games() => _libraries.Read();

    public string? AntiCheatIn(string folder) => _libraries.AntiCheatIn(folder);

    public MachineProfile? ReadMachine()
    {
        try
        {
            return MachineProfileReader.Read();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Management.ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            return null; // The session then says less about the PC.
        }
    }

    public bool IsRecordingByHand() => Presence.Exists(Presence.RecordingByHand);
}
