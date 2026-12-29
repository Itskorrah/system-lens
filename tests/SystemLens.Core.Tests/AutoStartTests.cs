using SystemLens.Core.Actions;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public sealed class AutoStartTests
{
    private const string Here = @"C:\Apps\SystemLens\SystemLens.exe";
    private readonly Entry _entry = new(AutoStartStepHandler.CommandFor(Here));
    private readonly AutoStartStepHandler _handler;

    public AutoStartTests() => _handler = new AutoStartStepHandler(_entry);

    [Fact]
    public async Task Switching_on_and_undoing_leaves_nothing_behind()
    {
        Assert.Equal(AutoStart.Off, AutoStartStepHandler.StateOf(_entry));
        ActionPlan plan = Plan(enable: true);
        Assert.Contains("--background", ((AutoStartStep)Assert.Single(plan.Steps)).Command, StringComparison.Ordinal);
        using var executor = new ActionExecutor([_handler], new Journal());
        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), null, CancellationToken.None);
        Assert.Equal(RunStatus.Completed, run.Status);
        Assert.Equal(AutoStart.On, AutoStartStepHandler.StateOf(_entry));
        Assert.Empty(Plan(enable: true).Steps); // Already so.
        await executor.RestoreAsync(run, null, CancellationToken.None);
        Assert.Null(_entry.Value);
    }

    [Fact]
    public async Task A_moved_folder_is_noticed_and_put_right()
    {
        _entry.Value = new OwnEntry(AutoStartStepHandler.CommandFor(@"D:\Old\SystemLens.exe"), StartupApproval.Enabled());
        Assert.Equal(AutoStart.Elsewhere, AutoStartStepHandler.StateOf(_entry));
        OwnEntry before = _entry.Value;
        ActionPlan plan = Plan(enable: true);
        using var executor = new ActionExecutor([_handler], new Journal());
        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), null, CancellationToken.None);
        Assert.Equal(AutoStart.On, AutoStartStepHandler.StateOf(_entry));
        await executor.RestoreAsync(run, null, CancellationToken.None);
        Assert.Equal((before.Command, 12), (_entry.Value!.Command, _entry.Value.Approval!.Length));
    }

    [Fact]
    public void Only_its_own_entry_is_ever_written()
    {
        _entry.Value = new OwnEntry(@"""C:\Other\Tool.exe"" --start", null);
        Assert.Equal(AutoStart.Foreign, AutoStartStepHandler.StateOf(_entry));
        Assert.Empty(Plan(enable: true).Steps);
        Assert.NotNull(_handler.Refuse(new AutoStartStep(true, @"""C:\Other\Tool.exe"" --background") { Before = new StepState("none", "") }));

        // Somebody edited the record that undo works from.
        _entry.Value = null;
        AutoStartStep off = new(false, _entry.Command) { Before = new StepState("", "") };
        string evil = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(@"cmd.exe /c calc")) + "|none";
        Assert.Throws<InvalidOperationException>(() => _handler.Restore(off, evil, new Progress<string>(), CancellationToken.None));
        Assert.Throws<InvalidOperationException>(() => _handler.Restore(off, "x|y", new Progress<string>(), CancellationToken.None));
        Assert.Null(_entry.Value);
    }

    [Fact]
    public void Undo_leaves_a_newer_choice_alone()
    {
        AutoStartStep on = new(true, _entry.Command) { Before = new StepState("none", "") };
        _entry.Value = new OwnEntry(_entry.Command, StartupApproval.Disabled(DateTimeOffset.UtcNow)); // Switched off in Task Manager since.
        Assert.Equal(AutoStart.SwitchedOff, AutoStartStepHandler.StateOf(_entry));
        Assert.Throws<ChangedSinceException>(() => _handler.Restore(on, "none", new Progress<string>(), CancellationToken.None));
    }

    private ActionPlan Plan(bool enable) => new PlanFactory([_handler]).AutoStart(_entry.Command, enable).Plan;

    private sealed class Entry(string command) : IOwnStartup
    {
        public string Command => command;
        public OwnEntry? Value { get; set; }
        public OwnEntry? Read() => Value;
        public void Write(OwnEntry? entry) => Value = entry;
    }

    private sealed class Journal : IActionJournal
    {
        public void Begin(ActionRun run)
        {
        }

        public void RecordStep(Guid runId, StepRecord step)
        {
        }

        public void Finish(Guid runId, RunStatus status, DateTimeOffset at)
        {
        }

        public IReadOnlyList<ActionRun> Recent(int count) => [];
    }
}
