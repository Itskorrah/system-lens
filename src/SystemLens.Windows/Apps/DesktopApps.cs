using System.Diagnostics;
using SystemLens.Core.Apps;
using SystemLens.Windows.Machine;

namespace SystemLens.Windows.Apps;

/// <summary>Reads the entries of desktop apps itself, and leaves uninstalling to WinGet, which runs what the entry names.</summary>
public sealed class DesktopApps(TimeSpan? patience = null) : IDesktopApps
{
    private readonly TimeSpan _patience = patience ?? TimeSpan.FromMinutes(3);

    public DesktopApp? Find(string entry) => InstalledAppsReader.FindDesktop(entry);

    public string? Uninstall(string entry, IProgress<string> activity, CancellationToken cancellation)
    {
        string? note = WinGetSource.Uninstall(entry, () => Find(entry) is null, activity, cancellation);

        // Many uninstallers copy themselves elsewhere, start that copy and end at once. The app is still there then.
        long start = Stopwatch.GetTimestamp();
        while (Find(entry) is not null)
        {
            activity.Report("Waiting for its uninstaller. If it has a window open, answer it there");
            if (Stopwatch.GetElapsedTime(start) > _patience || cancellation.WaitHandle.WaitOne(500))
            {
                return "Its uninstaller may still be open. Finish it there, or try again.";
            }
        }

        return note;
    }
}
