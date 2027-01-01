using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Knowledge;

namespace SystemLens.App.ViewModels;

public abstract class PageViewModel(string id, string title, string icon) : ObservableObject
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public string Icon { get; } = icon;

    /// <summary>Everyday words that lead to this page in the search.</summary>
    public virtual string SearchWords => "";

    /// <summary>The parts of this page that the search leads to. Every tab needs one.</summary>
    public virtual IEnumerable<PagePlace> Places => [];

    /// <summary>
    /// Shows each state of the page that is worth a look, one after the other, and calls <paramref name="look"/> with a short name for it.
    /// The screen tests and --capture both use it, so what is drawn is also what is checked. Runs on the demo PC only.
    /// </summary>
    internal virtual Task WalkAsync(Func<string, Task> look) => Task.CompletedTask;

    /// <summary>True while this page is on screen. Pages skip live updates when it is not.</summary>
    public bool IsShown { get; private set; }

    public void Show()
    {
        IsShown = true;
        OnShown();
    }

    public void Hide()
    {
        IsShown = false;
        OnHidden();
    }

    protected virtual void OnShown()
    {
    }

    protected virtual void OnHidden()
    {
    }
}

/// <param name="Words">Everyday words for it, also wrong ones that people use.</param>
/// <param name="View">Shows that part. The page itself is opened first.</param>
public sealed record PagePlace(string Title, string Words, Action View);

/// <summary>Pages that belong together, under one heading at the left.</summary>
public sealed record NavSection(string Title, IReadOnlyList<PageViewModel> Pages);

/// <param name="Section">The heading above it. Empty for Overview, which stands alone.</param>
public sealed record NavEntry(PageViewModel Page, string Section)
{
    public string Title => Page.Title;
    public string Icon => Page.Icon;

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Title;
}

public sealed partial class ShellViewModel : ObservableObject
{
    private readonly AppServices _services;

