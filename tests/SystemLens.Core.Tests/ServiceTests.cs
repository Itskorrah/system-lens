using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Services;

namespace SystemLens.Core.Tests;

public class ServiceTests
{
    private static ServiceEntry One(string name, bool runs = true, params string[] needs) =>
        new(name, name + " service", runs ? ServiceState.Running : ServiceState.Stopped, runs ? 100 : 0, runs) { Start = ServiceStart.Automatic, Needs = needs };

    private sealed class Control(params ServiceEntry[] entries) : IServiceControl
    {
        public List<ServiceEntry> All { get; } = [.. entries];
        public List<string> Done { get; } = [];
        public bool MayChange { get; set; } = true;
        public bool Ignores { get; set; }
        public string? DoesNotStart { get; set; }

        public IReadOnlyList<ServiceEntry> Read() => All;
        public ServiceEntry? Read(string name) => All.Find(s => s.Name == name);
        public void Start(string name) => Set(name, true);
        public void Stop(string name) => Set(name, false);

        private void Set(string name, bool runs)
        {
            Done.Add((runs ? "start " : "stop ") + name);
            if (!Ignores && !(runs && name == DoesNotStart))
            {
                All[All.FindIndex(s => s.Name == name)] = Read(name)! with { State = runs ? ServiceState.Running : ServiceState.Stopped, AcceptsStop = runs };
            }
        }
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

    private static (PlanFactory Plans, ActionExecutor Executor) With(Control control)
    {
        IStepHandler[] handlers = [new ServiceStepHandler(control, TimeSpan.FromMilliseconds(60))];
        return (new PlanFactory(handlers), new ActionExecutor(handlers, new Journal()));
    }

    private static Task<ActionRun> Run(ActionExecutor executor, ActionPlan plan) => executor.RunAsync(plan.Approve(plan.Fingerprint), null, TestContext.Current.CancellationToken);

    [Fact]
    public async Task What_needs_a_service_stops_first_and_starts_last()
    {
        var control = new Control(One("Base"), One("Middle", true, "Base"), One("Top", true, "Middle"), One("Off", false, "Base"));
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            Assert.Equal(["Top", "Middle"], ServiceRules.RunningOn(control.All[0], control.All).Select(s => s.Name));
            ProposedPlan plan = plans.RestartService(control.All[0], control.All);
            Assert.Contains(plan.Plan.SideEffects, e => e.Contains("Top service, Middle service", StringComparison.Ordinal));
            ActionRun run = await Run(executor, plan.Plan);
            Assert.All(run.Steps, s => Assert.Equal(StepStatus.Succeeded, s.Result.Status));
            Assert.Equal(["stop Top", "stop Middle", "stop Base", "start Base", "start Middle", "start Top"], control.Done);
            Assert.All(run.Steps, s => Assert.False(s.Result.CanRestore)); // Everything is as before already.
        }
    }

