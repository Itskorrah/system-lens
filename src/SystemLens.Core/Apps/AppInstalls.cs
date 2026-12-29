using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

/// <summary>One app in the search results. Version, publisher and the rest are fetched for one app at a time, when the user looks at it.</summary>
public sealed record FoundApp(string PackageId, string Name, string? InstalledVersion)
{
    /// <summary>What was typed is the catalogue's own short name for this app, such as "vscode".</summary>
    public bool IsKnownAsTyped { get; init; }
}

/// <param name="IsCut">There were more matches than the source returns at once.</param>
public sealed record AppSearch(IReadOnlyList<FoundApp> Apps, bool IsCut)
{
    /// <summary>
    /// Puts apps called what was typed before apps that only mention it. The catalogue has no measure of how
    /// well known an app is, and any app may tag itself "browser". Equal matches keep the order of the source.
    /// </summary>
    public static IReadOnlyList<FoundApp> Rank(string words, IEnumerable<FoundApp> apps)
    {
        string wanted = Letters(words);
        return [.. apps.OrderBy(app =>
        {
            string name = Letters(app.Name);
            return app.IsKnownAsTyped ? 0
                : name == wanted ? 1
                : StartsWithWord(app.Name, words) ? 2
                : name.StartsWith(wanted, StringComparison.Ordinal) ? 3
                : name.Contains(wanted, StringComparison.Ordinal) || Letters(app.PackageId.Split('.')[0]) == wanted ? 4
                : 5;
        })];
    }

    private static bool StartsWithWord(string name, string words) =>
        name.StartsWith(words, StringComparison.OrdinalIgnoreCase) && (name.Length == words.Length || !char.IsLetterOrDigit(name[words.Length]));

    /// <summary>So that "7zip" finds "7-Zip".</summary>
    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();
}

public sealed record AppOffer(string PackageId, string Name, string Publisher, string Version)
{
    public string? Description { get; init; }
    public string? License { get; init; }
    public string? HomePage { get; init; }

    /// <summary>The installer changes files shared by all users, so Windows asks for administrator approval.</summary>
    public bool AsksForAdmin { get; init; }

    /// <summary>What the publisher wants accepted first. SystemLens accepts it only if the user switched that on.</summary>
    public IReadOnlyList<PublisherAgreement> Agreements { get; init; } = [];
    public bool NeedsAgreement => Agreements.Count > 0;

    /// <summary>False when no installer matches this processor or Windows version.</summary>
    public bool FitsThisPc { get; init; } = true;

    /// <summary>Why SystemLens cannot install it, or null.</summary>
    public string? Obstacle(bool acceptsAgreements) => NeedsAgreement && !acceptsAgreements ? "Its publisher wants you to accept an agreement first. Install it from the publisher's website, or let SystemLens accept agreements in its settings."
        : !FitsThisPc ? "WinGet has no installer of it for this PC."
        : null;
}

public sealed class InstallStepHandler(IAppSource source) : IStepHandler
{
    public Type StepType => typeof(InstallStep);

    public StepState Observe(PlanStep step) => source.Observe(((InstallStep)step).PackageId);

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == ((InstallStep)step).Version;

    public string? Refuse(PlanStep step) => null;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var install = (InstallStep)step;
        return new StepOutcome(null, source.Install(install.PackageId, install.Version, install.Agreements ?? [], activity, cancellation));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new NotSupportedException("An installation cannot be undone here.");
}
