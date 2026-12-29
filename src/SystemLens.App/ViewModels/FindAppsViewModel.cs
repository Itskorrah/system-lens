using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;

namespace SystemLens.App.ViewModels;

public enum FindPhase { Ask, Searching, Ready }

public sealed partial class FoundAppRow(FoundApp app, bool isChosen, Action<FoundAppRow> choiceChanged) : ObservableObject
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => Name;

    public FoundApp App { get; } = app;
    public string Name => App.Name;
    public string PackageId => App.PackageId;
    public string Installed => App.InstalledVersion ?? "";
    public bool CanChoose => App.InstalledVersion is null;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = isChosen;

    partial void OnIsChosenChanged(bool value) => choiceChanged(this);
}

/// <summary>
/// Apps to get: our own list by category, which needs no internet, and the whole WinGet catalogue by search. What is ticked
/// stays ticked in both, and is installed, updated or uninstalled together.
/// </summary>
public sealed partial class FindAppsViewModel : ObservableObject
{
    private const int LooksAtOnce = 4;
    private static readonly TimeSpan LookDelay = TimeSpan.FromMilliseconds(250);
    private readonly ShellViewModel _shell;
    private readonly AppServices _services;
    private readonly Action _installed;
    private readonly List<ChosenApp> _chosen = [];
    private readonly AppCard[] _all;
    private bool _syncing;
    private CancellationTokenSource? _search;
    private CancellationTokenSource? _look;

    public FindAppsViewModel(ShellViewModel shell, AppServices services, Action installed)
    {
        (_shell, _services, _installed) = (shell, services, installed);
        Dictionary<string, string> icons = services.Apps.Categories.ToDictionary(c => c.Id, c => BrowsePlace.SignOf(c.Icon));
        _all = [.. services.Apps.Apps.Select(a => new AppCard(a, icons[a.Category], card => Choose(new FoundApp(card.App.Id, card.Name, null), card.Here, card.IsChosen)))];
        Categories = [.. services.Apps.Categories.Select(c => new BrowsePlace(c.Name, c.Icon, "", c, null))];
        Sets = [.. services.Apps.Sets.Select(s => new BrowsePlace(s.Name, s.Icon, s.What, null, s))];
        Open(Categories[0]);
    }

