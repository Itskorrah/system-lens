using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Repair;

namespace SystemLens.Windows.Repair;

/// <summary>Registers App Installer again, from the copy that Windows keeps.</summary>
public sealed class WinGetRepair(IStorePackages packages, IAppSource source) : IRepair
{
    private const string Family = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    private const string Works = "answers";

    public RepairKind Kind => RepairKind.WinGet;

    public StepState Look()
    {
        try
        {
            _ = source.InstalledVersion("Microsoft.AppInstaller"); // Asks only for what is on this PC.
            return new StepState(Works, "Answers");
        }
        catch (AppSourceException)
        {
            return packages.Installed(Family) is null ? new StepState("missing", "Not installed for you") : new StepState("silent", "Does not answer");
        }
    }

    public bool IsDone(StepState before, StepState now) => now.Token == Works;

    public string? WhyNot() => null;

    public string? Save() => null;

    public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation)
    {
        packages.PutBack(Family, activity);
        return new StepOutcome(null, "App Installer is set up again, and WinGet answers.");
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("There is nothing to undo.");
}
