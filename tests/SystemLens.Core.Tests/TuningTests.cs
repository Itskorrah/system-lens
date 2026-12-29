using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class TuningTests
{
    private static readonly RunningProcess First = new(10, 1, "app.exe");
    private static readonly RunningProcess Second = new(11, 2, "app.exe");

    private sealed class Pc : ITaskControl, IProcessTuner
    {
        public List<RunningProcess> Left { get; } = [First, Second];
        public Dictionary<(int, TuneKind), long> Values { get; } = [];
        public HashSet<int> Refuses { get; } = [];
        public string? Protected { get; set; }
        public int Processors => 8;
        public bool HasAdminRights => false;

        public long? Get(RunningProcess process, TuneKind kind) => Values.TryGetValue((process.Id, kind), out long value) ? value : kind switch { TuneKind.Priority => (long)ProcessPriority.Normal, TuneKind.Efficiency => 0, _ => 0xFF };

        public bool MayChange(RunningProcess process) => !Refuses.Contains(process.Id);

        public void Set(RunningProcess process, TuneKind kind, long value)
        {
            if (Refuses.Contains(process.Id))
            {
                throw new UnauthorizedAccessException();
            }

            Values[(process.Id, kind)] = value;
        }

        public IReadOnlyList<RunningProcess> Running(IReadOnlyList<RunningProcess> processes) => [.. processes.Where(Left.Contains)];
        public string? WhyProtected(RunningProcess process) => Protected;
        public bool HasOpenWindow(IReadOnlyList<RunningProcess> processes) => false;
        public bool AskToClose(IReadOnlyList<RunningProcess> processes) => throw new NotSupportedException();
        public void End(RunningProcess process) => throw new NotSupportedException();
        public RunningProcess? Shell() => throw new NotSupportedException();
        public void StartShell() => throw new NotSupportedException();
    }

    private static (PlanFactory Plans, TuneStepHandler Handler) With(Pc pc)
    {
        var handler = new TuneStepHandler(pc, pc);
        return (new PlanFactory([handler]), handler);
    }

    private static TuneStep Step(TuneKind kind, long value) => new("App", [First, Second], kind, value) { Before = new StepState("", "") };

    private static StepOutcome Run(TuneStepHandler handler, PlanStep step) => handler.Execute(step, new Progress<string>(), CancellationToken.None);

    [Fact]
    public void Each_process_gets_its_own_value_back()
    {
        var pc = new Pc();
        pc.Values[(11, TuneKind.Priority)] = (long)ProcessPriority.BelowNormal;
        (_, TuneStepHandler handler) = With(pc);
        TuneStep step = Step(TuneKind.Priority, (long)ProcessPriority.High);
        Assert.Equal("Different in each process", handler.Observe(step).Description);
        string data = Run(handler, step).RestoreData!;
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));

        handler.Restore(step, data, new Progress<string>(), CancellationToken.None);
        Assert.Equal((long)ProcessPriority.Normal, pc.Get(First, TuneKind.Priority));
        Assert.Equal((long)ProcessPriority.BelowNormal, pc.Get(Second, TuneKind.Priority));
    }

    [Fact]
    public void Undo_leaves_alone_what_ended_or_was_changed_since()
    {
        var pc = new Pc();
        (_, TuneStepHandler handler) = With(pc);
        TuneStep step = Step(TuneKind.Efficiency, 1);
        string data = Run(handler, step).RestoreData!;
        pc.Values[(10, TuneKind.Efficiency)] = 0;
        pc.Left.Remove(Second);
        Assert.Throws<ChangedSinceException>(() => handler.Restore(step, data, new Progress<string>(), CancellationToken.None));
        pc.Left.Clear();
        Assert.Throws<ChangedSinceException>(() => handler.Restore(step, data, new Progress<string>(), CancellationToken.None));
        Assert.Equal("It has ended.", handler.Refuse(step));
    }

    [Theory]
    [InlineData(TuneKind.Priority, (long)ProcessPriority.Realtime)]
    [InlineData(TuneKind.Priority, -1)]
    [InlineData(TuneKind.Efficiency, 2)]
    [InlineData(TuneKind.Processors, 0)]
    [InlineData(TuneKind.Processors, 0x100)]
    public void A_value_that_could_stop_the_PC_is_refused(TuneKind kind, long value)
    {
        (PlanFactory plans, TuneStepHandler handler) = With(new Pc());
        Assert.NotNull(handler.Refuse(Step(kind, value)));
        Assert.Empty(plans.Tune("App", [First], [(kind, value)]).Plan.Steps);
    }

    [Fact]
    public void What_Windows_needs_stays_as_it_is()
    {
        (PlanFactory plans, _) = With(new Pc { Protected = "Windows needs it." });
        ProposedPlan plan = plans.Tune("App", [First], [(TuneKind.Priority, (long)ProcessPriority.Idle)]);
        Assert.Empty(plan.Plan.Steps);
        Assert.Equal(TuneStepHandler.Kept, Assert.Single(plan.LeftOut).Reason);
    }

    [Fact]
    public void Says_how_many_processes_Windows_refused()
    {
        var pc = new Pc();
        (_, TuneStepHandler handler) = With(pc);
        pc.Refuses.Add(11);
        Assert.StartsWith("1 of 2 processes changed.", Assert.Throws<StoppedHalfwayException>(() => Run(handler, Step(TuneKind.Processors, 3))).Message, StringComparison.Ordinal);
        pc.Refuses.Add(10);
        Assert.Throws<UnauthorizedAccessException>(() => Run(handler, Step(TuneKind.Processors, 1)));
    }

    [Fact]
    public void A_plan_holds_only_real_changes_and_warns()
    {
        (PlanFactory plans, _) = With(new Pc());
        ActionPlan plan = plans.Tune("App", [First, Second], [(TuneKind.Priority, (long)ProcessPriority.High), (TuneKind.Efficiency, 0), (TuneKind.Processors, 1)]).Plan;
        Assert.Equal(["High", "Only number 0"], plan.Steps.Select(s => s.ProposedState));
        Assert.Contains(plan.SideEffects, s => s.Contains("stutter", StringComparison.Ordinal));
        Assert.Contains(plan.SideEffects, s => s.Contains("cheat protection", StringComparison.Ordinal));
    }
}
