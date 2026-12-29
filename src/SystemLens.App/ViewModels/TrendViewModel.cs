using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SystemLens.App.Controls;
using SystemLens.App.Services;
using SystemLens.Core.Changes;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;

namespace SystemLens.App.ViewModels;

public enum CompareWay { Pair, Time, Change, Runs }

/// <param name="Before">What the first column of numbers is called.</param>
/// <param name="Rows">What decides, and what is out of the ordinary.</param>
/// <param name="Rest">Everything else, shown on request.</param>
public sealed record MetricTable(string Before, string After, IReadOnlyList<ComparedMetric> Rows, IReadOnlyList<ComparedMetric> Rest)
{
    public string RestSummary => $"{Rest.Count} within normal";

    public static MetricTable? Of(RunComparison? result, string before, string after) => result is null || result.Deciding.Count + result.Others.Count == 0 ? null
        : new(before, after, [.. result.Deciding, .. result.Others.Where(o => o.IsUnusual)], [.. result.Others.Where(o => !o.IsUnusual)]);
}

public sealed record TrendMarkRow(string Name, string Title, string When);

public sealed record ChangeRow(GameChange Change)
{
    public string When => WhenOf(Change);
    public override string ToString() => $"{Change.Title}, {When}";

    internal static string WhenOf(GameChange change) => change.From == change.To ? ViewModels.When.Short(change.To)
        : change.From.LocalDateTime.Date == change.To.LocalDateTime.Date ? ViewModels.When.Short(change.To)
        : $"between {ViewModels.When.Short(change.From)} and {ViewModels.When.Short(change.To)}";
}

/// <summary>The parts of the Compare tab that look at more than two sessions of a game.</summary>
public sealed partial class TrendViewModel : ObservableObject
{
    private readonly AppServices _services;
    private readonly ChangeState _changes;
    private IReadOnlyList<SessionRow> _all = [];
    private Benchmark? _benchmark;

    public TrendViewModel(AppServices services, ChangeState changes)
    {
        (_services, _changes) = (services, changes);
        _benchmark = Benchmark.Read(services.History.GetSetting(Benchmark.Setting));
        ShowBenchmark();
    }

    [ObservableProperty]
    public partial CompareWay Way { get; set; }

    /// <summary>Games with sessions that can be compared, the most played first.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> Games { get; private set; } = [];

