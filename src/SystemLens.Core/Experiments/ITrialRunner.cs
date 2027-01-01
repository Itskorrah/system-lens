namespace SystemLens.Core.Experiments;

/// <param name="Share">How far the run is, from 0 to 1. Null while it waits for something.</param>
public sealed record TrialProgress(double? Share, string Text);

/// <summary>Measures. It changes no setting, and removes what it wrote.</summary>
public interface ITrialRunner
{
    /// <summary>Takes about a second, because it watches how busy the PC is.</summary>
    Task<TrialConditions> ReadConditionsAsync(CancellationToken cancellation);

    /// <exception cref="TrialException">The run gave no usable values. The message says why, in words for the user.</exception>
    Task<IReadOnlyDictionary<string, double>> RunAsync(TrialKind kind, string? target, IProgress<TrialProgress> progress, CancellationToken cancellation);
}

public sealed class TrialException(string message) : Exception(message);
