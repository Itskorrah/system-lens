using SystemLens.Core.Actions;

namespace SystemLens.Core.Apps;

public enum StorePackageKind
{
    App,
    /// <summary>A part that other apps share, or an addition to another app.</summary>
    SharedPart,
    /// <summary>Signed as part of Windows itself.</summary>
    WindowsPart,
}

/// <summary>One package that Windows has set up for the current user.</summary>
/// <param name="FullName">Names this exact version, so it changes with every update.</param>
public sealed record StorePackage(string FamilyName, string FullName, string Name, string? Publisher, string Version, StorePackageKind Kind)
{
    /// <summary>Names of other installed apps that say they depend on it.</summary>
    public IReadOnlyList<string> NeededBy { get; init; } = [];

    /// <summary>Why it cannot be touched at the moment, such as an update that is under way, or null.</summary>
    public string? Problem { get; init; }
}

public sealed record StoreVersion(string FullName, string Version);

/// <summary>Packages of the current user. Nothing here needs administrator rights or the internet.</summary>
public interface IStorePackages
{
    IReadOnlyList<StorePackage> Read();

    /// <summary>Null when the current user does not have it.</summary>
    StorePackage? Find(string familyName);

    /// <summary>Only whether it is there and in which version, which is much faster than <see cref="Find"/>.</summary>
    StoreVersion? Installed(string familyName);

    /// <summary>Removes the package and its data for the current user. Windows cannot be stopped once this has started.</summary>
    void Remove(string fullName, IProgress<string> activity);

    /// <summary>Sets the app up again from the copy that Windows keeps. Throws <see cref="AppSourceException"/> when there is none.</summary>
    void PutBack(string familyName, IProgress<string> activity, bool closeFirst = false);
}

/// <param name="Reason">Why it is not offered, or null.</param>
public sealed record PreinstalledApp(StorePackage Package, KnownApp? Known, string? Reason)
{
    public string Name => Known?.Name ?? Package.Name;
    public string Maker => Known?.Maker ?? Package.Publisher ?? "Not stated";
}

/// <param name="WindowsParts">How many packages belong to Windows itself. They are counted and not listed.</param>
/// <param name="SharedParts">How many packages exist only for other apps.</param>
public sealed record PreinstalledCheck(IReadOnlyList<PreinstalledApp> Offered, IReadOnlyList<PreinstalledApp> LeftOut, int WindowsParts, int SharedParts)
{
    public static PreinstalledCheck Of(IEnumerable<StorePackage> packages, PreinstalledCatalog catalog)
    {
        StorePackage[] all = [.. packages];
        PreinstalledApp[] apps =
        [
            .. all.Where(p => p.Kind == StorePackageKind.App)
                .Select(p => new PreinstalledApp(p, catalog.Find(p.FamilyName), WhyNot(p, catalog)))
                .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
        return new PreinstalledCheck(
            [.. apps.Where(a => a.Reason is null)],
            [.. apps.Where(a => a.Reason is not null).OrderBy(a => a.Known is null)],
            all.Count(p => p.Kind == StorePackageKind.WindowsPart),
            all.Count(p => p.Kind == StorePackageKind.SharedPart));
    }

    /// <summary>The one place that decides. An app that is not in the catalogue is never offered, whatever else is true.</summary>
    public static string? WhyNot(StorePackage package, PreinstalledCatalog catalog) =>
        package.Kind == StorePackageKind.WindowsPart ? "It is part of Windows."
        : package.Kind == StorePackageKind.SharedPart ? "Other apps share it."
        : catalog.Find(package.FamilyName) is not { } known ? "SystemLens does not know this app, so it cannot say what would stop working."
        : known.WhyKept
            ?? (package.NeededBy.Count > 0 ? "It is needed by " + string.Join(", ", package.NeededBy) + "." : null)
            ?? package.Problem;
}

public sealed class RemoveAppStepHandler(IStorePackages packages, PreinstalledCatalog catalog) : IStepHandler
{
    public Type StepType => typeof(RemoveAppStep);

    public StepState Observe(PlanStep step) => packages.Installed(((RemoveAppStep)step).FamilyName) is { } package
        ? new StepState(package.FullName, "Version " + package.Version)
        : new StepState(AppState.Missing, "Not installed");

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == AppState.Missing;

    /// <summary>Asks the catalogue again, so a plan alone can never name something that is not on the list.</summary>
    public string? Refuse(PlanStep step) => packages.Find(((RemoveAppStep)step).FamilyName) is { } package
        ? PreinstalledCheck.WhyNot(package, catalog)
        : "It is not installed for your account.";

    public string? Prepare(PlanStep step) => ((RemoveAppStep)step).FamilyName;

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        packages.Remove(step.Before.Token, activity);
        return new StepOutcome(((RemoveAppStep)step).FamilyName);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (packages.Installed(restoreData) is not null)
        {
            return; // The user or Windows was faster.
        }

        packages.PutBack(restoreData, activity);
        if (packages.Installed(restoreData) is null)
        {
            throw new AppSourceException("Windows reported no error, but the app is not there. " + RemoveAppStep.StoreHint);
        }
    }
}