    public ShellViewModel(AppServices services)
    {
        _services = services;
        State = new SystemState(services);
        Changes = new ChangeState(services, State);
        ProfileOn = new ProfileState(services, State);
        Explain = new ExplainViewModel(services, State, this);
        Storage = new StorageViewModel(services, State, this);
        WindowsSettings = new WindowsSettingsViewModel(services, this);
        Auto = new AutoRecordingViewModel(services, this);
        Rights = new RightsViewModel(services, this);
        Gaming = new GamingViewModel(services, State, Changes, this);
        Profiles = new ProfilesViewModel(services, ProfileOn, this);
        Connection = new ConnectionViewModel(services, this);
        Maintenance = new MaintenanceViewModel(services, State, this);
        Developer = new DeveloperViewModel(services, State, this);
        ProfileOn.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(ProfileMarker));
            OnPropertyChanged(nameof(ProfileMarkerDetail));
            OnPropertyChanged(nameof(ProfileMarkerName));
        };
        Sections =
        [
            new("", [new OverviewViewModel(services, State, this)]),
            new("Watch",
            [
                new ActivityViewModel(services, State, this),
                new ChangesViewModel(Changes, this),
            ]),
            new("This PC",
            [
                new MachineViewModel(State),
                Storage,
                new AppsViewModel(this, services),
                new StartupViewModel(services, State, this),
                Connection,
            ]),
            new("Look after",
            [
                Maintenance,
                new HistoryViewModel(services, State, this),
            ]),
            new("Improve",
            [
                WindowsSettings,
                Profiles,
                new ExperimentsViewModel(services, State, this),
            ]),
            new("Made for",
            [
                Gaming,
                Developer,
            ]),
        ];
        Pages = [.. Sections.SelectMany(s => s.Pages)];
        Navigation = [.. Sections.SelectMany(s => s.Pages.Select(p => new NavEntry(p, s.Title)))];
        Settings = new SettingsViewModel(services, this);
        Search = new SearchViewModel(this, services);
        SelectedPage = Pages[0];
    }

    public SystemState State { get; }
    public ChangeState Changes { get; }
    public ExplainViewModel Explain { get; }
    public StorageViewModel Storage { get; }
    public WindowsSettingsViewModel WindowsSettings { get; }
    public AutoRecordingViewModel Auto { get; }
    public RightsViewModel Rights { get; }
    public GamingViewModel Gaming { get; }
    public ProfileState ProfileOn { get; }
    public ProfilesViewModel Profiles { get; }
    public ConnectionViewModel Connection { get; }
    public MaintenanceViewModel Maintenance { get; }
    public DeveloperViewModel Developer { get; }

    /// <summary>Says beside every page that a profile is on. Null when none is.</summary>
    public string? ProfileMarker => ProfileOn.Active is not { } active ? null : active.IsPartlyEnded ? active.Name + " is partly on" : active.Name + " is on";
    public string ProfileMarkerDetail => ProfileOn.Active is { } active ? "since " + When.Short(active.Since) : "";
    public string ProfileMarkerName => $"{ProfileMarker} {ProfileMarkerDetail}. Open Profiles";
    public IReadOnlyList<NavSection> Sections { get; }

    /// <summary>All pages in the order of the list at the left. Ctrl and a number opens one of the first ten.</summary>
    public IReadOnlyList<PageViewModel> Pages { get; }
    public IReadOnlyList<NavEntry> Navigation { get; }
    public SettingsViewModel Settings { get; }
    public SearchViewModel Search { get; }
    public bool IsDemo => _services.IsDemo;

    /// <summary>Stays on screen, because every page shows and changes what belongs to the other account.</summary>
    public string? AccountNotice => _services.OtherAccount is not { } other ? null
        : $"SystemLens runs as {other.RunsAs}, but {other.SignedIn} is signed in to Windows. The settings, startup apps and Store apps you see and change here belong to {other.RunsAs}. "
        + $"To change those of {other.SignedIn}, close SystemLens and start it without administrator rights.";

    internal void SetAccount(Windows.Machine.OtherAccount? other)
    {
        _services.OtherAccount = other;
        OnPropertyChanged(nameof(AccountNotice));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMain), nameof(SelectedEntry), nameof(SelectedFooter))]
    public partial PageViewModel? SelectedPage { get; set; }

    /// <summary>What the main list has selected. Null while Settings is open, because that is in the list below.</summary>
    public PageViewModel? SelectedMain
    {
        get => Pages.Contains(SelectedPage) ? SelectedPage : null;
        set => SelectedPage = value ?? SelectedPage;
    }

    /// <inheritdoc cref="SelectedMain" />
    public NavEntry? SelectedEntry
    {
        get => Navigation?.FirstOrDefault(e => e.Page == SelectedPage);
        set => SelectedPage = value?.Page ?? SelectedPage;
    }

    public PageViewModel? SelectedFooter
    {
        get => SelectedPage == Settings ? Settings : null;
        set => SelectedPage = value ?? SelectedPage;
    }

    public IReadOnlyList<PageViewModel> FooterPages => [Settings];

    /// <summary>The review dialog, when open. It covers the window until the user decides.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial PlanDialogViewModel? Dialog { get; set; }

    /// <summary>A question that comes before a review, such as a new name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial PlacePromptViewModel? Prompt { get; set; }

    /// <summary>Says so when a change is running, because closing now would cut it off.</summary>
    public bool MayCloseNow()
    {
        if (Dialog is not { Phase: PlanPhase.Running })
        {
            return true;
        }

        Notice = "A change is still running. Stop it or let it finish before closing.";
        return false;
    }

    /// <summary>True while the page behind must wait for an answer.</summary>
    /// <summary>
    /// Shows what will be installed or updated, or starts it at once if the user switched the review off for that. Any other
    /// kind of change always waits for the confirmation. See ADR 24.
    /// </summary>
    internal void ReviewApps(ProposedPlan plan, string verb, Action<ActionRun?> closed)
    {
        int count = plan.Plan.Steps.Count;
        bool atOnce = _services.AppChoices.MayStart(plan.Plan);
        Dialog = new PlanDialogViewModel(_services, plan, count == 1 ? verb : $"{verb} {Format.Count(count)} apps", closed) { StartsAtOnce = atOnce };
        if (atOnce)
        {
            _ = Dialog.ConfirmAsync();
        }
    }

    public bool HasLayer => Dialog is not null || Prompt is not null || Confirm is not null || Details is not null || Tune is not null;

    /// <summary>How Windows runs one app.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial TuneViewModel? Tune { get; set; }

    /// <summary>What one process is and was started with.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial ProcessDetailsViewModel? Details { get; set; }

    /// <summary>A short question without a review, such as before ending a task.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLayer))]
    public partial ConfirmViewModel? Confirm { get; set; }

    [ObservableProperty]
    public partial string? Notice { get; set; }

    /// <summary>Stops a running change after its current step. False when none is running.</summary>
    public bool StopRunningChange()
    {
        if (Dialog is not { Phase: PlanPhase.Running } running)
        {
            return false;
        }

        running.Cancel();
        Notice = "Windows wanted to close while a change was running. SystemLens asked it to wait and stops after the current step.";
        return true;
    }

    [RelayCommand]
    public void OpenSettings()
    {
        if (!HasLayer)
        {
            SelectedPage = Settings;
        }
    }

    /// <summary>False in the demo, which says so instead of doing nothing.</summary>
    public bool CanLeaveApp()
    {
        if (IsDemo)
        {
            Notice = "This is the demo, so it does not open anything outside SystemLens.";
        }

        return !IsDemo;
    }

    /// <summary>Goes to a page id, or opens a Windows Settings address.</summary>
    [RelayCommand]
    public void Navigate(string destination)
    {
        if (destination.StartsWith("ms-settings:", StringComparison.Ordinal))
        {
            if (CanLeaveApp())
            {
                Notice = WindowsLinks.OpenSettings(destination) ? null : "Windows could not open that settings page.";
            }
        }
        else
        {
            SelectedPage = Pages.FirstOrDefault(p => p.Id == destination) ?? (destination == Settings.Id ? Settings : SelectedPage);
        }
    }

    [RelayCommand]
    public void OpenActiveProfile()
    {
        if (ProfileOn.Active is { } active)
        {
            Profiles.Open(active.Id);
        }
    }

    /// <summary>Tells monitoring whether anyone can see the window.</summary>
    public void SetInView(bool inView) => _services.Monitor.InView = inView;

    [RelayCommand]
    public void DismissNotice() => Notice = null;

    partial void OnSelectedPageChanged(PageViewModel? oldValue, PageViewModel? newValue)
    {
        oldValue?.Hide();
        newValue?.Show();
        Notice = null;
    }
}

