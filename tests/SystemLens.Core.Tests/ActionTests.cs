using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public sealed class ActionTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly FakeHandler _handler = new();
    private readonly ActionExecutor _executor;

    public ActionTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _executor = new ActionExecutor([_handler], _store);
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static StartupStep Off(string name) => new(name, StartupSource.UserRegistry, false) { Command = "", Before = new StepState("on", "On") };

    private static ActionPlan Plan(params PlanStep[] steps) => new()
    {
        Title = "Test",
        Why = "Test",
        Steps = steps,
        ExpectedBenefit = "None",
        SideEffects = [],
        Reversibility = Reversibility.Full,
        HowToReverse = "Restore",
    };

    private Task<ActionRun> Run(ActionPlan plan, CancellationToken cancel = default) => _executor.RunAsync(plan.Approve(plan.Fingerprint), null, cancel);

    [Fact]
    public void Approval_needs_the_exact_plan_that_was_reviewed()
    {
        ActionPlan shown = Plan(Off("a"));
        ActionPlan swapped = shown with { Steps = [Off("b")] };
        Assert.Throws<InvalidOperationException>(() => swapped.Approve(shown.Fingerprint));
        Assert.Throws<InvalidOperationException>(() => Plan().Approve(Plan().Fingerprint));
    }

    [Fact]
    public async Task Changing_the_list_after_approval_does_not_change_what_runs()
    {
        var steps = new List<PlanStep> { Off("a") };
        ActionPlan plan = Plan() with { Steps = steps };
        ApprovedPlan approved = plan.Approve(plan.Fingerprint);
        steps[0] = Off("victim");
        await _executor.RunAsync(approved, null, default);
        Assert.Equal(["a"], _handler.Executed);
    }

    [Fact]
    public async Task A_target_that_changed_since_review_is_left_alone()
    {
        _handler.States["a"] = "modified";
        ActionRun run = await Run(Plan(Off("a"), Off("b")));
        Assert.Equal([StepStatus.SkippedChanged, StepStatus.Succeeded], run.Steps.Select(s => s.Result.Status));
        Assert.Equal(["b"], _handler.Executed);
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    [Fact]
    public async Task Running_the_same_plan_twice_changes_nothing_the_second_time()
    {
        ActionPlan plan = Plan(Off("a"));
        await Run(plan);
        ActionRun second = await Run(plan);
        Assert.Equal(StepStatus.SkippedChanged, second.Steps[0].Result.Status);
        Assert.Single(_handler.Executed);
        Assert.False(second.CanRestore);
    }

    [Fact]
    public async Task A_target_that_reached_the_goal_by_itself_is_not_reported_as_done()
    {
        ActionPlan plan = Plan(Off("a"));
        _handler.States["a"] = "off";
        ActionRun run = await Run(plan);
        Assert.Equal((RunStatus.Failed, StepStatus.SkippedChanged), (run.Status, run.Steps[0].Result.Status));
    }

    [Fact]
    public async Task When_the_record_cannot_be_saved_the_run_stops_and_undo_still_works()
    {
        using var executor = new ActionExecutor([_handler], new BrokenJournal());
        ActionPlan plan = Plan(Off("a"), Off("b"));
        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);
        Assert.Equal([StepStatus.Succeeded, StepStatus.NotRun], run.Steps.Select(s => s.Result.Status));
        Assert.Equal("disk full", run.RecordProblem);
        Assert.Equal(StepStatus.Restored, (await executor.RestoreAsync(run, null, default)).Steps[0].Result.Status);
        Assert.Equal(["a"], _handler.Restored);
    }

    [Fact]
    public async Task Undo_data_survives_any_failure_to_check_the_result()
    {
        _handler.AfterExecute = () => _handler.ObserveError = new System.Security.SecurityException("no");
        ActionRun run = await Run(Plan(Off("a")));
        Assert.Equal(StepStatus.Unverified, run.Steps[0].Result.Status);
        Assert.True(run.CanRestore);
    }

    [Fact]
    public void Changing_anything_the_review_shows_needs_a_new_review()
    {
        ActionPlan plan = Plan(Off("a"));
        foreach (ActionPlan changed in new[] { plan with { Title = "x" }, plan with { SideEffects = ["x"] }, plan with { Reversibility = Reversibility.None }, plan with { RequiresAdmin = true } })
        {
            Assert.Throws<InvalidOperationException>(() => changed.Approve(plan.Fingerprint));
        }
    }

    [Fact]
    public async Task A_failure_does_not_stop_the_other_steps_and_is_not_hidden()
    {
        _handler.FailOn = "a";
        ActionRun run = await Run(Plan(Off("a"), Off("b")));
        Assert.Equal(StepStatus.Failed, run.Steps[0].Result.Status);
        Assert.Equal("boom", run.Steps[0].Result.Message);
        Assert.Equal(StepStatus.Succeeded, run.Steps[1].Result.Status);
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    [Fact]
    public async Task A_change_that_did_not_take_effect_is_not_called_a_success()
    {
        _handler.IgnoreOn = "a";
        ActionRun run = await Run(Plan(Off("a")));
        Assert.Equal(StepStatus.Unverified, run.Steps[0].Result.Status);
        Assert.Equal(RunStatus.Partial, run.Status);
    }

    [Fact]
    public async Task A_refusal_prevents_the_change()
    {
        _handler.RefuseOn = "a";
        ActionRun run = await Run(Plan(Off("a")));
        Assert.Empty(_handler.Executed);
        Assert.Equal(RunStatus.Failed, run.Status);
    }

    [Fact]
    public async Task Cancelling_leaves_later_steps_untouched()
    {
        using var stop = new CancellationTokenSource();
        _handler.AfterExecute = stop.Cancel;
        ActionRun run = await Run(Plan(Off("a"), Off("b")), stop.Token);
        Assert.Equal([StepStatus.Succeeded, StepStatus.NotRun], run.Steps.Select(s => s.Result.Status));
        Assert.Equal(RunStatus.Cancelled, run.Status);
        Assert.True(run.CanRestore);
    }

    [Fact]
    public async Task The_journal_shows_the_step_before_it_happens_so_a_crash_leaves_a_trace()
    {
        StepStatus? seen = null;
        _handler.BeforeExecute = () => seen = _store.Recent(1)[0].Steps[0].Result.Status;
        await Run(Plan(Off("a")));
        Assert.Equal(StepStatus.Started, seen);
    }

    [Fact]
    public async Task After_a_restart_a_run_can_still_be_restored_from_disk()
    {
        await Run(Plan(Off("a"), Off("b")));
        using var reopened = new HistoryStore(Path.Combine(_folder, "h.db"));
        using var executor = new ActionExecutor([_handler], reopened);
        ActionRun saved = Assert.Single(reopened.Recent(10));
        Assert.True(saved.CanRestore);

        ActionRun restored = await executor.RestoreAsync(saved, null, default);
        Assert.All(restored.Steps, s => Assert.Equal(StepStatus.Restored, s.Result.Status));
        Assert.Equal(["b", "a"], _handler.Restored);
        Assert.False(reopened.Recent(1)[0].CanRestore);
    }

    [Fact]
    public async Task A_failed_restore_keeps_the_data_for_another_try()
    {
        ActionRun run = await Run(Plan(Off("a")));
        _handler.FailRestore = true;
        ActionRun first = await _executor.RestoreAsync(run, null, default);
        Assert.True(first.CanRestore);
        _handler.FailRestore = false;
        Assert.False((await _executor.RestoreAsync(first, null, default)).CanRestore);
    }

    [Fact]
    public void Runs_left_open_by_a_crash_are_marked_interrupted()
    {
        ActionPlan plan = Plan(Off("a"));
        _store.Begin(new ActionRun { Id = Guid.NewGuid(), Plan = plan, StartedAt = DateTimeOffset.UtcNow, Status = RunStatus.Running, Steps = [new StepRecord(0, plan.Steps[0], new StepResult(StepStatus.Started, ""))] });
        Assert.Equal(1, _store.MarkInterruptedRuns());
        Assert.Equal(RunStatus.Interrupted, _store.Recent(1)[0].Status);
    }

    [Fact]
    public async Task A_step_without_a_handler_fails_before_anything_changes()
    {
        ActionPlan plan = Plan(Off("a"), new RecycleStep(@"C:\x", false, 1) { Before = new StepState("x", "x") });
        await Assert.ThrowsAsync<NotSupportedException>(() => Run(plan));
        Assert.Empty(_handler.Executed);
    }

    [Fact]
    public void Steps_keep_their_type_and_values_through_json()
    {
        PlanStep step = new RecycleStep(@"C:\a b\ü.txt", false, 5) { Before = new StepState("t", "d"), KeptCopyPath = @"C:\k", ContentSha256 = "AB" };
        Assert.Equal(step, JsonSerializer.Deserialize<PlanStep>(JsonSerializer.Serialize(step)));
    }

    private sealed class BrokenJournal : IActionJournal
    {
        public void Begin(ActionRun run) { }
        public void RecordStep(Guid runId, StepRecord step)
        {
            if (step.Result.Status != StepStatus.Started)
            {
                throw new IOException("disk full");
            }
        }

        public void Finish(Guid runId, RunStatus status, DateTimeOffset at) { }
        public IReadOnlyList<ActionRun> Recent(int count) => [];
    }

    private sealed class FakeHandler : IStepHandler
    {
        public Dictionary<string, string> States { get; } = [];
        public List<string> Executed { get; } = [];
        public List<string> Restored { get; } = [];
        public string? FailOn { get; set; }
        public string? IgnoreOn { get; set; }
        public string? RefuseOn { get; set; }
        public bool FailRestore { get; set; }
        public Action? BeforeExecute { get; set; }
        public Action? AfterExecute { get; set; }

        public Type StepType => typeof(StartupStep);
        public Exception? ObserveError { get; set; }
        public StepState Observe(PlanStep step) => ObserveError is not null ? throw ObserveError : new(States.GetValueOrDefault(step.Target, "on"), "state");
        public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "off";
        public string? Refuse(PlanStep step) => step.Target == RefuseOn ? "no" : null;

        public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
        {
            BeforeExecute?.Invoke();
            if (step.Target == FailOn)
            {
                throw new IOException("boom");
            }

            Executed.Add(step.Target);
            if (step.Target != IgnoreOn)
            {
                States[step.Target] = "off";
            }

            AfterExecute?.Invoke();
            return new StepOutcome("undo");
        }

        public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
        {
            if (FailRestore)
            {
                throw new IOException("busy");
            }

            Restored.Add(step.Target);
            States[step.Target] = "on";
        }
    }
}

