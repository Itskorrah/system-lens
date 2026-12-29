using SystemLens.Core.Actions;
using SystemLens.Core.Repair;

namespace SystemLens.Windows.Repair;

/// <summary>Compares the store of original Windows files with what they should be, and replaces damaged ones.</summary>
public sealed class FilesRepair : IRepair
{
    private const string Healthy = nameof(ImageHealth.Healthy);

    public RepairKind Kind => RepairKind.WindowsFiles;

    /// <summary>What earlier checks wrote down. That takes a moment, while a real check takes minutes.</summary>
    public StepState Look()
    {
        if (!Environment.IsPrivilegedProcess)
        {
            return new StepState("unknown", "Not checked");
        }

        using var windows = new Dism();
        return windows.Health(scan: false, new Percent("", new Progress<string>()), CancellationToken.None) switch
        {
            ImageHealth.Healthy => new StepState(Healthy, "No damage on record"),
            ImageHealth.Repairable => new StepState("damaged", "Damage on record"),
            _ => new StepState("beyond", "Damaged beyond repair"),
        };
    }

    public bool IsDone(StepState before, StepState now) => now.Token == Healthy;

    public string? WhyNot() => Environment.IsPrivilegedProcess ? null : RepairStepHandler.NeedsRights;

    public string? Save() => null;

    public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation)
    {
        using var windows = new Dism();
        switch (windows.Health(scan: true, new Percent("Checking", activity), cancellation))
        {
            case ImageHealth.Healthy:
                return new StepOutcome(null, "Checked. Nothing is damaged, so nothing was changed.");
            case ImageHealth.BeyondRepair:
                throw new InvalidOperationException("The store is damaged so badly that Windows cannot repair it. Install Windows again through Windows Update, as step 5 under By hand explains.");
        }

        bool restart;
        try
        {
            restart = windows.Repair(new Percent("Repairing", activity), cancellation);
        }
        catch (OperationCanceledException ex)
        {
            throw new StoppedHalfwayException("Damage was found, and you stopped the repair. Start it again to finish it.", ex);
        }

        return windows.Health(scan: true, new Percent("Checking again", activity), CancellationToken.None) == ImageHealth.Healthy
            ? new StepOutcome(null, "Damage was found and repaired." + (restart ? " Restart Windows to finish." : " Now do step 4 under By hand, which puts the repaired files to use."))
            : throw new StoppedHalfwayException("Damage was found, and some of it is left after the repair.");
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("A repair of Windows files cannot be undone.");
}
