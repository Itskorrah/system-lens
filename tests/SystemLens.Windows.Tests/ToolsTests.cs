using System.Net;
using System.Net.NetworkInformation;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;
using SystemLens.Core.Services;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Apps;
using SystemLens.Windows.Connection;
using SystemLens.Windows.Repair;

namespace SystemLens.Windows.Tests;

/// <summary>These tests interrupt the network and keep the machine busy, so they run by themselves.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WholeMachine
{
    public const string Name = "Whole machine";
}

/// <summary>Windows features, repairs and name servers. Everything that changes something runs only on disposable machines.</summary>
[Collection(WholeMachine.Name)]
public class ToolsTests
{
    private static readonly FeatureCatalog Features = FeatureCatalog.Load();
    private static readonly NameServerCatalog Choices = NameServerCatalog.Load();
    private readonly NameServers _names = new();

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

    private static async Task<ActionRun> Run(ActionExecutor executor, ProposedPlan plan)
    {
        Assert.Empty(plan.LeftOut);
        ActionRun run = await executor.RunAsync(plan.Plan.Approve(plan.Plan.Fingerprint), null, TestContext.Current.CancellationToken);
        TestContext.Current.TestOutputHelper!.WriteLine($"{plan.Plan.Title}: {run.Steps[0].Result.Status}, {run.Steps[0].Result.Message}");
        Assert.True(run.Steps[0].Result.Status == StepStatus.Succeeded, run.Steps[0].Result.Message);
        return run;
    }

    private static async Task Undo(ActionExecutor executor, ActionRun run)
    {
        ActionRun back = await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
        Assert.True(back.Steps[0].Result.Status == StepStatus.Restored, back.Steps[0].Result.Message);
    }

    [Fact]
    public void Features_are_read_without_rights()
    {
        Dictionary<string, PartState> all = WindowsFeatures.FromList();
        Assert.True(all.Count > 20);
        Assert.Contains("NetFx3", all.Keys);
        Assert.DoesNotContain(PartState.OnAfterRestart, all.Values);
    }

    [Fact]
    public void Name_servers_are_read_for_every_adapter_and_an_unknown_one_is_gone()
    {
        NameServerSetup[] read = [.. NetworkInterface.GetAllNetworkInterfaces().Where(a => a.NetworkInterfaceType != NetworkInterfaceType.Loopback).Select(a => _names.Read(a.Id)).OfType<NameServerSetup>()];
        Assert.NotEmpty(read);
        Assert.All(read, r => Assert.NotNull(NameServerSetup.Parse(r.Token)));
        Assert.Null(_names.Read(Guid.NewGuid().ToString("B")));
    }

    [Fact]
    public void A_question_is_written_as_the_standard_says_and_only_its_own_answer_counts()
    {
        byte[] question = NameServers.Question(0x1234, "a.example");
        Assert.Equal([0x12, 0x34, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1, (byte)'a', 7, .. "example"u8, 0, 0, 1, 0, 1], question);
        byte[] answer = [.. question];
        (answer[2], answer[7]) = (0x81, 1);
        Assert.True(NameServers.IsAnswer(answer, 0x1234));
        Assert.False(NameServers.IsAnswer(answer, 0x1235));
        answer[3] = 3; // The server says that the name does not exist.
        Assert.False(NameServers.IsAnswer(answer, 0x1234));
        Assert.False(NameServers.IsAnswer(question, 0x1234));
    }

