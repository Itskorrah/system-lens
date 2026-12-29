namespace SystemLens.Core.Gaming;

/// <summary>
/// Sorts frame times into classes, each 5% longer than the one before. So a difference counts as much at 5 ms as at 50 ms,
/// and a few numbers stand for hundreds of thousands of frames.
/// </summary>
public static class FrameSpread
{
    public const double Shortest = 0.5;
    public const double Step = 1.05;

    /// <summary>Up to the length at which a gap counts as a pause.</summary>
    public static readonly int Classes = (int)Math.Ceiling(Math.Log(SessionBuilder.PauseSeconds * 1000 / Shortest) / Math.Log(Step));

    public static int[] Of(IEnumerable<double> milliseconds)
    {
        int[] counts = new int[Classes];
        foreach (double time in milliseconds)
        {
            counts[Class(time)]++;
        }

        return counts;
    }

    public static int Class(double milliseconds) => milliseconds <= Shortest ? 0 : Math.Min(Classes - 1, (int)(Math.Log(milliseconds / Shortest) / Math.Log(Step)));

    /// <summary>The shortest time that belongs to a class.</summary>
    public static double From(int index) => Shortest * Math.Pow(Step, index);
}