    [ObservableProperty]
    public partial string? Game { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<Metric> Metrics { get; private set; } = [];

    [ObservableProperty]
    public partial Metric? Metric { get; set; }

    [ObservableProperty]
    public partial TrendData? Chart { get; private set; }

    /// <summary>The chart in words, for screen readers and as its caption.</summary>
    [ObservableProperty]
    public partial string ChartNote { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<TrendMarkRow> Marks { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    [ObservableProperty]
    public partial ChangeRow? Change { get; set; }

    [ObservableProperty]
    public partial string ChangeHeadline { get; private set; } = "";

    [ObservableProperty]
    public partial MetricTable? ChangeTable { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> ChangeDetail { get; private set; } = [];

    /// <summary>What the user wants to try, for a new benchmark.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BeginRunsCommand))]
    public partial string What { get; set; } = "";

    [ObservableProperty]
    public partial BenchmarkStep? RunStep { get; private set; }

    [ObservableProperty]
    public partial string RunTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string RunText { get; private set; } = "";

    /// <summary>Why the last recording did not count, or null.</summary>
    [ObservableProperty]
    public partial string? RunProblem { get; set; }

    [ObservableProperty]
    public partial string RunHeadline { get; private set; } = "";

    [ObservableProperty]
    public partial MetricTable? RunTable { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailPart> RunDetail { get; private set; } = [];

    public bool IsRunning => RunStep is not null;
    public bool ExpectsRun => RunStep is BenchmarkStep.Before or BenchmarkStep.After;
    public bool WaitsForChange => RunStep == BenchmarkStep.Change;
    public bool IsDone => RunStep == BenchmarkStep.Done;
    public bool CanTakeBack => _benchmark is { Before.Count: > 0 };
    public string EndLabel => IsDone ? "Close this benchmark" : "Give up this benchmark";
    public string? RunApp => _benchmark?.App;

    /// <summary>Called when the list of sessions or what is known about changes is new.</summary>
    public void Update(IReadOnlyList<SessionRow> all)
    {
        _all = all;
        string? game = Game;
        string[] games = [.. all.Where(r => RunComparison.IsUsable(r.Session)).GroupBy(r => r.Game, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key)];
        if (!games.SequenceEqual(Games))
        {
            Games = games;
        }

        Game = games.FirstOrDefault(g => g == game) ?? (games.Length > 0 ? games[0] : null);
        Refresh();
        ShowBenchmark();
    }

    public void Refresh()
    {
        GameSession[] sessions = Of(Game);
        Metric[] metrics = [.. RunComparison.Comparable.Where(m => sessions.Count(s => m.Value(s) is not null) >= 2)];
        Metric? chosen = Metric;
        if (!metrics.SequenceEqual(Metrics))
        {
            Metrics = metrics;
        }

        Metric = metrics.FirstOrDefault(m => m.Key == chosen?.Key) ?? (metrics.Length > 0 ? metrics[0] : null);
        IReadOnlyList<GameChange> changes = GameHistory.Changes(sessions, _changes.Timeline);
        ChangeRow? change = Change;
        ChangeRow[] rows = [.. changes.Select(c => new ChangeRow(c))];
        if (!rows.SequenceEqual(Changes))
        {
            Changes = rows;
        }

        Change = rows.FirstOrDefault(c => c == change) ?? (rows.Length > 0 ? rows[0] : null);
        Draw();
        Judge();
    }

    public GameSession[] Of(string? game) => [.. _all.Where(r => r.Game.Equals(game, StringComparison.OrdinalIgnoreCase)).Select(r => r.Session)];

    partial void OnGameChanged(string? value) => Refresh();

    partial void OnMetricChanged(Metric? value) => Draw();

    partial void OnChangeChanged(ChangeRow? value) => Judge();

    private void Draw()
    {
        if (Metric is not { } metric)
        {
            (Chart, Marks, ChartNote) = (null, [], _all.Count == 0 ? "Record a game first." : "It takes two sessions of a game that lasted at least half a minute.");
            return;
        }

        GameSession[] sessions = [.. Of(Game).Where(s => RunComparison.IsUsable(s) && metric.Value(s) is not null).OrderBy(s => s.StartedAt)];
        if (sessions.Length < 2)
        {
            (Chart, Marks, ChartNote) = (null, [], "It takes two sessions with this number.");
            return;
        }

        var marks = new List<TrendMark>();
        var list = new List<TrendMarkRow>();
        foreach (IGrouping<int, GameChange> here in Changes.Select(c => c.Change).Where(c => c.Kind is GameChangeKind.Driver or GameChangeKind.Windows or GameChangeKind.Game)
            .GroupBy(c => Array.FindIndex(sessions, s => s.StartedAt >= c.To)).Where(g => g.Key > 0).OrderBy(g => g.Key))
        {
            string name = (marks.Count + 1).ToString(System.Globalization.CultureInfo.CurrentCulture);
            marks.Add(new TrendMark(here.Key, name));
            list.AddRange(here.Select(c => new TrendMarkRow(name, c.Title, ChangeRow.WhenOf(c))));
        }

        double[] values = [.. sessions.Select(s => metric.Value(s)!.Value)];
        Chart = new TrendData([.. sessions.Select((s, i) => new TrendPoint(values[i], $"{When.Short(s.StartedAt)}{(s.Name.Length > 0 ? ", " + s.Name : "")}: {metric.Show(values[i])}", IsHeld(s)))], marks, metric.Show, When.Short(sessions[0].StartedAt), When.Short(sessions[^1].StartedAt));
        Marks = list;
        ChartNote = $"{Format.Count(sessions.Length)} sessions in order, one dot each. From {metric.Show(values.Min())} to {metric.Show(values.Max())}, the last {metric.Show(values[^1])}. {metric.Explanation}"
            + (sessions.Any(IsHeld) ? " In sessions with a hollow dot, the display or a frame rate limit held the game back." : "");
    }

    private static bool IsHeld(GameSession session) => LimitReport.Of(session).HeldAt is not null;

    private void Judge()
    {
        if (Change is not { } row)
        {
            (ChangeHeadline, ChangeTable, ChangeDetail) = (Game is null ? "Record a game first." : _changes.Timeline is null ? _changes.Problem ?? "Reading what changed on this PC." : "No change of drivers, Windows, settings or this game is known between its sessions.", null, []);
            return;
        }

        GameSession[] sessions = Of(Game);
        (IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after) = GameHistory.Around(row.Change, sessions);
        if (before.Count < RunComparison.FewestRuns || after.Count < RunComparison.FewestRuns)
        {
            (ChangeHeadline, ChangeTable) = ($"Too early to say. It takes {RunComparison.FewestRuns} sessions before the change and {RunComparison.FewestRuns} after it. There are {before.Count} and {after.Count}.", null);
            ChangeDetail = [];
            return;
        }

        RunComparison result = RunComparison.Of(before, after, "ran as before");
        ChangeHeadline = $"After this change, {Game} {result.Result}.";
        ChangeTable = MetricTable.Of(result, "Before", "After");
        IReadOnlyList<GameChange> others = GameHistory.SameTime(row.Change, [.. Changes.Select(c => c.Change)], before, after);
        ChangeDetail =
        [
            new("Also changed", [.. others.Take(6).Select(c => new DetailItem(c.Title, ChangeRow.WhenOf(c))), new DetailItem(
                (others.Count > 6 ? $"And {others.Count - 6} more. " : "") + (others.Count > 0 ? "Each of these could be the reason as well." : "Nothing else that SystemLens knows about. Something it cannot see may still be the reason."))]),
            new("Set up differently", Differences(before, after)),
            new("Keep in mind", [new DetailItem($"This compares {before.Count} sessions before with {after.Count} after. “After” does not mean “because of”."), .. result.Cautions.Select(c => new DetailItem(c))]),
        ];
    }

    internal static DetailItem[] Differences(IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after)
    {
        IReadOnlyList<SetupDifference> differences = GameHistory.Differences(before, after);
        return differences.Count == 0 ? [new DetailItem("Nothing that SystemLens recorded.")]
            : [.. differences.Select(d => new DetailItem($"{d.Label}: {d.Now} instead of {d.Usual}"))];
    }

    private bool CanBegin() => What.Trim().Length > 0;

    /// <summary>The app is only known with the first run, because it may not be open yet.</summary>
    [RelayCommand(CanExecute = nameof(CanBegin))]
    public void BeginRuns()
    {
        Keep(Benchmark.Start("", null, What.Trim()));
        What = "";
    }

    [RelayCommand]
    public void ChangeMade() => Keep(_benchmark! with { IsChanged = true });

    [RelayCommand]
    public void TakeBack() => Keep(_benchmark!.WithoutLast());

    /// <summary>The recorded sessions stay in the list.</summary>
    [RelayCommand]
    public void EndRuns() => Keep(null);

    /// <summary>A recording was saved. When a benchmark waits for it, it becomes one of the runs.</summary>
    public string? Offer(GameSession session)
    {
        if (_benchmark is not { Step: BenchmarkStep.Before or BenchmarkStep.After } running || running.Has(session.Id))
        {
            return null;
        }

        if (running.App.Length == 0)
        {
            running = running with { App = session.App, Game = session.Game };
        }

        RunProblem = running.Refuse(session, Runs(running.Before.Concat(running.After)));
        if (RunProblem is not null)
        {
            return null;
        }

        string name = $"{running.What}: {(running.Step == BenchmarkStep.Before ? "before" : "after")}";
        name = name.Length <= GamingViewModel.LongestName ? name : name[^GamingViewModel.LongestName..];
        Keep(running.Add(session.Id));
        return name;
    }

    /// <summary>Sessions were erased, so they are no runs any more. True when that ended the benchmark.</summary>
    public bool Erased(Func<long, bool> isErased)
    {
        if (_benchmark is not { } running || !running.Before.Concat(running.After).Any(isErased))
        {
            return false;
        }

        Keep(running.Without(isErased));
        return _benchmark is null;
    }

    private void Keep(Benchmark? benchmark)
    {
        _benchmark = benchmark;
        RunProblem = null;
        if (benchmark is null)
        {
            _services.History.RemoveSetting(Benchmark.Setting);
        }
        else
        {
            _services.History.SetSetting(Benchmark.Setting, benchmark.Write());
        }

        ShowBenchmark();
    }

    private GameSession[] Runs(IEnumerable<long> ids) => [.. ids.Select(id => _all.FirstOrDefault(r => r.Id == id)?.Session).OfType<GameSession>()];

    private void ShowBenchmark()
    {
        RunStep = _benchmark?.Step;
        foreach (string property in new[] { nameof(IsRunning), nameof(ExpectsRun), nameof(WaitsForChange), nameof(IsDone), nameof(CanTakeBack), nameof(EndLabel), nameof(RunApp) })
        {
            OnPropertyChanged(property);
        }

        (RunHeadline, RunTable, RunDetail) = ("", null, []);
        if (_benchmark is not { } benchmark)
        {
            return;
        }

        (RunTitle, RunText) = benchmark.Step switch
        {
            BenchmarkStep.Before => ($"Run {benchmark.Next} of {Benchmark.Runs} before the change", benchmark.Before.Count == 0
                ? "Leave everything as it is. Start the game, play the scene once to warm up, and then record it. One to three minutes are enough. Choose a scene that you can repeat, such as a built-in test or the same way through a level."
                : "Play the same scene again for about the same time."),
            BenchmarkStep.Change => ("Now make the change", $"All three runs are recorded. Now do what you want to try: {benchmark.What}. Change nothing else. You may restart the PC, because SystemLens remembers where you are."),
            BenchmarkStep.After => ($"Run {benchmark.Next} of {Benchmark.Runs} after the change", benchmark.After.Count == 0
                ? "Play the scene once to warm up, and then record the same scene as before for about the same time."
                : "Play the same scene again for about the same time."),
            _ => ("All six runs are recorded", ""),
        };
        if (benchmark.Step != BenchmarkStep.Done || _all.Count == 0)
        {
            return;
        }

        (GameSession[] before, GameSession[] after) = (Runs(benchmark.Before), Runs(benchmark.After));
        if (before.Length < Benchmark.Runs || after.Length < Benchmark.Runs)
        {
            RunHeadline = "Some of the runs were erased, so there is no result.";
            return;
        }

        RunComparison result = RunComparison.Of(before, after, "ran as before");
        RunHeadline = $"With “{benchmark.What}”, {before[0].Game ?? SessionRow.ShortName(before[0].App)} {result.Result}.";
        RunTable = MetricTable.Of(result, "Before", "After");
        RunDetail =
        [
            new("Set up differently", Differences(before, after)),
            new("Keep in mind", [.. result.Cautions.Select(c => new DetailItem(c)), new DetailItem("Three runs show a clear difference. For a small one, repeat all of it on another day.")]),
        ];
    }
}
