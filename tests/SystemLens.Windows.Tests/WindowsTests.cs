using System.Diagnostics;
using System.Net.NetworkInformation;
using SystemLens.Core.Actions;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Storage;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>
/// Tests that change real system state run only where that state is thrown away afterwards. CI sets the
/// variable on its virtual machines. Never set it on a computer someone uses.
/// </summary>
public sealed class DisposableMachineFactAttribute : FactAttribute
{
    public DisposableMachineFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? file = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int line = -1)
        : base(file, line)
    {
        if (Environment.GetEnvironmentVariable("SYSTEMLENS_DISPOSABLE_MACHINE") != "1")
        {
            Skip = "Changes real system state. Runs only on disposable machines.";
        }
    }
}

public sealed class DisposableMachineTheoryAttribute : TheoryAttribute
{
    public DisposableMachineTheoryAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? file = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int line = -1)
        : base(file, line) => Skip = new DisposableMachineFactAttribute().Skip;
}

public abstract class FixtureFolder : IDisposable
{
    protected string Root { get; } = Directory.CreateTempSubdirectory("systemlens-test-").FullName;

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        foreach (string link in Directory.GetDirectories(Root).Where(d => new DirectoryInfo(d).LinkTarget is not null))
        {
            Directory.Delete(link);
        }

        Directory.Delete(Root, recursive: true);
    }

    protected string Write(string name, int bytes)
    {
        string path = Path.Combine(Root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    protected static void Link(string kind, string link, string target)
    {
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", kind, link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    protected ScanResult Scan() => new StorageScanner(new WindowsDirectoryReader()).Scan(Root, null, CancellationToken.None);
}

public sealed class DirectoryReaderTests : FixtureFolder
{
    [Fact]
    public void Folders_deeper_than_260_characters_are_counted()
    {
        string name = string.Join('\\', Enumerable.Repeat(new string('d', 60), 6));
        string file = Write(name + @"\deep.bin", 200_000);
        Assert.True(file.Length > 300);
        Assert.Equal(200_000, Scan().Root.LogicalBytes);
    }

    [Fact]
    public void Real_hard_links_and_junctions_are_handled_without_admin_rights()
    {
        string file = Write(@"data\original.bin", 300_000);
        Link("/H", Path.Combine(Root, "second-name.bin"), file);
        Link("/J", Path.Combine(Root, "junction"), Path.Combine(Root, "data"));

        ScanResult scan = Scan();
        Assert.Equal(1, scan.ExtraHardLinks);
        Assert.Equal(2, scan.Root.FileCount);
        Assert.InRange(scan.Root.AllocatedBytes, 300_000, 320_000);
        Assert.Equal(DirectoryStatus.LinkNotFollowed, scan.Root.Directories.Single(d => d.Name == "junction").Status);
    }

    [Fact]
    public void Listing_agrees_with_dotnet_for_many_files_and_awkward_names()
    {
        for (int i = 0; i < 1500; i++)
        {
            Write($"many\\file with a fairly long name number {i:0000}.dat", i % 7);
        }

        Write("ünï cødé 日本語 🎮.txt", 5);
        Write(string.Join('\\', Enumerable.Repeat(new string('d', 60), 6)) + "\\deep.txt", 9);

        FileInfo[] expected = new DirectoryInfo(Root).GetFiles("*", SearchOption.AllDirectories);
        var actual = Scan().Root.SelfAndDescendants()
            .SelectMany(d => d.Files.Select(f => (Path: Path.Combine(d.FullPath, f.Name), f.LogicalBytes, f.LastWriteUtcTicks)));
        Assert.Equal(
            expected.Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc.Ticks)).Order(),
            actual.Order());
    }

    [Fact]
    public void Missing_folder_throws_an_io_error() =>
        Assert.ThrowsAny<IOException>(() => new WindowsDirectoryReader().Read(Path.Combine(Root, "nope"), []));
}

