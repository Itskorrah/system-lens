using System.Diagnostics;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>Ends only processes that the test itself has started.</summary>
public class WindowsTasksTests
{
    private const string Form = "Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; ";
    private readonly WindowsTasks _tasks = new();

    /// <summary>A command prompt without a window that waits for input that never comes.</summary>
    private static Process Harmless() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/q /k rem") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!;

    private static RunningProcess Of(Process process) => new(process.Id, process.StartTime.ToFileTimeUtc(), process.ProcessName + ".exe");

    private StepOutcome End(RunningProcess process, EndWay way = EndWay.AskFirst) =>
        new EndTaskStepHandler(_tasks).Execute(new EndTaskStep("Test", [process], way) { Before = new StepState("running", "") }, new Progress<string>(), CancellationToken.None);

    [Fact]
    public void Ends_a_process_without_a_window()
    {
        using Process process = Harmless();
        RunningProcess running = Of(process);
        Assert.Equal([running], _tasks.Running([running]));
        Assert.Null(_tasks.WhyProtected(running));
        Assert.False(_tasks.HasOpenWindow([running]));
        Assert.Equal("Ended.", End(running).Note);
        Assert.True(process.WaitForExit(2000));
        Assert.Empty(_tasks.Running([running])); // Although this test still holds on to it.
        _tasks.End(running); // Once more does nothing.
    }

    [Fact]
    public void Leaves_a_process_alone_that_only_has_the_same_number()
    {
        using Process process = Harmless();
        try
        {
            RunningProcess earlier = Of(process) with { StartedAt = 1 };
            Assert.Empty(_tasks.Running([earlier]));
            _tasks.End(earlier);
            Assert.False(process.WaitForExit(200));
        }
        finally
        {
            process.Kill();
        }
    }

    [Fact]
    public void Protects_what_Windows_needs_and_SystemLens_itself()
    {
        using var telemetry = new WindowsTelemetrySource();
        IReadOnlyList<ProcessReading> processes = telemetry.Read(includeProcesses: true).Processes;
        string[] needed = ["csrss.exe", "wininit.exe", "services.exe", "lsass.exe", "winlogon.exe", "smss.exe", "System"];
        ProcessReading[] found = [.. processes.Where(p => needed.Contains(p.Name))];
        Assert.True(found.Length >= 5);
        Assert.All(found, p => Assert.NotNull(_tasks.WhyProtected(new RunningProcess(p.Id, 0, p.Name))));
        Assert.Contains("SystemLens itself", _tasks.WhyProtected(new RunningProcess(Environment.ProcessId, 0, "test.exe")));
    }

    [Fact]
    public void Says_what_a_process_is()
    {
        using Process process = Harmless();
        try
        {
            using var telemetry = new WindowsTelemetrySource();
            IReadOnlyList<ProcessReading> processes = telemetry.Read(includeProcesses: true).Processes;
            IReadOnlyDictionary<int, ProcessFacts> facts = _tasks.Describe(processes);
            Assert.Equal(processes.Count, facts.Count);
            ProcessFacts prompt = facts[process.Id];
            Assert.EndsWith(@"\System32\cmd.exe", prompt.Path, StringComparison.OrdinalIgnoreCase);
            Assert.False(string.IsNullOrEmpty(prompt.Title));
            Assert.Equal((false, true), (prompt.HasWindow, prompt.IsOfWindows));
        }
        finally
        {
            process.Kill();
        }
    }

    [DisposableMachineFact]
    public void An_app_closes_by_itself_when_it_is_asked()
    {
        using Process process = WithWindow(Form + "$f.ShowDialog()");
        Assert.Equal("It closed by itself.", End(Of(process)).Note);
    }

    [DisposableMachineFact]
    public void An_app_that_does_not_want_to_close_is_left_until_someone_says_again()
    {
        using Process process = WithWindow(Form + "$f.Add_FormClosing({ $_.Cancel = $true }); $f.ShowDialog()");
        Assert.Equal(EndTaskStepHandler.StillOpen, Assert.Throws<InvalidOperationException>(() => End(Of(process))).Message);
        Assert.False(process.HasExited);
        End(Of(process), EndWay.AtOnce);
        Assert.True(process.WaitForExit(2000));
    }

    [DisposableMachineFact]
    public void Explorer_is_there_again_after_a_restart()
    {
        if (_tasks.Shell() is not { } before)
        {
            return; // This machine has no desktop.
        }

        var handler = new RestartExplorerStepHandler(_tasks);
        var step = new RestartExplorerStep { Before = new StepState("", "") };
        step = step with { Before = handler.Observe(step) };
        handler.Execute(step, new Progress<string>(), CancellationToken.None);
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));
        Assert.NotEqual(before, _tasks.Shell());
    }

    private Process WithWindow(string script)
    {
        Process process = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", script]) { CreateNoWindow = true, UseShellExecute = false })!;
        RunningProcess running = Of(process);
        for (int i = 0; i < 400 && !_tasks.HasOpenWindow([running]); i++)
        {
            Thread.Sleep(50);
        }

        Assert.True(_tasks.HasOpenWindow([running]));
        return process;
    }
}
