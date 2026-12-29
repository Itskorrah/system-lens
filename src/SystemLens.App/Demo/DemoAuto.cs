using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.Machine;

namespace SystemLens.App.Demo;

internal sealed class DemoOwnStartup : IOwnStartup
{
    private OwnEntry? _entry;

    public string Command { get; } = AutoStartStepHandler.CommandFor(@"C:\Users\Demo\Apps\SystemLens\SystemLens.exe");

    public OwnEntry? Read() => _entry;

    public void Write(OwnEntry? entry) => _entry = entry;
}

/// <summary>Pretends to run as soon as it is started. No program starts.</summary>
internal sealed class DemoBackground(IOwnStartup startup) : IBackgroundPart
{
    private bool _started;

    public bool IsRunning => _started &= startup.Read() is not null;

    public bool MayStart => true;

    public bool Start() => _started = true;

    public IDisposable? HoldBack() => null;
}

/// <summary>The demo PC has games of two launchers, and one that is known for strict anti-cheat.</summary>
internal static class DemoGames
{
    public const string Courier = @"D:\Games\steamapps\common\Star Courier\";

    public static IReadOnlyList<FoundGame> All { get; } =
    [
        new("Star Courier", Courier, "Steam") { Build = "1048233" },
        new("Old Quest", @"C:\Program Files\Old Quest\", "GOG"),
        new("Arena Rivals", @"C:\Program Files\Arena Rivals\", "Epic Games"),
    ];

    public static string? AntiCheatIn(string folder) => folder.Contains("Arena", StringComparison.Ordinal) ? "Example Anti-Cheat" : null;
}

/// <summary>For the icon beside the clock with --demo: a made-up game is in front, and nothing of the real PC is read.</summary>
internal sealed class DemoGameWatch : IGameWatch
{
    private readonly long _start = Environment.TickCount64;

    private bool IsPlaying => (Environment.TickCount64 - _start) / 1000 % 120 is >= 15 and < 105;

    public ProgramInFront? InFront() => IsPlaying ? new ProgramInFront(1, DemoGames.Courier + "StarCourier.exe", true) : null;

    public bool IsRunning(ProgramInFront program) => IsPlaying;

    public IReadOnlyList<int> ProcessesOf(string program) => [1];

    public double GraphicsUse(int process) => 0;

    public IReadOnlyList<FoundGame> Games() => DemoGames.All;

    public string? AntiCheatIn(string folder) => DemoGames.AntiCheatIn(folder);

    public MachineProfile? ReadMachine() => null;

    public bool IsRecordingByHand() => false;
}
