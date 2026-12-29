using System.Diagnostics;
using System.IO;
using SystemLens.App.Demo;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.History;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Native;

namespace SystemLens.App.Services;

/// <summary>
/// The part of SystemLens that starts with Windows: an icon beside the clock, and one thread that looks for a game every few
/// seconds. It ends by itself when the startup entry is gone, so undoing the switch is all it takes to be rid of it.
/// </summary>
internal sealed class BackgroundHost : ITrayOwner, IDisposable
{
    private const int Open = 1;
    private const int Pause = 2;
    private const int Quit = 3;
    private readonly bool _isDemo;
    private readonly HistoryStore _history;
    private readonly AutoRecorder _recorder;
    private readonly IOwnStartup? _startup;
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly TrayIcon _icon;
    private volatile bool _stops;
    private volatile AutoStatus _status = new(AutoState.Waiting);

    private BackgroundHost(HistoryStore history, IGameWatch watch, IGameRecorder recorder, IOwnStartup? startup, bool isDemo)
    {
        (_history, _startup, _isDemo) = (history, startup, isDemo);
        _recorder = new AutoRecorder(watch, recorder, history);
        _status = _recorder.Status;
        _icon = new TrayIcon(this);
        _recorder.Asked += question => _icon.Tell($"Is {question.Name} a game?", "SystemLens can record it. Open SystemLens and answer on the Gaming page. It asks only once.");
        _thread = new Thread(Work) { Name = "Games", IsBackground = true, Priority = ThreadPriority.BelowNormal };
    }

    public string Tip => (_isDemo ? "SystemLens demo: " : "SystemLens: ") + _status switch
    {
        { State: AutoState.Paused } => "recording is paused",
        { State: AutoState.Recording, Mode: RecordMode.PlayTime } now => $"counting the play time of {now.Game}",
        { State: AutoState.Recording } now => $"recording {now.Game}",
        _ => "waiting for a game",
    };

    /// <summary>Returns when the icon is gone. The exit code says whether it could start.</summary>
    public static int Run(bool isDemo)
    {
        using EventWaitHandle? only = Presence.Claim(isDemo ? Presence.Background + ".Demo" : Presence.Background);
        if (only is null)
        {
            return 0; // It already runs.
        }

        try
        {
            string folder = isDemo ? Directory.CreateTempSubdirectory("systemlens-demo-").FullName : DataPlace.Create();
            using var history = new HistoryStore(Path.Combine(folder, DataPlace.HistoryFile));
            using var host = isDemo ? new BackgroundHost(history, new DemoGameWatch(), new DemoGameRecorder(new DemoTelemetry()), null, isDemo)
                : new BackgroundHost(history, new GameWatch(), new GameRecorder(), new OwnStartup(Environment.ProcessPath!), isDemo);
            host._thread.Start();
            host._icon.Run();
            host.Stop();
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or System.ComponentModel.Win32Exception)
        {
            return 1; // Nobody is there to read a message at sign-in. The window says what is wrong with the history file.
        }
    }

    public IReadOnlyList<TrayEntry> Menu() =>
    [
        new(Open, "Open SystemLens"),
        new(0, ""),
        new(Pause, AutoRecorder.IsPaused(_history) ? "Go on recording" : "Pause recording"),
        new(Quit, "Quit"),
    ];

    public void Choose(int id)
    {
        switch (id)
        {
            case Open:
                ((ITrayOwner)this).Open();
                break;
            case Pause:
                AutoRecorder.SetPaused(_history, !AutoRecorder.IsPaused(_history));
                _wake.Set();
                break;
            case Quit:
                _icon.Quit();
                break;
        }
    }

    void ITrayOwner.Open()
    {
        try
        {
            using Process? window = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, _isDemo ? "--demo" : "") { WorkingDirectory = AppContext.BaseDirectory });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            _icon.Tell("SystemLens did not open", "Windows did not start it. Open it from its folder.");
        }
    }

    public void SessionEnds() => Stop();

    public void Dispose()
    {
        Stop();
        _icon.Dispose();
        _wake.Dispose();
    }

    private void Stop()
    {
        _stops = true;
        if (_thread.IsAlive)
        {
            _wake.Set();
            _thread.Join();
        }
    }

    private void Work()
    {
        long nextPrune = 0;
        AutoRecording.Publish(_history, _status);
        while (!_stops)
        {
            try
            {
                if (Environment.TickCount64 >= nextPrune)
                {
                    _history.ReduceSessions(DateTimeOffset.UtcNow);
                    nextPrune = Environment.TickCount64 + (long)TimeSpan.FromHours(12).TotalMilliseconds;
                }

                if (_startup is not null && AutoStartStepHandler.StateOf(_startup) is not (AutoStart.On or AutoStart.SwitchedOff))
                {
                    _icon.Quit();
                    break;
                }

                if (_recorder.Look())
                {
                    bool hasStopped = _status.State == AutoState.Recording && _recorder.Status.State != AutoState.Recording;
                    _status = _recorder.Status;
                    AutoRecording.Publish(_history, _status);
                    _icon.Refresh();
                    if (hasStopped)
                    {
                        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true); // The frames of a long game are gone, so Windows gets the memory back.
                    }
                }
            }
            catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // The history file can be busy for a moment. The next look tries again.
            }

            _wake.WaitOne(AutoRecorder.LookEvery);
        }

        _recorder.Finish();
        try
        {
            AutoRecording.Publish(_history, null);
        }
        catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            // The window also sees that nothing runs any more.
        }
    }
}

/// <summary>Where SystemLens keeps its own files.</summary>
internal static class DataPlace
{
    public const string HistoryFile = "history.db";

    public static string Create() => Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SystemLens")).FullName;
}
