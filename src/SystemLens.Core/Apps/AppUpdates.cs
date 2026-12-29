using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

/// <summary>One installed app that its publisher has a newer version of.</summary>
public sealed record AppUpdate(string PackageId, string Name, string Publisher, string InstalledVersion, string NewVersion)
{
    /// <summary>The installer changes files shared by all users, so Windows asks for administrator approval.</summary>
    public bool AsksForAdmin { get; init; }

    /// <summary>What the publisher wants accepted first. SystemLens accepts it only if the user switched that on.</summary>
    public IReadOnlyList<PublisherAgreement> Agreements { get; init; } = [];
    public bool NeedsAgreement => Agreements.Count > 0;

    public string? License { get; init; }
    public string? ReleaseNotesUrl { get; init; }
}

/// <param name="Known">How many installed apps the source knows. Nothing can be said about the others.</param>
public sealed record UpdateCheck(IReadOnlyList<AppUpdate> Updates, int Known, int Installed, DateTimeOffset At);

public sealed class UpdateStepHandler(IAppSource source) : IStepHandler
{
    public Type StepType => typeof(UpdateStep);

    public StepState Observe(PlanStep step) => source.Observe(((UpdateStep)step).PackageId);

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == ((UpdateStep)step).NewVersion;

    public string? Refuse(PlanStep step) => null;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var update = (UpdateStep)step;
        return new StepOutcome(null, source.Update(update.PackageId, update.NewVersion, update.Agreements ?? [], activity, cancellation));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new NotSupportedException("An app update cannot be undone here.");
}
