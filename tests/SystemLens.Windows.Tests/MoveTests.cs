using SystemLens.Core.Actions;
using SystemLens.Windows.Actions;

namespace SystemLens.Windows.Tests;

/// <summary>Moves only what each test made in its own temporary folder, so these are safe to run on any PC.</summary>
public sealed class MoveTests : FixtureFolder
{
    private static readonly PathGuard Nothing = new([], []);

    /// <summary>Reports at once, so a test can act in the middle of a move.</summary>
    private sealed class Listener(Action<string>? heard = null) : IProgress<string>
    {
        public void Report(string value) => heard?.Invoke(value);
    }

    private static MoveStepHandler Handler(bool copies) => new(Nothing, () => [], (_, _) => copies);

    private string At(string name) => Path.Combine(Root, name);

    private static MoveStep Step(MoveStepHandler handler, string from, string to, bool copies)
    {
        var draft = new MoveStep(from, to, Directory.Exists(from), 0) { Copies = copies, Before = new StepState("", "") };
        return draft with { Before = handler.Observe(draft) };
    }

    private string[] Everything() => [.. Directory.EnumerateFileSystemEntries(Root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }).Select(p => Path.GetRelativePath(Root, p)).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_moves_with_everything_in_it_and_comes_back(bool copies)
    {
        string note = Write(@"from\Trip\note.txt", 0);
        File.WriteAllText(note, "hello");
        File.WriteAllText(note + ":Zone.Identifier", "[ZoneTransfer]");
        File.WriteAllBytes(Write(@"from\Trip\deep\big.bin", 0), [.. Enumerable.Range(0, 3_000_000).Select(i => (byte)(i * 7 / 3))]);
        byte[] big = File.ReadAllBytes(At(@"from\Trip\deep\big.bin"));
        Directory.CreateDirectory(At(@"from\Trip\empty"));
        Directory.CreateDirectory(At("to"));
        var born = new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetCreationTimeUtc(note, born);
        File.SetLastWriteTimeUtc(note, born.AddDays(1));
        File.SetAttributes(note, FileAttributes.ReadOnly | FileAttributes.Hidden);
        Directory.SetLastWriteTimeUtc(At(@"from\Trip"), born.AddDays(2));
        string[] before = Everything();

        MoveStepHandler handler = Handler(copies);
        MoveStep step = Step(handler, At(@"from\Trip"), At(@"to\Trip"), copies);
        Assert.Null(handler.Refuse(step));
        string? prepared = handler.Prepare(step);
        StepOutcome outcome = handler.Execute(step, new Listener(), default);
        Assert.Null(outcome.Note);
        Assert.Equal(outcome.RestoreData, prepared); // So undo works even when nothing could be written after the move.
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));
        Assert.Equal(["from", "to", @"to\Trip", @"to\Trip\deep", @"to\Trip\deep\big.bin", @"to\Trip\empty", @"to\Trip\note.txt"], Everything());
        string moved = At(@"to\Trip\note.txt");
        Assert.Equal(("hello", "[ZoneTransfer]"), (File.ReadAllText(moved), File.ReadAllText(moved + ":Zone.Identifier")));
        Assert.Equal(big, File.ReadAllBytes(At(@"to\Trip\deep\big.bin")));
        Assert.Equal((born, born.AddDays(1), born.AddDays(2)), (File.GetCreationTimeUtc(moved), File.GetLastWriteTimeUtc(moved), Directory.GetLastWriteTimeUtc(At(@"to\Trip"))));
        Assert.Equal(FileAttributes.ReadOnly | FileAttributes.Hidden, File.GetAttributes(moved) & (FileAttributes.ReadOnly | FileAttributes.Hidden));

        handler.Restore(step, outcome.RestoreData!, new Listener(), default);
        Assert.Equal(before, Everything());
        Assert.Equal(step.Before.Token, handler.Observe(step).Token);
        handler.Restore(step, outcome.RestoreData!, new Listener(), default); // A second undo finds it done.
        Assert.Equal(before, Everything());
        File.SetAttributes(note, FileAttributes.Normal);
    }

    [Fact]
    public void Changing_only_the_case_of_a_name_works_and_is_checked()
    {
        Write(@"photos\a.jpg", 5);
        MoveStepHandler handler = Handler(false);
        MoveStep step = Step(handler, At("photos"), At("Photos"), false);
        Assert.Null(handler.Refuse(step));
        Assert.False(handler.IsSatisfied(step, handler.Observe(step)));
        StepOutcome outcome = handler.Execute(step, new Listener(), default);
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));
        Assert.Contains("Photos", Everything());
        handler.Restore(step, outcome.RestoreData!, new Listener(), default);
        Assert.Contains("photos", Everything());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_at_the_new_place_is_ever_replaced(bool copies)
    {
        string from = Write("a", 5);
        string to = Write(@"to\a", 0);
        File.WriteAllText(to, "mine");
        MoveStepHandler handler = Handler(copies);
        MoveStep step = Step(handler, from, to, copies);
        Assert.Contains("already there", handler.Refuse(step));

        // Even if it appears after the last check.
        Assert.ThrowsAny<Exception>(() => handler.Execute(step, new Listener(), default));
        Assert.Equal("mine", File.ReadAllText(to));
        Assert.Equal(["a", "to", @"to\a"], Everything());
    }

    [Fact]
    public void Something_that_arrives_during_the_copy_is_not_replaced()
    {
        string from = Write("a", 5);
        Directory.CreateDirectory(At("to"));
        MoveStepHandler handler = Handler(true);
        MoveStep step = Step(handler, from, At(@"to\a"), true);
        Assert.ThrowsAny<Exception>(() => handler.Execute(step, new Listener(_ => Write(@"to\a", 1)), default));
        Assert.Equal(1, new FileInfo(At(@"to\a")).Length);
        Assert.Equal(["a", "to", @"to\a"], Everything());
    }

    [Fact]
    public void Stopping_a_copy_leaves_only_the_original()
    {
        Write(@"f\1", 100);
        File.SetAttributes(At(@"f\1"), FileAttributes.ReadOnly);
        Write(@"f\2", 5_000_000);
        Directory.CreateDirectory(At("to"));
        string[] before = Everything();
        using var stop = new CancellationTokenSource();
        MoveStepHandler handler = Handler(true);
        MoveStep step = Step(handler, At("f"), At(@"to\f"), true);
        bool sawCopy = false;
        Assert.ThrowsAny<OperationCanceledException>(() => handler.Execute(step, new Listener(_ =>
        {
            sawCopy |= Directory.EnumerateDirectories(At("to"), "SystemLens unfinished copy *").Any();
            stop.Cancel();
        }), stop.Token));
        Assert.True(sawCopy);
        Assert.Equal(before, Everything());
        File.SetAttributes(At(@"f\1"), FileAttributes.Normal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_folder_with_a_file_in_use_stays_whole(bool copies)
    {
        Write(@"f\1", 100);
        string open = Write(@"f\2", 100);
        Directory.CreateDirectory(At("to"));
        string[] before = Everything();
        MoveStepHandler handler = Handler(copies);
        MoveStep step = Step(handler, At("f"), At(@"to\f"), copies);
        using (new FileStream(open, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.ThrowsAny<Exception>(() => handler.Execute(step, new Listener(), default));
        }

        Assert.Equal(before, Everything());
    }

    [Fact]
    public void A_file_that_changes_or_arrives_after_its_copy_stays_and_is_reported()
    {
        Write(@"f\1", 100);
        Write(@"f\2", 100);
        Directory.CreateDirectory(At("to"));
        MoveStepHandler handler = Handler(true);
        MoveStep step = Step(handler, At("f"), At(@"to\f"), true);
        StepOutcome outcome = handler.Execute(step, new Listener(text =>
        {
            if (text.StartsWith("Removing", StringComparison.Ordinal))
            {
                Write(@"f\2", 200);
                Write(@"f\new", 1);
            }
        }), default);
        Assert.Contains("1 file could not be removed", outcome.Note);
        Assert.False(handler.IsSatisfied(step, handler.Observe(step)));
        Assert.Equal(["f", @"f\2", @"f\new", "to", @"to\f", @"to\f\1", @"to\f\2"], Everything());
        Assert.Equal((200L, 100L), (new FileInfo(At(@"f\2")).Length, new FileInfo(At(@"to\f\2")).Length));
    }

    [Fact]
    public void Undo_leaves_anything_that_changed_since()
    {
        string from = Write("a", 5);
        Directory.CreateDirectory(At("to"));
        MoveStepHandler handler = Handler(false);
        MoveStep step = Step(handler, from, At(@"to\a"), false);
        string data = handler.Execute(step, new Listener(), default).RestoreData!;

        Write("a", 7);
        Assert.Contains("old place", Assert.Throws<IOException>(() => handler.Restore(step, data, new Listener(), default)).Message);
        Assert.Equal((7L, 5L), (new FileInfo(from).Length, new FileInfo(At(@"to\a")).Length));
        File.Delete(from);
        File.WriteAllText(At(@"to\a"), "edited");
        Assert.Contains("changed", Assert.Throws<IOException>(() => handler.Restore(step, data, new Listener(), default)).Message);
        Assert.Equal("edited", File.ReadAllText(At(@"to\a")));
        Assert.Throws<IOException>(() => handler.Restore(step with { Path = At("other") }, data, new Listener(), default));
    }

    [Fact]
    public void Links_are_refused_where_they_would_mislead()
    {
        Write(@"real\a", 1);
        Write(@"holder\b", 1);
        Link("/J", At("alias"), At("real"));
        MoveStepHandler near = Handler(false), far = Handler(true);
        Assert.Contains("link", near.Refuse(Step(near, At(@"alias\a"), At(@"real\c"), false)));
        Assert.Contains("link", near.Refuse(Step(near, At(@"holder\b"), At(@"alias\b"), false)));
        Assert.Contains("link", near.Refuse(Step(near, At("alias"), At("other"), false)));

        // Inside a folder a link moves along on the same drive, but it is not copied to another one.
        Link("/J", At(@"holder\inner"), At("real"));
        Directory.CreateDirectory(At("to"));
        Assert.Null(near.Refuse(Step(near, At("holder"), At(@"to\holder"), false)));
        Assert.Contains("links", far.Refuse(Step(far, At("holder"), At(@"to\holder"), true)));
        Directory.Delete(At(@"holder\inner"));
    }

    [Fact]
    public void A_changed_drive_or_a_missing_folder_is_noticed()
    {
        string from = Write("a", 5);
        Assert.Contains("is not there", Handler(false).Refuse(Step(Handler(false), from, At(@"gone\a"), false)));
        Directory.CreateDirectory(At("to"));
        Assert.Contains("drives changed", Handler(false).Refuse(Step(Handler(false), from, At(@"to\a"), true)));
    }

    [Fact]
    public void A_short_name_does_not_hide_a_protected_folder()
    {
        string secret = Path.GetDirectoryName(Write(@"A long protected folder\x", 1))!;
        string from = Write("a", 1);
        string real = SystemLens.Windows.Native.Kernel32.RealPath(secret);
        Assert.EndsWith("A long protected folder", real);
        string shortName = Path.Combine(Root, "ALONGP~1");
        if (!Directory.Exists(shortName))
        {
            return; // Short names are switched off on this drive.
        }

        var handler = new MoveStepHandler(new PathGuard([real], []), () => [], (_, _) => false);
        Assert.Contains("belongs to Windows", handler.Refuse(Step(handler, from, Path.Combine(shortName, "a"), false)));
        Assert.Null(handler.Refuse(Step(handler, from, Path.Combine(Root, "b"), false)));
    }

    [Fact]
    public void Real_guard_protects_app_data_and_reads_real_app_folders()
    {
        PathGuard guard = MoveStepHandler.CreateGuard();
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.NotNull(guard.Check(Path.Combine(profile, "AppData", "Local", "SomeApp", "data.db")));
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.NotNull(guard.Check(documents));
        Assert.Null(guard.Check(Path.Combine(documents, "letter.docx")));
        Assert.All(SystemLens.Windows.Machine.InstalledAppsReader.ReadFolders(), a => Assert.NotEmpty(a.Folder));
    }

    [Fact]
    public void Rounding_explains_a_later_time_but_not_a_change()
    {
        const long unit = 2 * TimeSpan.TicksPerSecond;
        static string Seen(string name, long bytes, long ticks) => new MoveStepHandler.Item([new(name, bytes, ticks), new("b", 1, unit)], [""], "").Version;
        var item = new MoveStepHandler.Item([new("a", 5, unit + 1), new("b", 1, unit)], [""], "");
        var info = new MoveStepHandler.RestoreInfo("f", "t", item.Version, [item.RoundedVersion(unit, up: true), item.RoundedVersion(unit, up: false)]);
        Assert.All(new[] { Seen("a", 5, unit + 1), Seen("a", 5, 2 * unit), Seen("a", 5, unit) }, v => Assert.True(info.Fits(v)));
        Assert.All(new[] { Seen("a", 5, 3 * unit), Seen("a", 5, 0), Seen("a", 5, unit + 2), Seen("a", 6, 2 * unit), Seen("c", 5, 2 * unit) }, v => Assert.False(info.Fits(v)));
    }

    /// <summary>
    /// After a crash only what was saved before the move is there. Real drives round the times of the files, and undo must
    /// recognise them all the same, but not a file that somebody changed.
    /// </summary>
    [DisposableMachineTheory]
    [InlineData("fs=fat32 unit=512", "FAT32", 2.0)]
    [InlineData("fs=exfat", "exFAT", 0.01)]
    public void Undo_works_after_a_crash_on_a_drive_that_rounds_times(string format, string fileSystem, double unit)
    {
        using var disk = new DiskImage(Root, format, 100);
        Assert.Equal(fileSystem, SystemLens.Windows.Native.Kernel32.FileSystemOf(disk.Root));
        var handler = new MoveStepHandler(Nothing, () => []);
        var written = new DateTime(2025, 3, 4, 5, 6, 0, DateTimeKind.Utc);
        double[] seconds = [0, 0.001, 0.15, 0.996, 1, 1.0000001, 1.5, 1.999, 2, 3.7654321];
        for (int i = 0; i < seconds.Length; i++)
        {
            File.SetLastWriteTimeUtc(Write(@$"Trip\deep\{i}", 10 + i), written.AddTicks((long)(seconds[i] * TimeSpan.TicksPerSecond)));
        }

        MoveStep step = Step(handler, At("Trip"), disk.Root + "Trip", true);
        string prepared = handler.Prepare(step)!;
        StepOutcome outcome = handler.Execute(step, new Listener(), default);
        Assert.NotEqual(prepared, outcome.RestoreData);
        string arrived = disk.Root + @"Trip\deep\";
        double[] off = [.. seconds.Select((s, i) => (File.GetLastWriteTimeUtc(arrived + i) - written).TotalSeconds - s)];
        Assert.All(off, o => Assert.InRange(o, -unit, unit));
        Assert.Contains(off, o => o != 0);

        // A real change stays noticed, even of the same size and by one step of the clock.
        DateTime time = File.GetLastWriteTimeUtc(arrived + "3");
        File.SetLastWriteTimeUtc(arrived + "3", time.AddSeconds(2));
        Assert.Contains("changed since", Assert.Throws<IOException>(() => handler.Restore(step, prepared, new Listener(), default)).Message);
        Assert.True(File.Exists(arrived + "3"));
        File.SetLastWriteTimeUtc(arrived + "3", time);

        handler.Restore(step, prepared, new Listener(), default);
        Assert.Equal(seconds.Length, Directory.GetFiles(At(@"Trip\deep")).Length);
        Assert.False(Path.Exists(disk.Root + "Trip"));
        handler.Restore(step, prepared, new Listener(), default); // Cut off once more, right after the undo.
        Assert.Equal(seconds.Length, Directory.GetFiles(At(@"Trip\deep")).Length);
    }

    /// <summary>A real second drive: a 64 MB exFAT disk image, which rounds times and cannot hold alternate streams.</summary>
    [DisposableMachineFact]
    public void Moving_to_a_real_other_drive_and_back()
    {
        using var disk = new DiskImage(Root, "fs=exfat");
        var handler = new MoveStepHandler(Nothing, () => []);
        string drive = disk.Root;
        Assert.True(handler.IsOtherDrive(Root, drive));
        Assert.False(handler.KeepsDetails(drive));
        Assert.InRange(handler.FreeBytes(drive), 1, 64 << 20);
        Write(@"Trip\deep\a.bin", 2_500_000);
        Write(@"Trip\b.txt", 11);
        var plans = new PlanFactory([handler]);

        // Too large for the drive.
        string big = Write("big.bin", 70_000_000);
        Assert.Contains("only", Assert.Single(plans.Move(drive, [new MoveRequest(big, false, 70_000_000)]).LeftOut).Reason);

        MoveStep step = Assert.IsType<MoveStep>(Assert.Single(plans.Move(drive, [new MoveRequest(At("Trip"), true, 2_500_011)]).Plan.Steps));
        Assert.True(step.Copies);
        StepOutcome outcome = handler.Execute(step, new Listener(), default);
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)), outcome.Note);
        Assert.False(Directory.Exists(At("Trip")));
        Assert.Equal(2_500_000, new FileInfo(drive + @"Trip\deep\a.bin").Length);
        Assert.Empty(Directory.EnumerateDirectories(drive, "SystemLens*"));

        handler.Restore(step, outcome.RestoreData!, new Listener(), default);
        Assert.Equal((2_500_000L, 11L), (new FileInfo(At(@"Trip\deep\a.bin")).Length, new FileInfo(At(@"Trip\b.txt")).Length));
        Assert.False(Directory.Exists(drive + "Trip"));
    }
}
