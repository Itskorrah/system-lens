using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;

namespace SystemLens.Core.Tests;

public sealed class PreinstalledTests : IDisposable
{
    private const string Weather = "Microsoft.BingWeather_8wekyb3d8bbwe";
    private const string News = "Microsoft.BingNews_8wekyb3d8bbwe";
    private const string Store = "Microsoft.WindowsStore_8wekyb3d8bbwe";
    private const string Tips = "Microsoft.Getstarted_8wekyb3d8bbwe";

    private static readonly PreinstalledCatalog Catalog = PreinstalledCatalog.Load();
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly HistoryStore _store;
    private readonly FakePackages _packages = new();
    private readonly RemoveAppStepHandler _handler;
    private readonly ActionExecutor _executor;

    public PreinstalledTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        _handler = new RemoveAppStepHandler(_packages, Catalog);
        _executor = new ActionExecutor([_handler], _store);
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private ProposedPlan Plan(params string[] families) => new PlanFactory([_handler]).RemoveApps([.. families.Select(f => Catalog.Find(f)!)]);

    private Task<ActionRun> Run(ActionPlan plan) => _executor.RunAsync(plan.Approve(plan.Fingerprint), null, default);

    [Fact]
    public void Every_app_on_the_list_is_either_fully_explained_or_has_a_reason_to_stay()
    {
        Assert.All(Catalog.Apps, app =>
        {
            Assert.Matches("^[A-Za-z0-9.-]+_[a-z0-9]{13}$", app.FamilyName);
            Assert.False(string.IsNullOrWhiteSpace(app.Name) || string.IsNullOrWhiteSpace(app.Maker));
            bool offered = app is { What: not null, Without: not null, Data: not null } && KnownApp.IsStoreId(app.StoreId);
            Assert.True(offered ^ (app.Keep is not null) ^ app.Ended, app.Name);
            Assert.True(offered || app is { What: null, Without: null, Data: null, StoreId: null }, app.Name);
            Assert.Equal(offered, app.WhyKept is null);
            foreach (string text in new[] { app.What, app.Without, app.Data, app.Keep }.OfType<string>())
            {
                Assert.EndsWith(".", text);
                Assert.DoesNotMatch("(?i)bloat|junk|crap|useless|spyware|—", text);
            }
        });
        KnownApp[] offers = [.. Catalog.Apps.Where(a => a.WhyKept is null)];
        Assert.InRange(offers.Length, 25, 60);
        Assert.Equal(offers.Length, offers.DistinctBy(a => a.StoreId).Count());
        Assert.Equal(Catalog.Apps.Count, Catalog.Apps.DistinctBy(a => a.Name).Count());
    }

    /// <summary>Parts that removing would break something else for. The list may grow, but none of these may ever be offered.</summary>
    [Theory]
    [InlineData(Store)]
    [InlineData("Microsoft.DesktopAppInstaller_8wekyb3d8bbwe")]
    [InlineData("Microsoft.SecHealthUI_8wekyb3d8bbwe")]
    [InlineData("Microsoft.StorePurchaseApp_8wekyb3d8bbwe")]
    [InlineData("Microsoft.XboxIdentityProvider_8wekyb3d8bbwe")]
    [InlineData("Microsoft.GamingServices_8wekyb3d8bbwe")]
    [InlineData("Microsoft.YourPhone_8wekyb3d8bbwe")]
    [InlineData("Microsoft.Windows.Photos_8wekyb3d8bbwe")]
    [InlineData("Microsoft.WindowsNotepad_8wekyb3d8bbwe")]
    [InlineData("Microsoft.HEIFImageExtension_8wekyb3d8bbwe")]
    [InlineData(Tips)]
    public void What_others_need_or_the_store_no_longer_has_is_never_offered(string family)
    {
        _packages.Add(family);
        Assert.NotNull(PreinstalledCheck.WhyNot(_packages.Find(family)!, Catalog));
        ProposedPlan plan = Plan(family);
        Assert.Empty(plan.Plan.Steps);
        Assert.Single(plan.LeftOut);
    }

    [Fact]
    public void Each_app_is_offered_left_out_with_a_reason_or_counted()
    {
        _packages.Add(Weather);
        _packages.Add(News, p => p with { NeededBy = ["Reader", "Widgets"] });
        _packages.Add(Store);
        _packages.Add("Someone.Else_abcdefghjkmnp", p => p with { Name = "Another app" });
        _packages.Add("Shared_abcdefghjkmnp", p => p with { Kind = StorePackageKind.SharedPart });
        _packages.Add("Windows_cw5n1h2txyewy", p => p with { Kind = StorePackageKind.WindowsPart });
        PreinstalledCheck check = PreinstalledCheck.Of(_packages.Read(), Catalog);
        Assert.Equal("Weather", Assert.Single(check.Offered).Name);
        Assert.Equal(["Microsoft Store", "News", "Another app"], check.LeftOut.Select(a => a.Name));
        Assert.Contains("Reader, Widgets", check.LeftOut[1].Reason);
        Assert.Contains("does not know", check.LeftOut[2].Reason);
        Assert.Equal((1, 1), (check.WindowsParts, check.SharedParts));
    }

    [Theory]
    [InlineData(StorePackageKind.SharedPart, null)]
    [InlineData(StorePackageKind.WindowsPart, null)]
    [InlineData(StorePackageKind.App, "It is being updated.")]
    public void A_known_name_is_not_enough(StorePackageKind kind, string? problem)
    {
        _packages.Add(Weather, p => p with { Kind = kind, Problem = problem });
        Assert.Empty(Plan(Weather).Plan.Steps);
    }

