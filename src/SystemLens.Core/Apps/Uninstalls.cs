using SystemLens.Core.Actions;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Apps;

/// <param name="Obstacle">Why it cannot be uninstalled from here, or null.</param>
public sealed record DesktopApp(string Name, string? Version, string? Obstacle);

/// <summary>Desktop apps by the entry that each one made in Windows. See <see cref="InstalledApp.Entry"/>.</summary>
public interface IDesktopApps
{
    /// <summary>Null when it is not installed. Changes nothing and needs no internet.</summary>
    DesktopApp? Find(string entry);

    /// <summary>
    /// Has Windows run the uninstaller that belongs to the entry, and waits until the app is gone. Returns a note for the
    /// user, or null. Cancelling only ends the waiting, because an uninstaller that is stopped halfway leaves a broken app.
    /// </summary>
    string? Uninstall(string entry, IProgress<string> activity, CancellationToken cancellation);
}

/// <summary>Uninstalls one app that the user chose. It names the app's entry in Windows, never a command.</summary>
/// <param name="Entry">For a desktop app its <see cref="InstalledApp.Entry"/>, for a Store app its family name.</param>
public sealed record UninstallStep(string Entry, string Name, string Publisher, AppKind Kind) : PlanStep
{
    public override string Title => "Uninstall";
    public override string Target => Name;
    public override string ProposedState => "Uninstalled";
}

public sealed class UninstallStepHandler(IDesktopApps desktop, IStorePackages packages, PreinstalledCatalog catalog) : IStepHandler
{
    private const string Gone = "It is not installed for your account.";

    public Type StepType => typeof(UninstallStep);

    public StepState Observe(PlanStep step)
    {
        var uninstall = (UninstallStep)step;
        return uninstall.Kind == AppKind.Store
            ? packages.Installed(uninstall.Entry) is { } package ? new StepState(package.FullName, "Version " + package.Version) : Missing
            : desktop.Find(uninstall.Entry) is { } app ? new StepState(app.Name + "\n" + app.Version, string.IsNullOrWhiteSpace(app.Version) ? "Installed" : "Version " + app.Version) : Missing;
    }

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == AppState.Missing;

    public string? Refuse(PlanStep step)
    {
        var uninstall = (UninstallStep)step;
        return uninstall.Kind == AppKind.Store
            ? packages.Find(uninstall.Entry) is { } package ? WhyNot(package, catalog) : Gone
            : desktop.Find(uninstall.Entry) is { } app ? app.Obstacle : Gone;
    }

    /// <summary>
    /// Unlike the list of preinstalled apps, this also allows an app that SystemLens does not know, because the user chose it by name.
    /// </summary>
    public static string? WhyNot(StorePackage package, PreinstalledCatalog catalog) =>
        package.Kind == StorePackageKind.App && catalog.Find(package.FamilyName) is null
            ? package.NeededBy.Count > 0 ? "It is needed by " + string.Join(", ", package.NeededBy) + "." : package.Problem
            : PreinstalledCheck.WhyNot(package, catalog);

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var uninstall = (UninstallStep)step;
        if (uninstall.Kind == AppKind.Store)
        {
            packages.Remove(step.Before.Token, activity);
            return new StepOutcome(null);
        }

        return new StepOutcome(null, desktop.Uninstall(uninstall.Entry, activity, cancellation));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) =>
        throw new AppSourceException("An uninstalled app cannot be put back. Install it again.");

    private static StepState Missing => new(AppState.Missing, "Not installed");
}
