using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Repair;

namespace SystemLens.Windows.Repair;

/// <summary>Registers App Installer again, from the copy that Windows keeps.</summary>
/// <param name="ask">Fails with an <see cref="AppSourceException"/> while WinGet does not answer. It must not need the internet.</param>
public sealed class WinGetRepair(IStorePackages packages, Action ask, TimeSpan? patience = null) : IRepair
{
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromSeconds(20);
    private const string Family = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    private const string Works = "answers";

    public RepairKind Kind => RepairKind.WinGet;

    public StepState Look()
    {
        try
        {
            ask();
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
        packages.PutBack(Family, activity, closeFirst: true); // It runs unseen as soon as somebody asked WinGet something. The review says that it is closed.
        activity.Report("Asking WinGet");
        for (long start = Environment.TickCount64; ; Thread.Sleep(500)) // It needs a moment after it was set up.
        {
            try
            {
                ask();
                return new StepOutcome(null, "App Installer is set up again, and WinGet answers.");
            }
            catch (AppSourceException ex) when (Environment.TickCount64 - start >= _patience.TotalMilliseconds)
            {
                throw new InvalidOperationException("App Installer is set up again, but WinGet still does not answer. " + ex.Message, ex);
            }
            catch (AppSourceException) when (!cancellation.IsCancellationRequested)
            {
                // Not yet.
            }
        }
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("There is nothing to undo.");
}
