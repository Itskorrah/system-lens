using SystemLens.Core.Connection;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;

namespace SystemLens.Core.Actions;

/// <summary>The plans for Windows features, repairs and name servers. Each has one step.</summary>
public sealed partial class PlanFactory
{
    public ProposedPlan SwitchFeature(WindowsFeature feature, bool turnOn)
    {
        var draft = new FeatureStep(feature.Id, feature.Name, turnOn, turnOn ? feature.What : feature.Off) { Before = new StepState("", "") };
        return Single(draft, now => draft with { Before = now }, steps => new ActionPlan
        {
            Title = $"Turn {(turnOn ? "on" : "off")} {feature.Name}",
            Why = "You chose this. It is a part of Windows that is delivered switched " + (feature.UsuallyOn ? "on" : "off") + ".",
            Steps = steps,
            ExpectedBenefit = turnOn ? feature.What : "One part less that runs or needs updates. Do not expect the PC to become faster.",
            SideEffects = [.. new[] { turnOn ? feature.Downside : feature.Off, turnOn && feature.Downloads ? "Windows downloads the files from Windows Update." : null, "It can take some minutes. Windows cannot be stopped in the middle of a part.",
                feature.Restart ? "Save your work and restart Windows afterwards. SystemLens never restarts it." : "Windows may need a restart to finish. SystemLens says so and never restarts it." }.OfType<string>()],
            Reversibility = Reversibility.Full,
            HowToReverse = $"Undo it here or in History. That turns exactly the parts {(turnOn ? "off" : "on")} again that this changed." + (feature.Restart ? " It takes another restart." : ""),
            RequiresAdmin = true,
            RequiresRestart = feature.Restart,
            UsesInternet = turnOn && feature.Downloads,
        });
    }

    public ProposedPlan Repair(RepairKind kind)
    {
        RepairInfo info = RepairInfo.Of(kind);
        var draft = new RepairStep(kind, info.Name, info.Does) { Before = new StepState("", "") };
        return Single(draft, now => draft with { Before = now }, steps => new ActionPlan
        {
            Title = info.Name,
            Why = "It helps when: " + info.When,
            Steps = steps,
            ExpectedBenefit = "It removes one common cause of this trouble. If the cause is somewhere else, nothing gets better.",
            SideEffects = info.Loses,
            Reversibility = info.Reversibility,
            HowToReverse = info.Undo,
            RequiresAdmin = info.NeedsRights,
            UsesInternet = info.UsesInternet,
        }, mayBeDone: true);
    }

    /// <param name="facts">How the PC is connected, for the warnings.</param>
    public ProposedPlan ChooseNameServers(NetworkLink link, NameServerChoice choice, ConnectionFacts facts, bool hasRules)
    {
        bool isAutomatic = choice.Id == NameServerChoice.Automatic;
        var draft = new NameServerStep(link.Id, link.Name, choice.Id, choice.Name, isAutomatic ? choice.What : string.Join(", ", choice.V4.Concat(choice.V6))) { Before = new StepState("", "") };
        return Single(draft, now => draft with { Before = now }, steps => new ActionPlan
        {
            Title = $"Use {(isAutomatic ? "automatic DNS" : choice.Name)} for {link.Name}",
            Why = "You chose this. " + choice.What,
            Steps = steps,
            ExpectedBenefit = "It can help when the servers of your provider are slow or fail. Downloads and games do not get faster.",
            SideEffects = [.. new[] { "Who learns which names you look up: " + choice.Sees, "What it blocks: " + choice.Blocks,
                isAutomatic ? null : "Names that exist only in your home, company or school network may stop working.",
                facts.Up.Any(l => l.Kind == LinkKind.Vpn) ? "A VPN is connected. While it is, it usually answers the lookups itself, and this has no effect." : null,
                hasRules ? "A VPN or your organisation has a rule on this PC that sends some names to its own servers. It still applies." : null,
                "SystemLens looks up one name of Microsoft to check. If nothing answers, it puts the earlier servers back." }.OfType<string>()],
            Reversibility = Reversibility.Full,
            HowToReverse = "Undo it here or in History. That puts back exactly the servers from before. If you change them in the meantime, your newer choice stays.",
            RequiresAdmin = true,
        });
    }

    private ProposedPlan Single(PlanStep draft, Func<StepState, PlanStep> reviewed, Func<IReadOnlyList<PlanStep>, ActionPlan> plan, bool mayBeDone = false)
    {
        IStepHandler handler = _handlers[draft.GetType()];
        if (handler.Refuse(draft) is { } reason)
        {
            return new ProposedPlan(plan([]), [(draft.Target, reason)]);
        }

        StepState now = handler.Observe(draft);
        return !mayBeDone && handler.IsSatisfied(draft, now) ? new ProposedPlan(plan([]), [(draft.Target, "It is already that way.")]) : new ProposedPlan(plan([reviewed(now)]), []);
    }
}
