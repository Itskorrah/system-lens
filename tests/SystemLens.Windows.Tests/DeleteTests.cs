using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Windows.Actions;

namespace SystemLens.Windows.Tests;

/// <summary>Whatever deletes for good runs only on temporary machines, even in a folder that the test made itself.</summary>
public sealed class DeleteTests : FixtureFolder
{
    private static readonly PathGuard Nothing = new([], []);

    private sealed class Listener(Action<string>? heard = null) : IProgress<string>
    {
        public void Report(string value) => heard?.Invoke(value);
    }

    private sealed class Steps(Action<StepRecord> heard) : IProgress<StepRecord>
    {
        public void Report(StepRecord value) => heard(value);
    }

    private static DeleteStepHandler Handler(bool? goesToBin = false) => new(Nothing, () => [], _ => goesToBin);

    private string At(string name) => Path.Combine(Root, name);

    [Fact]
    public void Only_what_windows_cannot_recycle_may_be_deleted()
    {
        string file = Write(@"f\a", 5);
        DeleteStep step = Handler().Look(file)!;
        Assert.Null(Handler(false).Refuse(step));
        Assert.Contains("can put this in the Recycle Bin", Handler(true).Refuse(step));
        Assert.Contains("did not say", Handler(null).Refuse(step));
        Assert.Null(Handler().Look(At("missing")));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Protected_places_apps_and_links_stay_refused()
    {
        string file = Write(@"app\data\a", 5);
        Write(@"holder\b", 1);
        Link("/J", At("alias"), At("holder"));
        Link("/J", At(@"app\inner"), At("holder"));
        string? Why(string path, DeleteStepHandler handler) => handler.Refuse(handler.Look(path)!);
        try
        {
            Assert.Contains("belongs to Windows", Why(file, new DeleteStepHandler(new PathGuard([At("app")], []), () => [], _ => false)));
            Assert.Contains("Painter is installed here", Why(file, new DeleteStepHandler(Nothing, () => [new AppFolder("Painter", At("app"))], _ => false)));
            Assert.Contains("link", Why(At(@"alias\b"), Handler()));
            Assert.Contains("links to other places", Why(At("app"), Handler()));
        }
        finally
        {
            Directory.Delete(At(@"app\inner"));
        }

        PathGuard real = MoveStepHandler.CreateGuard();
        Assert.All(new[] { @"E:\System Volume Information", @"E:\", @"C:\Windows\System32\x.dll" }, p => Assert.NotNull(real.Check(p)));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void The_review_counts_every_file_and_notices_any_change()
    {
        Write(@"f\a", 5);
        Write(@"f\deep\b", 7);
        DeleteStep step = Handler().Look(At("f"))!;
        Assert.Equal((true, 2L, 12L, "2 files, 12 B"), (step.IsDirectory, step.Files, step.Bytes, step.Before.Description));
        Write(@"f\deep\b", 8);
        Assert.NotEqual(step.Before.Token, Handler().Observe(step).Token);
    }

    [Fact]
    public void What_cannot_be_read_is_never_counted_as_nothing()
    {
        Write(@"f\a", 5);
        Write(@"f\closed\b", 7);
        var closed = new DirectoryInfo(At(@"f\closed"));
        DirectorySecurity rights = closed.GetAccessControl();
        var deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        rights.AddAccessRule(deny);
        closed.SetAccessControl(rights);
        try
        {
            DeleteStep step = Handler().Look(At("f"))!;
            Assert.Equal(("unreadable", "Some folders in it cannot be read"), (step.Before.Token, step.Before.Description));
            Assert.Contains("could not be read", Handler().Refuse(step));
        }
        finally
        {
            rights.RemoveAccessRule(deny);
            closed.SetAccessControl(rights);
        }
    }

    [DisposableMachineFact]
    public void Exactly_the_reviewed_items_are_gone_afterwards()
    {
        File.SetAttributes(Write(@"f\a", 5), FileAttributes.ReadOnly | FileAttributes.Hidden);
        Write(@"f\deep\b", 7);
        Directory.CreateDirectory(At(@"f\empty"));
        string beside = Write("f2", 1);
        DeleteStepHandler handler = Handler();
        DeleteStep step = handler.Look(At("f"))!;
        StepOutcome outcome = handler.Execute(step, new Listener(), default);
        Assert.Null(outcome.RestoreData);
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));
        Assert.False(Path.Exists(At("f")));
        Assert.True(File.Exists(beside));
        Assert.Throws<IOException>(() => handler.Restore(step, "x", new Listener(), default));
    }

    [DisposableMachineFact]
    public void Nothing_goes_when_a_file_is_in_use_or_changed_since_the_review()
    {
        Write(@"f\a", 5);
        string open = Write(@"f\b", 7);
        DeleteStepHandler handler = Handler();
        DeleteStep step = handler.Look(At("f"))!;
        using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Contains("Another program", Assert.Throws<IOException>(() => handler.Execute(step, new Listener(), default)).Message);
        }

        Assert.Equal(step.Before, handler.Observe(step));
        Write(@"f\b", 8);
        Assert.Contains("nothing was deleted", Assert.Throws<IOException>(() => handler.Execute(step, new Listener(), default)).Message);
        Assert.Equal((5L, 8L), (new FileInfo(At(@"f\a")).Length, new FileInfo(open).Length));
    }

    [DisposableMachineFact]
    public async Task Stopping_in_the_middle_says_what_is_gone_and_what_is_left()
    {
        for (int i = 1; i <= 5; i++)
        {
            Write(@$"f\{i}", 1000 * i);
        }

        using var store = new HistoryStore(At("h.db"));
        DeleteStepHandler handler = Handler();
        using var executor = new ActionExecutor([handler], store);
        ActionPlan plan = new PlanFactory([handler]).Delete([new RecycleRequest(At("f"), true, 0)]).Plan;
        using var stop = new CancellationTokenSource();
        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), new Steps(s =>
        {
            if (s.Result.Message.StartsWith("Deleting, 2 of 5", StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        }), stop.Token);

        StepResult result = Assert.Single(run.Steps).Result;
        Assert.Equal((StepStatus.Unverified, RunStatus.Cancelled, false), (result.Status, run.Status, run.CanRestore));
        Assert.Equal("You stopped it. Deleted for good: 2 of 5 files, 2.93 KB. Still there: 3 files, 11.7 KB, beginning with 3.", result.Message);
        Assert.Equal(["3", "4", "5"], Directory.GetFiles(At("f")).Select(Path.GetFileName));
        Assert.Equal(result.Message, Assert.Single(Assert.Single(store.Recent(5)).Steps).Result.Message);
        store.Dispose();
    }

    [DisposableMachineFact]
    public void What_arrives_or_changes_during_the_deletion_stays()
    {
        Write(@"f\1", 10);
        Write(@"f\2", 10);
        DeleteStepHandler handler = Handler();
        DeleteStep step = handler.Look(At("f"))!;
        string message = Assert.Throws<StoppedHalfwayException>(() => handler.Execute(step, new Listener(text =>
        {
            if (text.StartsWith("Deleting, 1", StringComparison.Ordinal))
            {
                Write(@"f\2", 20);
                Write(@"f\new", 1);
            }
        }), default)).Message;
        Assert.Equal("2 changed in the meantime. Deleted for good: 1 of 2 files, 10 B. Still there: 2 files, 21 B, beginning with 2.", message);
        Assert.Equal((20L, 1L), (new FileInfo(At(@"f\2")).Length, new FileInfo(At(@"f\new")).Length));
    }

    /// <summary>Windows itself answers here. Asking must leave every item where it is, whatever the answer.</summary>
    [DisposableMachineFact]
    public void Windows_says_beforehand_what_it_cannot_recycle()
    {
        string here = Write(@"here\a.txt", 10);
        using var disk = new DiskImage(Root, "fs=exfat");
        string folder = Path.Combine(disk.Root, "Trip");
        Directory.CreateDirectory(Path.Combine(folder, "deep"));
        File.WriteAllText(Path.Combine(folder, "deep", "a.txt"), "hello");
        string file = Path.Combine(disk.Root, "b.txt");
        File.WriteAllText(file, "hello");

        // What a USB stick answers by itself, a disk image answers after the user chose "Don't move files to the Recycle Bin".
        string volume = VolumeId(disk.Root);
        using (RegistryKey bin = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + volume))
        {
            bin.SetValue("NukeOnDelete", 1, RegistryValueKind.DWord);
            bin.SetValue("MaxCapacity", 10, RegistryValueKind.DWord);
        }

        var recycle = new RecycleStepHandler(Nothing, () => []);
        var delete = new DeleteStepHandler(Nothing, () => [], RecycleStepHandler.AsksForBin);
        Assert.Equal((true, true), (recycle.GoesToBin(here), recycle.GoesToBin(Path.GetDirectoryName(here)!)));
        Assert.Equal((false, false), (recycle.GoesToBin(file), recycle.GoesToBin(folder)));
        Assert.Equal((10L, "hello", "hello"), (new FileInfo(here).Length, File.ReadAllText(file), File.ReadAllText(Path.Combine(folder, "deep", "a.txt"))));

        var plans = new PlanFactory([recycle, delete]);
        ProposedPlan proposed = plans.Recycle("t", "w", [], [new RecycleRequest(here, false, 10), new RecycleRequest(file, false, 5), new RecycleRequest(folder, true, 5)], mayDelete: true);
        Assert.Equal(here, Assert.Single(proposed.Plan.Steps).Target);
        Assert.Equal([file, folder], proposed.OnlyDeletable.Select(d => d.Path));
        Assert.Contains("Recycle Bin", delete.Refuse(delete.Look(here)!));

        ActionPlan plan = plans.Delete(proposed.OnlyDeletable).Plan;
        Assert.Equal(2, plan.Steps.Count);
        Assert.All(plan.Steps, s => delete.Execute(s, new Listener(), default));
        Assert.False(Path.Exists(file) || Path.Exists(folder));
        Assert.True(File.Exists(here));
    }

    [DisposableMachineFact]
    public void A_drive_that_is_pulled_out_is_never_taken_for_deleted()
    {
        using var disk = new DiskImage(Root, "fs=exfat");
        string folder = Path.Combine(disk.Root, "f");
        Directory.CreateDirectory(folder);
        for (int i = 1; i <= 4; i++)
        {
            File.WriteAllBytes(Path.Combine(folder, "" + i), new byte[100]);
        }

        DeleteStepHandler handler = Handler();
        DeleteStep step = handler.Look(folder)!;
        string message = Assert.Throws<StoppedHalfwayException>(() => handler.Execute(step, new Listener(text =>
        {
            if (text.StartsWith("Deleting, 2", StringComparison.Ordinal))
            {
                disk.PullOut();
            }
        }), default)).Message;
        Assert.Contains("2 of 4 files had been deleted when the drive was no longer there", message);
    }

    private static string VolumeId(string root)
    {
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("mountvol.exe", [root, "/L"]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        string name = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return name[name.IndexOf('{', StringComparison.Ordinal)..(name.IndexOf('}', StringComparison.Ordinal) + 1)];
    }
}
