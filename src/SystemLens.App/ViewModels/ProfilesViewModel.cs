using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;
using SystemLens.Core.Profiles;

namespace SystemLens.App.ViewModels;

public sealed partial class ProfileTab(ProfilesViewModel page, Profile profile) : ObservableObject
{
    public Profile Profile { get; } = profile;
    public string Name => Profile.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    public partial bool IsOn { get; set; }

    public string FullName => IsOn ? Name + ", on" : Name;

    public bool IsChosen
    {
        get => page.Current == this;
        set
        {
            if (value)
            {
                page.Current = this;
            }
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsChosen));
}

/// <summary>One setting of a profile that is not on, with the choice to leave it out.</summary>
public sealed partial class ProfileRow(ProfileItemState state, bool isIncluded, Action changed) : ObservableObject
{
    public ProfileItemState State { get; } = state;
    public string Id => State.Item.Setting;
    public string Name => State.State.Setting.Name;
    public string Now => State.State.Now;
    public string After => State.Choice.Name;
    public string Gain => State.Item.Gain;
    public string Loss => State.Item.Loss;
    public bool CanInclude => State.Status == ProfileItemStatus.Offered;
    public string? Note => State.Status switch
    {
        ProfileItemStatus.AlreadySo => "Already set like this, so nothing changes.",
        ProfileItemStatus.LeftAlone => State.State.Reason,
        _ => null,
    };

    [ObservableProperty]
    public partial bool IsIncluded { get; set; } = isIncluded && state.Status == ProfileItemStatus.Offered;

    partial void OnIsIncludedChanged(bool value) => changed();
}

/// <summary>One setting of the profile that is on.</summary>
public sealed record ActiveRow(ActiveItem Item)
{
    public string Name => Item.Step.Name;
    public string Now => Item.Now;
    public string After => Item.Afterwards;
    public string? Note => Explain(Item);
    public bool IsProblem => Item.Status == ActiveItemStatus.Blocked;

    internal static string? Explain(ActiveItem item) => item.Status switch
    {
        ActiveItemStatus.Changed => "You or another program changed it since. This newer choice stays.",
        ActiveItemStatus.AsBefore => "It is already as it was before.",
        ActiveItemStatus.Blocked => "It cannot be put back now. " + item.Reason,
        _ => null,
    };
}

/// <summary>Settings that belong together, switched on after a review and put back together later.</summary>
public sealed partial class ProfilesViewModel : PageViewModel
{
    private const string Gaming = "gaming";
    private readonly AppServices _services;
    private readonly ProfileState _state;
    private readonly ShellViewModel _shell;
    private readonly HashSet<string> _takenOut = [];
    private (GameSession Before, GameSession After)? _pair;
    private int _reading;

    public ProfilesViewModel(AppServices services, ProfileState state, ShellViewModel shell)
        : base("profiles", "Profiles", "\uE8AB")
    {
        _services = services;
        _state = state;
        _shell = shell;
        Tabs = [.. services.ProfileList.Profiles.Select(p => new ProfileTab(this, p))];
        Current = Tabs[0];
        state.Changed += (_, _) =>
        {
            ShowActive();
            if (IsShown)
            {
                _ = ReloadAsync();
            }
        };
    }

    public IReadOnlyList<ProfileTab> Tabs { get; }

