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
        _source.Versions["done"] = "2.0";
        _source.Versions["moved"] = "1.5";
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
            _source.Versions["a"] = "2.0";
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

    private static AppOffer Offer(string id) => new(id, id, "P", "2.0");

    [Fact]
    public void Installing_leaves_out_what_is_there_does_not_fit_or_needs_an_agreement()
    {
        ProposedPlan plan = new PlanFactory([new InstallStepHandler(_source)]).Install(
            [Offer("new") with { AsksForAdmin = true }, Offer("NEW"), Offer("a"), Offer("agree2") with { NeedsAgreement = true, AsksForAdmin = true }, Offer("arm") with { FitsThisPc = false }]);
        Assert.Equal(["new (new)"], plan.Plan.Steps.Select(s => s.Target));
        Assert.Equal(["a", "agree2", "arm"], plan.LeftOut.Select(l => l.Target));
        Assert.True(plan.Plan is { RequiresAdmin: true, UsesInternet: true, Reversibility: Reversibility.None });
    }

    [Fact]
    public async Task An_app_is_installed_once_in_the_reviewed_version_and_never_over_an_existing_one()
    {
        var handler = new InstallStepHandler(_source);
        using var executor = new ActionExecutor([handler], _store);
        ActionPlan plan = new PlanFactory([handler]).Install([Offer("new"), Offer("raced")]).Plan;
        _source.Versions["raced"] = "1.9"; // Someone installed it between the review and the confirmation.
        ActionRun run = await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);
        Assert.Equal([StepStatus.Succeeded, StepStatus.SkippedChanged], run.Steps.Select(s => s.Result.Status));
        Assert.Equal([("new", "2.0")], _source.Requests);
        Assert.Equal("1.9", _source.Versions["raced"]);
        Assert.False(run.CanRestore);
        Assert.IsType<InstallStep>(_store.Recent(1)[0].Plan.Steps[0]);
    }

    [Fact]
    public async Task An_installer_that_brings_another_version_is_reported_as_it_is()
    {
        var handler = new InstallStepHandler(_source);
        using var executor = new ActionExecutor([handler], _store);
        _source.Brings = "3.0";
        ActionPlan plan = new PlanFactory([handler]).Install([Offer("new")]).Plan;
        StepResult result = (await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;
        Assert.Equal(StepStatus.Unverified, result.Status);
        Assert.Contains("3.0", result.Message);
    }

    [Theory]
    [InlineData("vscode", "Microsoft.VisualStudioCode")]
    [InlineData("7zip", "7zip.7zip")]
    [InlineData("git", "Git.Git")]
    [InlineData("browser", "Known.WebBrowser")]
    [InlineData("valve", "Valve.Steam")]
    public void The_app_that_was_meant_comes_first(string words, string expected)
    {
        FoundApp[] apps =
        [
            new("Zed.Browser", "Zed", null),
            new("Tools.VSCodeHelper", "VSCode Helper", null),
            new("Microsoft.VisualStudioCode", "Microsoft Visual Studio Code", null) { IsKnownAsTyped = words == "vscode" },
            new("GitHub.Desktop", "GitHub Desktop", null),
            new("Other.GitThing", "Git Thing", null),
            new("Git.Git", "Git", null),
            new("Fork.7zip", "7-Zip fork", null),
            new("7zip.7zip", "7-Zip", null),
            new("Known.WebBrowser", "Browser", null),
            new("Valve.Steam", "Steam", null),
        ];
        Assert.Equal(expected, AppSearch.Rank(words, apps)[0].PackageId);
        Assert.Equal(apps.Length, AppSearch.Rank(words, apps).Count);
    }

    private sealed class Sync(Action<StepRecord> report) : IProgress<StepRecord>
    {
        public void Report(StepRecord value) => report(value);
    }

    private sealed class FakeSource : IAppSource
    {
        public Dictionary<string, string> Versions { get; } = new() { ["a"] = "1.0", ["b"] = "1.0", ["agree"] = "1.0" };
        public List<(string, string)> Requests { get; } = [];
        public Action? OnInstall { get; set; }
        public bool Ignore { get; set; }
        public string? Note { get; set; }
        public UpdateCheck Check(CancellationToken cancellation) => throw new InvalidOperationException("Nothing here may look online.");
        public IReadOnlyList<InstalledPackage> Installed(CancellationToken cancellation) => throw new InvalidOperationException("Nothing here may look online.");
        public string? Brings { get; set; }
        public AppSearch Find(string words, CancellationToken cancellation) => throw new InvalidOperationException("Nothing here may look online.");
        public AppOffer Describe(string packageId, CancellationToken cancellation) => throw new InvalidOperationException("Nothing here may look online.");
        public string? InstalledVersion(string packageId) => Versions.GetValueOrDefault(packageId);

        public string? Install(string packageId, string version, IProgress<string> activity, CancellationToken cancellation)
        {
            Requests.Add((packageId, version));
            Versions.Add(packageId, Brings ?? version);
            return Note;
        }

        public string? Update(string packageId, string version, IProgress<string> activity, CancellationToken cancellation)
        {
            Requests.Add((packageId, version));
            activity.Report("Downloading");
            OnInstall?.Invoke();
            Versions[packageId] = Ignore ? Versions[packageId] : version;
            return Note;
        }
    }
}
