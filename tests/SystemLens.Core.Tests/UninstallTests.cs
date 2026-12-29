using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Tests;

public sealed class UninstallTests : IDisposable
{
    private const string Unknown = "Maker.Player_abcdefghjkmnp";
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly FakeDesktop _desktop = new();
    private readonly PreinstalledTests.FakePackages _packages = new();
    private readonly UninstallStepHandler _handler;
    private readonly ActionExecutor _executor;

    public UninstallTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _handler = new UninstallStepHandler(_desktop, _packages, PreinstalledCatalog.Load());
        _executor = new ActionExecutor([_handler], _store);
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static InstalledApp App(string? entry, AppKind kind = AppKind.Desktop, bool system = false) => new("x", "Tool", "Maker", "1.0", null, null, kind, null, system) { Entry = entry };

    private ProposedPlan Plan(InstalledApp app) => new PlanFactory([_handler]).Uninstall(app);

    private async Task<StepResult> Run(ActionPlan plan) => (await _executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;

    [Fact]
    public async Task A_desktop_app_goes_and_the_record_survives()
    {
        ActionPlan plan = Plan(App(@"machine\Tool")).Plan;
        Assert.Equal("Version 1.0", plan.Steps[0].Before.Description);
        StepResult result = await Run(plan);
        Assert.Equal((StepStatus.Succeeded, false), (result.Status, result.CanRestore));
        Assert.Equal(plan.Steps[0], _store.Recent(1)[0].Plan.Steps[0]);
        Assert.Contains("not installed", Assert.Single(Plan(App(@"machine\Tool")).LeftOut).Reason);
    }

    [Fact]
    public async Task Another_version_than_the_reviewed_one_is_left_alone()
    {
        ActionPlan plan = Plan(App(@"machine\Tool")).Plan;
        _desktop.App = _desktop.App! with { Version = "2.0" };
        Assert.Equal(StepStatus.SkippedChanged, (await Run(plan)).Status);
        Assert.NotNull(_desktop.App);
    }

    [Fact]
    public async Task An_app_that_stays_is_not_called_uninstalled()
    {
        _desktop.Stays = true;
        StepResult result = await Run(Plan(App(@"machine\Tool")).Plan);
        Assert.Equal(StepStatus.Unverified, result.Status);
        Assert.Contains("still be open", result.Message);
    }

    [Fact]
    public void What_cannot_be_uninstalled_has_a_reason()
    {
        Assert.Contains("part of Windows", Assert.Single(Plan(App(@"machine\Tool", system: true)).LeftOut).Reason);
        Assert.Contains("does not say", Assert.Single(Plan(App(null)).LeftOut).Reason);
        _desktop.App = _desktop.App! with { Obstacle = "No." };
        Assert.Equal("No.", Assert.Single(Plan(App(@"machine\Tool")).LeftOut).Reason);
    }

    [Fact]
    public async Task A_Store_app_that_SystemLens_does_not_know_may_go_but_what_Windows_needs_stays()
    {
        _packages.Add(Unknown);
        Assert.Equal(StepStatus.Succeeded, (await Run(Plan(App(Unknown, AppKind.Store)).Plan)).Status);
        Assert.Null(_packages.Find(Unknown));

        _packages.Add(Unknown, p => p with { NeededBy = ["Other"] });
        Assert.Contains("needed by Other", Assert.Single(Plan(App(Unknown, AppKind.Store)).LeftOut).Reason);
        _packages.Add(Unknown + "1", p => p with { Kind = StorePackageKind.WindowsPart });
        Assert.Contains("part of Windows", Assert.Single(Plan(App(Unknown + "1", AppKind.Store)).LeftOut).Reason);
        _packages.Add("Microsoft.WindowsStore_8wekyb3d8bbwe");
        Assert.Empty(Plan(App("Microsoft.WindowsStore_8wekyb3d8bbwe", AppKind.Store)).Plan.Steps);
    }

    [Fact]
    public async Task Several_apps_go_one_after_another_and_one_that_stays_does_not_stop_the_others()
    {
        const string Known = "Microsoft.WindowsCalculator_8wekyb3d8bbwe";
        _packages.Add(Unknown);
        _packages.Add(Known);
        _desktop.Stays = true;
        var catalog = PreinstalledCatalog.Load();
        var remove = new RemoveAppStepHandler(_packages, catalog);
        ProposedPlan proposed = new PlanFactory([_handler, remove]).Uninstall(
            [App(@"machine\Tool"), App(null), App(Unknown, AppKind.Store), App(Known, AppKind.Store)], a => a.Entry == Known ? catalog.Find(Known) : null);
        Assert.Equal([typeof(UninstallStep), typeof(UninstallStep), typeof(RemoveAppStep)], proposed.Plan.Steps.Select(s => s.GetType()));
        Assert.Equal(("Uninstall 3 apps", Reversibility.Conditional), (proposed.Plan.Title, proposed.Plan.Reversibility));
        Assert.Single(proposed.LeftOut);
        using var executor = new ActionExecutor([_handler, remove], _store);
        ActionRun run = await executor.RunAsync(proposed.Plan.Approve(proposed.Plan.Fingerprint), null, default);
        Assert.Equal([StepStatus.Unverified, StepStatus.Succeeded, StepStatus.Succeeded], run.Steps.Select(s => s.Result.Status));
        Assert.Equal([false, false, true], run.Steps.Select(s => s.Result.CanRestore));
    }

    private sealed class FakeDesktop : IDesktopApps
    {
        public DesktopApp? App { get; set; } = new("Tool", "1.0", null);
        public bool Stays { get; set; }

        public DesktopApp? Find(string entry) => entry == @"machine\Tool" ? App : null;

        public string? Uninstall(string entry, IProgress<string> activity, CancellationToken cancellation)
        {
            App = Stays ? App : null;
            return Stays ? "Its uninstaller may still be open." : null;
        }
    }
}
