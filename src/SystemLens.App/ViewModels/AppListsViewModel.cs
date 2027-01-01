using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum ListPhase { Ask, Reading, Ready }

public sealed partial class ListRow : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {Status}";

    private readonly Action _choiceChanged;

    /// <summary>An installed app that could go into a new list.</summary>
    public ListRow(InstalledPackage app, Action choiceChanged)
    {
        _choiceChanged = choiceChanged;
        bool isPackage = app.PackageId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase);
        Name = app.Name;
        PackageId = app.IsInCatalogue ? app.PackageId : "";
        Version = app.Version;
        CanChoose = IsChosen = app.IsInCatalogue;
        Status = app.IsInCatalogue ? "Can go in the list" : isPackage ? "Store or Windows app" : "Unknown to WinGet";
        Detail = app.IsInCatalogue ? "WinGet knows it, so the list can hold it. The other PC gets the version that is current then."
            : isPackage ? "WinGet does not know it, so it cannot go in the list. Apps like this one mostly come with Windows or from the Microsoft Store. Get it there on the other PC."
            : "WinGet does not know it, so it cannot go in the list. Get it from its publisher on the other PC.";
    }

    /// <summary>An app that an opened list asks for.</summary>
    public ListRow(ListedApp app, Action choiceChanged)
    {
        _choiceChanged = choiceChanged;
        Listed = app;
        Name = app.Name;
        PackageId = app.PackageId;
        Version = app.InstalledVersion ?? app.Offer?.Version ?? "";
        CanChoose = IsChosen = app.State == ListedState.CanInstall;
        Status = app.State switch
        {
            ListedState.CanInstall => "Can be installed",
            ListedState.Installed => "Already here",
            ListedState.NeedsAgreement => "Needs an agreement",
            ListedState.DoesNotFit => "No installer for this PC",
            ListedState.NotFound => "Not in the catalogue",
            ListedState.OtherSource => "From another source",
            _ => "Could not be looked up",
        };
        Detail = app.Reason ?? (app.State == ListedState.Installed ? "It is already on this PC." : app.Offer?.Description ?? "The publisher gave no description.");
    }

    public ListedApp? Listed { get; }
    public string Name { get; }
    public string PackageId { get; }

    /// <summary>Empty when the ID already stands in for an unknown name.</summary>
    public string Package => PackageId == Name ? "" : PackageId;
    public string Version { get; }
    public string Status { get; }
    public string Detail { get; }
    public string Facts => Listed?.Offer is { } offer ? $"Version {offer.Version} by {offer.Publisher}. Licence: {offer.License ?? "not stated"}." : "";
    public string? HomePage => Listed?.Offer?.HomePage?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true ? Listed.Offer.HomePage : null;
    public bool CanChoose { get; }

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    partial void OnIsChosenChanged(bool value) => _choiceChanged();
}