public class PathGuardTests
{
    private static readonly PathGuard Guard = new([@"C:\Windows", @"C:\Program Files", @"C:\ProgramData"], [@"C:\Users\me", @"C:\Users\me\Documents", @"C:\Users\me\AppData\Local"]);

    [Theory]
    [InlineData(@"C:\Users\me\Documents\report.docx")]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\x")]
    [InlineData(@"C:\WindowsBackup\x")]
    [InlineData(@"D:\boot notes\x")]
    [InlineData(@"D:\projects\boot\x")]
    [InlineData(@"D:\games\save..old\x")]
    public void Ordinary_items_are_allowed(string path) => Assert.Null(Guard.Check(path));

    [Theory]
    [InlineData("")]
    [InlineData(@"C:\")]
    [InlineData(@"C:")]
    [InlineData(@"C:file")]
    [InlineData(@"relative\file")]
    [InlineData(@"\Windows")]
    [InlineData(@"\\server\share\x")]
    [InlineData(@"\\?\C:\Windows\x")]
    [InlineData(@"C:\Windows")]
    [InlineData(@"c:\WINDOWS\System32\x.dll")]
    [InlineData(@"C:\Windows\")]
    [InlineData(@"C:\Users\me\..\..\Windows\x")]
    [InlineData(@"C:/Windows/x")]
    [InlineData(@"C:\Windows.\x")]
    [InlineData(@"C:\Windows \x")]
    [InlineData(@"C:\Users\me\file.txt:stream")]
    [InlineData(@"C:\Users\me\*")]
    [InlineData(@"C:\Users\me")]
    [InlineData(@"C:\Users")]
    [InlineData(@"C:\pagefile.sys")]
    [InlineData(@"D:\PageFile.sys")]
    [InlineData(@"C:\Windows.old\Users\me\x")]
    [InlineData(@"D:\System Volume Information")]
    [InlineData(@"E:\$RECYCLE.BIN\S-1-5-21\$R1.txt")]
    [InlineData(@"C:\Users\me\Documents")]
    [InlineData(@"C:\Users\me\AppData")]
    [InlineData(@"C:\Program Files\App\app.exe")]
    [InlineData("C:\\a\0b")]
    public void Protected_or_disguised_paths_are_refused(string path) => Assert.NotNull(Guard.Check(path));
}
