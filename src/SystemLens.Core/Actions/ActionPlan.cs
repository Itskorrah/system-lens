using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Actions;

/// <summary>
/// One concrete change, described completely by data. There is deliberately no step that runs a command
/// or script: a new kind of change needs a new type and a handler that can observe, verify and undo it.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(RecycleStep), "recycle")]
[JsonDerivedType(typeof(StartupStep), "startup")]
[JsonDerivedType(typeof(UpdateStep), "update")]
[JsonDerivedType(typeof(InstallStep), "install")]
[JsonDerivedType(typeof(MoveStep), "move")]
[JsonDerivedType(typeof(RemoveAppStep), "remove-app")]
[JsonDerivedType(typeof(SettingStep), "setting")]
[JsonDerivedType(typeof(DeleteStep), "delete")]
[JsonDerivedType(typeof(AutoStartStep), "auto-start")]
[JsonDerivedType(typeof(EndTaskStep), "end-task")]
[JsonDerivedType(typeof(RestartExplorerStep), "restart-explorer")]
[JsonDerivedType(typeof(Services.ServiceStep), "service")]
[JsonDerivedType(typeof(TuneStep), "tune")]
[JsonDerivedType(typeof(Apps.UninstallStep), "uninstall")]
[JsonDerivedType(typeof(Features.FeatureStep), "feature")]
[JsonDerivedType(typeof(Repair.RepairStep), "repair")]
[JsonDerivedType(typeof(Connection.NameServerStep), "name-servers")]
public abstract record PlanStep
{
    /// <summary>State seen when the plan was made. If it differs at run time, the step is skipped.</summary>
    public required StepState Before { get; init; }

    [JsonIgnore]
    public abstract string Title { get; }

    /// <summary>Exactly what is affected: a path or a named entry.</summary>
    [JsonIgnore]
    public abstract string Target { get; }

    [JsonIgnore]
    public abstract string ProposedState { get; }

    /// <summary>What an undo leads to and what to say afterwards. A change that cannot be reversed completely says so here.</summary>
    [JsonIgnore]
    public virtual string RestoredState => Before.Description;

    [JsonIgnore]
    public virtual string RestoredText => "Put back as it was.";

    /// <summary>True when a later step of the same plan takes this one back. Until that has worked, this one can still be undone.</summary>
    public virtual bool IsTakenBackBy(PlanStep later) => false;
}

/// <param name="Token">Compared for equality to detect change.</param>
/// <param name="Description">Shown to the user.</param>
public sealed record StepState(string Token, string Description);

public sealed record RecycleStep(string Path, bool IsDirectory, long Bytes) : PlanStep
{
    /// <summary>For duplicates: the identical copy that must still exist, unchanged, before this one may go.</summary>
    public string? KeptCopyPath { get; init; }

    /// <summary>SHA-256 both copies must still have. Set together with <see cref="KeptCopyPath"/>.</summary>
    public string? ContentSha256 { get; init; }

    public override string Title => "Move to Recycle Bin";
    public override string Target => Path;
    public override string ProposedState => "In the Recycle Bin";
}

/// <summary>Deletes one item for good. Only for something that Windows cannot put in the Recycle Bin, and there is no undo.</summary>
/// <param name="Files">How many files the review showed, all of them together with <paramref name="Bytes"/>.</param>
public sealed record DeleteStep(string Path, bool IsDirectory, long Files, long Bytes) : PlanStep
{
    public override string Title => "Delete permanently";
    public override string Target => Path;
    public override string ProposedState => "Deleted for good";
}

/// <summary>Gives one item a new place or a new name. A rename is a move within the same folder.</summary>
public sealed record MoveStep(string Path, string Destination, bool IsDirectory, long Bytes) : PlanStep
{
    /// <summary>The destination is on another drive, so the content is copied and compared before the original is removed.</summary>
    public bool Copies { get; init; }

    [JsonIgnore]
    public bool IsRename => string.Equals(System.IO.Path.GetDirectoryName(Path), System.IO.Path.GetDirectoryName(Destination), StringComparison.OrdinalIgnoreCase);

