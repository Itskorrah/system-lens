using System.Collections.Concurrent;
using System.Diagnostics;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Actions;

/// <summary>Says what the running processes are, and ends them.</summary>
public sealed class WindowsTasks : ITaskControl, IProcessReader
{
    private const string OfWindows = "Windows needs this to run. Ending it would stop the PC or sign you out.";

    /// <summary>Parts of Windows that may not even answer the question whether they are critical.</summary>
    private static readonly HashSet<string> Needed = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Secure System", "Registry", "Memory Compression", "Idle",
        "smss.exe", "csrss.exe", "wininit.exe", "services.exe", "lsass.exe", "LsaIso.exe", "winlogon.exe", "dwm.exe", "fontdrvhost.exe",
    };

    private static readonly string Folder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly ConcurrentDictionary<string, (string? Title, string? Maker)> _programs = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<(int Id, long StartedAt), string?> _paths = [];

    public IReadOnlyList<RunningProcess> Running(IReadOnlyList<RunningProcess> processes)
    {
        Dictionary<int, long> now = ProgramNative.Started();
        return [.. processes.Where(p => now.TryGetValue(p.Id, out long started) && started == p.StartedAt)];
    }

    public bool HasAdminRights => Environment.IsPrivilegedProcess;

    public string? WhyProtected(RunningProcess process)
    {
        if (process.Id == Environment.ProcessId)
        {
            return "This is SystemLens itself. Close its window instead.";
        }

        // A program elsewhere may use the name of a part of Windows to look harmless, and has to be ended all the more.
        bool isNeeded = Needed.Contains(process.Name) && (ProgramNative.PathOf(process.Id) is not { } path || IsInWindows(path));
        return process.Id <= 4 || isNeeded || TaskNative.IsCritical(process.Id) == true ? OfWindows : null;
    }

    public bool AskToClose(IReadOnlyList<RunningProcess> processes)
    {
        bool isAsked = false;
        foreach (nint window in AnsweringWindowsOf(processes))
        {
            isAsked |= TaskNative.AskToClose(window);
        }

        return isAsked;
    }

    public bool HasOpenWindow(IReadOnlyList<RunningProcess> processes) => AnsweringWindowsOf(processes).Any();

    public void End(RunningProcess process) => TaskNative.End(process.Id, process.StartedAt);

    public RunningProcess? Shell()
    {
        int id = WindowNative.OwnerOf(TaskNative.ShellWindow());
        return id != 0 && ProgramNative.Started().TryGetValue(id, out long started) ? new RunningProcess(id, started, "explorer.exe") : null;
    }

    public void StartShell()
    {
        using Process? shell = Process.Start(new ProcessStartInfo(Path.Combine(Folder, "explorer.exe")));
    }

    public IReadOnlyDictionary<int, ProcessFacts> Describe(IEnumerable<ProcessReading> processes)
    {
        HashSet<int> withWindow = WindowNative.Owners();
        var paths = new Dictionary<(int, long), string?>();
        var facts = new Dictionary<int, ProcessFacts>();
        foreach (ProcessReading process in processes)
        {
            (int, long) key = (process.Id, process.StartedAt?.ToFileTime() ?? 0);
            string? path = paths[key] = _paths.TryGetValue(key, out string? known) ? known : ProgramNative.PathOf(process.Id);
            (string? title, string? maker) = path is null ? default : _programs.GetOrAdd(path, ReadProgram);
            facts[process.Id] = new ProcessFacts(path, title, maker, withWindow.Contains(process.Id), path is null || IsInWindows(path));
        }

        _paths = paths;
        return facts;
    }

    public ProcessDetails? Read(RunningProcess process) => ProcessNative.Read(process.Id, process.StartedAt);

    private static bool IsInWindows(string path) => path.StartsWith(Folder + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>One that hangs cannot ask about unsaved work, and must not keep the others from being asked.</summary>
    private static IEnumerable<nint> AnsweringWindowsOf(IReadOnlyList<RunningProcess> processes)
    {
        HashSet<int> ids = [.. processes.Select(p => p.Id)];
        return WindowNative.All().Where(w => ids.Contains(WindowNative.OwnerOf(w)) && !TaskNative.Hangs(w));
    }

    private static (string? Title, string? Maker) ReadProgram(string path)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(path);
            return (Clean(info.FileDescription), Clean(info.CompanyName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return default;
        }

        static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
