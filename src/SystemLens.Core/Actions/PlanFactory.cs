using SystemLens.Core.Apps;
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

    public ProposedPlan Update(IReadOnlyList<AppUpdate> updates)
    {
        IStepHandler handler = _handlers[typeof(UpdateStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (AppUpdate update in updates)
        {
            var draft = new UpdateStep(update.PackageId, update.Name, update.NewVersion) { Before = new StepState("", "") };
            StepState now = handler.Observe(draft);
            string? reason = update.NeedsAgreement ? "Its publisher wants you to accept an agreement first. Update it from the app itself."
                : handler.IsSatisfied(draft, now) ? "It is already up to date."
                : now.Token != update.InstalledVersion ? "It changed since the last check. Check for updates again."
                : handler.Refuse(draft);
            if (reason is null)
            {
                steps.Add(draft with { Before = now });
            }
            else
            {
                leftOut.Add((update.Name, reason));
            }
        }

        return new ProposedPlan(
            new ActionPlan
            {
                Title = steps.Count == 1 ? "Update " + ((UpdateStep)steps[0]).Name : $"Update {Format.Count(steps.Count)} apps",
                Why = "Newer versions often fix faults and security problems.",
                Steps = steps,
                ExpectedBenefit = "You get the current version from the publisher. SystemLens has not judged what changed in it.",
                SideEffects = ["An app that is open may close or fail to update. Save your work and close it first.", "WinGet downloads each installer and checks it against the fingerprint in its catalogue.", "The installer comes from the publisher, so what it does beyond updating the app is up to them."],
                Reversibility = Reversibility.None,
                HowToReverse = "SystemLens cannot undo an update. To go back, uninstall the app and install the older version from its publisher.",
                RequiresAdmin = updates.Any(u => u.AsksForAdmin && steps.Any(s => ((UpdateStep)s).PackageId == u.PackageId)),
                UsesInternet = true,
            },
            leftOut);
    }

    public ProposedPlan Install(IReadOnlyList<AppOffer> offers)
    {
        IStepHandler handler = _handlers[typeof(InstallStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (AppOffer offer in offers.DistinctBy(o => o.PackageId, StringComparer.OrdinalIgnoreCase))
        {
            var draft = new InstallStep(offer.PackageId, offer.Name, offer.Publisher, offer.Version) { License = offer.License, Before = new StepState("", "") };
            StepState now = handler.Observe(draft);
            string? reason = now.Token != AppState.Missing ? $"It is already installed ({now.Description})."
                : offer.NeedsAgreement ? "Its publisher wants you to accept an agreement first. Install it from the publisher's website."
                : !offer.FitsThisPc ? "WinGet has no installer of it for this PC."
                : handler.Refuse(draft);
            if (reason is null)
            {
                steps.Add(draft with { Before = now });
            }
            else
            {
                leftOut.Add((offer.Name, reason));
            }
        }

        return new ProposedPlan(
            new ActionPlan
            {
                Title = steps.Count == 1 ? "Install " + ((InstallStep)steps[0]).Name : $"Install {Format.Count(steps.Count)} apps",
                Why = "Check that the publisher is the one you expect. A name alone does not prove who made an app.",
                Steps = steps,
                ExpectedBenefit = "You get the version shown, from the address its publisher gave. SystemLens has not tried or judged the app.",
                SideEffects =
                [
                    "WinGet downloads each installer and checks it against the fingerprint in its catalogue.",
                    "If an app needs another package, such as a Microsoft runtime, WinGet installs that too. It is not listed here, and it stays even if you stop.",
                    "Installers run without asking questions, so their usual choices apply. An app may add shortcuts, start when you sign in or update itself.",
                    "Each publisher licenses its app to you under the licence shown above. SystemLens has no part in that.",
                ],
                Reversibility = Reversibility.None,
                HowToReverse = "Uninstall it in Windows Settings, under Installed apps. Files and settings it made may stay behind.",
                RequiresAdmin = offers.Any(o => o.AsksForAdmin && steps.Any(s => ((InstallStep)s).PackageId == o.PackageId)),
                UsesInternet = true,
            },
            leftOut);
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
