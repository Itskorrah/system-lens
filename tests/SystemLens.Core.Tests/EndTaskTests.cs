using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class EndTaskTests
{
    private static readonly RunningProcess One = new(10, 100, "app.exe");
    private static readonly RunningProcess Two = new(11, 101, "app.exe");

    private sealed class Tasks(params RunningProcess[] running) : ITaskControl
    {
        public List<RunningProcess> Alive { get; } = [.. running];
        public List<string> Done { get; } = [];
        public bool HasWindow { get; set; }
        public bool ClosesWhenAsked { get; set; }
        public bool HidesWhenAsked { get; set; }
        public HashSet<RunningProcess> OnlyForAdministrators { get; } = [];
        public string? Protected { get; set; }
        public bool HasAdminRights { get; set; }
        public bool ComesBack { get; set; }

        public IReadOnlyList<RunningProcess> Running(IReadOnlyList<RunningProcess> processes) => [.. processes.Where(Alive.Contains)];
        public string? WhyProtected(RunningProcess process) => Protected;
        public bool HasOpenWindow(IReadOnlyList<RunningProcess> processes) => HasWindow;

        public bool AskToClose(IReadOnlyList<RunningProcess> processes)
        {
            if (!HasWindow)
            {
                return false;
            }

            Done.Add("asked");
            HasWindow = !ClosesWhenAsked && !HidesWhenAsked;
            if (ClosesWhenAsked)
            {
                Alive.Clear();
            }

            return true;
        }

        public void End(RunningProcess process)
        {
            if (OnlyForAdministrators.Contains(process))
            {
                throw new UnauthorizedAccessException();
            }

            Done.Add("ended " + process.Id);
            Alive.Remove(process);
            if (ComesBack)
            {
                Alive.Add(process with { StartedAt = process.StartedAt + 1 });
            }
        }

        public RunningProcess? Shell() => Alive.FirstOrDefault();

        public void StartShell()
        {
            Done.Add("started");
            Alive.Add(new RunningProcess(99, 999, "explorer.exe"));
        }
    }

    private static async Task<StepResult> Run(Tasks tasks, EndWay way = EndWay.AskFirst, params RunningProcess[] processes)
    {
        var wait = TimeSpan.FromMilliseconds(60);
        IStepHandler[] handlers = [new EndTaskStepHandler(tasks, wait), new RestartExplorerStepHandler(tasks, wait)];
        using var executor = new ActionExecutor(handlers, new MemoryJournal());
        ActionPlan plan = processes.Length == 0 ? new PlanFactory(handlers).RestartExplorer() : new PlanFactory(handlers).EndTask("App", processes, way).Plan;
        return plan.Steps.Count == 0 ? new StepResult(StepStatus.NotRun, "left out") : (await executor.RunAsync(plan.Approve(plan.Fingerprint), null, TestContext.Current.CancellationToken)).Steps[0].Result;
    }

    [Fact]
    public async Task An_app_that_closes_when_asked_is_not_forced()
    {
        var tasks = new Tasks(One, Two) { HasWindow = true, ClosesWhenAsked = true };
        Assert.Equal((StepStatus.Succeeded, "It closed by itself."), await Outcome(tasks, EndWay.AskFirst, One, Two));
        Assert.Equal(["asked"], tasks.Done);
    }

    [Fact]
    public async Task An_app_that_only_hides_is_ended()
    {
        var tasks = new Tasks(One) { HasWindow = true, HidesWhenAsked = true };
        Assert.Equal(StepStatus.Succeeded, (await Run(tasks, EndWay.AskFirst, One)).Status);
        Assert.Equal(["asked", "ended 10"], tasks.Done);
    }

    [Fact]
    public async Task A_window_that_stays_open_may_hold_unsaved_work_so_it_is_left_until_someone_says_again()
    {
        var tasks = new Tasks(One) { HasWindow = true };
        Assert.Equal((StepStatus.Failed, EndTaskStepHandler.StillOpen), await Outcome(tasks, EndWay.AskFirst, One));
        Assert.Contains(One, tasks.Alive);
        Assert.Equal(StepStatus.Succeeded, (await Run(tasks, EndWay.AtOnce, One)).Status);
        Assert.Equal(["asked", "ended 10"], tasks.Done);
    }

    [Fact]
    public async Task Without_a_window_that_answers_it_is_ended_at_once()
    {
        var tasks = new Tasks(One, Two);
        Assert.Equal((StepStatus.Succeeded, "Ended."), await Outcome(tasks, EndWay.AskFirst, One, Two));
        Assert.Equal(["ended 10", "ended 11"], tasks.Done);
    }

    [Fact]
    public async Task What_only_administrators_may_end_is_said()
    {
        var tasks = new Tasks(One, Two) { OnlyForAdministrators = { One, Two } };
        Assert.Equal((StepStatus.Failed, EndTaskStepHandler.NeedsRights), await Outcome(tasks, EndWay.AskFirst, One, Two));
        tasks.HasAdminRights = true;
        Assert.Equal((StepStatus.Failed, EndTaskStepHandler.Never), await Outcome(tasks, EndWay.AskFirst, One, Two));
        tasks.OnlyForAdministrators.Remove(Two);
        (StepStatus status, string message) = await Outcome(tasks, EndWay.AskFirst, One, Two);
        Assert.Equal(StepStatus.Unverified, status);
        Assert.StartsWith("1 of 2 processes ended.", message);
    }

    [Fact]
    public async Task What_Windows_needs_never_gets_into_a_plan_and_is_refused_even_then()
    {
        var tasks = new Tasks(One) { Protected = "Windows needs it." };
        Assert.Equal(StepStatus.NotRun, (await Run(tasks, EndWay.AtOnce, One)).Status);
        IStepHandler handler = new EndTaskStepHandler(tasks);
        Assert.Equal("Windows needs it.", handler.Refuse(new EndTaskStep("App", [One], EndWay.AtOnce) { Before = new StepState("running", "") }));
        Assert.Empty(tasks.Done);
    }

    [Fact]
    public async Task Another_process_with_the_same_number_is_left_alone()
    {
        var tasks = new Tasks(One with { StartedAt = 500 });
        Assert.Equal(StepStatus.NotRun, (await Run(tasks, EndWay.AtOnce, One)).Status);
        Assert.Single(tasks.Alive);
    }

    [Fact]
    public void A_record_of_it_can_be_read_again()
    {
        PlanStep step = new EndTaskStep("App", [One, Two], EndWay.AtOnce) { Before = new StepState("running", "Running") };
        string text = System.Text.Json.JsonSerializer.Serialize(step);
        EndTaskStep read = Assert.IsType<EndTaskStep>(System.Text.Json.JsonSerializer.Deserialize<PlanStep>(text));
        Assert.Equal([One, Two], read.Processes);
        Assert.Equal((step.Target, EndWay.AtOnce), (read.Target, read.Way));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Explorer_comes_back_by_Windows_or_by_SystemLens(bool byWindows)
    {
        var tasks = new Tasks(One) { ComesBack = byWindows };
        Assert.Equal(StepStatus.Succeeded, (await Run(tasks)).Status);
        Assert.Equal(byWindows ? ["ended 10"] : ["ended 10", "started"], tasks.Done);
    }

    private sealed class MemoryJournal : IActionJournal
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

    private static async Task<(StepStatus, string)> Outcome(Tasks tasks, EndWay way, params RunningProcess[] processes)
    {
        StepResult result = await Run(tasks, way, processes);
        return (result.Status, result.Message);
    }
}

public class ProcessTreeTests
{
    private static ProcessReading Process(int id, int parent, int minute) =>
        new(id, parent, id + ".exe", DateTimeOffset.UnixEpoch.AddMinutes(minute), 0, 0, 0, 0, 0, 0, 0);

    [Fact]
    public void Holds_what_a_process_started_and_what_that_started()
    {
        ProcessReading root = Process(1, 0, 10);
        ProcessReading[] all = [root, Process(2, 1, 11), Process(3, 2, 12), Process(4, 0, 9), Process(5, 5, 20)];
        Assert.Equal([1, 2, 3], ProcessTree.With([root], all).Select(p => p.Id));
    }

    [Fact]
    public void Leaves_out_what_is_older_than_its_parent()
    {
        ProcessReading root = Process(1, 0, 10); // Got the number of an earlier process, which had started number 2.
        Assert.Equal([1], ProcessTree.With([root], [root, Process(2, 1, 5)]).Select(p => p.Id));
    }
}
