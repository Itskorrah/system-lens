using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

public sealed class AutomationTests : IDisposable
{
    private static readonly SettingsCatalog Catalog = SettingsCatalog.Load();
    private static readonly ProfileCatalog Profiles = ProfileCatalog.Load();
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
    private readonly ProfileTests.FakeWindows _windows = new();
    private readonly HistoryStore _store;
    private readonly ActionExecutor _executor;
    private readonly ProfileSwitch _switch;
    private readonly PlanFactory _plans;
    private Automation _automation;
    private bool _game;
    private bool? _battery = false;

    public AutomationTests()
    {
        _store = new HistoryStore(Path.Combine(_folder, "h.db"));
        IStepHandler[] handlers = [new SettingStepHandler(_windows, Catalog)];
        _executor = new ActionExecutor(handlers, _store);
        _plans = new PlanFactory(handlers);
        _switch = new ProfileSwitch(_store, _executor, Catalog, _windows);
        _automation = Create();
    }

    public void Dispose()
    {
        _executor.Dispose();
        _store.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Automation Create() => new(_store, _switch, _plans, Catalog, _windows, Profiles);

    private static AutomationRule Rule(string profile, Occasion when) => new(when.ToString(), profile, when, null, null, null, true, AutomationRule.AgreementOf(Profiles.Find(profile)!));

    private async Task Look(int times = Automation.LooksBeforeSwitching)
    {
        for (int i = 0; i < times; i++)
        {
            await _automation.LookAsync(new AutomationFacts(_battery, _game, _ => false, new TimeOnly(12, 0)), default);
        }
    }

    [Fact]
    public async Task A_rule_switches_on_and_puts_everything_back()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game)]);
        _game = true;
        await Look(1);
        Assert.Null(_switch.Read()); // One look can be a program that only came by.
        await Look(1);
        Assert.Equal("quiet", _switch.Read()?.Id);
        _game = false;
        await Look();
        Assert.Null(_switch.Read());
        Assert.Equal(2, _store.AutomationEvents(10).Count);
    }

    [Fact]
    public async Task The_first_rule_that_holds_wins_and_the_next_takes_over()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game), Rule("battery", Occasion.Battery)]);
        (_game, _battery) = (true, true);
        await Look();
        Assert.Equal("quiet", _switch.Read()?.Id);
        await Look(6);
        Assert.Equal("quiet", _switch.Read()?.Id);
        _game = false;
        await Look();
        Assert.Equal("battery", _switch.Read()?.Id);
    }

    [Fact]
    public async Task What_the_user_ended_stays_off_until_the_occasion_is_over()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game)]);
        _game = true;
        await Look();
        await _switch.EndAsync(_switch.Read()!.Run, null, default);
        await Look(5);
        Assert.Null(_switch.Read());
        _game = false;
        await Look();
        _game = true;
        await Look();
        Assert.NotNull(_switch.Read());
    }

    [Fact]
    public async Task A_profile_switched_on_by_hand_is_left_alone()
    {
        Profile work = Profiles.Find("work")!;
        ActionPlan plan = _plans.SwitchOn(work, [.. ProfileItemState.Of(work, Catalog, _windows).Where(i => i.Status == ProfileItemStatus.Offered)], null).Plan;
        await _switch.SwitchOnAsync(work, plan.Approve(plan.Fingerprint), null, default);
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game)]);
        _game = true;
        await Look(5);
        Assert.Equal("work", _switch.Read()?.Id);
    }

    [Fact]
    public async Task After_a_crash_the_next_start_ends_what_no_longer_holds()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game)]);
        _game = true;
        await Look();
        _automation = Create();
        _game = false;
        await Look();
        Assert.Null(_switch.Read());
    }

    [Fact]
    public async Task A_profile_that_changed_since_the_yes_does_not_start()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game) with { Agreed = "something-else=1" }]);
        _game = true;
        await Look(4);
        Assert.Null(_switch.Read());
    }

    [Fact]
    public async Task Deleting_the_rule_ends_its_profile()
    {
        new AutomationRules(_store).Save([Rule("quiet", Occasion.Game)]);
        _game = true;
        await Look();
        new AutomationRules(_store).Save([]);
        await Look();
        Assert.Null(_switch.Read());
    }

    [Theory]
    [InlineData(22, 6, 23, true)]
    [InlineData(22, 6, 5, true)]
    [InlineData(22, 6, 12, false)]
    [InlineData(9, 17, 12, true)]
    [InlineData(9, 17, 17, false)]
    public void A_time_can_go_over_midnight(int from, int until, int now, bool holds) =>
        Assert.Equal(holds, new AutomationRule("t", "quiet", Occasion.Time, null, new(from, 0), new(until, 0), true, "").Holds(new(null, false, _ => false, new(now, 0))));

    [Theory]
    [InlineData("code.exe", true)]
    [InlineData(@"C:\x\code.exe", false)]
    [InlineData("code.exe /run", false)]
    [InlineData("code", false)]
    [InlineData(null, false)]
    public void A_program_is_only_a_file_name(string? name, bool isOne) => Assert.Equal(isOne, AutomationRule.IsProgram(name));

    [Fact]
    public void Own_profiles_hold_only_settings_of_the_account()
    {
        var own = new OwnProfiles(_store);
        Assert.NotEmpty(OwnProfiles.Eligible(Catalog));
        Assert.All(OwnProfiles.Eligible(Catalog), s => Assert.Equal(SettingScope.User, s.Scope));
        Assert.NotNull(own.Save(new OwnProfile("own-1", " ", [new("game-mode", 1)])));
        Assert.NotNull(own.Save(new OwnProfile("own-1", "Mine", [])));
        Assert.Null(own.Save(new OwnProfile("own-1", "Mine", [new("game-mode", 1), new("no-such-setting", 1)])));
        Assert.NotNull(own.Save(new OwnProfile("own-2", "mine", [new("game-mode", 1)])));
        ProfileItem item = Assert.Single(Assert.Single(own.Read()).ToProfile(Catalog).Items);
        Assert.Equal("game-mode", item.Setting);
        own.Delete("own-1");
        Assert.Empty(own.Read());
    }
}
