using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Settings;

namespace SystemLens.App.ViewModels;

/// <summary>One line under "Switch to". Without a choice it stands for leaving the setting alone.</summary>
public sealed class SettingOption(SettingRow row, SettingChoice? choice) : ObservableObject
{
    public SettingChoice? Choice { get; } = choice;
    public string Name => Choice?.Name ?? "Leave it";
    public string Effect => Choice?.Effect ?? "It stays as it is now: " + row.Now + ".";
    public string FullName => row.Name + ": " + Name;

    public bool IsChosen
    {
        get => row.Chosen == Choice;
        set
        {
            if (value)
            {
                row.Chosen = Choice;
            }
        }
    }

    internal void Refresh() => OnPropertyChanged(nameof(IsChosen));
}

public sealed partial class SettingRow : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Now}";

    private readonly Action _choiceChanged;

    public SettingRow(SettingState state, SettingChoice? chosen, Action choiceChanged)
    {
        State = state;
        _choiceChanged = choiceChanged;
        SettingChoice[] offered = [.. state.Offered];
        Options = offered.Length == 0 ? [] : [new SettingOption(this, null), .. offered.Select(c => new SettingOption(this, c))];
        Chosen = offered.Contains(chosen) ? chosen : null;
    }

    public SettingState State { get; }
    public string Id => State.Setting.Id;
    public string Name => State.Setting.Name;
    public string What => State.Setting.What;
    public string Now => State.Now;
    public string Normally => State.DefaultText;
    public string? Limits => State.Setting.Limits;
    public string? Downside => State.Setting.Downside;
    public string? Speed => State.Setting.Speed;
    public bool LacksRights => State.LacksRights;

    /// <summary>What is unusual about how it is changed.</summary>
    public string? Note
    {
        get
        {
            WindowsSetting setting = State.Setting;
            string?[] parts =
            [
                setting.Undocumented ? "Microsoft does not describe this, so an update of Windows can change or ignore it." : null,
                setting.Scope == SettingScope.Pc && !State.LacksRights ? "It applies to everyone who uses this PC." : null,
                setting.IsPolicy ? "Windows takes it as a rule and may then say that your organisation manages some settings." : null,
                setting.Takes switch
                {
                    SettingTakes.Restart => "You see the change after a restart.",
                    SettingTakes.SignOut => "You see the change after you sign out and in again.",
                    SettingTakes.Explorer => "You see the change after you sign out and in again, or restart Windows Explorer on the page Activity.",
                    SettingTakes.App => "You see the change the next time the app starts.",
                    _ => null,
                },
            ];
            return string.Join(" ", parts.OfType<string>()) is { Length: > 0 } text ? text : null;
        }
    }

    public string SourceLabel => State.Setting.Undocumented ? "Read where it is described" : "Read about it at Microsoft";
    public string LimitsLabel => State.Setting.Group == SettingGroup.Privacy ? "What it stops" : "Good to know";
    public string? Page => State.Setting.Page;
    public string Source => State.Setting.Source;
    public IReadOnlyList<SettingOption> Options { get; }

    /// <summary>Why it, or one of its choices, cannot be changed here.</summary>
    public string? WhyNot => State.Reason ?? (State.Setting.Choices.FirstOrDefault(c => c.OnlyInWindows is not null && c != State.Current) is { } left ? $"{left.Name}: {left.OnlyInWindows}" : null);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Change), nameof(HasChange))]
    public partial SettingChoice? Chosen { get; set; }

    public bool HasChange => Chosen is not null;

    public string Change => Chosen is { } chosen ? "To: " + chosen.Name
        : Options.Count > 0 ? "Can be changed"
        : State.Reason == SettingsCheck.Managed ? "Managed"
        : State.LacksRights ? "Needs rights"
        : State.CanChange || State.Setting.OnlyInWindows is not null ? "In Windows Settings"
        : "Left alone";

    partial void OnChosenChanged(SettingChoice? value)
    {
        foreach (SettingOption option in Options)
        {
            option.Refresh();
        }

        _choiceChanged();
    }
}

/// <summary>Settings and tweaks of Windows: what they do, how they are set, and a reviewed way to switch most of them.</summary>
public sealed partial class WindowsSettingsViewModel(AppServices services, ShellViewModel shell) : PageViewModel("windows-settings", "Windows settings", "\uE9E9")
{
    private IReadOnlyList<SettingRow> _all = [];
    private string? _open;
    private int _reading;

    public RightsViewModel Rights => shell.Rights;

