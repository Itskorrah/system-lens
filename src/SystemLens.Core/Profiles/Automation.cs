using System.Globalization;
using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.History;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Profiles;

public enum Occasion { Game, App, Battery, Mains, Time }

/// <summary>Switches a profile on while something is the case, and ends it afterwards.</summary>
/// <param name="Program">The file name of a program, such as "code.exe". Only for <see cref="Occasion.App"/>.</param>
/// <param name="From">The start of a time of day. It can be later than <paramref name="Until"/>, which means over midnight.</param>
/// <param name="Agreed">What the user saw and agreed to. When the profile holds something else, the rule waits for a new yes.</param>
public sealed record AutomationRule(string Id, string ProfileId, Occasion When, string? Program, TimeOnly? From, TimeOnly? Until, bool IsOn, string Agreed)
{
    public bool Holds(AutomationFacts facts) => When switch
    {
        Occasion.Game => facts.IsGameRunning,
        Occasion.App => Program is { } program && facts.IsRunning(program),
        Occasion.Battery => facts.IsOnBattery == true,
        Occasion.Mains => facts.IsOnBattery == false,
        Occasion.Time => From is { } from && Until is { } until && facts.Now.IsBetween(from, until),
        _ => false,
    };

    public string Describe() => When switch
    {
        Occasion.Game => "While a game runs",
        Occasion.App => $"While {Program} runs",
        Occasion.Battery => "While the PC runs on battery",
        Occasion.Mains => "While the PC is plugged in",
        _ => string.Create(CultureInfo.CurrentCulture, $"From {From:t} to {Until:t}"),
    };

    /// <summary>Exactly the settings of the profile, so that a later change of it is noticed.</summary>
    public static string AgreementOf(Profile profile) => string.Join(";", profile.Items.OrderBy(i => i.Setting, StringComparer.Ordinal).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i.Setting}={i.Value}")));

    /// <summary>A file name and nothing else, so that a rule cannot name a place or a command.</summary>
    public static bool IsProgram(string? name) =>
        name is { Length: > 4 and <= 120 } && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.Any(char.IsControl);
}

/// <param name="IsOnBattery">Null when the PC has no battery or Windows did not say.</param>
public sealed record AutomationFacts(bool? IsOnBattery, bool IsGameRunning, Func<string, bool> IsRunning, TimeOnly Now);

public sealed record AutomationEvent(DateTimeOffset At, string Text, bool IsProblem);

/// <summary>Keeps the rules in the history file. Their order is their rank.</summary>
public sealed class AutomationRules(HistoryStore store)
{
    public const int Most = 20;
    private const string Setting = "automation.rules";

    public IReadOnlyList<AutomationRule> Read()
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<AutomationRule?[]>(store.GetSetting(Setting) ?? "[]") ?? []).OfType<AutomationRule>()
                .Where(r => r is { Id: not null, ProfileId: not null, Agreed: not null } && (r.When != Occasion.App || AutomationRule.IsProgram(r.Program)))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<AutomationRule> rules) => store.SetSetting(Setting, JsonSerializer.Serialize(rules.Take(Most)));
}

/// <summary>
/// Decides which profile should be on, and switches it. The first rule in the list that holds wins. A profile that the user switched
/// on by hand is never touched, and a profile that the user ended stays off until its occasion is over. What is on is written down
/// before the first change, so that a crash, a restart or a shutdown is settled at the next look.
/// </summary>
public sealed class Automation(HistoryStore store, ProfileSwitch profiles, PlanFactory plans, SettingsCatalog settings, IWindowsSettings windows, ProfileCatalog builtIn, TimeProvider? time = null)
{
    public static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(10);

    /// <summary>A short visit of a program, or a plug that is loose, should not switch settings to and fro.</summary>
    public const int LooksBeforeSwitching = 2;
    private const string OnSetting = "automation.on";
    private const string HeldSetting = "automation.held";
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly AutomationRules _rules = new(store);
    private (string? Rule, int Looks) _candidate;

    private sealed record Mine(string Rule, Guid Plan, string Name);

