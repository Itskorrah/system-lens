using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.App.Demo;

/// <summary>Ends made-up programs. Each of them behaves differently, so that everything that can happen can be tried.</summary>
internal sealed class DemoTasks(DemoTelemetry telemetry) : ITaskControl, IProcessReader
{
    private static readonly Dictionary<string, (string Title, string Maker, string Path, bool HasWindow)> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WebBrowser.exe"] = ("Web Browser", "Example Software", @"C:\Program Files\Web Browser\WebBrowser.exe", true),
        ["CodeEditor.exe"] = ("Code Editor", "Example Software", @"C:\Program Files\Code Editor\CodeEditor.exe", true),
        ["PhotoStudio.exe"] = ("Photo Studio", "Pixel Works", @"C:\Program Files\Photo Studio\PhotoStudio.exe", true),
        ["Chat.exe"] = ("Chat", "Example Chat", @"C:\Users\Alex\AppData\Local\Chat\Chat.exe", true),
        ["StarCourier.exe"] = ("Star Courier", "Blue Comet Games", @"C:\Games\Star Courier\StarCourier.exe", true),
        ["GameLauncher.exe"] = ("Game Launcher", "Blue Comet Games", @"C:\Program Files (x86)\Game Launcher\GameLauncher.exe", false),
        ["CloudDrive.exe"] = ("Cloud Drive", "Example Cloud", @"C:\Program Files\Cloud Drive\CloudDrive.exe", false),
        ["MsMpEng.exe"] = ("Antimalware Service Executable", "Microsoft Corporation", @"C:\ProgramData\Microsoft\Windows Defender\Platform\MsMpEng.exe", false),
        ["svchost.exe"] = ("Host Process for Windows Services", "Microsoft Corporation", @"C:\Windows\System32\svchost.exe", false),
        ["dwm.exe"] = ("Desktop Window Manager", "Microsoft Corporation", @"C:\Windows\System32\dwm.exe", false),
        ["explorer.exe"] = ("Windows Explorer", "Microsoft Corporation", @"C:\Windows\explorer.exe", true),
        ["SearchIndexer.exe"] = ("Microsoft Windows Search Indexer", "Microsoft Corporation", @"C:\Windows\System32\SearchIndexer.exe", false),
        ["SystemLens.exe"] = ("SystemLens", "SystemLens", @"C:\Users\Alex\SystemLens\SystemLens.exe", true),
    };

    public IReadOnlyList<RunningProcess> Running(IReadOnlyList<RunningProcess> processes)
    {
        HashSet<(int, long)> now = [.. telemetry.Now.Select(p => (p.Id, p.StartedAt!.Value.ToFileTime()))];
        return [.. processes.Where(p => now.Contains((p.Id, p.StartedAt)))];
    }

    public bool HasAdminRights => false;

    public string? WhyProtected(RunningProcess process) => process.Name switch
    {
        "SystemLens.exe" => "This is SystemLens itself. Close its window instead.",
        "System" or "Registry" or "Memory Compression" or "dwm.exe" or "svchost.exe" => "Windows needs this to run. Ending it would stop the PC or sign you out.",
        _ => null,
    };

    public bool AskToClose(IReadOnlyList<RunningProcess> processes)
    {
        if (!HasOpenWindow(processes))
        {
            return false;
        }

        foreach (RunningProcess process in processes.Where(p => p.Name != "PhotoStudio.exe"))
        {
            End(process);
        }

        return true;
    }

    /// <summary>Photo Studio has a picture that was not saved, and asks about it.</summary>
    public bool HasOpenWindow(IReadOnlyList<RunningProcess> processes) => processes.Any(p => Programs.TryGetValue(p.Name, out var program) && program.HasWindow);

    public void End(RunningProcess process)
    {
        if (process.Name == "MsMpEng.exe")
        {
            throw new UnauthorizedAccessException();
        }

        if (process.Name == "explorer.exe")
        {
            telemetry.ExplorerStarted = DateTimeOffset.Now;
            return;
        }

        telemetry.Ended[process.Id] = 0;
    }

    public RunningProcess? Shell() => telemetry.Now.Where(p => p.Name == "explorer.exe").Select(p => new RunningProcess(p.Id, p.StartedAt!.Value.ToFileTime(), p.Name)).FirstOrDefault();

    public void StartShell()
    {
    }

    public ProcessDetails? Read(RunningProcess process)
    {
        if (Running([process]).Count == 0)
        {
            return null;
        }

        bool isOfWindows = !Programs.TryGetValue(process.Name, out var program) || program.Path.StartsWith(@"C:\Windows\System32\", StringComparison.Ordinal) || process.Name == "MsMpEng.exe";
        return isOfWindows ? new ProcessDetails(null, null, null, null, null, null, null, null)
            : new ProcessDetails($"\"{program.Path}\"", @"EXAMPLE-PC\Alex", false, "x64", ProcessPriority.Normal, TimeSpan.FromMinutes(7.4), 1_840_000_000, 212_000_000);
    }

    public IReadOnlyDictionary<int, ProcessFacts> Describe(IEnumerable<ProcessReading> processes) => processes.ToDictionary(p => p.Id, p =>
        Programs.TryGetValue(p.Name, out var program) ? new ProcessFacts(program.Path, program.Title, program.Maker, program.HasWindow, program.Path.StartsWith(@"C:\Windows\", StringComparison.Ordinal)) : new ProcessFacts(null, null, null, false, true));
}
