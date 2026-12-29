using SystemLens.Core.Actions;
using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;

namespace SystemLens.Core.Tests;

/// <summary>Windows features, repairs and name servers.</summary>
public class ToolsTests
{
    private static readonly FeatureCatalog Features = FeatureCatalog.Load();
    private static readonly NameServerCatalog Names = NameServerCatalog.Load();

    private sealed class Windows : IWindowsFeatures
    {
        public Dictionary<string, PartState> Parts { get; } = Features.Features.SelectMany(f => f.Parts).ToDictionary(p => p, _ => PartState.Off);
        public List<string> Done { get; } = [];
        public string? Fails { get; set; }
        public bool Restarts { get; set; }
        public bool HasAdminRights { get; set; } = true;

        public IReadOnlyDictionary<string, PartState> Read(IReadOnlyCollection<string> parts) => Parts;

        public bool Switch(string part, bool on, IProgress<string> activity)
        {
            if (part == Fails)
            {
                throw new InvalidOperationException("No files.");
            }

            Done.Add((on ? "+" : "-") + part);
            Parts[part] = Restarts ? on ? PartState.OnAfterRestart : PartState.OffAfterRestart : on ? PartState.On : PartState.Off;
            return Restarts;
        }
    }

    private sealed class Servers : INameServers
    {
        public NameServerSetup? Stored { get; set; } = new("192.0.2.1 192.0.2.2", "");
        public bool? Works { get; set; } = true;
        public bool HasAdminRights { get; set; } = true;
        public bool IsManaged { get; set; }
        public bool HasRules => false;
        public NameServerSetup? Read(string adapterId) => Stored;
        public void Write(string adapterId, NameServerSetup setup) => Stored = setup;
        public bool? Answers(string adapterId, NameServerSetup servers, CancellationToken cancellation) => Works;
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

    private static async Task<ActionRun> Run(IStepHandler handler, ProposedPlan plan, bool undo = false)
    {
        using var executor = new ActionExecutor([handler], new Journal());
        ActionRun run = await executor.RunAsync(plan.Plan.Approve(plan.Plan.Fingerprint), null, TestContext.Current.CancellationToken);
        return undo ? await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken) : run;
    }

    [Fact]
    public void Features_and_servers_are_described_and_every_part_that_can_be_changed_is_spelled_out()
    {
        Assert.Equal(["wsl", "hyper-v", "sandbox", "net-framework-3", "media-player", "direct-play", "nfs"], Features.Features.Select(f => f.Id));
        Assert.All(Features.Features, f =>
        {
            Assert.All([f.Name, f.What, f.Downside, f.Off], Assert.NotEmpty);
            Assert.StartsWith("https://", f.More, StringComparison.Ordinal);
        });
        Assert.Equal(["ClientForNFS-Infrastructure", "Containers-DisposableClientVM", "DirectPlay", "LegacyComponents", "MediaPlayback", "Microsoft-Hyper-V", "Microsoft-Hyper-V-All", "Microsoft-Hyper-V-Hypervisor", "Microsoft-Hyper-V-Management-Clients", "Microsoft-Hyper-V-Management-PowerShell",
            "Microsoft-Hyper-V-Services", "Microsoft-Hyper-V-Tools-All", "Microsoft-Windows-Subsystem-Linux", "NFS-Administration", "NetFx3", "ServicesForNFS-ClientOnly", "VirtualMachinePlatform", "WindowsMediaPlayer"], Features.Features.SelectMany(f => f.Parts).Order(StringComparer.Ordinal));
        Assert.Equal(["automatic", "google", "cloudflare", "quad9", "opendns", "adguard"], Names.Choices.Select(c => c.Id));
        Assert.All(Names.Choices, c =>
        {
            Assert.NotNull(NameServerSetup.Parse(c.Setup.Token)); // Nothing but addresses, each of its own kind.
            Assert.Equal(c.Id == NameServerChoice.Automatic ? 0 : 2, c.V4.Count);
            Assert.Equal(c.V4.Count, c.V6.Count);
            Assert.All([c.What, c.Sees, c.Blocks], Assert.NotEmpty);
        });
        Assert.All(RepairInfo.All, r => Assert.All([r.Name, r.When, r.Does, r.Undo, r.Otherwise, .. r.Loses], Assert.NotEmpty));
        Assert.Equal(Enum.GetValues<RepairKind>(), RepairInfo.All.Select(r => r.Kind));
    }