    [Fact]
    public async Task Stopping_can_be_undone()
    {
        var control = new Control(One("Base"), One("Top", true, "Base"));
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            ActionRun run = await Run(executor, plans.StopService(control.All[0], control.All, "Something is missing.").Plan);
            Assert.All(control.All, s => Assert.Equal(ServiceState.Stopped, s.State));
            run = await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
            Assert.All(run.Steps, s => Assert.Equal(StepStatus.Restored, s.Result.Status));
            Assert.Equal(["start Base", "start Top"], control.Done[2..]);
        }
    }

    [Fact]
    public async Task A_restart_that_does_not_finish_can_be_undone()
    {
        var control = new Control(One("Base"), One("Top", true, "Base")) { DoesNotStart = "Top" };
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            ActionRun run = await Run(executor, plans.RestartService(control.All[0], control.All).Plan);
            Assert.Equal(["Top"], run.Steps.Where(s => s.Result.CanRestore).Select(s => ((ServiceStep)s.Step).Name));
            Assert.Equal(ServiceState.Stopped, control.Read("Top")!.State);
            control.DoesNotStart = null;
            await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
            Assert.All(control.All, s => Assert.Equal(ServiceState.Running, s.State));
        }
    }

    [Fact]
    public void A_restart_is_refused_when_something_would_stay_off()
    {
        var control = new Control(One("Base"), One("Top", true, "Base") with { Start = ServiceStart.Disabled });
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            Assert.Equal("Top service needs it and is switched off, so Windows would not start it again.", Assert.Single(plans.RestartService(control.All[0], control.All).LeftOut).Reason);
            Assert.StartsWith("It is switched off", Assert.Single(plans.RestartService(control.All[1], control.All).LeftOut).Reason, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("RpcSs")]
    [InlineData("WinDefend")]
    [InlineData("mpssvc")]
    public async Task What_Windows_needs_or_what_protects_it_is_never_stopped(string name)
    {
        var control = new Control(One(name), One("Below"), One(name + "2", true, "Below"));
        Assert.NotNull(ServiceRules.WhyNotStop(control.All[0], control.All));
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            ProposedPlan proposed = plans.StopService(control.All[0], control.All, null);
            Assert.Empty(proposed.Plan.Steps);
            Assert.Single(proposed.LeftOut);

            // Also when a plan asks for it in another way.
            var forced = proposed.Plan with { Steps = [new ServiceStep(name, name, Run: false) { Before = ServiceStepHandler.Running }] };
            ActionRun run = await Run(executor, forced);
            Assert.Equal(StepStatus.SkippedChanged, run.Steps[0].Result.Status);
            Assert.Empty(control.Done);
        }
    }

    [Fact]
    public void One_that_something_important_needs_is_kept_as_well()
    {
        ServiceEntry[] all = [One("Base"), One("EventLog", true, "Base")];
        Assert.Equal("EventLog service needs it, and that cannot be stopped.", ServiceRules.WhyNotStop(all[0], all));
        Assert.Equal("Windows does not let it be stopped.", ServiceRules.WhyNotStop(One("Fixed") with { AcceptsStop = false }, all));
    }

    [Fact]
    public async Task Failures_say_what_happened()
    {
        var control = new Control(One("Base")) { MayChange = false };
        (PlanFactory plans, ActionExecutor executor) = With(control);
        using (executor)
        {
            ActionPlan plan = plans.StopService(control.All[0], control.All, null).Plan;
            StepResult result = (await Run(executor, plan)).Steps[0].Result;
            Assert.Equal((StepStatus.Failed, ServiceStepHandler.NeedsRights), (result.Status, result.Message));
            Assert.Empty(control.Done);
            (control.MayChange, control.Ignores) = (true, true);
            result = (await Run(executor, plan)).Steps[0].Result;
            Assert.Equal((StepStatus.Failed, "It kept running."), (result.Status, result.Message));
        }

        Assert.NotNull(ServiceRules.WhyNotStart(One("Off", false) with { Start = ServiceStart.Disabled }));
    }

    [Fact]
    public void The_step_is_kept_in_the_history_as_it_was()
    {
        PlanStep step = new ServiceStep("Spooler", "Print Spooler", Run: false) { Before = ServiceStepHandler.Running, IsPartOfRestart = true };
        Assert.Equal(step, JsonSerializer.Deserialize<PlanStep>(JsonSerializer.Serialize(step)));
    }

    [Fact]
    public void Every_explanation_is_complete()
    {
        ServiceCatalog catalog = ServiceCatalog.Load();
        Assert.True(catalog.Services.Count > 50);
        Assert.All(catalog.Services, s => Assert.True(s.What.EndsWith('.') && s.Without.EndsWith('.'), s.Name));
        Assert.Equal("Receives notifications for apps.", catalog.Find(One("WpnService_1a2b3") with { IsPerUser = true })!.What);
        Assert.Null(catalog.Find(One("WpnService_1a2b3")));
    }
}
