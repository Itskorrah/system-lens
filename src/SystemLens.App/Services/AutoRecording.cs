using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.History;
using SystemLens.Windows.Machine;

namespace SystemLens.App.Services;

/// <summary>The part without a window, as the window sees it.</summary>
public interface IBackgroundPart
{
    bool IsRunning { get; }

    /// <summary>False when SystemLens has administrator rights now, because the background part would get them too.</summary>
    bool MayStart { get; }
    bool Start();

    /// <summary>Tells it to stay out while a recording runs that was started by hand.</summary>
    IDisposable? HoldBack();
}

internal sealed class BackgroundPart : IBackgroundPart
{
    public bool IsRunning => Presence.Exists(Presence.Background);

    public bool MayStart => !Environment.IsPrivilegedProcess;

    public bool Start()
    {
        try
        {
            using Process? started = MayStart ? Process.Start(new ProcessStartInfo(Environment.ProcessPath!, AutoStartStepHandler.Argument) { WorkingDirectory = AppContext.BaseDirectory }) : null;
            return started is not null;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    public IDisposable? HoldBack() => Presence.Claim(Presence.RecordingByHand);
}

/// <summary>Everything the interface needs to know about automatic recording.</summary>
public sealed class AutoRecording(IOwnStartup startup, IBackgroundPart background, HistoryStore history, Func<IReadOnlyList<FoundGame>> games, Func<string, string?> antiCheatIn, Func<int, string?> programOf)
{
    private const string StatusSetting = "gaming.auto.status";
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> _antiCheat = new(StringComparer.OrdinalIgnoreCase);

    public string Command => startup.Command;
    public AutoStart Start => AutoStartStepHandler.StateOf(startup);
    public IBackgroundPart Background => background;

    /// <summary>Remembers what lies in the folder of a game, because looking through all of them takes a while.</summary>
    public GameJudge Judge => field ??= new(GameCatalog.Load(), folder => _antiCheat.GetOrAdd(folder, antiCheatIn));

    public bool IsPaused
    {
        get => AutoRecorder.IsPaused(history);
        set => AutoRecorder.SetPaused(history, value);
    }

    /// <summary>What the background part does now. Null when it does not run.</summary>
    public AutoStatus? Status
    {
        get
        {
            if (!background.IsRunning)
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<AutoStatus>(history.GetSetting(StatusSetting) ?? "null") ?? new AutoStatus(AutoState.Waiting);
            }
            catch (JsonException)
            {
                return new AutoStatus(AutoState.Waiting);
            }
        }
    }

    public IReadOnlyList<FoundGame> FindGames() => games();

    /// <summary>Which game a running program is, for a recording that was started by hand. Null when it is none that is known.</summary>
    public Judgement? GameOf(IReadOnlyList<int> processes) =>
        processes.Select(programOf).FirstOrDefault(p => p is not null) is { } program && Judge.Judge(program, games(), history.GameChoices()) is { As: JudgedAs.Game } game ? game : null;

    /// <summary>For the background part, so that the window can say what it does.</summary>
    internal static void Publish(HistoryStore history, AutoStatus? status) => history.SetSetting(StatusSetting, JsonSerializer.Serialize(status));
}
