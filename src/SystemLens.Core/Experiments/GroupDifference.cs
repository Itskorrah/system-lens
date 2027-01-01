namespace SystemLens.Core.Experiments;

/// <summary>
/// Sets one group of measurements against another. A difference counts only when chance would rarely make one that large,
/// judged by how much the measurements within each group differ.
/// </summary>
/// <param name="Before">The average of the first group.</param>
/// <param name="Normal">How far the second may be from the first by chance, in the unit of the measurement.</param>
public sealed record GroupDifference(double Before, double After, double Normal, int BeforeCount, int AfterCount)
{
    /// <summary>Two values say almost nothing about how much measurements differ.</summary>
    public const int FewestRuns = 3;

    /// <summary>For 1 to 20 free values, how many standard errors chance exceeds once in twenty times.</summary>
    private static readonly double[] OnceInTwenty = [12.71, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228, 2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086];
    private static readonly double[] OnceInHundred = [63.66, 9.925, 5.841, 4.604, 4.032, 3.707, 3.499, 3.355, 3.250, 3.169, 3.106, 3.055, 3.012, 2.977, 2.947, 2.921, 2.898, 2.878, 2.861, 2.845];

    public double Change => After - Before;
    public bool IsReal => Math.Abs(Change) > Normal;

    /// <param name="least">Differences below this mean nothing, however alike the runs were. It gets the average of the first group.</param>
    /// <param name="isStrict">For one of many measurements that are looked at together. Chance may then mislead once in a hundred times instead of once in twenty.</param>
    /// <returns>Null when there are too few values on one side.</returns>
    public static GroupDifference? Of(IReadOnlyList<double> before, IReadOnlyList<double> after, Func<double, double> least, bool isStrict)
    {
        if (before.Count < FewestRuns || after.Count == 0)
        {
            return null;
        }

        int free = before.Count + after.Count - 2;
        double spread = Math.Sqrt((Squares(before) + Squares(after)) / free);
        double[] rare = isStrict ? OnceInHundred : OnceInTwenty;
        double chance = rare[Math.Min(free, rare.Length) - 1] * spread * Math.Sqrt((1.0 / before.Count) + (1.0 / after.Count));
        double usual = before.Average();
        return new GroupDifference(usual, after.Average(), Math.Max(chance, least(usual)), before.Count, after.Count);
    }

    private static double Squares(IReadOnlyList<double> values)
    {
        double mean = values.Average();
        return values.Sum(v => (v - mean) * (v - mean));
    }
}