    [Fact]
    public void The_review_says_what_stops_what_is_lost_and_how_to_get_it_back()
    {
        _packages.Add(Weather);
        _packages.Add(News);
        ActionPlan plan = Plan(Weather, News, Weather, Store).Plan;
        Assert.Equal(2, plan.Steps.Count);
        Assert.True(plan is { RequiresAdmin: false, UsesInternet: false, Reversibility: Reversibility.Conditional });
        KnownApp known = Catalog.Find(Weather)!;
        var step = (RemoveAppStep)plan.Steps[0];
        Assert.Equal((known.Without + " " + known.Data, "Microsoft"), (step.Consequence, step.Maker));
        Assert.Contains("does not bring that back", string.Join(' ', plan.SideEffects));
        Assert.Contains("add an app again by itself", string.Join(' ', plan.SideEffects));
        Assert.Contains("Microsoft Store", plan.HowToReverse);
        Assert.Equal(step, JsonSerializer.Deserialize<PlanStep>(JsonSerializer.Serialize<PlanStep>(step)));
    }

    [Fact]
    public async Task An_app_is_removed_checked_recorded_and_put_back()
    {
        _packages.Add(Weather);
        ActionRun run = await Run(Plan(Weather).Plan);
        Assert.Equal((RunStatus.Completed, "Not installed"), (run.Status, run.Steps[0].Result.After!.Description));
        Assert.Equal([Weather + "/1.0"], _packages.Removed);

        ActionRun recorded = Assert.Single(_store.Recent(5));
        Assert.True(recorded.CanRestore);
        StepResult back = (await _executor.RestoreAsync(recorded, null, default)).Steps[0].Result;
        Assert.Equal(StepStatus.Restored, back.Status);
        Assert.Contains("data are not", back.Message);
        Assert.NotNull(_packages.Find(Weather));
        Assert.False(_store.Recent(5)[0].CanRestore);
    }

    [Fact]
    public async Task Without_a_kept_copy_the_undo_says_so_and_can_be_tried_again()
    {
        _packages.Add(Weather);
        ActionRun run = await Run(Plan(Weather).Plan);
        _packages.KeepsCopies = false;
        ActionRun tried = await _executor.RestoreAsync(run, null, default);
        Assert.Contains("kept no copy", tried.Steps[0].Result.Message);
        Assert.True(tried.CanRestore);

        // The user gets it from the Store. The next undo finds it there and settles the record.
        _packages.Add(Weather);
        Assert.Equal(StepStatus.Restored, (await _executor.RestoreAsync(tried, null, default)).Steps[0].Result.Status);
    }

    [Fact]
    public async Task An_undo_that_brings_nothing_back_is_not_a_success()
    {
        _packages.Add(Weather);
        ActionRun run = await Run(Plan(Weather).Plan);
        _packages.IgnorePutBack = true;
        StepResult result = (await _executor.RestoreAsync(run, null, default)).Steps[0].Result;
        Assert.Equal(StepStatus.Succeeded, result.Status);
        Assert.Contains("Undo did not finish", result.Message);
    }

    [Fact]
    public async Task Nothing_happens_to_an_app_that_changed_or_became_needed_since_the_review()
    {
        _packages.Add(Weather);
        _packages.Add(News);
        ActionPlan plan = Plan(Weather, News).Plan;
        _packages.Add(Weather, p => p with { FullName = Weather + "/2.0", Version = "2.0" });
        _packages.Add(News, p => p with { NeededBy = ["Reader"] });
        ActionRun run = await Run(plan);
        Assert.All(run.Steps, s => Assert.Equal(StepStatus.SkippedChanged, s.Result.Status));
        Assert.Empty(_packages.Removed);
    }

    [Fact]
    public async Task A_plan_that_names_anything_else_is_refused_when_it_runs()
    {
        _packages.Add(Store);
        _packages.Add("Someone.Else_abcdefghjkmnp");
        PlanStep[] steps = [.. _packages.Read().Select(p => new RemoveAppStep(p.FamilyName, p.Name, "x", "x") { Before = new StepState(p.FullName, "x") })];
        ActionRun run = await Run(new PlanFactory([_handler]).RemoveApps([]).Plan with { Steps = steps });
        Assert.All(run.Steps, s => Assert.Equal(StepStatus.SkippedChanged, s.Result.Status));
        Assert.Empty(_packages.Removed);
    }

    internal sealed class FakePackages : IStorePackages
    {
        private readonly Dictionary<string, StorePackage> _here = [];

        public bool KeepsCopies { get; set; } = true;
        public bool IgnorePutBack { get; set; }
        public List<string> Removed { get; } = [];

        public void Add(string family, Func<StorePackage, StorePackage>? change = null)
        {
            var package = new StorePackage(family, family + "/1.0", family, "P", "1.0", StorePackageKind.App);
            _here[family] = change?.Invoke(package) ?? package;
        }

        public IReadOnlyList<StorePackage> Read() => [.. _here.Values];
        public StorePackage? Find(string familyName) => _here.GetValueOrDefault(familyName);
        public StoreVersion? Installed(string familyName) => Find(familyName) is { } p ? new StoreVersion(p.FullName, p.Version) : null;

        public void Remove(string fullName, IProgress<string> activity)
        {
            Removed.Add(fullName);
            _here.Remove(_here.Values.Single(p => p.FullName == fullName).FamilyName);
        }

        public void PutBack(string familyName, IProgress<string> activity, bool closeFirst = false)
        {
            if (!KeepsCopies)
            {
                throw new AppSourceException("Windows kept no copy of it.");
            }

            if (!IgnorePutBack)
            {
                Add(familyName);
            }
        }
    }
}
