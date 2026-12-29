using System.Text.Json;

namespace SystemLens.Core.Gaming;

public enum BenchmarkStep { Before, Change, After, Done }

/// <summary>
/// Three runs before a change and three after it. It is stored after each step, because a change such as a new driver may
/// need a restart of the PC.
/// </summary>
/// <param name="What">What the user wants to try, in their words.</param>
public sealed record Benchmark(string App, string? Game, string What, IReadOnlyList<long> Before, IReadOnlyList<long> After, bool IsChanged)
{
    public const int Runs = RunComparison.FewestRuns;
    public const string Setting = "gaming.benchmark";

    /// <summary>Runs of very different length do not show the same scene.</summary>
    private const double LengthsDiffer = 2;

    public BenchmarkStep Step => Before.Count < Runs ? BenchmarkStep.Before : !IsChanged ? BenchmarkStep.Change : After.Count < Runs ? BenchmarkStep.After : BenchmarkStep.Done;

    /// <summary>The number of the run that comes next, from 1.</summary>
    public int Next => (Step == BenchmarkStep.Before ? Before.Count : After.Count) + 1;

    public static Benchmark Start(string app, string? game, string what) => new(app, game, what, [], [], false);

    /// <summary>Why a session cannot be one of the runs, or null.</summary>
    public string? Refuse(GameSession session, IReadOnlyList<GameSession> runs)
    {
        double? usual = runs.Count == 0 ? null : runs.Average(r => r.CountedSeconds);
        return Step is not (BenchmarkStep.Before or BenchmarkStep.After) ? "No run is expected now."
            : !session.App.Equals(App, StringComparison.OrdinalIgnoreCase) ? $"This was {session.App}, and the runs are of {App}."
            : session.Frames is null ? "This run has no frame rate, so it does not count."
            : session.LostRecords > 0 ? "Some records of this run went missing, so it does not count."
            : session.CountedSeconds < SessionComparison.FewestSeconds ? $"This run was shorter than {SessionComparison.FewestSeconds:0} seconds, so it does not count."
            : usual is { } length && (session.CountedSeconds > LengthsDiffer * length || session.CountedSeconds < length / LengthsDiffer) ? "This run was much longer or shorter than the others, so it does not count. Play the same scene for about the same time."
            : null;
    }

    public Benchmark Add(long session) => Step switch
    {
        BenchmarkStep.Before => this with { Before = [.. Before, session] },
        BenchmarkStep.After => this with { After = [.. After, session] },
        _ => this,
    };

    /// <summary>Takes back the last run, such as one where something went wrong in the game.</summary>
    public Benchmark WithoutLast() => After.Count > 0 ? this with { After = [.. After.SkipLast(1)] }
        : IsChanged ? this with { IsChanged = false } : this with { Before = [.. Before.SkipLast(1)] };

    public bool Has(long session) => Before.Contains(session) || After.Contains(session);

    /// <summary>
    /// What is left when sessions are erased. Their runs can be repeated, except those from before a change that was made already.
    /// Null when that ends it.
    /// </summary>
    public Benchmark? Without(Func<long, bool> isErased) => IsChanged && Before.Any(isErased) ? null
        : this with { Before = [.. Before.Where(id => !isErased(id))], After = [.. After.Where(id => !isErased(id))] };

    public string Write() => JsonSerializer.Serialize(this);

    public static Benchmark? Read(string? text)
    {
        try
        {
            return text is null ? null : JsonSerializer.Deserialize<Benchmark>(text) is { App: not null, Before: not null, After: not null, What: not null } found ? found : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