public class TelemetryTests
{
    [Fact]
    public void Readings_are_plausible_and_agree_with_dotnet()
    {
        using var source = new WindowsTelemetrySource();
        source.Read(includeProcesses: true);
        var burn = Stopwatch.StartNew();
        while (burn.ElapsedMilliseconds < 700)
        {
        }

        SystemSample sample = source.Read(includeProcesses: true);
        Assert.InRange(sample.CpuPercent!.Value, 0.1, 100);
        Assert.InRange(sample.Memory.InUsePercent, 1, 100);
        Assert.True(sample.Memory.CommitLimitBytes >= sample.Memory.TotalBytes);

        using Process self = Process.GetCurrentProcess();
        ProcessReading me = sample.Processes.Single(p => p.Id == self.Id);
        Assert.Equal(self.ProcessName + ".exe", me.Name, ignoreCase: true);
        Assert.InRange(me.CpuPercent, 40.0 / Environment.ProcessorCount, 100);
        Assert.InRange(me.CommitBytes, self.PrivateMemorySize64 / 2, self.PrivateMemorySize64 * 2);
        Assert.InRange((me.StartedAt!.Value - self.StartTime).TotalSeconds, -1, 1);
        Assert.InRange(sample.Processes.Where(p => p.Id != 0).Sum(p => p.CpuPercent), 0, 110);
        Assert.InRange(sample.Processes.Count, Process.GetProcesses().Length * 0.8, Process.GetProcesses().Length * 1.25);
    }

    [Fact]
    public void Network_totals_match_dotnet_for_the_same_adapters()
    {
        // Confirms the row offsets. The sum can only be one that some set of real adapters produces.
        long received = NetworkCounters.Read()!.Values.Sum(a => a.Received);
        long all = NetworkInterface.GetAllNetworkInterfaces().Sum(n => n.GetIPStatistics().BytesReceived);
        Assert.InRange(received, 0, all + 50_000_000);
    }

    [Theory]
    [InlineData("pid_1234_luid_0x0_0xD1F5_phys_0_eng_3_engtype_3D", true, 1234)]
    [InlineData("pid_x_luid", false, 0)]
    [InlineData("_Total", false, 0)]
    [InlineData("pid_12", false, 0)]
    public void Gpu_instance_names(string name, bool ok, int process)
    {
        Assert.Equal(ok, CounterQuery.TryParseInstance(name, out int id, out _));
        Assert.Equal(process, id);
    }
}

public class MachineTests
{
    [Fact]
    public void Profile_reads_on_this_machine()
    {
        MachineProfile profile = MachineProfileReader.Read();
        Assert.StartsWith("Windows", profile.OperatingSystem.Name);
        Assert.True(profile.OperatingSystem.Build >= 17763);
        Assert.Equal(Environment.ProcessorCount, profile.Processor!.LogicalProcessors);
        Assert.Contains(profile.Volumes, v => v.IsSystem && v.TotalBytes > v.FreeBytes);
    }

    [Fact]
    public void Lists_read_without_throwing()
    {
        Assert.NotNull(StartupReader.Read(new RegistryStartupApprovals()));
        Assert.NotEmpty(InstalledAppsReader.Read());
        _ = StabilityReader.Read(TimeSpan.FromDays(30));
        _ = MachineProfileReader.IsRestartPending();
    }
}

public class NetworkRateTests
{
    [Fact]
    public void An_adapter_that_reconnects_does_not_count_its_whole_history_as_traffic()
    {
        var before = new Dictionary<ulong, (long, long)> { [1] = (1000, 500) };
        var now = new Dictionary<ulong, (long, long)> { [1] = (3000, 700), [2] = (5_000_000_000, 9_000_000) };
        Assert.Equal((1000.0, 100.0), SystemLens.Windows.Telemetry.NetworkCounters.Rate(before, now, 2));
    }
}

public sealed class RecycleTests : FixtureFolder
{
    private static readonly IProgress<string> Silent = new Progress<string>();
    private readonly RecycleStepHandler _handler = new(RecycleStepHandler.CreateGuard(), () => []);

    private static RecycleStep Step(string path) => new(path, Directory.Exists(path), 0) { Before = RecycleStepHandler.Observe(path) };

    [Fact]
    public void Observed_state_changes_with_any_edit_inside_a_folder()
    {
        Write(@"f\a", 10);
        string before = RecycleStepHandler.Observe(Path.Combine(Root, "f")).Token;
        Write(@"f\sub\b", 0);
        Assert.NotEqual(before, RecycleStepHandler.Observe(Path.Combine(Root, "f")).Token);
    }

