using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Actions;

public sealed partial class PlanFactory
{
    /// <summary>Sets what was chosen back to how a snapshot, or the setup of another PC, has it. Everything else stays.</summary>
    /// <param name="from">Names the source in a sentence, such as "the snapshot Before the update".</param>
    public ProposedPlan SetAsIn(string from, IReadOnlyList<SettingRequest> settings, IReadOnlyList<(StartupEntry Entry, bool Enable)> startup)
    {
        (List<PlanStep> steps, List<WindowsSetting> changed, List<(string, string)> leftOut) = SettingSteps(settings, null);
        foreach ((StartupEntry entry, bool enable) in startup)
        {
            ProposedPlan one = Startup(entry, enable);
            steps.AddRange(one.Plan.Steps);
            leftOut.AddRange(one.LeftOut);
        }

        string[] notes = [.. changed.Select(s => s.UndoNote).OfType<string>().Distinct()];
        return new ProposedPlan(
            new ActionPlan
            {
                Title = $"Set {Format.Plural(steps.Count, "thing", "things")} as in {from}",
                Why = $"You chose these from {from}. Everything else stays as it is.",
                Steps = steps,
                ExpectedBenefit = "These settings and startup apps are as they were there. Files, apps and accounts are not part of it.",
                SideEffects = [.. changed.Zip(steps.OfType<SettingStep>()).Where(p => p.First.Downside is not null && p.Second.Value != p.First.Default).Select(p => p.First.Name + ": " + p.First.Downside), .. changed.Count > 0 ? SettingSideEffects(changed) : ["You see the change the next time you sign in."]],
                Reversibility = notes.Length == 0 ? Reversibility.Full : Reversibility.Conditional,
                HowToReverse = "Undo it here or in the list of changes. That puts back exactly what was there before." + string.Concat(notes.Select(n => " " + n)),
                RequiresAdmin = changed.Any(s => s.Scope == SettingScope.Pc) || steps.OfType<StartupStep>().Any(s => s.Source is StartupSource.MachineRegistry or StartupSource.MachineRegistry32 or StartupSource.MachineFolder),
                RequiresRestart = changed.Any(s => s.Takes == SettingTakes.Restart),
            },
            leftOut);
    }
}
