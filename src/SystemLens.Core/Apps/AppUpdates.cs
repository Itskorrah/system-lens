using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

/// <summary>One installed app that its publisher has a newer version of.</summary>
public sealed record AppUpdate(string PackageId, string Name, string Publisher, string InstalledVersion, string NewVersion)
{
    /// <summary>The installer changes files shared by all users, so Windows asks for administrator approval.</summary>
    public bool AsksForAdmin { get; init; }

    /// <summary>The publisher wants an agreement accepted first. SystemLens never accepts one for the user.</summary>
    public bool NeedsAgreement { get; init; }

    public string? License { get; init; }
    public string? ReleaseNotesUrl { get; init; }
}

/// <param name="Known">How many installed apps the source knows. Nothing can be said about the others.</param>
public sealed record UpdateCheck(IReadOnlyList<AppUpdate> Updates, int Known, int Installed, DateTimeOffset At);

/// <summary>A trusted place that knows installed apps and newer versions. Everything except <see cref="InstalledVersion"/> may use the internet.</summary>
public interface IAppUpdateSource
{
    UpdateCheck Check(CancellationToken cancellation);

    /// <summary>Null when the app is not installed.</summary>
    string? InstalledVersion(string packageId);

    /// <summary>
    /// Installs exactly this version and returns a note for the user, or null. Throws <see cref="OperationCanceledException"/>
    /// only while nothing has been changed, which means during the download.
    /// </summary>
    string? Install(string packageId, string version, IProgress<string> activity, CancellationToken cancellation);
}

/// <summary>An expected failure whose message can be shown as it is.</summary>
public sealed class AppUpdateException : InvalidOperationException
{
    public AppUpdateException() { }
    public AppUpdateException(string message) : base(message) { }
    public AppUpdateException(string message, Exception inner) : base(message, inner) { }
}

public sealed class UpdateStepHandler(IAppUpdateSource source) : IStepHandler
{
    private const string Missing = "missing";

    public Type StepType => typeof(UpdateStep);

    public StepState Observe(PlanStep step) => source.InstalledVersion(((UpdateStep)step).PackageId) is { } version
        ? new StepState(version, version)
        : new StepState(Missing, "Not installed");

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == ((UpdateStep)step).NewVersion;

    public string? Refuse(PlanStep step) => null;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var update = (UpdateStep)step;
        return new StepOutcome(null, source.Install(update.PackageId, update.NewVersion, activity, cancellation));
    }

    public void Restore(PlanStep step, string restoreData) => throw new NotSupportedException("An app update cannot be undone here.");
}