    [Fact]
    public void Swapping_one_file_for_another_of_the_same_size_counts_as_a_change()
    {
        string newest = Write(@"f\newest", 10);
        string old = Write(@"f\old", 10);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-9));
        File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);
        string before = RecycleStepHandler.Observe(Path.Combine(Root, "f")).Token;
        File.Move(old, Path.Combine(Root, @"f\thesis"));
        Assert.NotEqual(before, RecycleStepHandler.Observe(Path.Combine(Root, "f")).Token);
    }

    [Fact]
    public void A_kept_copy_behind_a_junction_is_refused()
    {
        string extra = Write(@"real\a", 5);
        Link("/J", Path.Combine(Root, "alias"), Path.Combine(Root, "real"));
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[5]));
        Assert.Contains("link", _handler.Refuse(Step(extra) with { KeptCopyPath = Path.Combine(Root, @"alias\a"), ContentSha256 = hash }));
    }

    [Fact]
    public void An_installed_app_and_what_belongs_to_it_are_refused()
    {
        string program = Write(@"tools\Painter\painter.exe", 5);
        string other = Write(@"tools\notes.txt", 5);
        string app = Path.GetDirectoryName(program)!;
        var handler = new RecycleStepHandler(new PathGuard([], []), () => [new AppFolder("Painter", app)]);
        foreach (string path in new[] { program, app, Path.GetDirectoryName(app)! })
        {
            Assert.Contains("Painter is installed here", handler.Refuse(Step(path)));
        }

        Assert.Null(handler.Refuse(Step(other)));
    }

    [Fact]
    public void Undo_of_something_already_put_back_succeeds()
    {
        string file = Write("back", 5);
        _handler.Restore(Step(file), System.Text.Json.JsonSerializer.Serialize(new RecycleStepHandler.RestoreInfo(file, @"C:\$Recycle.Bin\S-1-5-0\$Rgone")), Silent, default);
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void Undo_refuses_when_the_item_at_the_old_place_is_a_different_one()
    {
        string file = Write("other", 5);
        RecycleStep step = Step(file);
        File.WriteAllText(file, "written since");
        string data = System.Text.Json.JsonSerializer.Serialize(new RecycleStepHandler.RestoreInfo(file, @"C:\$Recycle.Bin\S-1-5-0\$Rgone"));
        Assert.Throws<IOException>(() => _handler.Restore(step, data, Silent, default));
        Assert.Equal("written since", File.ReadAllText(file));
    }

    [Theory]
    [InlineData(0x80270027, "using")]
    [InlineData(0x80270021, "not allow")]
    [InlineData(0x80279999, "80279999")]
    public void Shell_errors_are_not_read_as_unrelated_windows_errors(uint code, string expected) =>
        Assert.Contains(expected, SystemLens.Windows.Native.Shell32.Describe(unchecked((int)code)));

    [Fact]
    public void Folders_a_profile_depends_on_cannot_be_moved()
    {
        PathGuard guard = RecycleStepHandler.CreateGuard();
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string shared = Environment.GetEnvironmentVariable("PUBLIC")!;
        foreach (string path in new[] { profile, Path.Combine(profile, "Downloads"), Path.Combine(profile, "AppData", "LocalLow"), Path.Combine(profile, "AppData", "Roaming", "Microsoft"), shared, Path.Combine(shared, "Documents") })
        {
            Assert.NotNull(guard.Check(path));
        }

        Assert.Null(guard.Check(Path.Combine(profile, "Downloads", "setup.exe")));
    }

    [Fact]
    public void A_path_through_a_junction_is_refused()
    {
        Write(@"real\a", 1);
        Link("/J", Path.Combine(Root, "alias"), Path.Combine(Root, "real"));
        Assert.Null(_handler.Refuse(Step(Path.Combine(Root, @"real\a"))));
        Assert.Contains("link", _handler.Refuse(Step(Path.Combine(Root, @"alias\a"))));
    }

    [Fact]
    public void A_duplicate_is_refused_once_the_kept_copy_changes()
    {
        string keep = Write("keep", 5);
        string extra = Write("extra", 5);
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(new byte[5]));
        RecycleStep step = Step(extra) with { KeptCopyPath = keep, ContentSha256 = hash };
        Assert.Null(_handler.Refuse(step));
        Assert.NotNull(_handler.Refuse(step with { KeptCopyPath = extra }));
        File.WriteAllText(keep, "other");
        Assert.NotNull(_handler.Refuse(step));
        File.Delete(keep);
        Assert.NotNull(_handler.Refuse(step));
    }

    [Theory]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\$RABC123.txt", true)]
    [InlineData(@"C:\Users\me\file.txt", false)]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\$IABC123.txt", false)]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\..\$Rx", false)]
    [InlineData(@"C:\$Recycle.Bin\S-1-5-21-1\$R..", false)]
    [InlineData(@"\\server\$Recycle.Bin\S-1-5\$Rx", false)]
    public void Only_recycle_bin_items_are_accepted_for_restore(string path, bool ok) => Assert.Equal(ok, RecycleStepHandler.IsRecycledItem(path));

    [Fact]
    public void Restore_data_for_another_file_is_rejected()
    {
        string file = Write("a", 1);
        Assert.Throws<IOException>(() => _handler.Restore(Step(file), """{"OriginalPath":"C:\\x","RecycledPath":"C:\\$Recycle.Bin\\S-1-5\\$Rx"}""", Silent, default));
    }

    [DisposableMachineFact]
    public void A_file_and_a_folder_go_to_the_bin_and_come_back()
    {
        string file = Write("page.htm", 10);
        string companion = Write(@"page_files\img.png", 10);
        string folder = Path.GetDirectoryName(Write(@"folder\sub\x.bin", 5000))!;
        foreach (string path in new[] { file, Path.GetDirectoryName(folder)! })
        {
            RecycleStep step = Step(path);
            string data = _handler.Execute(step, Silent, default).RestoreData!;
            Assert.False(Path.Exists(path));
            Assert.True(File.Exists(companion), "Recycling page.htm must not take page_files with it.");

            _handler.Restore(step, data, Silent, default);
            Assert.Equal(step.Before, RecycleStepHandler.Observe(path));

            // A second undo finds the item already back and changes nothing.
            _handler.Restore(step, data, Silent, default);
            Assert.Equal(step.Before, RecycleStepHandler.Observe(path));
        }
    }

    [DisposableMachineFact]
    public void Undo_never_replaces_something_new_at_the_old_place()
    {
        string file = Write("report", 10);
        RecycleStep step = Step(file);
        string data = _handler.Execute(step, Silent, default).RestoreData!;
        File.WriteAllText(file, "written since");
        Assert.Throws<IOException>(() => _handler.Restore(step, data, Silent, default));
        Assert.Equal("written since", File.ReadAllText(file));

        // The recycled item is still there, so undo works once the place is free.
        File.Delete(file);
        _handler.Restore(step, data, Silent, default);
        Assert.Equal(step.Before, RecycleStepHandler.Observe(file));
    }

    [DisposableMachineFact]
    public void A_file_in_use_fails_cleanly()
    {
        string file = Write("locked", 10);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.ThrowsAny<Exception>(() => _handler.Execute(Step(file), Silent, default));
        }

        Assert.True(File.Exists(file));
    }
}