    public override string Title => IsRename ? "Rename" : "Move";
    public override string Target => Path;
    public override string ProposedState => IsRename ? "Renamed" : "Moved";
}

public sealed record StartupStep(string Name, Machine.StartupSource Source, bool Enable) : PlanStep
{
    /// <summary>What the entry runs. If this changes after the review, the step is refused.</summary>
    public required string Command { get; init; }

    public override string Title => Enable ? "Turn on at sign-in" : "Turn off at sign-in";
    public override string Target => Name;
    public override string ProposedState => Enable ? "On" : "Off";
}

public sealed record UpdateStep(string PackageId, string Name, string NewVersion) : PlanStep
{
    /// <summary>What SystemLens accepts for the user, because the user allowed that. Null when there is nothing to accept.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Apps.PublisherAgreement>? Agreements { get; init; }

    public override string Title => "Update";
    public override string Target => Name + " (" + PackageId + ")";
    public override string ProposedState => NewVersion;
}

public sealed record InstallStep(string PackageId, string Name, string Publisher, string Version) : PlanStep
{
    public string? License { get; init; }

    /// <inheritdoc cref="UpdateStep.Agreements" />
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Apps.PublisherAgreement>? Agreements { get; init; }

    public override string Title => "Install";
    public override string Target => Name + " (" + PackageId + ")";
    public override string ProposedState => Version;
}

/// <summary>Removes one app that came with Windows for the current user, together with the data that the app keeps for itself.</summary>
/// <param name="Consequence">What stops working and what is lost, as shown in the review.</param>
public sealed record RemoveAppStep(string FamilyName, string Name, string Maker, string Consequence) : PlanStep
{
    public const string StoreHint = "Get it from the Microsoft Store instead. Apps, Preinstalled, Removed has a button for that.";

    public override string Title => "Remove";
    public override string Target => Name;
    public override string ProposedState => "Removed";
    public override string RestoredState => "Installed as new"; // Windows may have kept another version than the one that was removed.
    public override string RestoredText => "The app is back, as new. Its earlier settings and data are not.";
}

/// <summary>Switches one Windows setting of the current user. It names an entry of the list that comes with SystemLens, never a place in the registry.</summary>
/// <param name="Value">The number that stands for the choice in that list.</param>
/// <param name="Effect">What changes, as shown in the review.</param>
public sealed record SettingStep(string SettingId, string Name, int Value, string Choice, string Effect) : PlanStep
{
    public override string Title => "Change setting";
    public override string Target => Name;
    public override string ProposedState => Choice;
}

public enum Reversibility { Full, Conditional, None }

public sealed record ActionPlan
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Title { get; init; }
    public required string Why { get; init; }
    public required IReadOnlyList<PlanStep> Steps { get; init; }
    public required string ExpectedBenefit { get; init; }
    public required IReadOnlyList<string> SideEffects { get; init; }
    public required Reversibility Reversibility { get; init; }
    public required string HowToReverse { get; init; }
    public bool RequiresAdmin { get; init; }
    public bool RequiresRestart { get; init; }
    public bool UsesInternet { get; init; }

    /// <summary>Covers everything the review shows, including the state each step was based on. Any difference changes it.</summary>
    [JsonIgnore]
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this))));

    /// <summary>
    /// The only way to get something the executor accepts. The caller passes the fingerprint of what was on
    /// screen, so a plan that changed after it was shown cannot be approved by accident.
    /// </summary>
    public ApprovedPlan Approve(string reviewedFingerprint) =>
        Steps.Count == 0 ? throw new InvalidOperationException("A plan without steps cannot be approved.")
        : reviewedFingerprint == Fingerprint ? new ApprovedPlan(this)
        : throw new InvalidOperationException("The plan changed after it was reviewed. Review it again.");
}

public sealed class ApprovedPlan
{
    // Copies the steps, so mutating the list behind the plan after approval has no effect.
    internal ApprovedPlan(ActionPlan plan) => Plan = plan with { Steps = [.. plan.Steps] };

    public ActionPlan Plan { get; }
}