    [Theory]
    [InlineData("""{"Adapters":[{"Id":"{0A0A0A0A-0000-0000-0000-000000000001}","Name":"x","Addresses":["192.0.2.5"],"Masks":["255.255.255.0"],"Gateways":[],"Costs":[],"Names":"|"}],"Proxy":3}""", true)]
    [InlineData("""{"Adapters":[{"Id":"x' OR 1=1","Name":"x","Addresses":[],"Masks":[],"Gateways":[],"Costs":[],"Names":"|"}],"Proxy":3}""", false)]
    [InlineData("""{"Adapters":[{"Id":"{0A0A0A0A-0000-0000-0000-000000000001}","Name":"x","Addresses":["calc"],"Masks":["255.255.255.0"],"Gateways":[],"Costs":[],"Names":"|"}],"Proxy":3}""", false)]
    [InlineData("""{"Adapters":null}""", false)]
    [InlineData("{}", false)]
    [InlineData("nothing", false)]
    public void A_record_of_the_network_holds_nothing_but_addresses(string saved, bool isGood) => Assert.Equal(isGood, NetworkRepair.Parse(saved) is not null);

    private sealed class NoServices : IServiceControl
    {
        public bool MayChange => true;
        public IReadOnlyList<ServiceEntry> Read() => [];
        public ServiceEntry? Read(string name) => null;
        public void Start(string name) => throw new InvalidOperationException();
        public void Stop(string name) => throw new InvalidOperationException();
    }

    [Fact]
    public void Update_folders_are_put_aside_and_come_back_and_a_folder_in_use_changes_nothing()
    {
        string windows = Directory.CreateTempSubdirectory("systemlens-update-").FullName;
        try
        {
            string store = Path.Combine(windows, @"SoftwareDistribution\DataStore"), download = Path.Combine(windows, @"SoftwareDistribution\Download");
            string file = Path.Combine(store, "list");
            Directory.CreateDirectory(store);
            Directory.CreateDirectory(download);
            Directory.CreateDirectory(Path.Combine(windows, @"System32\catroot2"));
            File.WriteAllText(file, "old");
            var repair = new UpdateRepair(new NoServices(), windows, () => true);
            var quiet = new Progress<string>();
            StepState before = repair.Look();
            string saved = "20260102030405";

            using (File.Open(Path.Combine(download, "busy"), FileMode.Create, FileAccess.Write, FileShare.None))
            {
                Assert.Throws<InvalidOperationException>(() => repair.Run(saved, quiet, CancellationToken.None));
                Assert.Equal("old", File.ReadAllText(file));
                Assert.Equal(before, repair.Look());
            }

            StepOutcome outcome = repair.Run(saved, quiet, CancellationToken.None);
            Assert.True(repair.IsDone(before, repair.Look()));
            Directory.CreateDirectory(store);
            File.WriteAllText(file, "new");
            Assert.Throws<InvalidOperationException>(() => repair.PutBack(@"..\..\other", quiet, CancellationToken.None));
            if (repair.WhyNot() is null) // This PC may be waiting for a restart itself.
            {
                repair.PutBack(outcome.RestoreData!, quiet, CancellationToken.None);
                Assert.Equal("old", File.ReadAllText(file));
                Assert.Equal(before, repair.Look());
                Assert.Empty(Directory.EnumerateDirectories(windows, "*before-reset*", SearchOption.AllDirectories));
            }
        }
        finally
        {
            Directory.Delete(windows, true);
        }
    }

    /// <summary>Like Windows Update right after a reset: it starts, takes no orders at first, and then runs.</summary>
    private sealed class StartingService : IServiceControl
    {
        private int _looks;
        private bool _stopped;
        public bool MayChange => true;
        public IReadOnlyList<ServiceEntry> Read() => [];
        public ServiceEntry? Read(string name) => name != "wuauserv" ? null
            : _stopped ? new ServiceEntry(name, name, ServiceState.Stopped, 0, false)
            : ++_looks < 4 ? new ServiceEntry(name, name, ServiceState.Starting, 1, false) : new ServiceEntry(name, name, ServiceState.Running, 1, true);
        public void Start(string name) => _stopped = false;
        public void Stop(string name) => _stopped = _looks >= 4 ? true : throw new System.ComponentModel.Win32Exception(1061);
    }