public sealed partial class ExplainViewModel(AppServices services, SystemState state, ShellViewModel shell) : ObservableObject
{
    private readonly Stack<Topic> _back = new();

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Related))]
    public partial Topic? Topic { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> OnThisPc { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial bool CanGoBack { get; private set; }

    [ObservableProperty]
    public partial bool ShowTechnical { get; set; }

    public IReadOnlyList<Topic> Related => Topic is null ? [] : [.. Topic.Related.Select(services.Knowledge.Find).OfType<Topic>()];

    [RelayCommand]
    public void Open(string topicId)
    {
        if (services.Knowledge.Find(topicId) is not { } topic)
        {
            return;
        }

        if (IsOpen && Topic is not null && Topic != topic)
        {
            _back.Push(Topic);
        }

        Show(topic);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    public void Back() => Show(_back.Pop());

    [RelayCommand]
    public void Close()
    {
        _back.Clear();
        CanGoBack = false;
        IsOpen = false;
    }

    [RelayCommand]
    public void OpenSource(string url)
    {
        if (shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(url);
        }
    }

    private void Show(Topic topic)
    {
        Topic = topic;
        OnThisPc = KnowledgeBase.Personalise(topic, state.LiveValues());
        CanGoBack = _back.Count > 0;
        IsOpen = true;
    }
}
