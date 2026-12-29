using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming.Automatic;

namespace SystemLens.App.ViewModels;

/// <summary>The switch "Record my games automatically", which the Gaming page and Settings share.</summary>
public sealed partial class AutoRecordingViewModel(AppServices services, ShellViewModel shell) : ObservableObject
{
    private AutoRecording Auto => services.Auto;

    /// <summary>What Windows really does at sign-in, not what was clicked last.</summary>
    [ObservableProperty]
    public partial bool IsOn { get; private set; }

    /// <summary>What it does now, in one or two sentences.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>What the button beside the text does, or null when there is nothing to do.</summary>
    [ObservableProperty]
    public partial string? ActionLabel { get; private set; }

    public void Refresh()
    {
        AutoStart start = Auto.Start;
        AutoStatus? status = Auto.Status;
        IsOn = start == AutoStart.On;
        (Text, ActionLabel) = (start, status) switch
        {
            (AutoStart.Off, _) => ("Off. SystemLens records only when you press “Start recording”.", null),
            (AutoStart.Foreign, _) => ("Another program uses the name SystemLens for its startup entry, so this cannot be switched on.", null),
            (AutoStart.Elsewhere, _) => ("The startup entry leads to another folder, so games are not recorded from here. This happens when SystemLens was moved. Switch it on to use this copy.", null),
            (AutoStart.SwitchedOff, _) => ("It was set up, but it is off among the startup apps of Windows. Switch it on here to use it again.", null),
            (_, null) => Auto.Background.MayStart ? ("It does not run at the moment. It starts at your next sign-in.", "Start it now")
                : ("It starts at your next sign-in. SystemLens has administrator rights now, and the part in the background should not get them.", null),
            (_, { State: AutoState.Paused }) => ("Paused. No game is recorded until you go on.", "Go on recording"),
            (_, { State: AutoState.Recording, Mode: RecordMode.PlayTime } now) => ($"Counting the play time of {now.Game}.{Problem(now)}", "Pause"),
            (_, { State: AutoState.Recording } now) => ($"Recording {now.Game} since {When.Short(now.Since ?? DateTimeOffset.Now)}. The session appears here when the game ends.{Problem(now)}", "Pause"),
            (_, var now) => ($"Waiting for a game. The icon beside the clock shows that it is there.{Problem(now)}", "Pause"),
        };
    }

    /// <summary>Opens the review. Nothing changes before the user agrees there.</summary>
    [RelayCommand]
    public void Toggle()
    {
        bool enable = !IsOn;
        OnPropertyChanged(nameof(IsOn)); // A click moves the tick by itself. It goes back until the change is made.
        if (shell.HasLayer)
        {
            return;
        }

        shell.Dialog = new PlanDialogViewModel(services, services.Plans.AutoStart(Auto.Command, enable), enable ? "Switch on" : "Switch off", run =>
        {
            shell.Dialog = null;
            if (run is not null && enable && Auto.Start == AutoStart.On && !Auto.Background.IsRunning)
            {
                Auto.IsPaused = false;
                Auto.Background.Start();
            }

            Refresh();
            _ = shell.State.RefreshAsync(); // The startup apps have one entry more or less.
        });
    }

    [RelayCommand]
    public void Act()
    {
        if (Auto.Status is null)
        {
            if (!Auto.Background.Start())
            {
                shell.Notice = "Windows did not start the part of SystemLens that records games.";
            }
        }
        else
        {
            Auto.IsPaused = !Auto.IsPaused;
        }

        Refresh();
        if (Auto.Status is { } status && status.State == AutoState.Paused != Auto.IsPaused)
        {
            (Text, ActionLabel) = Auto.IsPaused ? ("Paused. No game is recorded until you go on.", "Go on recording") : ("Waiting for a game. The icon beside the clock shows that it is there.", "Pause"); // It looks every few seconds.
        }
    }

    private static string Problem(AutoStatus status) => status.Problem is { } problem ? " " + problem : "";
}
