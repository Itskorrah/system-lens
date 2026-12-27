using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Services;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum FindPhase { Ask, Searching, Ready }

public sealed partial class FoundAppRow(FoundApp app, bool isChosen, Action<FoundAppRow> choiceChanged) : ObservableObject
{
    public FoundApp App { get; } = app;
    public string Name => App.Name;
    public string PackageId => App.PackageId;
    public string Installed => App.InstalledVersion ?? "";
    public bool CanChoose => App.InstalledVersion is null;

    [ObservableProperty]
    public partial bool IsChosen { get; set; } = isChosen;

    partial void OnIsChosenChanged(bool value) => choiceChanged(this);
}

/// <summary>Looks for new apps in the WinGet catalogue and installs the ones the user chooses. Choices stay while searching for more.</summary>
public sealed partial class FindAppsViewModel(ShellViewModel shell, AppServices services, Action installed) : ObservableObject
{
    private static readonly TimeSpan LookDelay = TimeSpan.FromMilliseconds(250);
    private readonly List<FoundApp> _chosen = [];
    private CancellationTokenSource? _search;
    private CancellationTokenSource? _look;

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
    public string ChosenText => $"{Format.Plural(_chosen.Count, "app", "apps")} chosen: {string.Join(", ", _chosen.Select(a => a.Name))}";
    public string OfferDescription => OfferProblem.Length > 0 ? OfferProblem : Offer is null ? "Reading the details" : Offer.Description ?? "The publisher gave no description.";
    public string OfferFacts => Offer is null ? "" : string.Join(" ", new[]
    {
        $"Version {Offer.Version} by {Offer.Publisher}.",
        $"Licence: {Offer.License ?? "not stated"}.",
        !Offer.FitsThisPc ? "There is no installer for this PC."
            : Offer.NeedsAgreement ? "The publisher wants an agreement accepted first, so it cannot be installed from here."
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
            AppSearch result = await Task.Run(() => services.AppSource.Find(words, stop.Token), stop.Token).WaitAsync(stop.Token);
            Rows = [.. result.Apps.Select(a => new FoundAppRow(a, _chosen.Any(c => c.PackageId == a.PackageId), OnChoiceChanged))];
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
        foreach (FoundAppRow row in Rows)
        {
            row.IsChosen = false;
        }

        ReportChosen();
    }

    [RelayCommand]
    public async Task ReviewAsync()
    {
        if (!CanReview)
        {
            return;
        }

        FoundApp[] chosen = [.. _chosen];
        IsPreparing = true;
        Problem = "";
        try
        {
            ProposedPlan plan = await Task.Run(() => services.Plans.Install([.. chosen.Select(a => services.AppSource.Describe(a.PackageId, CancellationToken.None))]));
            int count = plan.Plan.Steps.Count;
            shell.Dialog = new PlanDialogViewModel(services, plan, count == 1 ? "Install" : $"Install {Format.Count(count)} apps", OnReviewClosed);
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

    [RelayCommand]
    public void OpenHomePage()
    {
        if (HasHomePage && shell.CanLeaveApp())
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
            AppOffer offer = await Task.Run(() => services.AppSource.Describe(row.PackageId, look.Token), look.Token).WaitAsync(look.Token);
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

    private void OnChoiceChanged(FoundAppRow row)
    {
        _chosen.RemoveAll(a => a.PackageId == row.PackageId);
        if (row.IsChosen)
        {
            _chosen.Add(row.App);
        }

        ReportChosen();
    }

    private void OnReviewClosed(ActionRun? run)
    {
        shell.Dialog = null;
        if (run is null)
        {
            return;
        }

        // What was read after each step says what is there now, even when it is not the version that was promised.
        Dictionary<string, string> added = run.Steps
            .Where(s => s.Result is { Status: StepStatus.Succeeded or StepStatus.Unverified, After: { } after } && after.Token != s.Step.Before.Token)
            .ToDictionary(s => ((InstallStep)s.Step).PackageId, s => s.Result.After!.Description);
        _chosen.RemoveAll(a => added.ContainsKey(a.PackageId));
        Current = null;
        Rows = [.. Rows.Select(r => added.TryGetValue(r.PackageId, out string? version) ? new FoundAppRow(r.App with { InstalledVersion = version }, false, OnChoiceChanged) : r)];
        ReportChosen();
        installed();
    }

    private void ReportChosen()
    {
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ChosenText));
    }
}
