using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Changes;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;

namespace SystemLens.App.ViewModels;

public enum ChangesTab { Timeline, Sources }

public enum TimelineFilter { All, Problems, Changes }

/// <summary>One line of the table. The same problem on one day is one line.</summary>
/// <param name="SortedAt">For sorting only. A date without a time counts as the end of that day.</param>
public sealed record TimelineRow(string When, DateTimeOffset SortedAt, string What, string Kind, Change? Change, Problem? Problem, IReadOnlyList<Occurrence> Occurrences)
{
    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{What}, {When}";

    public bool IsProblem => Problem is not null;
    public DateOnly Day => DateOnly.FromDateTime(SortedAt.LocalDateTime);

    /// <summary>The same line after the timeline was read again.</summary>
    public string Key => (Problem?.Title ?? What) + "\n" + (Problem is null ? SortedAt.UtcTicks : Day.DayNumber);
}

public sealed record DetailItem(string Text, string? Note = null);

public sealed record DetailPart(string Label, IReadOnlyList<DetailItem> Items);

public sealed record SourceRow(string Name, string State, bool IsMissing, string Shows, string Times, string Limits, string Place, string Note);

public sealed partial class ChangesViewModel : PageViewModel
{
    private readonly ChangeState _changes;
    private readonly ShellViewModel _shell;
    private IReadOnlyList<TimelineRow> _all = [];
    private TimelineRow? _standout;

    public ChangesViewModel(ChangeState changes, ShellViewModel shell)
        : base("changes", "What changed?", "\uE787")
    {
        _changes = changes;
        _shell = shell;
        changes.Changed += (_, _) => Load();
    }

    [ObservableProperty]
    public partial ChangesTab Tab { get; set; }

    [ObservableProperty]
    public partial TimelineFilter Filter { get; set; }

    [ObservableProperty]
    public partial bool ShowRoutine { get; set; }

    [ObservableProperty]
    public partial string Headline { get; private set; } = "Reading what Windows recorded";

    [ObservableProperty]
    public partial string? Counts { get; private set; }