    [Theory]
    [InlineData("On,On", FeatureStatus.On)]
    [InlineData("Off,Off", FeatureStatus.Off)]
    [InlineData("On,Off", FeatureStatus.Partly)]
    [InlineData("On,OnAfterRestart", FeatureStatus.OnAfterRestart)]
    [InlineData("OffAfterRestart,Off", FeatureStatus.OffAfterRestart)]
    [InlineData("On,Missing", FeatureStatus.On)]
    [InlineData("Missing,Off", FeatureStatus.NotHere)]
    [InlineData("On,Unknown", FeatureStatus.Unknown)]
    public void The_state_of_a_feature_comes_from_its_parts(string parts, FeatureStatus status)
    {
        WindowsFeature feature = Features.Find("wsl")!;
        PartState[] states = [.. parts.Split(',').Select(Enum.Parse<PartState>)];
        Assert.Equal(status, FeatureState.Of(feature, feature.Parts.Zip(states).ToDictionary(p => p.First, p => p.Second)).Status);
        Assert.Equal(FeatureStatus.Unknown, FeatureState.Of(feature, null).Status); // No answer is not the same as off.
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Turning_a_feature_on_and_back_changes_exactly_the_same_parts(bool restarts)
    {
        var windows = new Windows { Restarts = restarts };
        windows.Parts["VirtualMachinePlatform"] = PartState.On; // Another program needs it, so undo must leave it.
        var handler = new FeatureStepHandler(windows, Features);
        ProposedPlan plan = new PlanFactory([handler]).SwitchFeature(Features.Find("wsl")!, true);
        Assert.True(plan.Plan is { RequiresAdmin: true, RequiresRestart: true });
        ActionRun run = await Run(handler, plan);
        Assert.Equal(StepStatus.Succeeded, run.Steps[0].Result.Status);
        Assert.Equal(restarts, run.Steps[0].Result.Message.Contains("Restart Windows", StringComparison.Ordinal));
        using var executor = new ActionExecutor([handler], new Journal());
        await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
        Assert.Equal(["+Microsoft-Windows-Subsystem-Linux", "-Microsoft-Windows-Subsystem-Linux"], windows.Done);
        Assert.Equal(PartState.On, windows.Parts["VirtualMachinePlatform"]);
    }

    [Fact]
    public async Task A_feature_that_fails_halfway_says_so_and_can_be_put_back()
    {
        var windows = new Windows { Fails = "WindowsMediaPlayer" };
        var handler = new FeatureStepHandler(windows, Features);
        var plans = new PlanFactory([handler]);
        ActionRun run = await Run(handler, plans.SwitchFeature(Features.Find("media-player")!, true), undo: true);
        Assert.Equal(StepStatus.Restored, run.Steps[0].Result.Status);
        Assert.Equal(["+MediaPlayback", "-MediaPlayback"], windows.Done);

        windows.HasAdminRights = false;
        Assert.Equal(FeatureStepHandler.NeedsRights, Assert.Single(plans.SwitchFeature(Features.Find("wsl")!, true).LeftOut).Reason);
        windows.Parts.Remove("Containers-DisposableClientVM");
        Assert.Contains("Pro, Enterprise", Assert.Single(plans.SwitchFeature(Features.Find("sandbox")!, true).LeftOut).Reason, StringComparison.Ordinal);
    }

    private sealed class Counting : IRepair
    {
        private int _saves;
        public string? Used { get; private set; }
        public RepairKind Kind => RepairKind.WindowsUpdate;
        public StepState Look() => new(Used ?? "before", "");
        public bool IsDone(StepState before, StepState now) => now != before;
        public string? WhyNot() => null;
        public string? Save() => (++_saves).ToString(System.Globalization.CultureInfo.InvariantCulture);
        public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation) => new(Used = saved);
        public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation) => Used = null;
    }

    [Fact]
    public async Task A_repair_uses_exactly_what_was_written_down_for_undo()
    {
        var repair = new Counting();
        var handler = new RepairStepHandler([repair]);
        ActionRun run = await Run(handler, new PlanFactory([handler]).Repair(RepairKind.WindowsUpdate));
        Assert.Equal(StepStatus.Succeeded, run.Steps[0].Result.Status);
        Assert.Equal("1", repair.Used); // Asked once, so a crash in the middle leaves the right record.
    }

    private static readonly ConnectionFacts Facts = new() { Links = [Link("wifi", LinkKind.WiFi), Link("vpn", LinkKind.Vpn)] };

    private static NetworkLink Link(string id, LinkKind kind) => new() { Id = id, Name = id, Adapter = id, Kind = kind, IsUp = true };

    private static ProposedPlan Choose(NameServerStepHandler handler, string choice) => new PlanFactory([handler]).ChooseNameServers(Facts.Links![0], Names.Find(choice)!, Facts, false);

    [Fact]
    public async Task Name_servers_change_and_come_back_exactly_as_they_were_written()
    {
        var servers = new Servers();
        var handler = new NameServerStepHandler(servers, Names);
        ProposedPlan plan = Choose(handler, "quad9");
        Assert.Contains(plan.Plan.SideEffects, s => s.StartsWith("A VPN is connected", StringComparison.Ordinal));
        ActionRun run = await Run(handler, plan);
        Assert.Equal(StepStatus.Succeeded, run.Steps[0].Result.Status);
        Assert.Equal("9.9.9.9,149.112.112.112|2620:fe::fe,2620:fe::9", servers.Stored!.Token);
        Assert.Empty(Choose(handler, "quad9").Plan.Steps);

        using var executor = new ActionExecutor([handler], new Journal());
        servers.Stored = new NameServerSetup("8.8.8.8", "");
        ActionRun kept = await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
        Assert.Contains("changed after SystemLens", kept.Steps[0].Result.Message, StringComparison.Ordinal);
        servers.Stored = Names.Find("quad9")!.Setup;
        await executor.RestoreAsync(run, null, TestContext.Current.CancellationToken);
        Assert.Equal("192.0.2.1 192.0.2.2|", servers.Stored.Token);
    }

    [Fact]
    public async Task Servers_that_do_not_answer_are_taken_back_at_once()
    {
        var servers = new Servers { Works = false };
        var handler = new NameServerStepHandler(servers, Names);
        ActionRun run = await Run(handler, Choose(handler, "google"));
        Assert.Equal(StepStatus.Failed, run.Steps[0].Result.Status);
        Assert.Equal("192.0.2.1 192.0.2.2|", servers.Stored!.Token);

        servers.Works = null;
        run = await Run(handler, Choose(handler, "google"));
        Assert.Contains("could not look up a name", run.Steps[0].Result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Name_servers_that_something_else_decides_are_left_alone()
    {
        var servers = new Servers();
        var handler = new NameServerStepHandler(servers, Names);
        string Reason() => Assert.Single(Choose(handler, "google").LeftOut).Reason;
        servers.HasAdminRights = false;
        Assert.Equal(NameServerStepHandler.NeedsRights, Reason());
        servers.HasAdminRights = true;
        servers.Stored = new("", "") { HasOwnForWiFi = true };
        Assert.Contains("this Wi-Fi network", Reason(), StringComparison.Ordinal);
        servers.Stored = new("", "") { IsEncrypted = true };
        Assert.Contains("encrypted", Reason(), StringComparison.Ordinal);
        servers.Stored = new("not an address", "");
        Assert.Contains("does not understand", Reason(), StringComparison.Ordinal);
        servers.Stored = null;
        Assert.Contains("no longer has", Reason(), StringComparison.Ordinal);
        servers.IsManaged = true;
        Assert.Equal(NameServerStepHandler.Managed, Reason());
        Assert.Null(NameServerSetup.Parse("8.8.8.8 & calc|")); // A changed record cannot bring in anything but addresses.
        Assert.Null(NameServerSetup.Parse("2620:fe::fe|"));
    }
}