    [Fact]
    public void A_service_that_is_still_starting_is_stopped_once_it_runs()
    {
        string windows = Directory.CreateTempSubdirectory("systemlens-update-").FullName;
        try
        {
            string download = Path.Combine(windows, @"SoftwareDistribution\Download");
            Directory.CreateDirectory(download);
            Directory.CreateDirectory(Path.Combine(windows, "System32"));
            _ = new UpdateRepair(new StartingService(), windows, () => true).Run("20260102030405", new Progress<string>(), CancellationToken.None);
            Assert.True(Directory.Exists(download + ".before-reset-20260102030405"));
        }
        finally
        {
            Directory.Delete(windows, true);
        }
    }

    private sealed class NoPackages : IStorePackages
    {
        public IReadOnlyList<StorePackage> Read() => [];
        public StorePackage? Find(string familyName) => null;
        public StoreVersion? Installed(string familyName) => null;
        public void Remove(string fullName, IProgress<string> activity) => throw new InvalidOperationException();
        public void PutBack(string familyName, IProgress<string> activity, bool closeFirst = false) => activity.Report("Setting up");
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(int.MaxValue, false)]
    public void WinGet_gets_a_moment_to_answer_and_silence_is_not_called_a_success(int silentFor, bool works)
    {
        int asked = 0;
        var repair = new WinGetRepair(new NoPackages(), () => _ = ++asked > silentFor ? 0 : throw new AppSourceException("No answer."), TimeSpan.FromSeconds(works ? 20 : 1));
        if (works)
        {
            Assert.Contains("answers", repair.Run(null, new Progress<string>(), CancellationToken.None).Note, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains("still does not answer. No answer.", Assert.Throws<InvalidOperationException>(() => repair.Run(null, new Progress<string>(), CancellationToken.None)).Message, StringComparison.Ordinal);
        }
    }

    [DisposableMachineFact]
    public async Task A_real_feature_goes_on_and_off()
    {
        var windows = new WindowsFeatures();
        Assert.True(windows.HasAdminRights);
        IReadOnlyList<FeatureState> all = Features.Look(windows);
        TestContext.Current.TestOutputHelper!.WriteLine(string.Join("; ", all.Select(f => f.Feature.Name + ": " + f.Text)));
        Assert.DoesNotContain(all, f => f.Status == FeatureStatus.Unknown);
        IStepHandler[] handlers = [new FeatureStepHandler(windows, Features)];
        using var executor = new ActionExecutor(handlers, new NoJournal());
        FeatureState feature = all.First(f => f.Feature.Id is "direct-play" or "nfs" && f.Status == FeatureStatus.Off);
        ActionRun run = await Run(executor, new PlanFactory(handlers).SwitchFeature(feature.Feature, true));
        Assert.Contains(Features.Look(windows).Single(f => f.Feature.Id == feature.Feature.Id).Status, new[] { FeatureStatus.On, FeatureStatus.OnAfterRestart });
        await Undo(executor, run);
        Assert.Contains(Features.Look(windows).Single(f => f.Feature.Id == feature.Feature.Id).Status, new[] { FeatureStatus.Off, FeatureStatus.OffAfterRestart });
    }

    [DisposableMachineFact]
    public async Task Real_name_servers_change_answer_and_come_back()
    {
        IStepHandler[] handlers = [new NameServerStepHandler(_names, Choices)];
        using var executor = new ActionExecutor(handlers, new NoJournal());
        ConnectionFacts facts = new ConnectionProbe().Read();
        NetworkLink link = facts.Way!;
        string before = _names.Read(link.Id)!.Token;
        ActionRun run = await Run(executor, new PlanFactory(handlers).ChooseNameServers(link, Choices.Find("cloudflare")!, facts, _names.HasRules));
        Assert.Equal(Choices.Find("cloudflare")!.Setup.Token, _names.Read(link.Id)!.Token);
        await Undo(executor, run);
        Assert.Equal(before, _names.Read(link.Id)!.Token);
        Assert.False(NameServers.Ask(IPAddress.Loopback, IPAddress.Loopback)); // Nobody answers there.
    }

    [DisposableMachineFact]
    public async Task The_real_network_is_reset_and_comes_back()
    {
        NetworkLink link = new ConnectionProbe().Read().Way!;
        var id = Guid.Parse(link.Id);
        NameServerSetup before = _names.Read(link.Id)!;
        _names.Write(link.Id, Choices.Find("google")!.Setup);
        uint proxy = Native.NameServerNative.ReadProxyFlags()!.Value;
        Native.NameServerNative.WriteProxyFlags(proxy | Native.NameServerNative.NamedProxy);
        try
        {
            var repair = new NetworkRepair(_names, a => a == id);
            StepState changed = repair.Look();
            Assert.Contains("own DNS servers", changed.Description, StringComparison.Ordinal);
            IStepHandler[] handlers = [new RepairStepHandler([repair])];
            using var executor = new ActionExecutor(handlers, new NoJournal());
            ActionRun run = await Run(executor, new PlanFactory(handlers).Repair(RepairKind.Network));
            Assert.Equal("Automatic already", repair.Look().Description);
            await Undo(executor, run);
            Assert.Equal(changed, repair.Look());
        }
        finally
        {
            _names.Write(link.Id, before);
            Native.NameServerNative.WriteProxyFlags(proxy);
        }
    }

    [DisposableMachineFact]
    public async Task Windows_update_is_reset_and_comes_back()
    {
        var repair = new UpdateRepair(new WindowsServices());
        if (repair.WhyNot() is { } reason)
        {
            Assert.Contains("restart", reason, StringComparison.Ordinal); // The machine was delivered in the middle of an update.
            Assert.Skip(reason);
        }

        IStepHandler[] handlers = [new RepairStepHandler([repair])];
        using var executor = new ActionExecutor(handlers, new NoJournal());
        StepState before = repair.Look();
        ActionRun run = await Run(executor, new PlanFactory(handlers).Repair(RepairKind.WindowsUpdate));
        Assert.NotEqual(before, repair.Look());
        await Undo(executor, run);
        Assert.Equal(before, repair.Look());
    }

    /// <summary>The full check takes longer than a test may, so this asks for the stored result only.</summary>
    [DisposableMachineFact]
    public void The_store_of_windows_files_says_how_it_is() => Assert.Contains(new FilesRepair().Look().Token, new[] { "Healthy", "damaged", "beyond" });

    [DisposableMachineFact]
    public async Task App_installer_is_set_up_again()
    {
        var packages = new StorePackages();
        if (packages.Installed("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe") is null)
        {
            Assert.Skip("This machine comes without App Installer.");
        }

        IStepHandler[] handlers = [new RepairStepHandler([new WinGetRepair(packages, WinGetSource.Ask)])];
        using var executor = new ActionExecutor(handlers, new NoJournal());
        ProposedPlan plan = new PlanFactory(handlers).Repair(RepairKind.WinGet);
        Exception? before = Record.Exception(WinGetSource.Ask); // It also starts WinGet, so that the repair finds it in use.
        TestContext.Current.TestOutputHelper!.WriteLine($"App Installer {packages.Installed("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe")}, before: {before?.ToString() ?? "answers"}");
        if (before is null)
        {
            await Run(executor, plan);
            return;
        }

        // The same version is set up again, so one that never worked may stay silent. Then the repair must say so.
        ActionRun run = await executor.RunAsync(plan.Plan.Approve(plan.Plan.Fingerprint), null, TestContext.Current.CancellationToken);
        StepResult result = run.Steps[0].Result;
        TestContext.Current.TestOutputHelper.WriteLine(result.Status + ": " + result.Message);
        Assert.True(Record.Exception(WinGetSource.Ask) is null ? result.Status == StepStatus.Succeeded : result.Status == StepStatus.Failed && result.Message.Contains("still does not answer", StringComparison.Ordinal), result.Message);
    }
}
