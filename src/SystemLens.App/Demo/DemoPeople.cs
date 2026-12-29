using System.Collections.Concurrent;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>Two made-up people. One of them has left a game launcher open.</summary>
internal sealed class DemoUsers : IUserSessions
{
    public const int Alex = 1;
    public const int Sam = 2;

    public IReadOnlyList<UserSession> Read() => [new(Alex, "Alex", true, DateTimeOffset.Now.AddHours(-3.2)), new(Sam, "Sam", false, DateTimeOffset.Now.AddHours(-26))];
}

/// <summary>Remembers what was set for made-up processes.</summary>
internal sealed class DemoTuner : IProcessTuner
{
    private readonly ConcurrentDictionary<(int, TuneKind), long> _set = [];

    public int Processors => 16;

    public long? Get(RunningProcess process, TuneKind kind) => process.Name is "MsMpEng.exe" ? null : _set.TryGetValue((process.Id, kind), out long value) ? value : kind switch
    {
        TuneKind.Priority => (long)ProcessPriority.Normal,
        TuneKind.Efficiency => 0,
        _ => TuneStepHandler.All(Processors),
    };

    public bool MayChange(RunningProcess process) => process.Name is not "MsMpEng.exe";

    public void Set(RunningProcess process, TuneKind kind, long value) => _set[(process.Id, kind)] = value;
}

internal static class DemoAppUse
{
    private static readonly (string Program, string Title, double Minutes, double Gigabytes, int Every)[] Apps =
    [
        ("StarCourier.exe", "Star Courier", 96, 4.2, 2), ("WebBrowser.exe", "Web Browser", 41, 2.6, 1), ("CodeEditor.exe", "Code Editor", 33, 5.1, 1), ("PhotoStudio.exe", "Photo Studio", 28, 9.4, 4),
        ("MsMpEng.exe", "Antimalware Service Executable", 12, 6.8, 1), ("svchost.exe", "Host Process for Windows Services", 9, 1.9, 1), ("CloudDrive.exe", "Cloud Drive", 6, 3.3, 1), ("Chat.exe", "Chat", 5, 0.4, 1),
        ("dwm.exe", "Desktop Window Manager", 14, 0, 1), ("explorer.exe", "Windows Explorer", 3, 0.6, 1), ("SearchIndexer.exe", "Microsoft Windows Search Indexer", 2, 0.8, 1), ("GameLauncher.exe", "Game Launcher", 1.5, 0.2, 2),
    ];

    public static void Fill(HistoryStore history, DateOnly today)
    {
        var random = new Random(21);
        for (int day = 0; day < 26; day++)
        {
            history.AddAppUses(today.AddDays(-day), [.. Apps.Where(a => day % a.Every == 0).Select(a =>
                new AppUse(a.Program, a.Title, TimeSpan.FromMinutes(a.Minutes * (0.5 + random.NextDouble()) * (day == 0 ? 0.4 : 1)), (long)(a.Gigabytes * (0.5 + random.NextDouble()) * (1L << 30))))]);
        }
    }
}
