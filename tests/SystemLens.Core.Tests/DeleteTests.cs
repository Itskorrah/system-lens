using SystemLens.Core.Actions;
using SystemLens.Core.History;

namespace SystemLens.Core.Tests;

public sealed class DeleteTests
{
    private static RecycleRequest File(string path, long bytes = 10) => new(path, false, bytes);

    [Fact]
    public void Items_without_a_recycle_bin_are_named_before_anything_happens()
    {
        var bin = new Bin();
        var delete = new Delete { Refused = { @"E:\boot" } };
        ProposedPlan plan = new PlanFactory([bin, delete]).Recycle("t", "w", [], [File(@"C:\a", 5), File(@"E:\b"), File(@"C:\big", 1000), File(@"C:\c", 7), File(@"E:\boot"), File(@"F:\odd")], mayDelete: true);

        // F: gives no answer. Such an item stays in the plan, and the step itself refuses to delete it.
        Assert.Equal([@"C:\a", @"C:\c", @"F:\odd"], plan.Plan.Steps.Select(s => s.Target));
        Assert.Equal([@"E:\b", @"C:\big", @"E:\boot"], plan.LeftOut.Select(l => l.Target));
        Assert.All(plan.LeftOut, l => Assert.Equal(PlanFactory.NoRecycleBin, l.Reason));
        Assert.Equal([@"E:\b", @"C:\big"], plan.OnlyDeletable.Select(d => d.Path));
        Assert.DoesNotContain(@"C:\a", bin.Asked); // The larger one beside it already had room.
    }

    [Fact]
    public void Clean_up_and_duplicates_never_lead_to_deleting_for_good()
    {
        var plans = new PlanFactory([new Bin(), new Delete()]);
        Assert.Empty(plans.Recycle("t", "w", [], [File(@"E:\b")]).OnlyDeletable);
        RecycleRequest duplicate = File(@"E:\b") with { KeptCopyPath = @"E:\a", ContentSha256 = "AB" };
        ProposedPlan plan = plans.Recycle("t", "w", [], [duplicate], mayDelete: true);
        Assert.Empty(plan.OnlyDeletable);
        Assert.Empty(plan.Plan.Steps);
        Assert.Throws<ArgumentException>(() => plans.Delete([duplicate]));
    }

    [Fact]
    public void The_review_says_how_much_goes_and_that_nothing_brings_it_back()
    {
        ProposedPlan plan = new PlanFactory([new Delete { Refused = { @"C:\Windows" }, Gone = { @"E:\gone" } }]).Delete([File(@"E:\a"), File(@"E:\b"), File(@"C:\Windows"), File(@"E:\gone")]);
        Assert.Equal("Delete 2 items permanently", plan.Plan.Title);
        Assert.StartsWith("6 files, 200 B.", plan.Plan.ExpectedBenefit);
        Assert.Equal(Reversibility.None, plan.Plan.Reversibility);
        Assert.StartsWith("This cannot be undone.", plan.Plan.HowToReverse);
        Assert.Equal([@"C:\Windows", @"E:\gone"], plan.LeftOut.Select(l => l.Target));
        Assert.All(plan.Plan.Steps, s => Assert.IsType<DeleteStep>(s));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task History_keeps_it_without_an_undo(bool halfway)
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        try
        {
            using var store = new HistoryStore(Path.Combine(folder, "h.db"));
            var delete = new Delete { Halfway = halfway };
            using var executor = new ActionExecutor([delete], store);
            ActionPlan plan = new PlanFactory([delete]).Delete([File(@"E:\a")]).Plan;
            await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);
            ActionRun run = Assert.Single(store.Recent(5));
            Assert.Equal(new DeleteStep(@"E:\a", false, 3, 100) { Before = new StepState("there", "3 files, 100 B") }, run.Plan.Steps[0]);
            Assert.False(run.CanRestore);
            Assert.Equal(halfway ? (StepStatus.Unverified, "1 of 3 gone.") : (StepStatus.Succeeded, "Done and checked."), (run.Steps[0].Result.Status, run.Steps[0].Result.Message));
            Assert.Equal(halfway ? RunStatus.Partial : RunStatus.Completed, run.Status);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>C: has a bin with room for 100 bytes, E: has none, and F: gives no answer.</summary>
    private sealed class Bin : IRecycleHandler
    {
        private readonly Dictionary<string, long> _sizes = [];
        public List<string> Asked { get; } = [];
        public Type StepType => typeof(RecycleStep);

        public bool? GoesToBin(string path)
        {
            Asked.Add(path);
            return path[0] switch { 'C' => _sizes[path] <= 100, 'E' => false, _ => null };
        }

        public StepState Observe(PlanStep step)
        {
            _sizes[step.Target] = ((RecycleStep)step).Bytes;
            return new StepState("there", "10 B");
        }

        public bool IsSatisfied(PlanStep step, StepState state) => false;
        public string? Refuse(PlanStep step) => null;
        public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("Planning must not change anything.");
        public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException();
    }

    private sealed class Delete : IDeleteHandler
    {
        private bool _done;
        public HashSet<string> Refused { get; } = [];
        public HashSet<string> Gone { get; } = [];
        public bool Halfway { get; init; }
        public Type StepType => typeof(DeleteStep);
        public DeleteStep? Look(string path) => Gone.Contains(path) ? null : new DeleteStep(path, false, 3, 100) { Before = new StepState("there", "3 files, 100 B") };
        public StepState Observe(PlanStep step) => _done ? new StepState("missing", "Not there") : new StepState("there", "3 files, 100 B");
        public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "missing";
        public string? Refuse(PlanStep step) => Refused.Contains(step.Target) ? "No." : null;

        public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
        {
            _done = !Halfway;
            return Halfway ? throw new StoppedHalfwayException("1 of 3 gone.") : new StepOutcome(null);
        }

        public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException();
    }
}
