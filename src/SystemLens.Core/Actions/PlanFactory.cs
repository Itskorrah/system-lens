using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Actions;

/// <param name="LeftOut">Requested items the plan does not include, with the reason. Shown next to the plan.</param>
public sealed record ProposedPlan(ActionPlan Plan, IReadOnlyList<(string Target, string Reason)> LeftOut);

public sealed record RecycleRequest(string Path, bool IsDirectory, long Bytes, string? KeptCopyPath = null, string? ContentSha256 = null);

/// <summary>Builds plans from what the user selected. It observes the current state and changes nothing.</summary>
public sealed class PlanFactory(IEnumerable<IStepHandler> handlers)
{
    private readonly Dictionary<Type, IStepHandler> _handlers = handlers.ToDictionary(h => h.StepType);

    public ProposedPlan Recycle(string title, string why, IReadOnlyList<string> sideEffects, IEnumerable<RecycleRequest> requests)
    {
        IStepHandler handler = _handlers[typeof(RecycleStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (RecycleRequest request in WithoutNested(requests))
        {
            var draft = new RecycleStep(request.Path, request.IsDirectory, request.Bytes) { Before = new StepState("", "") };

            // The content comparison of duplicates runs once, right before the move. Here only the location matters.
            if (handler.Refuse(draft) is { } reason)
            {
                leftOut.Add((request.Path, reason));
                continue;
            }

            StepState now = handler.Observe(draft);
            if (handler.IsSatisfied(draft, now))
            {
                leftOut.Add((request.Path, "It is no longer there."));
                continue;
            }

            steps.Add(draft with { Before = now, KeptCopyPath = request.KeptCopyPath, ContentSha256 = request.ContentSha256 });
        }

        long bytes = steps.Sum(s => ((RecycleStep)s).Bytes);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = title,
                Why = why,
                Steps = steps,
                ExpectedBenefit = $"About {Format.Bytes(bytes)} becomes free after you empty the Recycle Bin. Until then the files keep using space.",
                SideEffects = sideEffects,
                Reversibility = Reversibility.Conditional,
                HowToReverse = "Put the items back from History or from the Recycle Bin, as long as the bin has not been emptied.",
            },
            leftOut);
    }

    public ProposedPlan Startup(StartupEntry entry, bool enable)
    {
        IStepHandler handler = _handlers[typeof(StartupStep)];
        var draft = new StartupStep(entry.Name, entry.Source, enable) { Command = entry.Command, Before = new StepState("", "") };
        StepState now = handler.Observe(draft);
        string? refusal = handler.Refuse(draft) ?? (now.Token == "missing" ? "The entry is no longer there." : null);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = enable ? $"Start {entry.Name} when you sign in" : $"Stop {entry.Name} from starting when you sign in",
                Why = enable
                    ? "It will be ready without you opening it."
                    : "Fewer programs compete for the processor and disk just after you sign in, and it uses no memory until you open it.",
                Steps = refusal is null ? [draft with { Before = now }] : [],
                ExpectedBenefit = enable
                    ? "The app runs from your next sign-in."
                    : "The difference depends on the app. SystemLens has not measured this one.",
                SideEffects = enable
                    ? ["Signing in may take slightly longer."]
                    : ["It stays installed, and you can still open it yourself.", "Anything it does in the background, such as syncing, notifications or updates, waits until you open it."],
                Reversibility = Reversibility.Full,
                HowToReverse = "Switch it back here, in History, or in Task Manager.",
            },
            refusal is null ? [] : [(entry.Name, refusal)]);
    }

    /// <summary>When a folder is selected together with something inside it, the folder already covers it.</summary>
    private static IEnumerable<RecycleRequest> WithoutNested(IEnumerable<RecycleRequest> requests)
    {
        RecycleRequest[] all = [.. requests.DistinctBy(r => r.Path, StringComparer.OrdinalIgnoreCase)];
        var folders = all.Where(r => r.IsDirectory).Select(r => Path.TrimEndingDirectorySeparator(r.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(r =>
        {
            for (string? parent = Path.GetDirectoryName(r.Path); parent is not null; parent = Path.GetDirectoryName(parent))
            {
                if (folders.Contains(parent))
                {
                    return false;
                }
            }

            return true;
        });
    }
}