public class StartupHandlerTests
{
    private static readonly IProgress<string> Silent = new Progress<string>();
    private static readonly byte[] Original = Convert.FromHexString("010000000102030405060708");

    private static StartupStep Step(bool enable, string token) => new("App", StartupSource.UserRegistry, enable) { Command = "app.exe", Before = new StepState(token, "") };

    [Fact]
    public void Turning_on_and_restoring_puts_back_the_exact_bytes()
    {
        var approvals = new FakeApprovals { Value = Original };
        var handler = new StartupStepHandler(approvals);
        StartupStep step = Step(true, Convert.ToHexString(Original));

        string data = handler.Execute(step, Silent, default).RestoreData!;
        Assert.True(handler.IsSatisfied(step, handler.Observe(step)));
        handler.Restore(step, data, Silent, default);
        Assert.Equal(Original, approvals.Value);
    }

    [Fact]
    public void An_entry_without_a_record_returns_to_having_none()
    {
        var approvals = new FakeApprovals();
        var handler = new StartupStepHandler(approvals);
        StartupStep step = Step(false, "none");
        string data = handler.Execute(step, Silent, default).RestoreData!;
        Assert.False(StartupApproval.IsEnabled(approvals.Value));
        handler.Restore(step, data, Silent, default);
        Assert.Null(approvals.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_undo_needs_is_known_before_the_change(bool hadRecord)
    {
        var approvals = new FakeApprovals { Value = hadRecord ? Original : null };
        var handler = new StartupStepHandler(approvals);
        StartupStep step = Step(hadRecord, hadRecord ? Convert.ToHexString(Original) : "none");
        step = step with { Before = handler.Observe(step) };
        string prepared = handler.Prepare(step)!;
        handler.Restore(step, prepared, Silent, default); // Cut off just before the change: there is nothing to put back.
        Assert.Equal(hadRecord ? Original : null, approvals.Value);
        Assert.Equal(prepared, handler.Execute(step, Silent, default).RestoreData);
        handler.Restore(step, prepared, Silent, default);
        Assert.Equal(hadRecord ? Original : null, approvals.Value);
    }

    [Fact]
    public void Restore_refuses_when_someone_else_changed_it_since()
    {
        var approvals = new FakeApprovals();
        var handler = new StartupStepHandler(approvals);
        StartupStep step = Step(false, "none");
        string data = handler.Execute(step, Silent, default).RestoreData!;
        approvals.Value = StartupApproval.Enabled();
        Assert.Throws<InvalidOperationException>(() => handler.Restore(step, data, Silent, default));
        approvals.Exists = false;
        Assert.Throws<InvalidOperationException>(() => handler.Restore(step, data, Silent, default));
    }

    [Fact]
    public void An_entry_that_now_runs_something_else_is_a_change_and_is_refused()
    {
        var approvals = new FakeApprovals();
        var handler = new StartupStepHandler(approvals);
        StartupStep step = Step(true, "none");
        string before = handler.Observe(step).Token;
        Assert.Null(handler.Refuse(step));
        approvals.Command = "other.exe";
        Assert.NotEqual(before, handler.Observe(step).Token);
        Assert.NotNull(handler.Refuse(step));
    }

    [Fact]
    public void Entries_for_all_users_are_refused() =>
        Assert.NotNull(new StartupStepHandler(new FakeApprovals()).Refuse(new StartupStep("x", StartupSource.MachineRegistry, false) { Command = "", Before = new StepState("", "") }));

    [DisposableMachineFact]
    public void The_real_registry_round_trips()
    {
        const string run = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string name = "SystemLensTestEntry";
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(run);
        const string command = @"C:\Windows\System32\cmd.exe /c exit";
        key.SetValue(name, command);
        try
        {
            var approvals = new RegistryStartupApprovals();
            var handler = new StartupStepHandler(approvals);
            var step = new StartupStep(name, StartupSource.UserRegistry, false) { Command = command, Before = new StepState("none", "On") };
            Assert.Equal("none|" + command, handler.Observe(step).Token);
            Assert.Null(handler.Refuse(step));
            string data = handler.Execute(step, Silent, default).RestoreData!;
            Assert.False(StartupReader.Read(approvals).Single(e => e.Name == name).IsEnabled);
            handler.Restore(step, data, Silent, default);
            Assert.Null(approvals.Read(StartupSource.UserRegistry, name));
        }
        finally
        {
            key.DeleteValue(name);
        }
    }

    private sealed class FakeApprovals : IStartupApprovals
    {
        public byte[]? Value { get; set; }
        public bool Exists { get; set; } = true;
        public byte[]? Read(StartupSource source, string name) => Value;
        public void Write(StartupSource source, string name, byte[]? value) => Value = value;
        public string Command { get; set; } = "app.exe";
        public StartupTarget? Find(StartupSource source, string name) => Exists ? new StartupTarget(Command, Command) : null;
    }
}
