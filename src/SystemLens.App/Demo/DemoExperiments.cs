using SystemLens.Core.Experiments;
using SystemLens.Core.History;

namespace SystemLens.App.Demo;

/// <summary>Made-up runs. They take a moment, so that the progress can be seen.</summary>
internal sealed class DemoTrials : ITrialRunner
{
    private static readonly TrialConditions Calm = new(false, "Balanced", 3, TimeSpan.FromHours(77));
    private readonly Random _random = new(20);

    public Task<TrialConditions> ReadConditionsAsync(CancellationToken cancellation) => Task.FromResult(Calm);

    public async Task<IReadOnlyDictionary<string, double>> RunAsync(TrialKind kind, string? target, IProgress<TrialProgress> progress, CancellationToken cancellation)
    {
        for (int i = 0; i < 20; i++)
        {
            progress.Report(new TrialProgress(i / 20.0, $"A made-up run, {(20 - i) / 10.0:0.0} seconds left"));
            await Task.Delay(100, cancellation);
        }

        return TrialPlan.Of(kind).Measures.ToDictionary(m => m.Key, m => Usual(kind, m.Key) * (0.96 + (0.08 * _random.NextDouble())));
    }

    private static double Usual(TrialKind kind, string key) => (kind, key) switch
    {
        (TrialKind.Quiet, "cpu") => 2.4,
        (TrialKind.Quiet, "memory") => 7.9 * (1L << 30),
        (TrialKind.Quiet, "disk") => 640 << 10,
        (TrialKind.Quiet, _) => 34 << 10,
        (TrialKind.AppStart, _) => 3.1,
        (TrialKind.Processor, "one") => 1.9 * (1L << 30),
        (TrialKind.Processor, _) => 14.2 * (1L << 30),
        (TrialKind.Drive, "random") => 0.09,
        (TrialKind.Drive, "read") => 3.1 * (1L << 30),
        (TrialKind.Drive, _) => 2.2 * (1L << 30),
        (TrialKind.Connection, "latency") => 21,
        (TrialKind.Connection, "jitter") => 3.4,
        (TrialKind.Connection, _) => 0,
        (TrialKind.Battery, _) => 9.4,
        _ => 48,
    };

    /// <summary>Three finished experiments with different answers, and one that waits for its next run.</summary>
    public static void Fill(HistoryStore history, DateTimeOffset now)
    {
        const double gb = 1L << 30;
        Add(21, TrialKind.Quiet, null, new TriedChange(ChangeKind.Setting, "Edge after you close it: It ends", "tweak-edge-background", 0), Decision.Kept,
            ["cpu", "memory", "disk", "network"],
            [[3.1, 8.61 * gb, 710e3, 41e3], [2.8, 8.55 * gb, 655e3, 39e3], [3.3, 8.70 * gb, 802e3, 52e3], [2.9, 8.58 * gb, 690e3, 37e3], [3.0, 8.66 * gb, 733e3, 44e3]],
            [[2.7, 7.92 * gb, 640e3, 35e3], [2.9, 7.88 * gb, 702e3, 31e3], [2.6, 7.97 * gb, 611e3, 38e3], [3.0, 7.90 * gb, 745e3, 40e3], [2.7, 7.85 * gb, 660e3, 33e3]]);
        Add(12, TrialKind.AppStart, "PhotoStudio.exe", new TriedChange(ChangeKind.Setting, "Animations: Off", "tweak-animations", 0), Decision.Undone,
            ["start"], [[4.3], [4.9], [4.1], [4.6], [4.4]], [[4.2], [4.8], [4.5], [4.0], [4.6]]);
        Add(5, TrialKind.Connection, null, new TriedChange(ChangeKind.Own, "Router moved out of the cupboard"), Decision.Kept,
            ["latency", "jitter", "lost"], [[38, 14, 3.3], [44, 19, 6.7], [41, 16, 3.3]], [[22, 4.1, 0], [20, 3.2, 0], [23, 4.8, 0]]);

        Experiment open = Experiment.Start(now.AddHours(-2), TrialKind.Stopwatch, "Building the shop project", 3, new TriedChange(ChangeKind.Own, "Project moved to the faster drive"));
        history.SaveExperiment(open.Add(Run(now.AddHours(-2), ["time"], [52.4])).Add(Run(now.AddHours(-1.9), ["time"], [50.8])));

        void Add(int daysAgo, TrialKind kind, string? target, TriedChange change, Decision decision, string[] keys, double[][] before, double[][] after)
        {
            DateTimeOffset at = now.AddDays(-daysAgo);
            Experiment e = Experiment.Start(at, kind, target, before.Length, change) with { ChangedAt = at.AddMinutes(25), Decision = decision, Ended = at.AddMinutes(55) };
            history.SaveExperiment(e with
            {
                Before = [.. before.Select((values, i) => Run(at.AddMinutes(i * 4), keys, values))],
                After = [.. after.Select((values, i) => Run(at.AddMinutes(30 + (i * 4)), keys, values))],
            });
        }
    }

    private static Trial Run(DateTimeOffset at, string[] keys, double[] values) => new(at, keys.Zip(values).ToDictionary(p => p.First, p => p.Second), Calm);
}
