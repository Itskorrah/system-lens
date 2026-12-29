using SystemLens.Core.Actions;
using SystemLens.Core.Services;
using SystemLens.Windows.Actions;

namespace SystemLens.Windows.Tests;

public class WindowsServicesTests
{
    private readonly WindowsServices _services = new();

    [Fact]
    public void Reads_what_Windows_lists()
    {
        IReadOnlyList<ServiceEntry> all = _services.Read()!;
        Assert.True(all.Count > 100);
        Assert.Equal(all.Count, all.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        ServiceEntry log = all.Single(s => s.Name == "EventLog");
        Assert.Equal((ServiceState.Running, ServiceStart.Automatic), (log.State, log.Start));
        Assert.True(log.ProcessId > 0);
        Assert.EndsWith("svchost.exe", log.Path, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(log.Description);
        Assert.Contains("RpcSs", all.Single(s => s.Name == "Schedule").Needs, StringComparer.OrdinalIgnoreCase);
        ServiceEntry again = _services.Read("EventLog")!;
        Assert.Equal((log.State, log.ProcessId, log.DisplayName), (again.State, again.ProcessId, again.DisplayName));
        Assert.Null(_services.Read("SystemLens has no such service"));
    }

    /// <summary>Asks for the right only. Nothing would change, because a service with this name does not exist.</summary>
    [Fact]
    public void A_service_that_does_not_exist_cannot_be_changed() => Assert.ThrowsAny<Exception>(() => _services.Stop("SystemLens has no such service"));

    [DisposableMachineFact]
    public async Task Stops_starts_and_restarts_a_real_service()
    {
        IReadOnlyList<ServiceEntry> all = _services.Read()!;
        ServiceEntry service = new[] { "Spooler", "Themes", "W32Time", "WSearch", "SysMain" }.Select(n => all.FirstOrDefault(s => s.Name == n))
            .OfType<ServiceEntry>().First(s => ServiceRules.WhyNotStop(s, all) is null && s.Start != ServiceStart.Disabled);
        IStepHandler[] handlers = [new ServiceStepHandler(_services)];
        var plans = new PlanFactory(handlers);
        using var executor = new ActionExecutor(handlers, new NoJournal());
        async Task<ActionRun> Run(ProposedPlan plan)
        {
            ActionRun run = await executor.RunAsync(plan.Plan.Approve(plan.Plan.Fingerprint), null, TestContext.Current.CancellationToken);
            Assert.NotEmpty(run.Steps);
            Assert.All(run.Steps, s => Assert.True(s.Result.Status == StepStatus.Succeeded, $"{s.Step.Target}: {s.Result.Message}"));
            return run;
        }

        ActionRun stopped = await Run(plans.StopService(service, all, null));
        Assert.Equal(ServiceState.Stopped, _services.Read(service.Name)!.State);
        await executor.RestoreAsync(stopped, null, TestContext.Current.CancellationToken);
        ServiceEntry back = _services.Read(service.Name)!;
        Assert.Equal(ServiceState.Running, back.State);
        await Run(plans.RestartService(back, _services.Read()!));
        ServiceEntry restarted = _services.Read(service.Name)!;
        Assert.Equal((ServiceState.Running, service.Start), (restarted.State, restarted.Start));
    }

    private sealed class NoJournal : IActionJournal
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