    [ObservableProperty]
    public partial bool HasStandout { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<TimelineRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string? EmptyNote { get; private set; }

    [ObservableProperty]
    public partial TimelineRow? Current { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> Detail { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<FindingAction> Actions { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DayCount> Days { get; private set; } = [];

    [ObservableProperty]
    public partial string FirstDay { get; private set; } = "";

    [ObservableProperty]
    public partial DateOnly? SelectedDay { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SourceRow> Sources { get; private set; } = [];

    [RelayCommand]
    public void ShowStandout()
    {
        Tab = ChangesTab.Timeline;
        Filter = TimelineFilter.All;
        Current = _standout;
    }

    [RelayCommand]
    public void Go(FindingAction action) => _shell.Navigate(action.Destination);

    protected override void OnShown() => _ = _changes.RefreshIfOlderAsync(TimeSpan.FromMinutes(1));

    partial void OnFilterChanged(TimelineFilter value) => ShowRows();

    partial void OnShowRoutineChanged(bool value) => ShowRows();

    partial void OnCurrentChanged(TimelineRow? value)
    {
        Describe(value);
        SelectedDay = value?.Day;
    }

    /// <summary>A click on a day goes to its newest line.</summary>
    partial void OnSelectedDayChanged(DateOnly? value)
    {
        if (value is { } day && Current?.Day != day)
        {
            Current = Rows.FirstOrDefault(r => r.Day == day);
            SelectedDay = day;
        }
    }

    private void Load()
    {
        if (_changes.Timeline is not { } timeline)
        {
            Headline = _changes.Problem ?? Headline;
            return;
        }

        _all =
        [
            .. timeline.Changes.Select(c => new TimelineRow(When.Short(c.When), c.When.Precision == TimePrecision.Day ? c.When.To.AddTicks(-1) : c.When.To, c.Title, Name(c.Kind), c, null, []))
                .Concat(timeline.Problems.SelectMany(p => p.Occurrences.GroupBy(o => o.At.LocalDateTime.Date).Select(day => new TimelineRow(
                    When.Short(day.Last().At),
                    day.Last().At,
                    p.Title + (day.Count() > 1 ? $", {day.Count()} times" : ""),
                    "Problem",
                    null,
                    p,
                    [.. day]))))
                .OrderByDescending(r => r.SortedAt),
        ];

        (HappenedBefore Before, EarlierChange Change)? standout = HappenedBefore.Standout(timeline, TimeZoneInfo.Local);
        _standout = standout is null ? null : _all.LastOrDefault(r => r.Problem == standout.Value.Before.Problem);
        HasStandout = _standout is not null;
        Headline = _changes.Problem ?? Summarise(timeline, standout);
        string[] missing = [.. timeline.Missing.Select(s => s.Name)];
        Counts = $"{Format.Plural(timeline.Problems.Count, "problem", "problems")} and {Format.Plural(_all.Count(r => r.Change is { IsRoutine: false }), "change", "changes")} in the last 30 days."
            + (missing.Length > 0 ? $" Missing: {string.Join(", ", missing)}." : "");

        DateOnly today = DateOnly.FromDateTime(timeline.Now.LocalDateTime);
        ILookup<DateOnly, TimelineRow> byDay = _all.Where(r => r.Change is not { IsRoutine: true }).ToLookup(r => r.Day);
        Days = [.. Enumerable.Range(0, 31).Select(d => today.AddDays(d - 30)).Select(d => new DayCount(d, byDay[d].Count(r => r.IsProblem), byDay[d].Count(r => !r.IsProblem)))];
        FirstDay = Days[0].Day.ToString("d MMM", CultureInfo.CurrentCulture);
        Sources = [.. timeline.Sources.Select(s => new SourceRow(s.Name, State(s), s.State != SourceState.Read, s.Shows + ".", s.Exactness, s.Limits, s.Place + ".", s.Note))];
        ShowRows();
    }

    private void ShowRows()
    {
        string? key = Current?.Key;
        Rows = [.. _all.Where(r => (Filter == TimelineFilter.All || r.IsProblem == (Filter == TimelineFilter.Problems)) && (ShowRoutine || r.Change is not { IsRoutine: true }))];
        Current = Rows.FirstOrDefault(r => r.Key == key);
        Describe(Current); // Also when the line is equal but what came before it is not.
        EmptyNote = Rows.Count > 0 || _changes.Timeline is null ? null
            : Filter == TimelineFilter.Problems ? "No crashes, unexpected shutdowns or slow periods in what could be read."
            : "Nothing in what could be read.";
    }

    private static string Summarise(Timeline timeline, (HappenedBefore Before, EarlierChange Change)? standout)
    {
        if (standout is var (before, change))
        {
            return $"{change.Change.Title}, {change.Gap} this began: {before.Problem.Title}, {before.Problem.Occurrences.Count} times so far. {change.Sureness}";
        }

        return timeline.Problems.Count == 0 ? "No problem was recorded in what could be read." : "No change stands out as the start of a problem.";
    }

    private void Describe(TimelineRow? row)
    {
        if (row is null || _changes.Timeline is not { } timeline)
        {
            Detail = [];
            Actions = [];
            return;
        }

        (Detail, Actions) = row.Problem is { } problem ? OfProblem(problem, row, timeline) : OfChange(row.Change!, timeline);
    }

    private static (IReadOnlyList<DetailPart>, IReadOnlyList<FindingAction>) OfProblem(Problem problem, TimelineRow row, Timeline timeline)
    {
        HappenedBefore before = HappenedBefore.Of(problem, timeline, TimeZoneInfo.Local);
        var parts = new List<DetailPart>
        {
            new("Recorded",
            [
                new DetailItem(
                    problem.Occurrences.Count == 1 ? $"Once, on {When.Text(problem.First)}." : $"{problem.Occurrences.Count} times, first on {When.Text(problem.First)} and last on {When.Text(problem.Last)}.",
                    string.Join(" ", new[] { problem.BelongsTo is { } owner ? $"It is part of {owner}." : null, row.Occurrences[^1].Detail is { } detail ? detail + "." : null }.OfType<string>()) is { Length: > 0 } note ? note : null),
            ]),
            new("Happened before", before.Changes.Count == 0
                ? [new DetailItem($"No change was recorded in the {HappenedBefore.Lookback.Days} days before it began.")]
                : [.. before.Changes.Select(c => new DetailItem(c.Change.Title, $"{When.Short(c.Change.When)}{(c.Gap is null ? "" : ", " + c.Gap)}. {c.Sureness}"))]),
        };
        if (before.Remark is { } remark)
        {
            parts.Add(new DetailPart("How sure", [new DetailItem(remark)]));
        }

        if (before.Unknown.Count > 0)
        {
            parts.Add(new DetailPart("Not known", [.. before.Unknown.Select(u => new DetailItem(u))]));
        }

        parts.Add(new DetailPart("Check it yourself", [new DetailItem(before.Look), .. before.Checks.Select(c => new DetailItem(c))]));
        return (parts, [.. before.Changes.Select(c => c.Change.Action).OfType<FindingAction>().Distinct().Take(3)]);
    }

    private static (IReadOnlyList<DetailPart>, IReadOnlyList<FindingAction>) OfChange(Change change, Timeline timeline)
    {
        var parts = new List<DetailPart> { new("When", [new DetailItem(When.Long(change.When))]) };
        if (change.Parts.Count > 0)
        {
            parts.Add(new DetailPart("What", [.. change.Parts.Select(p => new DetailItem(p))]));
        }

        DetailItem[] after = change.IsRoutine ? [] :
        [
            .. timeline.Problems.Where(p => change.When.MayBeBefore(p.First) && p.First - change.When.To <= HappenedBefore.Lookback).OrderBy(p => p.First)
                .Select(p => new DetailItem(p.Title, $"First on {When.Short(p.First)}. Choose it in the list to see everything that happened before it.")),
        ];
        if (after.Length > 0)
        {
            parts.Add(new DetailPart("Began after it", after));
        }

        parts.Add(new DetailPart("Comes from", [new DetailItem(string.Join(", ", change.Sources.Select(s => timeline.Sources.First(r => r.Source == s).Name)))]));
        return (parts, change.Action is { } action ? [action] : []);
    }

    private static string State(SourceReport source) => source.State switch
    {
        SourceState.Off => "Turned off",
        SourceState.Missing => "Missing",
        _ when source.Since is { } since => "Since " + since.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture),
        _ => source.Reach,
    };

    private static string Name(ChangeKind kind) => kind switch
    {
        ChangeKind.App => "App",
        ChangeKind.WindowsUpdate => "Windows",
        ChangeKind.Driver => "Driver",
        ChangeKind.Startup => "Startup",
        ChangeKind.Setting => "Setting",
        ChangeKind.Clock => "Clock",
        _ => "SystemLens",
    };
}
