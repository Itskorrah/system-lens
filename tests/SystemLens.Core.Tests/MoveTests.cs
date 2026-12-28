using SystemLens.Core.Actions;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Tests;

public class MoveTests
{
    private static readonly PathGuard Guard = new([@"C:\Windows", @"C:\Program Files"], [@"C:\Users\me", @"C:\Users\me\Documents"]);

    private static MoveStep Step(string from, string to, bool isFolder = false) => new(from, to, isFolder, 10) { Before = new StepState("", "") };

    [Theory]
    [InlineData("report.docx", true)]
    [InlineData(".gitignore", true)]
    [InlineData("console.txt", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("a/b", false)]
    [InlineData(@"..\up", false)]
    [InlineData("..", false)]
    [InlineData("name:stream", false)]
    [InlineData("trailing.", false)]
    [InlineData("trailing ", false)]
    [InlineData("con", false)]
    [InlineData("NUL.txt", false)]
    [InlineData("nul .txt", false)]
    [InlineData("tab\there", false)]
    public void Only_names_windows_keeps_as_typed_are_accepted(string name, bool ok) => Assert.Equal(ok, MoveRules.CheckName(name) is null);

    [Theory]
    [InlineData(@"C:\d", "a.txt", false, @"C:\d\a (3).txt")]
    [InlineData(@"C:\d", ".gitignore", false, @"C:\d\.gitignore (2)")]
    [InlineData(@"C:\d", "v1.2", true, @"C:\d\v1.2 (2)")]
    [InlineData(@"C:\d", "free.txt", false, @"C:\d\free.txt")]
    public void A_taken_name_gets_the_first_free_number(string folder, string name, bool isFolder, string expected)
    {
        string[] taken = [@"C:\d\a.txt", @"C:\d\a (2).txt", @"C:\d\.gitignore", @"C:\d\v1.2"];
        Assert.Equal(expected, MoveRules.FreePath(folder, name, isFolder, taken.Contains));
    }

    [Fact]
    public void A_numbered_name_stays_within_the_limit()
    {
        string name = new string('a', 251) + ".txt";
        string free = Path.GetFileName(MoveRules.FreePath(@"C:\d", name, false, p => Path.GetFileName(p) == name));
        Assert.Equal(255, free.Length);
        Assert.EndsWith(" (2).txt", free);
    }

    [Theory]
    [InlineData(@"C:\Windows\x", @"C:\d\x", "belongs to Windows")]
    [InlineData(@"C:\d\x", @"C:\Windows\x", "cannot go to")]
    [InlineData(@"C:\d\x", @"C:\Program Files\App\x", "cannot go to")]
    [InlineData(@"C:\Users\me\Documents", @"D:\Documents", "depends on")]
    [InlineData(@"C:\d\x", @"D:\d\..\x", "plain form")]
    [InlineData(@"C:\d\x", @"C:\d\x", "already there")]
    [InlineData(@"C:\d", @"C:\d\sub\d", "inside itself")]
    [InlineData(@"C:\d", @"c:\D\d", "inside itself")]
    [InlineData(@"D:\Games\Star", @"E:\Star", "Star Game is installed here")]
    [InlineData(@"D:\Games", @"E:\Games", "Star Game is installed here")]
    [InlineData(@"D:\Games\Star\data\x.pak", @"E:\x.pak", "Star Game is installed here")]
    public void Unsafe_moves_are_refused(string from, string to, string reason) =>
        Assert.Contains(reason, MoveRules.Check(Step(from, to, isFolder: true), Guard, [new AppFolder("Star Game", @"D:/Games/Star/")]));

    [Theory]
    [InlineData(@"C:\d", @"C:\d2\d")]
    [InlineData(@"C:\d", @"C:\D")]
    [InlineData(@"D:\Games\Star Atlas", @"E:\Star Atlas")]
    [InlineData(@"C:\Users\me\Documents\a", @"D:\a")]
    public void Ordinary_moves_are_allowed(string from, string to) =>
        Assert.Null(MoveRules.Check(Step(from, to, isFolder: true), Guard, [new AppFolder("Star Game", @"D:\Games\Star"), new AppFolder("Odd", @"D:\"), new AppFolder("Odder", @"C:\Users\me"), new AppFolder("Empty", "")]));

    [Fact]
    public void Items_with_the_same_name_do_not_meet_in_the_new_folder()
    {
        var disk = new Disk { Taken = { @"D:\new\a.txt" } };
        ProposedPlan plan = Move(disk, @"D:\new\", new(@"C:\1\a.txt", false, 5), new(@"C:\2\A.TXT", false, 5), new(@"C:\2\b.txt", false, 5), new(@"C:\2\B.txt", false, 5));
        Assert.Equal([@"D:\new\a (2).txt", @"D:\new\A (3).TXT", @"D:\new\b.txt"], plan.Plan.Steps.Cast<MoveStep>().Select(s => s.Destination));
        Assert.Contains(plan.Plan.SideEffects, e => e.StartsWith("2 names are already taken", StringComparison.Ordinal));
    }

    [Fact]
    public void Free_space_counts_everything_the_plan_already_copies()
    {
        ProposedPlan plan = Move(new Disk { Free = 100 }, @"D:\new", new(@"C:\1\a", false, 60), new(@"C:\1\b", false, 60), new(@"C:\1\c", false, 40));
        Assert.Equal([@"C:\1\a", @"C:\1\c"], plan.Plan.Steps.Select(s => s.Target));
        Assert.Contains("only 40 B", Assert.Single(plan.LeftOut).Reason);
        Assert.All(plan.Plan.Steps, s => Assert.True(((MoveStep)s).Copies));
    }

    [Fact]
    public void A_move_within_one_drive_needs_no_space_and_promises_none()
    {
        ProposedPlan plan = Move(new Disk { Free = 0 }, @"C:\new", new(@"C:\1\a", false, 60), new(@"C:\new\b", false, 60));
        Assert.False(Assert.IsType<MoveStep>(Assert.Single(plan.Plan.Steps)).Copies);
        Assert.Contains("does not free any space", plan.Plan.ExpectedBenefit);
        Assert.Equal(@"C:\new\b", Assert.Single(plan.LeftOut).Target);
    }

    [Theory]
    [InlineData("new")]
    [InlineData(@"\\server\share")]
    [InlineData("//server/share")]
    [InlineData(@"D:new")]
    [InlineData("")]
    public void The_new_folder_must_be_a_full_local_path(string folder) =>
        Assert.Throws<IOException>(() => Move(new Disk(), folder, new MoveRequest(@"C:\1\a", false, 1)));

    [Fact]
    public void A_rename_says_when_the_ending_changes()
    {
        var factory = new PlanFactory([new Disk()]);
        ActionPlan changed = factory.Rename(new MoveRequest(@"C:\1\photo.jpg", false, 1), "photo.png").Plan;
        Assert.True(Assert.IsType<MoveStep>(Assert.Single(changed.Steps)).IsRename);
        Assert.Contains(changed.SideEffects, e => e.Contains("from .jpg to .png", StringComparison.Ordinal));
        Assert.DoesNotContain(factory.Rename(new MoveRequest(@"C:\1\photo.jpg", false, 1), "Photo.JPG").Plan.SideEffects, e => e.Contains("ending", StringComparison.Ordinal));
        Assert.Empty(factory.Rename(new MoveRequest(@"C:\1\photo.jpg", false, 1), @"..\photo.jpg").Plan.Steps);
    }

    [Fact]
    public void A_scan_follows_a_move_and_keeps_its_totals()
    {
        var disk = new FakeDisk();
        disk.File(@"C:\a\x\one.bin", 8192);
        disk.File(@"C:\a\two.bin", 4096);
        disk.File(@"C:\b\three.bin", 4096);
        DirectoryNode root = disk.Scan().Root;
        (long bytes, long files) = (root.AllocatedBytes, root.FileCount);

        Assert.True(ScanEdits.Move(root, @"C:\a\x", @"C:\b\y"));
        Assert.True(ScanEdits.Move(root, @"C:\a\two.bin", @"C:\b\y\2.bin"));
        Assert.Equal((bytes, files), (root.AllocatedBytes, root.FileCount));
        Assert.Null(root.Find(@"C:\a\x"));
        DirectoryNode moved = root.Find(@"C:\b\y")!;
        Assert.Equal((@"C:\b\y", 12288L, 2L), (moved.FullPath, moved.AllocatedBytes, moved.FileCount));
        Assert.Equal(["one.bin", "2.bin"], moved.Files.Select(f => f.Name));
        Assert.Equal(0, root.Find(@"C:\a")!.FileCount);

        // Another drive was not scanned, so the item only leaves.
        Assert.True(ScanEdits.Move(root, @"C:\b\y", @"D:\y"));
        Assert.Equal((4096L, 1L), (root.AllocatedBytes, root.FileCount));
        Assert.False(ScanEdits.Move(root, @"C:\b\y", @"D:\y"));
    }

    [Fact]
    public void The_review_names_what_a_simpler_drive_loses()
    {
        string Effects(string folder) => string.Join(" ", Move(new Disk(), folder, new MoveRequest(@"C:\d\x", false, 10)).Plan.SideEffects);
        Assert.Contains("the time of each file is rounded, by less than 2 seconds", Effects(@"E:\"));
        Assert.DoesNotContain("rounded", Effects(@"D:\"));
    }

    private static ProposedPlan Move(Disk disk, string folder, params MoveRequest[] requests) => new PlanFactory([disk]).Move(folder, requests);

    private sealed class Disk : IMoveHandler
    {
        public HashSet<string> Taken { get; } = new(StringComparer.OrdinalIgnoreCase);
        public long Free { get; init; } = 1000;
        public Type StepType => typeof(MoveStep);
        public bool Exists(string path) => Taken.Contains(path);
        public bool IsOtherDrive(string path, string folder) => path[0] != folder[0];
        public long SpaceNeeded(MoveStep step) => step.Bytes;
        public long FreeBytes(string folder) => Free;
        public bool KeepsDetails(string folder) => folder[0] != 'E';
        public string? WhyFixed(string path) => MoveRules.WhyFixed(path, Guard, []);
        public StepState Observe(PlanStep step) => new("there", "10 B");
        public bool IsSatisfied(PlanStep step, StepState state) => false;
        public string? Refuse(PlanStep step) => MoveRules.Check((MoveStep)step, Guard, []);
        public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException("Planning must not change anything.");
        public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation) => throw new InvalidOperationException();
    }
}