    /// <summary>What the two groups of tweaks mean. Null for ordinary settings.</summary>
    public string? About => Group switch
    {
        SettingGroup.Recommended => "Little to lose for most people, and easy to put back. None of these is needed, and nothing is chosen for you.",
        SettingGroup.Advanced => "For people who know why they want it. Read the downside first. Something you use may stop working.",
        _ => null,
    };

    public string TermLabel => About is null ? "What is “not set”?" : "What do tweaks do?";
    public string TermTopic => About is null ? "windows-settings" : "tweaks";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(About), nameof(TermLabel), nameof(TermTopic))]
    public partial SettingGroup Group { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SettingRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial SettingRow? Current { get; set; }

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsPreparing { get; private set; }

    public bool HasCurrent => Current is not null;
    public bool CanReview => !IsPreparing && _all.Any(r => r.HasChange);

    public string ChosenText => _all.Where(r => r.HasChange).Select(r => r.Name).ToArray() is { Length: > 0 } names
        ? Format.Plural(names.Length, "change", "changes") + " chosen: " + string.Join(", ", names)
        : "Choose what to change. Nothing changes until you confirm.";

    protected override void OnShown() => _ = ReloadAsync();

    /// <summary>Shows one setting, for example from search.</summary>
    public void Open(string id)
    {
        SettingGroup group = services.Settings.Find(id)?.Group ?? Group;
        _open = id;
        shell.SelectedPage = this;
        if (Group == group)
        {
            ShowGroup();
        }
        else
        {
            Group = group; // Shows it as well, and that uses up the wish to open this one.
        }
    }

    public void Show(SettingGroup group)
    {
        shell.SelectedPage = this;
        Group = group;
    }

    /// <summary>Reads again each time the page is shown, because settings also change in Windows Settings. Choices stay.</summary>
    [RelayCommand]
    public async Task ReloadAsync()
    {
        int reading = ++_reading;
        try
        {
            IReadOnlyList<SettingState> states = await Task.Run(() => SettingsCheck.Of(services.Settings, services.WindowsSettings));
            if (reading == _reading)
            {
                Dictionary<string, SettingChoice?> chosen = _all.ToDictionary(r => r.Id, r => r.Chosen);
                _open ??= Current?.Id;
                Problem = "";
                _all = [.. states.Select(s => new SettingRow(s, chosen.GetValueOrDefault(s.Setting.Id), OnChoiceChanged))];
                ShowGroup();
                OnChoiceChanged();
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            if (reading == _reading)
            {
                Problem = "The settings could not be read. " + ex.Message;
                _all = [];
                ShowGroup();
                OnChoiceChanged();
            }
        }
    }

    [RelayCommand]
    public async Task ReviewAsync()
    {
        if (!CanReview)
        {
            return;
        }

        SettingRequest[] chosen = [.. _all.Where(r => r.HasChange).Select(r => new SettingRequest(r.State.Setting, r.Chosen!))];
        IsPreparing = true;
        Problem = "";
        try
        {
            ProposedPlan plan = await Task.Run(() => services.Plans.ChangeSettings(chosen));
            int count = plan.Plan.Steps.Count;
            shell.Dialog = new PlanDialogViewModel(services, plan, count == 1 ? "Change it" : $"Change {Format.Count(count)} settings", OnReviewClosed);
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

    [RelayCommand]
    public void OpenWindowsSettings() => shell.Navigate("ms-settings:");

    [RelayCommand]
    public void OpenPage()
    {
        if (Current?.Page is { } page)
        {
            shell.Navigate(page);
        }
    }

    [RelayCommand]
    public void OpenSource()
    {
        if (Current is { } row && shell.CanLeaveApp())
        {
            shell.Notice = WindowsLinks.OpenWeb(row.Source) ? null : "Windows could not open that page.";
        }
    }

    private void OnReviewClosed(ActionRun? run)
    {
        shell.Dialog = null;
        if (run is not null)
        {
            HashSet<string> tried = [.. run.Plan.Steps.OfType<SettingStep>().Select(s => s.SettingId)];
            foreach (SettingRow row in _all.Where(r => tried.Contains(r.Id)))
            {
                row.Chosen = null; // Also after an undo, so that nothing waits for a second review by accident.
            }

            _ = ReloadAsync();
        }
    }

    partial void OnGroupChanged(SettingGroup value) => ShowGroup();

    private void ShowGroup()
    {
        Rows = [.. _all.Where(r => r.State.Setting.Group == Group)];
        Current = Rows.FirstOrDefault(r => r.Id == _open) ?? (Rows.Count > 0 ? Rows[0] : null);
        if (Rows.Count > 0)
        {
            _open = null;
        }
    }

    private void OnChoiceChanged()
    {
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ChosenText));
    }
}