    public async Task LookAsync(AutomationFacts facts, CancellationToken cancellation)
    {
        IReadOnlyList<AutomationRule> rules = _rules.Read();
        Mine? mine = ReadMine();
        if (rules.Count == 0 && mine is null)
        {
            return;
        }

        ActiveProfile? active = profiles.Read();
        string? held = store.GetSetting(HeldSetting);
        if (mine is not null && active?.Run.Plan.Id != mine.Plan)
        {
            // The user ended it, or chose another one. Their choice stands until the occasion is over.
            store.RemoveSetting(OnSetting);
            store.SetSetting(HeldSetting, held = mine.Rule);
            Tell($"{mine.Name} was ended by hand. It does not come back until the next time.", false);
            mine = null;
        }

        if (held is not null && rules.FirstOrDefault(r => r.Id == held)?.Holds(facts) != true)
        {
            store.RemoveSetting(HeldSetting);
            held = null;
        }

        if (active is not null && mine is null)
        {
            _candidate = default;
            return; // Switched on by hand.
        }

        AutomationRule? winner = rules.FirstOrDefault(r => r.IsOn && r.Id != held && r.Holds(facts) && AgreedProfile(r) is not null);
        if (winner?.Id == mine?.Rule)
        {
            _candidate = default;
            return;
        }

        _candidate = _candidate.Rule == (winner?.Id ?? "") ? (_candidate.Rule, _candidate.Looks + 1) : (winner?.Id ?? "", 1);
        if (_candidate.Looks < LooksBeforeSwitching)
        {
            return;
        }

        _candidate = default;
        if (mine is not null && active is not null && !await EndAsync(mine, active, cancellation).ConfigureAwait(false))
        {
            return;
        }

        if (winner is not null)
        {
            await BeginAsync(winner, AgreedProfile(winner)!, cancellation).ConfigureAwait(false);
        }
    }

    /// <summary>Ends what automation switched on. For when the background part is closed.</summary>
    public async Task FinishAsync()
    {
        if (ReadMine() is { } mine && profiles.Read() is { } active && active.Run.Plan.Id == mine.Plan)
        {
            await EndAsync(mine, active, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>The profile of a rule, if it still is what the user agreed to.</summary>
    public Profile? AgreedProfile(AutomationRule rule) => Find(rule.ProfileId) is { } profile && AutomationRule.AgreementOf(profile) == rule.Agreed ? profile : null;

    public Profile? Find(string id) => builtIn.Find(id) ?? new OwnProfiles(store).Read().FirstOrDefault(p => p.Id == id)?.ToProfile(settings);

    private async Task BeginAsync(AutomationRule rule, Profile profile, CancellationToken cancellation)
    {
        ProfileItemState[] offered = [.. ProfileItemState.Of(profile, settings, windows).Where(i => i.Status == ProfileItemStatus.Offered && i.State.Setting.Scope == SettingScope.User)];
        ActionPlan plan = plans.SwitchOn(profile, offered, null).Plan;
        if (plan.Steps.Count == 0)
        {
            store.SetSetting(HeldSetting, rule.Id); // Everything is so already. Asking again every few seconds would not change that.
            Tell($"{rule.Describe()}, {profile.Name} had nothing to change.", false);
            return;
        }

        store.SetSetting(OnSetting, JsonSerializer.Serialize(new Mine(rule.Id, plan.Id, profile.Name)));
        try
        {
            ActionRun run = (await profiles.SwitchOnAsync(profile, plan.Approve(plan.Fingerprint), null, cancellation).ConfigureAwait(false)).Started;
            if (run.CanRestore)
            {
                Tell($"{profile.Name} switched on. {rule.Describe()}.", run.Status != RunStatus.Completed);
                return;
            }

            store.RemoveSetting(OnSetting);
            store.SetSetting(HeldSetting, rule.Id);
            Tell($"{profile.Name} could not switch on. " + (run.Steps.FirstOrDefault(s => s.Result.Status == StepStatus.Failed)?.Result.Message ?? ""), true);
        }
        catch (InvalidOperationException ex)
        {
            store.RemoveSetting(OnSetting);
            store.SetSetting(HeldSetting, rule.Id);
            Tell($"{profile.Name} could not switch on. {ex.Message}", true);
        }
    }

    private async Task<bool> EndAsync(Mine mine, ActiveProfile active, CancellationToken cancellation)
    {
        int newer = active.Items.Count(i => i.Status == ActiveItemStatus.Changed);
        ActionRun run = await profiles.EndAsync(active.Run, null, cancellation).ConfigureAwait(false);
        store.RemoveSetting(OnSetting);
        Tell(run.CanRestore ? $"{mine.Name} did not end completely. Open Profiles to finish it." : $"{mine.Name} ended, and the settings are as before." + (newer > 0 ? " What you changed in the meantime stayed." : ""), run.CanRestore);
        return !run.CanRestore;
    }

    private void Tell(string text, bool isProblem) => store.AddAutomationEvent(new AutomationEvent(_time.GetUtcNow(), text, isProblem));

    private Mine? ReadMine()
    {
        try
        {
            return store.GetSetting(OnSetting) is { } text ? JsonSerializer.Deserialize<Mine>(text) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
