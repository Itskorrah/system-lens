namespace SystemLens.Core.Gaming;

/// <summary>
/// What stays of a session when its seconds are let go: each number that was worked out from them. Lists use it too, so that
/// showing hundreds of sessions does not read hundreds of long recordings.
/// </summary>
public sealed record SessionDigest
{
    /// <summary>By the key of the metric: its value and, if it has one, its second value. Unknown ones are left out.</summary>
    public required IReadOnlyDictionary<string, double[]> Values { get; init; }

    /// <summary>The frame rates of the seconds from the lowest to the highest, in 100 equal steps. Null without frames.</summary>
    public IReadOnlyList<double>? Rates { get; init; }
    public int? RefreshHertz { get; init; }
    public required LimitReport Limit { get; init; }

    public static SessionDigest Of(GameSession session)
    {
        var values = new Dictionary<string, double[]>();
        foreach (Metric metric in SessionMetrics.All)
        {
            if (metric.Value(session) is { } value && double.IsFinite(value))
            {
                values[metric.Key] = metric.SecondValue(session) is { } second && double.IsFinite(second) ? [Short(value), Short(second)] : [Short(value)];
            }
        }

        double[] rates = [.. session.Timeline.Where(s => s.Counts).Select(s => s.Rate).OfType<double>().Order()];
        return new SessionDigest
        {
            Values = values,
            Rates = rates.Length == 0 ? null : [.. Enumerable.Range(0, 101).Select(i => Math.Round(rates[(int)Math.Round(i / 100.0 * (rates.Length - 1))], 1))],
            RefreshHertz = session.RefreshHertz,
            Limit = LimitReport.Of(session),
        };
    }

    /// <summary>Four digits say more than any two runs of a game have in common.</summary>
    private static double Short(double value) => value == 0 ? 0 : Math.Round(value, Math.Clamp(4 - (int)Math.Ceiling(Math.Log10(Math.Abs(value))), 0, 6));
}