/// <summary>Saves which apps are on this PC, and installs the apps of a saved list on another one.</summary>
public sealed partial class AppListsViewModel(ShellViewModel shell, AppServices services, Action installed) : ObservableObject
{
    private CancellationTokenSource? _work;
    private string _fileName = "";
    private int _unreadable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish), nameof(ChosenText))]
    public partial ListPhase Phase { get; private set; }

    /// <summary>True while choosing apps for a new list, false while looking at an opened one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FinishLabel))]
    public partial bool IsSaving { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AllChosen), nameof(CanChooseAny), nameof(CanFinish), nameof(ChosenText), nameof(Summary))]
    public partial IReadOnlyList<ListRow> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial ListRow? Current { get; set; }

    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    public partial string Activity { get; private set; } = "";

    [ObservableProperty]
    public partial int Done { get; private set; }

    /// <summary>How many apps have to be looked up. Zero while that is not known yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCounting))]
    public partial int Total { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    public partial bool IsPreparing { get; private set; }

    public bool IsCounting => Total > 0;
    public bool HasCurrent => Current is not null;
    public bool CanChooseAny => Rows.Any(r => r.CanChoose);
    public bool CanFinish => Phase == ListPhase.Ready && !IsPreparing && Rows.Any(r => r.IsChosen);
    public string FinishLabel => IsSaving ? "Save the list" : services.AppChoices.StartsAtOnce ? "Install now" : "Review installation";

    public string ChosenText => Rows.Count(r => r.IsChosen) is var count and > 0
        ? Format.Plural(count, "app", "apps") + " chosen"
        : CanChooseAny ? IsSaving ? "Choose the apps for the list." : services.AppChoices.StartsAtOnce ? "Choose the apps to install. They start right after your click." : "Choose the apps to install. Nothing changes until you confirm."
        : IsSaving ? "WinGet knows none of these apps, so there is nothing to save."
        : Rows.All(r => r.Listed?.State == ListedState.Installed) ? "Every app on this list is already here."
        : "There is nothing to install from this list.";

    public string Summary => IsSaving ? SavingSummary() : OpenedSummary();

    public bool? AllChosen
    {
        get => Rows.Where(r => r.CanChoose).All(r => r.IsChosen) ? CanChooseAny : Rows.Any(r => r.IsChosen) ? null : false;
        set
        {
            foreach (ListRow row in Rows.Where(r => r.CanChoose))
            {
                row.IsChosen = value == true;
            }
        }
    }

    /// <summary>Uses the internet, so it starts only from its button.</summary>
    [RelayCommand]
    public Task ChooseAppsAsync() => ReadAsync("Asking WinGet which of your apps it knows. The first time can take a minute.", (stop, _) =>
    {
        IReadOnlyList<InstalledPackage> apps = services.AppSource.Installed(stop);
        return () =>
        {
            IsSaving = true;
            Rows =
            [
                .. apps.OrderBy(a => a.IsInCatalogue ? 0 : a.PackageId.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase) ? 2 : 1)
                    .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(a => new ListRow(a, ReportChosen)),
            ];
        };
    });

    /// <summary>Uses the internet after a file is chosen, and says so beside its button.</summary>
    [RelayCommand]
    public async Task OpenAsync()
    {
        if (Phase == ListPhase.Reading || services.ListPlaces.ChooseExisting() is not { } path)
        {
            return;
        }

        await ReadAsync("Reading the list. The first time can take a minute while WinGet gets its catalogue.", (stop, looked) =>
        {
            return Compare(AppListFile.Load(path), Path.GetFileName(path), looked, stop);
        });
    }

    /// <summary>Uses the internet, like opening a list. The IDs come from the setup of a PC.</summary>
    internal Task LookUpAsync(AppList list, string name) => ReadAsync("Looking up the apps. The first time can take a minute while WinGet gets its catalogue.", (stop, looked) => Compare(list, name, looked, stop));

    private Action Compare(AppList list, string name, IProgress<LookedUp> looked, CancellationToken stop)
    {
        IReadOnlyList<ListedApp> apps = AppListCheck.Compare(list, services.AppSource, looked, stop, services.AppChoices.AcceptsAgreements);
        return () =>
        {
            IsSaving = false;
            _fileName = name;
            _unreadable = list.Unreadable;
            Rows = [.. apps.Select(a => new ListRow(a, ReportChosen))];
        };
    }

    [RelayCommand]
    public void Stop() => _work?.Cancel();

    [RelayCommand]
    public void Close()
    {
        Rows = [];
        Current = null;
        Problem = "";
        Phase = ListPhase.Ask;
    }

    [RelayCommand]
    public Task FinishAsync() => !CanFinish ? Task.CompletedTask : IsSaving ? SaveAsync() : ReviewAsync();

    [RelayCommand]
    public void OpenHomePage()
    {
        if (Current?.HomePage is { } page && shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(page);
        }
    }

    /// <summary>Runs <paramref name="read"/> in the background and then what it returns on the interface thread.</summary>
    private async Task ReadAsync(string activity, Func<CancellationToken, IProgress<LookedUp>, Action> read)
    {
        if (Phase == ListPhase.Reading)
        {
            return;
        }

        using var stop = new CancellationTokenSource();
        _work = stop;
        Close();
        Total = 0;
        Done = 0;
        Activity = activity;
        Phase = ListPhase.Reading;
        var progress = new Progress<LookedUp>(at =>
        {
            // Several threads report, so a lower number can arrive late, and so can news about work that was stopped.
            if (_work == stop && at.Done > Done)
            {
                (Done, Total) = (at.Done, at.Total);
                Activity = $"Looked up {Format.Count(at.Done)} of {Format.Plural(at.Total, "app", "apps")}.";
            }
        });
        try
        {
            // WinGet cannot be interrupted in the middle of a request, so stopping leaves it to finish unseen.
            Action show = await Task.Run(() => read(stop.Token, progress), stop.Token).WaitAsync(stop.Token);
            show();
            Phase = ListPhase.Ready;
        }
        catch (OperationCanceledException)
        {
            Phase = ListPhase.Ask;
        }
        catch (Exception ex) when (ex is AppSourceException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Problem = ex.Message;
            Phase = ListPhase.Ask;
        }
        finally
        {
            _work = null;
        }
    }

    private async Task SaveAsync()
    {
        string[] chosen = [.. Rows.Where(r => r.IsChosen).Select(r => r.PackageId)];
        if (services.ListPlaces.ChooseNew($"Apps {DateTime.Now:yyyy-MM-dd}.json") is not { } path)
        {
            return;
        }

        Problem = "";
        try
        {
            await Task.Run(() => AppListFile.Save(path, chosen, DateTimeOffset.UtcNow));
            shell.Notice = $"Saved {Format.Plural(chosen.Length, "app", "apps")} to {Path.GetFileName(path)}."
                + (services.IsDemo ? " In the demo it goes to a temporary folder that is removed at the end." : " Copy that file to the other PC and open it there.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem = "The list was not saved. " + ex.Message;
        }
    }

    private async Task ReviewAsync()
    {
        AppOffer[] chosen = [.. Rows.Where(r => r.IsChosen).Select(r => r.Listed!.Offer!)];
        IsPreparing = true;
        Problem = "";
        try
        {
            ProposedPlan plan = await Task.Run(() => services.Plans.Install(chosen, services.AppChoices.AcceptsAgreements));
            shell.ReviewApps(plan, "Install", OnReviewClosed);
        }
        catch (AppSourceException ex)
        {
            Problem = ex.Message;
        }
        finally
        {
            IsPreparing = false;
        }
    }

    private void OnReviewClosed(ActionRun? run)
    {
        shell.Dialog = null;
        if (run is null)
        {
            return;
        }

        IReadOnlyDictionary<string, string> added = InstalledBy(run);
        Current = null;
        Rows = [.. Rows.Select(r => added.TryGetValue(r.PackageId, out string? version) ? new ListRow(r.Listed! with { State = ListedState.Installed, InstalledVersion = version }, ReportChosen) : r)];
        installed();
    }

    /// <summary>What was read after each step says what is there now, even when it is not the version that was promised.</summary>
    internal static IReadOnlyDictionary<string, string> InstalledBy(ActionRun run) => run.Steps
        .Where(s => s.Result is { Status: StepStatus.Succeeded or StepStatus.Unverified, After: { } after } && after.Token != s.Step.Before.Token)
        .ToDictionary(s => ((InstallStep)s.Step).PackageId, s => s.Result.After!.Description);


    private string SavingSummary()
    {
        int known = Rows.Count(r => r.CanChoose);
        int unknown = Rows.Count - known;
        return $"WinGet knows {Format.Count(known)} of the {Format.Plural(Rows.Count, "app", "apps")} it found here."
            + (unknown > 0 ? $" The other {Format.Count(unknown)} cannot go in a list. They are at the end of the table, with the reason." : "");
    }

    private string OpenedSummary()
    {
        int ready = Rows.Count(r => r.Listed?.State == ListedState.CanInstall);
        int here = Rows.Count(r => r.Listed?.State == ListedState.Installed);
        int blocked = Rows.Count - ready - here;
        return $"{_fileName}: {Format.Count(ready)} can be installed, {Format.Count(here)} already here, {Format.Count(blocked)} cannot be installed."
            + (_unreadable > 0 ? $" {Format.Plural(_unreadable, "entry has", "entries have")} no valid package name and {(_unreadable == 1 ? "is" : "are")} not shown." : "");
    }

    internal void ReportChosen()
    {
        OnPropertyChanged(nameof(FinishLabel));
        OnPropertyChanged(nameof(AllChosen));
        OnPropertyChanged(nameof(CanFinish));
        OnPropertyChanged(nameof(ChosenText));
    }
}
