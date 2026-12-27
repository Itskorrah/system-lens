using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Tests;

public class PlanTests
{
    private static RecycleRequest File(string path, long bytes = 10) => new(path, false, bytes);

    private static ProposedPlan Plan(Handler handler, params RecycleRequest[] requests) => new PlanFactory([handler]).Recycle("t", "w", [], requests);

    [Fact]
    public void Items_inside_a_selected_folder_are_not_listed_twice()
    {
        ProposedPlan plan = Plan(new Handler(), new RecycleRequest(@"C:\a\b", true, 5), File(@"C:\a\b\c\x"), File(@"C:\a\bc"), File(@"C:\A\BC"), File(@"C:\a\B\y"));
        Assert.Equal([@"C:\a\b", @"C:\a\bc"], plan.Plan.Steps.Select(s => s.Target));
    }

    [Fact]
    public void Refused_and_missing_items_are_left_out_with_a_reason()
    {
        var handler = new Handler { Refused = { @"C:\Windows" }, Gone = { @"C:\gone" } };
        ProposedPlan plan = Plan(handler, File(@"C:\Windows"), File(@"C:\gone"), File(@"C:\ok"));
        Assert.Equal(@"C:\ok", Assert.Single(plan.Plan.Steps).Target);
        Assert.Equal([@"C:\Windows", @"C:\gone"], plan.LeftOut.Select(l => l.Target));
        Assert.All(plan.LeftOut, l => Assert.NotEmpty(l.Reason));
    }

    [Fact]
    public void The_plan_carries_the_observed_state_and_the_copy_that_stays()
    {
        ProposedPlan plan = Plan(new Handler(), File(@"C:\x") with { KeptCopyPath = @"C:\kept", ContentSha256 = "AB" });
        var step = Assert.IsType<RecycleStep>(Assert.Single(plan.Plan.Steps));
        Assert.Equal(("present", @"C:\kept", "AB"), (step.Before.Token, step.KeptCopyPath, step.ContentSha256));
    }

    [Fact]
    public void Removing_a_folder_or_file_lowers_every_total_above_it()
    {
        DirectoryNode root = Tree();
        long before = root.AllocatedBytes;
        DirectoryNode sub = root.Directories.Single();
        long folder = sub.Directories.Single().AllocatedBytes;
        Assert.True(ScanEdits.Remove(root, sub.Directories.Single().FullPath));
        Assert.Equal(before - folder, root.AllocatedBytes);
        Assert.Equal(2, root.FileCount);
        string file = Path.Combine(sub.FullPath, sub.Files.Single().Name);
        Assert.True(ScanEdits.Remove(root, file));
        Assert.False(ScanEdits.Remove(root, file));
        Assert.Equal((0L, 0L, 1L), (sub.AllocatedBytes, sub.FileCount, root.FileCount));
        Assert.False(ScanEdits.Remove(root, root.FullPath));
    }

    private static DirectoryNode Tree()
    {
        var disk = new FakeDisk();
        disk.File(@"C:\top.bin", 4096);
        disk.File(@"C:\sub\one.bin", 8192);
        disk.File(@"C:\sub\deep\two.bin", 16384);
        return disk.Scan().Root;
    }

    private sealed class Handler : IStepHandler
    {
        public HashSet<string> Refused { get; } = [];
        public HashSet<string> Gone { get; } = [];
        public Type StepType => typeof(RecycleStep);
        public StepState Observe(PlanStep step) => new(Gone.Contains(step.Target) ? "missing" : "present", "10 B");
        public bool IsSatisfied(PlanStep step, StepState state) => state.Token == "missing";
        public string? Refuse(PlanStep step) => Refused.Contains(step.Target) ? "Windows needs it." : null;
        public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("Planning must not change anything.");
        public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException();
    }
}