    public IReadOnlyList<BrowsePlace> Categories { get; }
    public IReadOnlyList<BrowsePlace> Sets { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCards))]
    public partial IReadOnlyList<AppCard> Cards { get; private set; } = [];

    /// <summary>What the cards are.</summary>
    [ObservableProperty]
    public partial string BrowseText { get; private set; } = "";

    public bool HasCards => Cards.Count > 0;

    /// <summary>Shows a category, or a starter set with its apps ticked. Each of them can be unticked.</summary>
    [RelayCommand]
    public void Open(BrowsePlace place)
    {
        foreach (BrowsePlace other in Categories.Concat(Sets))
        {
            other.IsSelected = other == place;
        }

        if (place.Set is { } set)
        {
            foreach (AppCard card in _all.Where(c => !c.IsHere && set.Apps.Contains(c.App.Id)))
            {
                card.IsChosen = true;
            }
        }

        Words = "";
        ShowCards();
    }

    [RelayCommand]
    public void Browse()
    {
        Words = "";
        if (Phase == FindPhase.Ready) // The field was already empty, because it was cleared during the search.
        {
            Current = null;
            Phase = FindPhase.Ask;
        }
    }

    partial void OnWordsChanged(string value)
    {
        if (Phase == FindPhase.Ready && value.Length == 0)
        {
            Current = null;
            Phase = FindPhase.Ask;
        }

        ShowCards();
    }

    private void ShowCards()
    {
        if (Words.Trim() is { Length: > 0 } words)
        {
            Cards = [.. _services.Apps.Filter(words).Select(a => Array.Find(_all, c => c.App == a)!)];
            BrowseText = (Cards.Count == 0 ? "No app on our list matches." : $"{Format.Plural(Cards.Count, "app", "apps")} on our list {(Cards.Count == 1 ? "matches" : "match")}.") + " Press Search to look through the whole WinGet catalogue.";
        }
        else if (Categories.Concat(Sets).FirstOrDefault(p => p.IsSelected) is { } place)
        {
            Cards = [.. _all.Where(c => place.Holds(c.App))];
            BrowseText = place.IsSet ? place.What + " All of them are ticked. Untick what you do not want." : Format.Plural(Cards.Count, "app", "apps");
        }
    }

    /// <summary>Marks what is here already. Reads only the list of this PC.</summary>
    internal void ShowInstalled(IReadOnlyList<InstalledApp> apps)
    {
        IReadOnlyDictionary<string, InstalledApp> here = _services.Apps.On(apps);
        foreach (AppCard card in _all)
        {
            InstalledApp? now = here.GetValueOrDefault(card.App.Id);
            if (card.IsChosen && card.IsHere != now is not null)
            {
                card.IsChosen = false; // It was ticked for something that no longer applies.
            }

            card.Here = now;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSearch))]
    public partial string Words { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSearch), nameof(IsEmpty))]
    public partial FindPhase Phase { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRows), nameof(IsEmpty))]
    public partial IReadOnlyList<FoundAppRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    /// <summary>Why the last request gave nothing.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial FoundAppRow? Current { get; set; }

    /// <summary>Details of the current app, or null while they are on their way.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OfferDescription), nameof(OfferFacts), nameof(HasHomePage))]
    public partial AppOffer? Offer { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OfferDescription))]
    public partial string OfferProblem { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReview))]
    public partial bool IsPreparing { get; private set; }

    public bool CanSearch => Phase != FindPhase.Searching && Words.Trim().Length > 1;
    public bool HasRows => Rows.Count > 0;
    public bool IsEmpty => Phase == FindPhase.Ready && Rows.Count == 0;
    public bool HasCurrent => Current is not null;
    public bool HasHomePage => Offer?.HomePage?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;
    public bool HasChosen => _chosen.Count > 0;
    public bool CanReview => HasChosen && !IsPreparing;
    public string ChosenText => IsPreparing ? $"Asking WinGet about {Format.Plural(_chosen.Count, "app", "apps")}"
        : $"{Format.Plural(_chosen.Count, "app", "apps")} chosen: {string.Join(", ", _chosen.Select(a => a.App.Name))}";
    private int New => _chosen.Count(c => c.Here is null);
    private int Old => _chosen.Count(c => c.Here is not null);
    public bool HasNew => New > 0;
    public bool HasOld => Old > 0;
    public string InstallLabel => _services.AppChoices.StartsAtOnce ? $"Install {Format.Count(New)} now" : HasOld ? $"Review {Format.Plural(New, "installation", "installations")}" : "Review installation";
    public string UpdateLabel => $"Update {Format.Count(Old)}";
    public string UninstallLabel => $"Uninstall {Format.Count(Old)}";
    public string OfferDescription => OfferProblem.Length > 0 ? OfferProblem : Offer is null ? "Reading the details" : Offer.Description ?? "The publisher gave no description.";
    public string OfferFacts => Offer is null ? "" : string.Join(" ", new[]
    {
        $"Version {Offer.Version} by {Offer.Publisher}.",
        $"Licence: {Offer.License ?? "not stated"}.",
        !Offer.FitsThisPc ? "There is no installer for this PC."
            : Offer.NeedsAgreement ? _services.AppChoices.AcceptsAgreements ? "The publisher wants an agreement accepted, and SystemLens does that for you." : "The publisher wants an agreement accepted first, so it cannot be installed from here."
            : Offer.AsksForAdmin ? "Windows may ask for approval."
            : "",
    }).TrimEnd();

    /// <summary>Uses the internet, so it starts only when the user asks for it.</summary>
    [RelayCommand]
    public async Task SearchAsync()
    {
        if (!CanSearch)
        {
            return;
        }

        string words = Words.Trim();
        using var stop = new CancellationTokenSource();
        _search = stop;
        Problem = "";
        Current = null;
        Rows = [];
        Phase = FindPhase.Searching;
        try
        {
            // WinGet cannot be interrupted in the middle of a request, so stopping leaves it to finish unseen.
            AppSearch result = await Task.Run(() => _services.AppSource.Find(words, stop.Token), stop.Token).WaitAsync(stop.Token);
            Rows = [.. result.Apps.Select(a => new FoundAppRow(a, _chosen.Any(c => c.App.PackageId == a.PackageId), OnChoiceChanged))];
            Summary = result.IsCut
                ? $"The first {Format.Count(Rows.Count)} matches for \"{words}\". Add a word to narrow it down."
                : $"{Format.Plural(Rows.Count, "match", "matches")} for \"{words}\".";
            Phase = FindPhase.Ready;
        }
        catch (OperationCanceledException)
        {
            Phase = FindPhase.Ask;
        }
        catch (AppSourceException ex)
        {
            Problem = ex.Message;
            Phase = FindPhase.Ask;
        }
        finally
        {
            _search = null;
        }
    }

    [RelayCommand]
    public void StopSearch() => _search?.Cancel();

    [RelayCommand]
    public void ClearChosen()
    {
        _chosen.Clear();
        Sync();
    }

    /// <summary>Installs what is ticked and not here yet.</summary>
    [RelayCommand]
    public Task ReviewAsync() => PrepareAsync(HasNew, () =>
    {
        FoundApp[] apps = [.. _chosen.Where(c => c.Here is null).Select(c => c.App)];
        return () => PlanInstall(apps);
    }, plan => _shell.ReviewApps(plan, "Install", OnReviewClosed));

    /// <summary>Asks WinGet for newer versions of the ticked apps that are here.</summary>
    [RelayCommand]
    public Task UpdateAsync() => PrepareAsync(HasOld, () =>
    {
        ChosenApp[] apps = [.. _chosen.Where(c => c.Here is not null)];
        return () =>
        {
            UpdateCheck check = _services.AppSource.Check(CancellationToken.None);
            AppUpdate[] updates = [.. check.Updates.Where(u => apps.Any(a => a.App.PackageId.Equals(u.PackageId, StringComparison.OrdinalIgnoreCase)))];
            ProposedPlan plan = _services.Plans.Update(updates, _services.AppChoices.AcceptsAgreements);
            return plan with { LeftOut = [.. plan.LeftOut, .. apps.Where(a => updates.All(u => !u.PackageId.Equals(a.App.PackageId, StringComparison.OrdinalIgnoreCase))).Select(a => (a.App.Name, "WinGet has no newer version for it."))] };
        };
    }, plan => _shell.ReviewApps(plan, "Update", OnReviewClosed));

    /// <summary>Always with the review, because there is no undo.</summary>
    [RelayCommand]
    public Task UninstallAsync() => PrepareAsync(HasOld, () =>
    {
        InstalledApp[] apps = [.. _chosen.Select(c => c.Here).OfType<InstalledApp>()];
        return () => AppsViewModel.PlanUninstall(_services, apps);
    }, plan => _shell.Dialog = new PlanDialogViewModel(_services, plan, "Uninstall", OnReviewClosed));

    private async Task PrepareAsync(bool canStart, Func<Func<ProposedPlan>> prepare, Action<ProposedPlan> show)
    {
        if (!canStart || IsPreparing)
        {
            return;
        }

        Func<ProposedPlan> work = prepare();
        IsPreparing = true;
        OnPropertyChanged(nameof(ChosenText));
        Problem = "";
        try
        {
            show(await Task.Run(work));
        }
        catch (AppSourceException ex)
        {
            Problem = ex.Message;
        }
        finally
        {
            IsPreparing = false;
            OnPropertyChanged(nameof(ChosenText));
        }
    }

    /// <summary>One app that WinGet cannot describe is left out with the reason, and does not stop the others.</summary>
    private ProposedPlan PlanInstall(FoundApp[] apps)
    {
        var offers = new AppOffer?[apps.Length];
        var problems = new string?[apps.Length];
        Parallel.For(0, apps.Length, new ParallelOptions { MaxDegreeOfParallelism = LooksAtOnce }, i =>
        {
            try
            {
                offers[i] = _services.AppSource.Describe(apps[i].PackageId, CancellationToken.None);
            }
            catch (AppSourceException ex)
            {
                problems[i] = ex.Message;
            }
        });
        if (offers.All(o => o is null))
        {
            throw new AppSourceException(problems[0]!);
        }

        ProposedPlan plan = _services.Plans.Install([.. offers.OfType<AppOffer>()], _services.AppChoices.AcceptsAgreements);
        return plan with { LeftOut = [.. plan.LeftOut, .. apps.Zip(problems).Where(p => p.Second is not null).Select(p => (p.First.Name, p.Second!))] };
    }

    [RelayCommand]
    public void OpenHomePage()
    {
        if (HasHomePage && _shell.CanLeaveApp())
        {
            WindowsLinks.OpenWeb(Offer!.HomePage!);
        }
    }

    partial void OnCurrentChanged(FoundAppRow? value) => _ = LookAsync(value);

    /// <summary>Waits a moment first, so moving through the list with the arrow keys does not fetch every app on the way.</summary>
    private async Task LookAsync(FoundAppRow? row)
    {
        _look?.Cancel();
        Offer = null;
        OfferProblem = "";
        if (row is null)
        {
            return;
        }

        using var look = new CancellationTokenSource();
        _look = look;
        try
        {
            await Task.Delay(LookDelay, look.Token);
            AppOffer offer = await Task.Run(() => _services.AppSource.Describe(row.PackageId, look.Token), look.Token).WaitAsync(look.Token);
            Offer = offer;
        }
        catch (OperationCanceledException)
        {
            // Another app was selected in the meantime.
        }
        catch (AppSourceException ex) when (!look.IsCancellationRequested)
        {
            OfferProblem = ex.Message;
        }
        catch (AppSourceException)
        {
            // It belongs to an app that is no longer selected.
        }
        finally
        {
            if (_look == look)
            {
                _look = null;
            }
        }
    }

    private void OnChoiceChanged(FoundAppRow row) => Choose(row.App, null, row.IsChosen);

    private void Choose(FoundApp app, InstalledApp? here, bool isChosen)
    {
        if (_syncing)
        {
            return;
        }

        _chosen.RemoveAll(a => a.App.PackageId.Equals(app.PackageId, StringComparison.OrdinalIgnoreCase));
        if (isChosen)
        {
            _chosen.Add(new ChosenApp(app, here));
        }

        Sync();
    }

    /// <summary>The same app can be a card and a search result at once.</summary>
    private void Sync()
    {
        _syncing = true;
        HashSet<string> ids = new(_chosen.Select(c => c.App.PackageId), StringComparer.OrdinalIgnoreCase);
        foreach (AppCard card in _all)
        {
            card.IsChosen = ids.Contains(card.App.Id);
        }

        foreach (FoundAppRow row in Rows)
        {
            row.IsChosen = ids.Contains(row.PackageId);
        }

        _syncing = false;
        ReportChosen();
    }

    private void OnReviewClosed(ActionRun? run)
    {
        _shell.Dialog = null;
        if (run is null)
        {
            return;
        }

        if (run.Steps.Any(s => s.Step is InstallStep))
        {
            IReadOnlyDictionary<string, string> added = AppListsViewModel.InstalledBy(run);
            _chosen.RemoveAll(a => added.ContainsKey(a.App.PackageId));
            Current = null;
            Rows = [.. Rows.Select(r => added.TryGetValue(r.PackageId, out string? version) ? new FoundAppRow(r.App with { InstalledVersion = version }, false, OnChoiceChanged) : r)];
        }
        else
        {
            HashSet<string> done = [.. run.Steps.Where(s => s.Result.Status == StepStatus.Succeeded).Select(s => s.Step switch { UpdateStep u => u.PackageId, UninstallStep u => u.Entry, RemoveAppStep r => r.FamilyName, _ => "" })];
            _chosen.RemoveAll(a => done.Contains(a.App.PackageId) || (a.Here?.Entry is { } entry && done.Contains(entry)));
        }

        Sync();
        _installed();
    }

    internal void ReportChosen()
    {
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ChosenText));
        OnPropertyChanged(nameof(HasNew));
        OnPropertyChanged(nameof(HasOld));
        OnPropertyChanged(nameof(InstallLabel));
        OnPropertyChanged(nameof(UpdateLabel));
        OnPropertyChanged(nameof(UninstallLabel));
    }
}