    [ObservableProperty]
    public partial ProfileTab Current { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ProfileRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ActiveRow> ActiveRows { get; private set; } = [];

    /// <summary>Heads the column with the state before. While another profile is on, that is the state after it has ended.</summary>
    [ObservableProperty]
    public partial string NowLabel { get; private set; } = "Now";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsPreparing { get; private set; }

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    public partial string? ActiveTitle { get; private set; }

    [ObservableProperty]
    public partial string ActiveDetail { get; private set; } = "";

    [ObservableProperty]
    public partial string EndLabel { get; private set; } = "";

    /// <summary>Something is left that cannot be put back now, so there is a way to be done with it.</summary>
    [ObservableProperty]
    public partial bool CanLetGo { get; private set; }

    [ObservableProperty]
    public partial string? MeasureText { get; private set; }

    [ObservableProperty]
    public partial string MeasureLabel { get; private set; } = "";

    /// <summary>True while the profile on screen is the one that is on.</summary>
    public bool IsCurrentOn => _state.Active?.Id == Current.Profile.Id;
    public bool IsCurrentOff => !IsCurrentOn;
    public bool CanReview => !IsPreparing && IsCurrentOff && Rows.Any(r => r.IsIncluded);
    public string ReviewLabel => _state.Active is null ? "Review and switch on" : $"Review and switch to {Current.Name}";

    public string ChosenText
    {
        get
        {
            int chosen = Rows.Count(r => r.IsIncluded);
            int offered = Rows.Count(r => r.CanInclude);
            return Rows.Count == 0 ? ""
                : offered == 0 ? "There is nothing to switch on. " + (Rows.All(r => r.State.Status == ProfileItemStatus.AlreadySo) ? "All of this is set already." : "What is left cannot be changed here.")
                : chosen == 0 ? "You took everything out."
                : $"{Format.Plural(chosen, "setting changes", "settings change")}. Nothing changes until you confirm.";
        }
    }

    protected override void OnShown() => _ = _state.RefreshAsync(); // Leads to a reload of the page as well.

    /// <summary>Shows one profile, for example from search or the marker beside the pages.</summary>
    public void Open(string id)
    {
        Current = Tabs.FirstOrDefault(t => t.Profile.Id == id) ?? Current;
        _shell.SelectedPage = this;
    }

    public async Task ReloadAsync()
    {
        int reading = ++_reading;
        Profile profile = Current.Profile;
        ActiveProfile? active = _state.Active;
        try
        {
            (IReadOnlyList<ProfileItemState> items, (GameSession, GameSession)? pair) = await Task.Run(() => (
                ProfileItemState.Of(profile, _services.Settings, _services.WindowsSettings, active?.Id == profile.Id ? null : active),
                profile.Id == Gaming && active?.Id == Gaming ? SessionComparison.Around(_services.History.Sessions(), active.Since) : null));
            if (reading != _reading)
            {
                return;
            }

            Problem = _state.Problem ?? "";
            _pair = pair;
            Rows = [.. items.Select(i => new ProfileRow(i, !_takenOut.Contains(profile.Id + "/" + i.Item.Setting), OnIncludedChanged))];
            NowLabel = active is null || active.Id == profile.Id ? "Now" : $"After {active.Name} ends";
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (reading != _reading)
            {
                return;
            }

            Problem = "The profile could not be read. " + ex.Message;
            Rows = [];
            _pair = null;
        }

        ShowMeasure(profile, active);
        Announce();
    }

    [RelayCommand]
    public async Task ReviewAsync()
    {
        if (!CanReview)
        {
            return;
        }

        Profile profile = Current.Profile;
        HashSet<string> chosen = [.. Rows.Where(r => r.IsIncluded).Select(r => r.Id)];
        IsPreparing = true;
        Problem = "";
        try
        {
            (ActiveProfile? ending, ProposedPlan? plan) = await Task.Run(() =>
            {
                ActiveProfile? on = _services.Profiles.Read(); // Not the one on screen, which can be minutes old.
                return on?.Items.Any(i => i.Status == ActiveItemStatus.Blocked) == true ? (on, null)
                    : (on, _services.Plans.SwitchOn(profile, [.. ProfileItemState.Of(profile, _services.Settings, _services.WindowsSettings, on).Where(i => chosen.Contains(i.Item.Setting))], on));
            });
            if (plan is null)
            {
                Problem = $"{ending!.Name} cannot end completely now, so {profile.Name} cannot start. End {ending.Name} first, and leave the rest as it is if you have to.";
                return;
            }

            _shell.Dialog = new PlanDialogViewModel(_services, plan, ending is null ? "Switch on" : "Switch", profile, ending, OnClosed);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            Problem = "The review could not be prepared. " + ex.Message;
        }
        finally
        {
            IsPreparing = false;
        }
    }

    /// <summary>Shows what goes back and what stays, and ends the profile after a yes.</summary>
    [RelayCommand]
    public async Task EndAsync()
    {
        await _state.RefreshAsync();
        if (_state.Active is { } active && !_shell.HasLayer)
        {
            End(active, null);
        }
    }

    public void End(ActiveProfile active, Action<ActionRun?>? closed) => _shell.Dialog = new PlanDialogViewModel(_services, active, run =>
    {
        OnClosed(run);
        closed?.Invoke(run);
    });

    [RelayCommand]
    public async Task LetGoAsync()
    {
        try
        {
            await Task.Run(_services.Profiles.LetGo);
            _shell.Notice = "The profile has ended. What was left of it stays as it is now. History can still undo it.";
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Problem = "This could not be saved. " + ex.Message;
        }

        await _state.RefreshAsync();
    }

    [RelayCommand]
    public void OpenLink(ProfileLink link) => _shell.Navigate(link.Page);

    [RelayCommand]
    public async Task MeasureAsync()
    {
        (GameSession Before, GameSession After)? pair = _pair;
        _shell.SelectedPage = _shell.Gaming;
        if (pair is { } two)
        {
            await _shell.Gaming.CompareSessions(two.Before.Id, two.After.Id);
        }
    }

    partial void OnCurrentChanged(ProfileTab value)
    {
        foreach (ProfileTab tab in Tabs)
        {
            tab.Refresh();
        }

        if (IsShown)
        {
            _ = ReloadAsync();
        }

        Announce();
    }

    private void OnClosed(ActionRun? run)
    {
        _shell.Dialog = null;
        _ = _state.RefreshAsync(); // Also without a run, because one profile can have ended before the next failed to start.
        if (run is not null)
        {
            if (_shell.Changes.Timeline is not null)
            {
                _ = _shell.Changes.RefreshAsync(); // So that a comparison of two sessions knows about it.
            }
        }
    }

    private void OnIncludedChanged()
    {
        foreach (ProfileRow row in Rows.Where(r => r.CanInclude))
        {
            _ = row.IsIncluded ? _takenOut.Remove(Current.Profile.Id + "/" + row.Id) : _takenOut.Add(Current.Profile.Id + "/" + row.Id);
        }

        Announce();
    }

    private void ShowActive()
    {
        ActiveProfile? active = _state.Active;
        foreach (ProfileTab tab in Tabs)
        {
            tab.IsOn = tab.Profile.Id == active?.Id;
        }

        ActiveRows = [.. (active?.Items ?? []).Select(i => new ActiveRow(i))];
        ActiveTitle = active is null ? null : active.IsPartlyEnded ? active.Name + " has not ended completely" : $"{active.Name} is on since {When.Short(active.Since)}";
        ActiveDetail = active is null ? ""
            : active.IsPartlyEnded ? $"{Format.Plural(active.Items.Count, "setting is", "settings are")} left. Try again, or leave the rest as it is now."
            : active.WasInterrupted ? "SystemLens stopped while it was switching this on, so a part may be missing. End it to put everything back."
            : "It stays on until you end it, also after a restart or when SystemLens is closed.";
        EndLabel = active is null ? "" : active.IsPartlyEnded ? "Try again" : "End " + active.Name;
        CanLetGo = active?.Items.Any(i => i.Status == ActiveItemStatus.Blocked) == true || active?.IsPartlyEnded == true;
        Announce();
    }

    private void ShowMeasure(Profile profile, ActiveProfile? active)
    {
        MeasureText = profile.Id != Gaming ? null
            : _pair is { } pair ? $"You recorded {SessionRow.ShortName(pair.Before.App)} before you switched the profile on and again since."
            : active?.Id == Gaming ? "Now record the same scene of the same game again, for as long as before. SystemLens then compares the two sessions."
            : "Record a session of your game first. Then switch the profile on and record the same scene again. SystemLens says whether the difference is larger than normal.";
        MeasureLabel = _pair is null ? "Record a session" : "Compare the two";
    }

    private void Announce()
    {
        foreach (string name in new[] { nameof(IsCurrentOn), nameof(IsCurrentOff), nameof(CanReview), nameof(ReviewLabel), nameof(ChosenText) })
        {
            OnPropertyChanged(name);
        }
    }
}
