using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;

namespace SystemLens.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly FakeSource _source = new();
    private readonly UpdateStepHandler _handler;
    private readonly ActionExecutor _executor;

    public UpdateTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _handler = new UpdateStepHandler(_source);
        _executor = new ActionExecutor([_handler], _store);
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static AppUpdate App(string id, string from = "1.0", string to = "2.0") => new(id, id, "P", from, to);

    private ProposedPlan Plan(params AppUpdate[] updates) => new PlanFactory([_handler]).Update(updates);

    [Fact]
    public void The_plan_leaves_out_what_changed_or_needs_an_agreement()
    {
        _source.Installed["done"] = "2.0";
        _source.Installed["moved"] = "1.5";
        ProposedPlan plan = Plan(App("a"), App("done"), App("moved"), App("gone"), App("agree") with { NeedsAgreement = true }, App("b") with { AsksForAdmin = true });
        Assert.Equal(["a (a)", "b (b)"], plan.Plan.Steps.Select(s => s.Target));
        Assert.Equal(["done", "moved", "gone", "agree"], plan.LeftOut.Select(l => l.Target));
        Assert.True(plan.Plan is { RequiresAdmin: true, UsesInternet: true, Reversibility: Reversibility.None });
        Assert.False(Plan(App("a")).Plan.RequiresAdmin);
    }

    [Fact]
    public async Task Exactly_the_reviewed_version_is_installed_and_checked()
    {
        ActionPlan plan = Plan(App("a")).Plan;
        var seen = new List<string>();
        ActionRun run = await _executor.RunAsync(plan.Approve(plan.Fingerprint), new Sync(r => seen.Add(r.Result.Message)), default);
        Assert.Equal((RunStatus.Completed, "2.0"), (run.Status, run.Steps[0].Result.After!.Description));
        Assert.Equal([("a", "2.0")], _source.Requests);
        Assert.Equal(["Downloading", "Done and checked."], seen);
        Assert.False(run.CanRestore);
        Assert.IsType<UpdateStep>(_store.Recent(1)[0].Plan.Steps[0]);
    }

    [Fact]
    public async Task An_installer_that_reports_success_without_changing_the_version_is_not_a_success()
    {
        _source.Ignore = true;
        _source.Note = "Restart Windows to finish this update.";
        ActionPlan plan = Plan(App("a")).Plan;
        StepResult result = (await _executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;
        Assert.Equal(StepStatus.Unverified, result.Status);
        Assert.Contains("1.0", result.Message);
        Assert.Contains("Restart", result.Message);
    }

    [Fact]
    public async Task An_error_after_the_change_happened_is_not_reported_as_nothing_changed()
    {
        _source.OnInstall = () =>
        {
            _source.Installed["a"] = "2.0";
            throw new InvalidOperationException("The installer returned 1.");
        };
        ActionPlan plan = Plan(App("a")).Plan;
        ActionRun run = await _executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);
        Assert.Equal((RunStatus.Partial, StepStatus.Unverified), (run.Status, run.Steps[0].Result.Status));
        Assert.Contains("did change", run.Steps[0].Result.Message);
        Assert.Contains("returned 1", run.Steps[0].Result.Message);
    }

    [Fact]
    public async Task Stopping_during_the_download_changes_nothing_and_says_so()
    {
        using var stop = new CancellationTokenSource();
        _source.OnInstall = () =>
        {
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
        };
        ActionPlan plan = Plan(App("a"), App("b")).Plan;
        ActionRun run = await _executor.RunAsync(plan.Approve(plan.Fingerprint), null, stop.Token);
        Assert.Equal(RunStatus.Cancelled, run.Status);
        Assert.All(run.Steps, s => Assert.Equal(StepStatus.NotRun, s.Result.Status));
        Assert.Single(_source.Requests);
    }

    private sealed class Sync(Action<StepRecord> report) : IProgress<StepRecord>
    {
        public void Report(StepRecord value) => report(value);
    }

    private sealed class FakeSource : IAppUpdateSource
    {
        public Dictionary<string, string> Installed { get; } = new() { ["a"] = "1.0", ["b"] = "1.0", ["agree"] = "1.0" };
        public List<(string, string)> Requests { get; } = [];
        public Action? OnInstall { get; set; }
        public bool Ignore { get; set; }
        public string? Note { get; set; }
        public UpdateCheck Check(CancellationToken cancellation) => throw new InvalidOperationException("Nothing here may look online.");
        public string? InstalledVersion(string packageId) => Installed.GetValueOrDefault(packageId);

        public string? Install(string packageId, string version, IProgress<string> activity, CancellationToken cancellation)
        {
            Requests.Add((packageId, version));
            activity.Report("Downloading");
            OnInstall?.Invoke();
            Installed[packageId] = Ignore ? Installed[packageId] : version;
            return Note;
        }
    }
}
