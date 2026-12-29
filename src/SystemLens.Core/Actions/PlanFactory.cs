using SystemLens.Core.Apps;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Actions;

/// <param name="LeftOut">Requested items the plan does not include, with the reason. Shown next to the plan.</param>
public sealed record ProposedPlan(ActionPlan Plan, IReadOnlyList<(string Target, string Reason)> LeftOut)
{
    /// <summary>Items left out because Windows has no Recycle Bin for them, and that could be deleted for good in a review of its own.</summary>
    public IReadOnlyList<RecycleRequest> OnlyDeletable { get; init; } = [];
}

public sealed record RecycleRequest(string Path, bool IsDirectory, long Bytes, string? KeptCopyPath = null, string? ContentSha256 = null);

public sealed record SettingRequest(WindowsSetting Setting, SettingChoice Choice);

/// <summary>Builds plans from what the user selected. It observes the current state and changes nothing.</summary>
public sealed partial class PlanFactory(IEnumerable<IStepHandler> handlers)
{
    public const string NoRecycleBin = "Windows cannot put this in the Recycle Bin. The drive has none, or this is too large for it.";

    private readonly Dictionary<Type, IStepHandler> _handlers = handlers.ToDictionary(h => h.StepType);

    /// <param name="mayDelete">Names the items that could only be deleted for good. Never for clean-up and duplicates.</param>
    public ProposedPlan Recycle(string title, string why, IReadOnlyList<string> sideEffects, IEnumerable<RecycleRequest> requests, bool mayDelete = false)
    {
        IStepHandler handler = _handlers[typeof(RecycleStep)];
        var steps = new List<RecycleStep>();
        var leftOut = new List<(string, string)>();
        var deletable = new List<RecycleRequest>();
        foreach (RecycleRequest request in WithoutNested(requests, r => r.Path, r => r.IsDirectory))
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

        if (handler is IRecycleHandler bin)
        {
            foreach (RecycleStep step in WithoutBin(bin, steps))
            {
                steps.Remove(step);
                leftOut.Add((step.Path, NoRecycleBin));
                if (mayDelete && step.KeptCopyPath is null && _handlers.GetValueOrDefault(typeof(DeleteStep)) is IDeleteHandler delete
                    && delete.Look(step.Path) is { } look && delete.Refuse(look) is null)
                {
                    deletable.Add(new RecycleRequest(step.Path, step.IsDirectory, step.Bytes));
                }
            }
        }

        long bytes = steps.Sum(s => s.Bytes);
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
            leftOut)
        {
            OnlyDeletable = deletable,
        };
    }

    /// <summary>
    /// Asks from the largest item of each drive down. What has room for one item has room for the smaller ones, so most
    /// drives need one question. If that is ever wrong, the step itself still refuses to delete.
    /// </summary>
    private static List<RecycleStep> WithoutBin(IRecycleHandler bin, List<RecycleStep> steps)
    {
        var without = new HashSet<RecycleStep>();
        foreach (IGrouping<string, RecycleStep> drive in steps.GroupBy(s => Path.GetPathRoot(s.Path)!, StringComparer.OrdinalIgnoreCase))
        {
            foreach (RecycleStep step in drive.OrderByDescending(s => s.Bytes))
            {
                bool? goes = bin.GoesToBin(step.Path);
                if (goes == true)
                {
                    break;
                }

                if (goes == false)
                {
                    without.Add(step);
                }
            }
        }

        return [.. steps.Where(without.Contains)];
    }

    /// <summary>Deletes items for good. The handler refuses anything that Windows could put in the Recycle Bin.</summary>
    public ProposedPlan Delete(IEnumerable<RecycleRequest> requests)
    {
        var handler = (IDeleteHandler)_handlers[typeof(DeleteStep)];
        var steps = new List<DeleteStep>();
        var leftOut = new List<(string, string)>();
        foreach (RecycleRequest request in WithoutNested(requests, r => r.Path, r => r.IsDirectory))
        {
            if (request.KeptCopyPath is not null)
            {
                throw new ArgumentException("Duplicates are never deleted for good.", nameof(requests));
            }

            DeleteStep? step = handler.Look(request.Path);
            if ((step is null ? "It is no longer there." : handler.Refuse(step)) is { } reason)
            {
                leftOut.Add((request.Path, reason));
            }
            else
            {
                steps.Add(step!);
            }
        }

        string amount = $"{Format.Plural(steps.Sum(s => s.Files), "file", "files")}, {Format.Bytes(steps.Sum(s => s.Bytes))}";
        return new ProposedPlan(
            new ActionPlan
            {
                Title = steps.Count == 1 ? $"Delete {Path.GetFileName(steps[0].Path)} permanently" : $"Delete {Format.Count(steps.Count)} items permanently",
                Why = "You chose these items. Windows has no Recycle Bin for them, so nothing keeps a copy.",
                Steps = steps,
                ExpectedBenefit = $"{amount}. The space becomes free at once.",
                SideEffects =
                [
                    "SystemLens cannot bring these items back, and neither can Windows.",
                    "Apps that use these files will no longer find them.",
                    "You can stop between two files. What was deleted until then stays deleted, and the result says what is left.",
                ],
                Reversibility = Reversibility.None,
                HowToReverse = "This cannot be undone. Only a backup or another copy of yours can bring the files back.",
            },
            leftOut);
    }

    /// <summary>Moves items into one folder. A taken name gets a number, so nothing there is ever replaced.</summary>
    public ProposedPlan Move(string folder, IEnumerable<MoveRequest> requests)
    {
        if (!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\", StringComparison.Ordinal) || folder.StartsWith("//", StringComparison.Ordinal))
        {
            throw new IOException(@"Type the full path of a folder on this PC, such as D:\Archive.");
        }

        folder = Path.TrimEndingDirectorySeparator(folder.Replace('/', '\\'));
        var handler = (IMoveHandler)_handlers[typeof(MoveStep)];
        var steps = new List<MoveStep>();
        var leftOut = new List<(string, string)>();
        var planned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long needed = 0;
        int renamed = 0;
        foreach (MoveRequest request in WithoutNested(requests, r => r.Path, r => r.IsDirectory))
        {
            if (string.Equals(Path.GetDirectoryName(request.Path), folder, StringComparison.OrdinalIgnoreCase))
            {
                leftOut.Add((request.Path, "It is already in that folder."));
                continue;
            }

            string name = Path.GetFileName(request.Path);
            string destination = MoveRules.FreePath(folder, name, request.IsDirectory, p => planned.Contains(p) || handler.Exists(p));
            (MoveStep? step, string? reason) = Propose(handler, request, destination);
            long size = step is { Copies: true } ? handler.SpaceNeeded(step) : 0;
            if (size > 0 && handler.FreeBytes(folder) - needed is var left && size > left)
            {
                reason = $"It needs {Format.Bytes(size)}, and only {Format.Bytes(Math.Max(0, left))} would be free there.";
            }

            if (step is null || reason is not null)
            {
                leftOut.Add((request.Path, reason!));
                continue;
            }

            needed += size;
            renamed += Path.GetFileName(destination).Equals(name, StringComparison.Ordinal) ? 0 : 1;
            planned.Add(destination);
            steps.Add(step);
        }

        MoveStep[] copied = [.. steps.Where(s => s.Copies)];
        string drive = Path.GetPathRoot(folder)?.TrimEnd('\\') ?? folder;
        var effects = new List<string> { "Apps, shortcuts and lists of recent files that point to the old place will no longer find these items." };
        if (renamed > 0)
        {
            effects.Add($"{Format.Plural(renamed, "name is", "names are")} already taken there, so a number is added. Nothing is replaced.");
        }

        if (copied.Length > 0)
        {
            effects.Add($"{drive} is another drive. SystemLens copies each item, compares the copy with the original, and only then removes the original. It does not go to the Recycle Bin.");
            effects.Add("You can stop during the copy. The unfinished copy is then removed and the original stays.");
            if (!handler.KeepsDetails(folder))
            {
                effects.Add($"{drive} cannot hold everything Windows stores with a file. Permissions and the mark that a file came from the internet are lost, and the time of each file is rounded, by less than 2 seconds. Undo does not bring these details back.");
            }
        }

        effects.Add("In a folder that syncs with OneDrive or a similar service, your other devices see the change too.");
        return new ProposedPlan(
            new ActionPlan
            {
                Title = steps.Count == 1 ? $"Move {Path.GetFileName(steps[0].Path)} to {folder}" : $"Move {Format.Count(steps.Count)} items to {folder}",
                Why = "You chose these items and the new place. SystemLens has not judged whether an app needs them where they are.",
                Steps = steps,
                ExpectedBenefit = copied.Length == 0
                    ? "The items are where you want them. A move within one drive does not free any space."
                    : $"About {Format.Bytes(copied.Sum(s => s.Bytes))} becomes free where the items are now. {drive} will have about {Format.Bytes(Math.Max(0, handler.FreeBytes(folder) - needed))} left.",
                SideEffects = effects,
                Reversibility = Reversibility.Conditional,
                HowToReverse = "Undo it here or in History. That works while the items are unchanged in the new place and the old place is still free.",
            },
            leftOut);
    }

    /// <summary>Why this can be neither moved nor renamed, wherever it would go, or null.</summary>
    public string? WhyFixed(string path) => ((IMoveHandler)_handlers[typeof(MoveStep)]).WhyFixed(path);

    /// <summary>Why this can never go to the Recycle Bin or be deleted, or null.</summary>
    public string? WhyKept(string path) => _handlers[typeof(RecycleStep)].Refuse(new RecycleStep(path, false, 0) { Before = new StepState("", "") });

    public ProposedPlan Rename(MoveRequest item, string newName)
    {
        var handler = (IMoveHandler)_handlers[typeof(MoveStep)];
        string oldName = Path.GetFileName(item.Path);
        (MoveStep? step, string? reason) = Propose(handler, item, Path.GetDirectoryName(item.Path) + '\\' + newName);
        var effects = new List<string> { "Apps, shortcuts and lists of recent files that use the old name will no longer find it." };
        if (!item.IsDirectory && !Path.GetExtension(oldName).Equals(Path.GetExtension(newName), StringComparison.OrdinalIgnoreCase))
        {
            effects.Insert(0, $"The ending changes from {Ending(oldName)} to {Ending(newName)}. Windows uses it to choose which app opens the file. The content is not converted.");
        }

        effects.Add("In a folder that syncs with OneDrive or a similar service, your other devices see the change too.");
        return new ProposedPlan(
            new ActionPlan
            {
                Title = $"Rename {oldName} to {newName}",
                Why = item.IsDirectory ? "Only the name of the folder changes. Everything inside stays as it is." : "Only the name changes. The content stays as it is.",
                Steps = step is null ? [] : [step],
                ExpectedBenefit = "The name you chose. A rename does not free any space.",
                SideEffects = effects,
                Reversibility = Reversibility.Conditional,
                HowToReverse = "Undo it here or in History. That works while the item is unchanged and the old name is still free.",
            },
            step is null ? [(item.Path, reason!)] : []);

        static string Ending(string name) => Path.GetExtension(name) is { Length: > 0 } ending ? ending : "no ending";
    }

    private static (MoveStep? Step, string? Reason) Propose(IMoveHandler handler, MoveRequest request, string destination)
    {
        var draft = new MoveStep(request.Path, destination, request.IsDirectory, request.Bytes) { Before = new StepState("", "") };
        if (Path.GetDirectoryName(destination) is { } folder && !draft.IsRename)
        {
            draft = draft with { Copies = handler.IsOtherDrive(request.Path, folder) };
        }

        return handler.Refuse(draft) is { } reason ? (null, reason) : (draft with { Before = handler.Observe(draft) }, null);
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

    /// <summary>Automatic recording works by starting SystemLens with Windows, so switching it on or off is this one entry.</summary>
    public ProposedPlan AutoStart(string command, bool enable)
    {
        IStepHandler handler = _handlers[typeof(AutoStartStep)];
        var draft = new AutoStartStep(enable, command) { Before = new StepState("", "") };
        StepState now = handler.Observe(draft);
        string? refusal = handler.Refuse(draft) ?? (handler.IsSatisfied(draft, now) ? "It is already so." : null);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = enable ? "Record my games automatically" : "Stop recording games automatically",
                Why = enable
                    ? "SystemLens then starts when you sign in to Windows, without a window. It waits for a game, records it and saves the session when the game ends."
                    : "SystemLens then no longer starts with Windows. The sessions it recorded stay.",
                Steps = refusal is null ? [draft with { Before = now }] : [],
                ExpectedBenefit = enable ? "You see how each game ran without thinking of recording it, and how that changes over time." : "One program less runs in the background.",
                SideEffects = enable
                    ? ["A small icon beside the clock shows that it is there. Its menu opens SystemLens, pauses recording and quits.",
                        "Which games you play, and when, is kept on this PC. Nothing is sent anywhere.",
                        "Of games with strict anti-cheat only the play time is recorded, until you choose otherwise.",
                        "While it runs, Windows does not let you move or delete the folder of SystemLens. Switch this off first. If the folder is gone anyway, the entry does nothing."]
                    : ["You can still record a game yourself on the Gaming page."],
                Reversibility = Reversibility.Full,
                HowToReverse = "Use the same switch again, or undo it in History.",
            },
            refusal is null ? [] : [("SystemLens", refusal)]);
    }

    /// <summary>Ends all of these processes, or none when Windows needs one of them.</summary>
    public ProposedPlan EndTask(string name, IReadOnlyList<RunningProcess> processes, EndWay way)
    {
        IStepHandler handler = _handlers[typeof(EndTaskStep)];
        var draft = new EndTaskStep(name, processes, way) { Before = new StepState("", "") };
        StepState now = handler.Observe(draft);
        string? refusal = handler.IsSatisfied(draft, now) ? "It is no longer running." : handler.Refuse(draft);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = "End " + name,
                Why = "You asked for it on the Activity page.",
                Steps = refusal is null ? [draft with { Before = now }] : [],
                ExpectedBenefit = "It stops, and what it used becomes free.",
                SideEffects = ["Work that was not saved in it is lost.", "Windows or the app itself may start it again."],
                Reversibility = Reversibility.None,
                HowToReverse = "Open the app again.",
            },
            refusal is null ? [] : [(name, refusal)]);
    }

    public ActionPlan RestartExplorer()
    {
        var draft = new RestartExplorerStep { Before = new StepState("", "") };
        return new ActionPlan
        {
            Title = "Restart Windows Explorer",
            Why = "You asked for it on the Activity page.",
            Steps = [draft with { Before = _handlers[typeof(RestartExplorerStep)].Observe(draft) }],
            ExpectedBenefit = "Helps when the taskbar or a folder window hangs.",
            SideEffects = ["The taskbar and the desktop go away for a moment.", "Open folder windows close."],
            Reversibility = Reversibility.None,
            HowToReverse = "Nothing has to be put back.",
        };
    }

    /// <summary>Changes how Windows runs these processes, until they end.</summary>
    public ProposedPlan Tune(string name, IReadOnlyList<RunningProcess> processes, IReadOnlyList<(TuneKind Kind, long Value)> changes)
    {
        IStepHandler handler = _handlers[typeof(TuneStep)];
        TuneStep[] drafts = [.. changes.Select(c => new TuneStep(name, processes, c.Kind, c.Value) { Before = new StepState("", "") })];
        string? refusal = drafts.Select(handler.Refuse).FirstOrDefault(r => r is not null);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = $"Change how {name} runs",
                Why = "You asked for it on the Activity page.",
                Steps = refusal is null ? [.. drafts.Select(d => d with { Before = handler.Observe(d) }).Where(d => !handler.IsSatisfied(d, d.Before))] : [],
                ExpectedBenefit = "Windows shares the processor the way you want. You notice it only while the processor is busy.",
                SideEffects = [.. WhatTuningMeans(changes), "Processes that it starts later can run in another way.", "A game with cheat protection may refuse this, or take it for tampering. Leave such a game as it is."],
                Reversibility = Reversibility.Conditional,
                HowToReverse = "Undo it here or in History while the app runs. The next time it starts, it is as before anyway.",
            },
            refusal is null ? [] : [(name, refusal)]);
    }

    /// <summary>What to expect from each of these changes.</summary>
    public static IEnumerable<string> WhatTuningMeans(IEnumerable<(TuneKind Kind, long Value)> changes)
    {
        foreach ((TuneKind kind, long value) in changes)
        {
            if (kind == TuneKind.Priority && value > (long)Telemetry.ProcessPriority.Normal)
            {
                yield return "Everything else has to wait for it when the processor is busy. Sound, the mouse and other apps can stutter.";
            }
            else if (kind == TuneKind.Priority && value < (long)Telemetry.ProcessPriority.Normal)
            {
                yield return "It can become slow while other apps are busy.";
            }
            else if (kind == TuneKind.Efficiency && value != 0)
            {
                yield return "It runs slower and uses less power. Not for something you are waiting for.";
            }
            else if (kind == TuneKind.Processors)
            {
                yield return "It can use only the processor threads you chose, which often makes it slower.";
            }
        }
    }

    /// <summary>Starts one service.</summary>

    public ProposedPlan StartService(Services.ServiceEntry service) => Service(service, "Start", Services.ServiceRules.WhyNotStart(service),
        [Change(service, run: true)], ["It stops again when the PC restarts, unless it starts with Windows."], "Stop it again.");

    /// <param name="without">What is missing while it does not run.</param>
    public ProposedPlan StopService(Services.ServiceEntry service, IReadOnlyList<Services.ServiceEntry> all, string? without) => Service(service, "Stop", Services.ServiceRules.WhyNotStop(service, all),
        [.. Services.ServiceRules.RunningOn(service, all).Append(service).Select(s => Change(s, run: false))],
        [.. With(service, all), .. without is null ? ["Something that relies on it may stop working."] : new[] { without }, "Windows can start it again by itself."], "Start it again.");

    /// <summary>Stops it and what needs it, and starts all of them again.</summary>
    public ProposedPlan RestartService(Services.ServiceEntry service, IReadOnlyList<Services.ServiceEntry> all)
    {
        Services.ServiceEntry[] order = [.. Services.ServiceRules.RunningOn(service, all), service];
        return Service(service, "Restart", Services.ServiceRules.WhyNotStop(service, all) ?? order.Where(s => s.Start == Services.ServiceStart.Disabled).Select(s => (s == service ? "It" : s.DisplayName + " needs it and") + " is switched off, so Windows would not start it again.").FirstOrDefault(),
            [.. order.Select(s => Change(s, run: false) with { IsPartOfRestart = true }), .. order.Reverse().Select(s => Change(s, run: true) with { IsPartOfRestart = true, Before = Services.ServiceStepHandler.Stopped })],
            [.. With(service, all), "What it does is missing for a moment."], "Nothing has to be put back.");
    }

    private Services.ServiceStep Change(Services.ServiceEntry service, bool run)
    {
        var draft = new Services.ServiceStep(service.Name, service.DisplayName, run) { Before = new StepState("", "") };
        return draft with { Before = _handlers[typeof(Services.ServiceStep)].Observe(draft) };
    }

    private static IEnumerable<string> With(Services.ServiceEntry service, IReadOnlyList<Services.ServiceEntry> all) =>
        Services.ServiceRules.RunningOn(service, all) is { Count: > 0 } others ? ["These need it and stop first: " + string.Join(", ", others.Select(o => o.DisplayName)) + "."] : [];

    private static ProposedPlan Service(Services.ServiceEntry service, string what, string? refusal, IReadOnlyList<PlanStep> steps, IReadOnlyList<string> effects, string back) => new(
        new ActionPlan
        {
            Title = $"{what} {service.DisplayName}",
            Why = "You asked for it on the Activity page.",
            Steps = refusal is null ? steps : [],
            ExpectedBenefit = what switch { "Start" => "What it does is available again.", "Stop" => "It no longer runs, and what it used becomes free.", _ => "Often helps when something it does hangs." },
            SideEffects = effects,
            RequiresAdmin = true,
            Reversibility = what == "Restart" ? Reversibility.None : Reversibility.Full,
            HowToReverse = back,
        },
        refusal is null ? [] : [(service.DisplayName, refusal)]);

    /// <param name="acceptAgreements">The user allowed SystemLens to accept what publishers ask for. The steps then name each agreement.</param>
    public ProposedPlan Update(IReadOnlyList<AppUpdate> updates, bool acceptAgreements = false)
    {
        IStepHandler handler = _handlers[typeof(UpdateStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (AppUpdate update in updates.OrderByDescending(u => u.AsksForAdmin))
        {
            var draft = new UpdateStep(update.PackageId, update.Name, update.NewVersion) { Before = new StepState("", ""), Agreements = update.NeedsAgreement ? update.Agreements : null };
            StepState now = handler.Observe(draft);
            string? reason = update.NeedsAgreement && !acceptAgreements ? "Its publisher wants you to accept an agreement first. Update it from the app itself, or let SystemLens accept agreements in its settings."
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
                SideEffects = ["An app that is open may close or fail to update. Save your work and close it first.", "WinGet downloads each installer and checks it against the fingerprint in its catalogue.", "The installer comes from the publisher, so what it does beyond updating the app is up to them.", .. AboutApproval(steps.Count, updates.Count(u => u.AsksForAdmin && steps.Any(s => ((UpdateStep)s).PackageId == u.PackageId))), .. AboutAgreements(steps.Any(s => ((UpdateStep)s).Agreements is not null))],
                Reversibility = Reversibility.None,
                HowToReverse = "SystemLens cannot undo an update. To go back, uninstall the app and install the older version from its publisher.",
                RequiresAdmin = updates.Any(u => u.AsksForAdmin && steps.Any(s => ((UpdateStep)s).PackageId == u.PackageId)),
                UsesInternet = true,
            },
            leftOut);
    }

    /// <summary>Said only when it matters: with several apps, those that need an approval come first.</summary>
    private static string[] AboutApproval(int steps, int asking) => steps < 2 || asking == 0 ? []
        : [$"{(asking == 1 ? "One installer" : Format.Count(asking) + " installers")} may ask Windows for your approval, each by itself. {(asking == 1 ? "That one comes" : "Those come")} first, so you can leave the PC after that."];

    private static string[] AboutAgreements(bool accepts) => accepts ? ["SystemLens accepts the agreements named above for you, because you allowed that in its settings. History keeps which ones."] : [];

    /// <inheritdoc cref="Update" />
    public ProposedPlan Install(IReadOnlyList<AppOffer> offers, bool acceptAgreements = false)
    {
        IStepHandler handler = _handlers[typeof(InstallStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (AppOffer offer in offers.DistinctBy(o => o.PackageId, StringComparer.OrdinalIgnoreCase).OrderByDescending(o => o.AsksForAdmin))
        {
            var draft = new InstallStep(offer.PackageId, offer.Name, offer.Publisher, offer.Version) { License = offer.License, Before = new StepState("", ""), Agreements = offer.NeedsAgreement ? offer.Agreements : null };
            StepState now = handler.Observe(draft);
            string? reason = now.Token != AppState.Missing ? $"It is already installed ({now.Description})."
                : offer.Obstacle(acceptAgreements) ?? handler.Refuse(draft);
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
                    "If an app needs another package or a Windows feature, WinGet adds that too. It is not listed here, and it stays even if you stop.",
                    "Installers run without asking questions, so their usual choices apply. An app may add shortcuts, start when you sign in or update itself.",
                    "Each publisher licenses its app to you under the licence shown above. SystemLens has no part in that.",
                    .. AboutApproval(steps.Count, offers.Count(o => o.AsksForAdmin && steps.Any(s => ((InstallStep)s).PackageId == o.PackageId))),
                    .. AboutAgreements(steps.Any(s => ((InstallStep)s).Agreements is not null)),
                ],
                Reversibility = Reversibility.None,
                HowToReverse = "Uninstall it under Apps, Installed. Files and settings it made may stay behind.",
                RequiresAdmin = offers.Any(o => o.AsksForAdmin && steps.Any(s => ((InstallStep)s).PackageId == o.PackageId)),
                UsesInternet = true,
            },
            leftOut);
    }

    public ProposedPlan RemoveApps(IReadOnlyList<KnownApp> apps)
    {
        IStepHandler handler = _handlers[typeof(RemoveAppStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        foreach (KnownApp app in apps.DistinctBy(a => a.FamilyName, StringComparer.OrdinalIgnoreCase))
        {
            var draft = new RemoveAppStep(app.FamilyName, app.Name, app.Maker, app.Without + " " + app.Data) { Before = new StepState("", "") };
            StepState now = handler.Observe(draft);
            if (handler.Refuse(draft) is { } reason)
            {
                leftOut.Add((app.Name, reason));
            }
            else
            {
                steps.Add(draft with { Before = now });
            }
        }

        bool one = steps.Count == 1;
        return new ProposedPlan(
            new ActionPlan
            {
                Title = one ? "Remove " + ((RemoveAppStep)steps[0]).Name : $"Remove {Format.Count(steps.Count)} apps",
                Why = "You chose " + (one ? "this app" : "these apps") + ". Read what stops working and what is deleted before you confirm.",
                Steps = steps,
                ExpectedBenefit = (one ? "It leaves" : "They leave") + " the Start menu and no longer run or update for your account. This may free little space, because Windows often keeps a copy of the apps it came with.",
                SideEffects =
                [
                    "Windows deletes what an app keeps for itself on this PC, such as settings, sign-ins and work you have not saved elsewhere. Getting the app back does not bring that back.",
                    "Files you saved in your own folders, such as Documents and Pictures, stay.",
                    "An app that is open is closed. Save your work first.",
                    "Only your account on this PC changes. Other people who use it keep the app.",
                    "Windows may add an app again by itself, when you sign in or after a large update. SystemLens cannot prevent that without administrator rights.",
                ],
                Reversibility = Reversibility.Conditional,
                HowToReverse = "Undo it here or in History. Windows then sets the app up as new from its own copy, without the internet. If it kept none, get the app from the Microsoft Store, which uses the internet and may ask you to sign in.",
            },
            leftOut);
    }

    /// <summary>
    /// Several apps that the user ticked, one after another, because each uninstaller may ask questions of its own. An app
    /// that Windows can often bring back takes the step with the undo.
    /// </summary>
    /// <param name="known">The entry on the list of preinstalled apps, for an app that may take that way.</param>
    public ProposedPlan Uninstall(IReadOnlyList<InstalledApp> apps, Func<InstalledApp, KnownApp?> known)
    {
        ProposedPlan[] each = [.. apps.Select(app => known(app) is { } preinstalled ? RemoveApps([preinstalled]) : Uninstall(app))];
        if (each.Length == 1)
        {
            return each[0];
        }

        ActionPlan[] parts = [.. each.Select(e => e.Plan).Where(p => p.Steps.Count > 0)];
        bool some = parts.Any(p => p.Reversibility != Reversibility.None);
        return new ProposedPlan(
            new ActionPlan
            {
                Title = parts.Length == 1 ? parts[0].Title : $"Uninstall {Format.Count(parts.Length)} apps",
                Why = "You chose these apps. They go one after another, and one that fails does not stop the others. SystemLens does not know whether another app needs them.",
                Steps = [.. parts.SelectMany(p => p.Steps)],
                ExpectedBenefit = "They no longer run or update. How much space becomes free is not known exactly.",
                SideEffects = [.. parts.SelectMany(p => p.SideEffects).Distinct()],
                Reversibility = some ? Reversibility.Conditional : Reversibility.None,
                HowToReverse = some
                    ? "Only the apps marked \"Removed\" can be put back here or in History, as new, if Windows kept a copy. The others cannot be undone. Install them again if you want them back."
                    : "SystemLens cannot undo this. Install the apps again, from Get apps, their publishers or the Microsoft Store. Settings and data may not come back.",
            },
            [.. each.SelectMany(e => e.LeftOut)]);
    }

    public ProposedPlan Uninstall(InstalledApp app)
    {
        IStepHandler handler = _handlers[typeof(UninstallStep)];
        var draft = new UninstallStep(app.Entry ?? "", app.Name, app.Publisher ?? "", app.Kind) { Before = new StepState("", "") };
        string? refusal = app.IsSystemComponent ? "It is part of Windows or of another app." : app.Entry is null ? "Windows does not say how to uninstall it." : handler.Refuse(draft);
        bool store = app.Kind == AppKind.Store;
        return new ProposedPlan(
            new ActionPlan
            {
                Title = "Uninstall " + app.Name,
                Why = "You chose this app. SystemLens does not know whether another app needs it.",
                Steps = refusal is null ? [draft with { Before = handler.Observe(draft) }] : [],
                ExpectedBenefit = app.SizeBytes is { } bytes ? $"It no longer runs or updates. Its installer stated a size of {Format.Bytes(bytes)}, and what really becomes free can differ." : "It no longer runs or updates. How much space becomes free is not known.",
                SideEffects = store
                    ?
                    [
                        "Windows deletes what the app keeps for itself on this PC, such as settings, sign-ins and work you have not saved elsewhere.",
                        "Files you saved in your own folders, such as Documents and Pictures, stay.",
                        "An app that is open is closed. Save your work first.",
                        "Only your account on this PC changes. Other people who use it keep the app.",
                    ]
                    :
                    [
                        "Windows Package Manager starts the app's own uninstaller. What it removes is up to its publisher, and that can include settings and data.",
                        "It may work without asking anything more, or open a window of its own with questions.",
                        "Close the app and save your work first.",
                        "If it was installed for everyone, it is gone for everyone who uses this PC, and Windows may ask you to approve that.",
                        "Some files and settings may stay behind.",
                    ],
                Reversibility = Reversibility.None,
                HowToReverse = "SystemLens cannot undo this. Install the app again, from " + (store ? "the Microsoft Store" : "Get apps or its publisher") + ". Settings and data may not come back.",
            },
            refusal is null ? [] : [(app.Name, refusal)]);
    }

    public ProposedPlan ChangeSettings(IReadOnlyList<SettingRequest> requests)
    {
        (List<PlanStep> steps, List<WindowsSetting> changed, List<(string, string)> leftOut) = SettingSteps(requests, null);
        string[] notes = [.. changed.Select(s => s.UndoNote).OfType<string>().Distinct()];
        return new ProposedPlan(
            new ActionPlan
            {
                Title = steps.Count == 1 ? "Change a Windows setting" : $"Change {Format.Count(steps.Count)} Windows settings",
                Why = "You chose " + (steps.Count == 1 ? "this" : "these") + ". Which choice is better depends on you, so SystemLens does not recommend one.",
                Steps = steps,
                ExpectedBenefit = "Windows works the way you chose. Do not expect the PC to become faster.",
                SideEffects = [.. steps.Cast<SettingStep>().Zip(changed).Where(p => p.Second.Downside is not null && p.First.Value != p.Second.Default).Select(p => p.Second.Name + ": " + p.Second.Downside), .. SettingSideEffects(changed)],
                Reversibility = notes.Length == 0 ? Reversibility.Full : Reversibility.Conditional,
                HowToReverse = "Undo it here or in History. That puts back exactly what was stored before, or nothing if it was not set." + string.Concat(notes.Select(n => " " + n)),
                RequiresAdmin = changed.Any(s => s.Scope == SettingScope.Pc),
                RequiresRestart = changed.Any(s => s.Takes == SettingTakes.Restart),
            },
            leftOut);
    }

    /// <summary>Switches several settings together, to be put back together later.</summary>
    /// <param name="chosen">The parts of the profile that the user left in.</param>
    /// <param name="ending">The profile that ends first, or null. The review then starts from how things are after that.</param>
    public ProposedPlan SwitchOn(Profile profile, IReadOnlyList<ProfileItemState> chosen, ActiveProfile? ending)
    {
        Dictionary<string, StepState> after = (ending?.Items ?? []).Where(i => i.Status == ActiveItemStatus.On).ToDictionary(i => i.Step.SettingId, i => i.Step.Before);
        (List<PlanStep> steps, List<WindowsSetting> changed, List<(string, string)> leftOut) = SettingSteps([.. chosen.Select(i => new SettingRequest(i.State.Setting, i.Choice))], after);
        ProfileItem[] items = [.. chosen.Select(i => i.Item).Where(i => changed.Any(c => c.Id == i.Setting))];
        return new ProposedPlan(
            new ActionPlan
            {
                Title = $"Switch on the profile {profile.Name}",
                Why = (ending is null ? "" : $"{ending.Name} ends first. ") + $"These settings change together and stay that way until you end {profile.Name}, also after a restart and when SystemLens is closed.",
                Steps = steps,
                ExpectedBenefit = string.Join(" ", items.Select(i => i.Gain)),
                SideEffects = [.. items.Select(i => i.Loss), .. SettingSideEffects(changed)],
                Reversibility = Reversibility.Full,
                HowToReverse = "End the profile on the page Profiles, or undo it here. That puts back exactly what was stored before, or nothing if it was not set. If you change one of these settings in the meantime, your newer choice stays." + (ending is null ? "" : $" {ending.Name} does not come back."),
            },
            leftOut);
    }

    private static string[] SettingSideEffects(List<WindowsSetting> changed)
    {
        string Names(Func<WindowsSetting, bool> which) => string.Join(", ", changed.Where(which).Select(s => s.Name));
        string[] later = [.. changed.Where(s => !s.ShowsAtOnce && s.Takes == SettingTakes.Nothing).Select(s => s.Name)];
        var effects = new List<string>();
        foreach ((SettingTakes takes, string text) in new[] { (SettingTakes.Restart, "You see this after the next restart"), (SettingTakes.SignOut, "You see this after you sign out and in again"), (SettingTakes.Explorer, "You see this after you sign out and in again, or restart Windows Explorer on the page Activity"), (SettingTakes.App, "You see this the next time the app starts") })
        {
            if (Names(s => s.Takes == takes) is { Length: > 0 } names)
            {
                effects.Add(text + ": " + names + ".");
            }
        }

        if (later.Length > 0 || changed.Any(s => s.ShowsAtOnce) || changed.Count == 0)
        {
            effects.Add(later.Length == 0 && changed.Any(s => !s.ShowsAtOnce) ? "You see the others straight away." : later.Length == 0 ? "You see the change straight away."
                : later.Length == changed.Count ? "Windows uses the change the next time it looks at the setting. If nothing seems to happen, sign out and in again."
                : "Windows uses some of the changes only the next time it looks at the setting: " + string.Join(", ", later) + ". If nothing seems to happen, sign out and in again." + (changed.Any(s => s.ShowsAtOnce) ? " You see the others straight away." : ""));
        }

        if (Names(s => s.IsPolicy) is { Length: > 0 } rules)
        {
            effects.Add("Windows takes this as a rule for the PC, so it may say that your organisation manages some settings: " + rules + ".");
        }

        if (Names(s => s.Undocumented) is { Length: > 0 } unwritten)
        {
            effects.Add("Microsoft does not describe this, so an update of Windows can change or ignore it: " + unwritten + ".");
        }

        string wide = Names(s => s.Scope == SettingScope.Pc);
        effects.Add(wide.Length == 0 ? "Only your account on this PC changes." : "This applies to everyone who uses this PC: " + wide + ".");
        if (changed.Any(s => s.Scope == SettingScope.User))
        {
            effects.Add("If Windows Backup remembers your preferences, Windows may bring the change to other PCs where you use the same account.");
        }

        return [.. effects];
    }

    /// <param name="expected">How some settings will be when the plan runs, because something is put back before.</param>
    private (List<PlanStep> Steps, List<WindowsSetting> Changed, List<(string, string)> LeftOut) SettingSteps(IReadOnlyList<SettingRequest> requests, Dictionary<string, StepState>? expected)
    {
        IStepHandler handler = _handlers[typeof(SettingStep)];
        var steps = new List<PlanStep>();
        var leftOut = new List<(string, string)>();
        var changed = new List<WindowsSetting>();
        foreach ((WindowsSetting setting, SettingChoice choice) in requests.DistinctBy(r => r.Setting.Id))
        {
            var draft = new SettingStep(setting.Id, setting.Name, choice.Data, choice.Name, choice.Effect) { Before = new StepState("", "") };
            if (handler.Refuse(draft) is { } reason)
            {
                leftOut.Add((setting.Name, reason));
                continue;
            }

            StepState now = expected?.GetValueOrDefault(setting.Id) ?? handler.Observe(draft);
            if (handler.IsSatisfied(draft, now))
            {
                leftOut.Add((setting.Name, "It is already set to that."));
                continue;
            }

            steps.Add(draft with { Before = now });
            changed.Add(setting);
        }

        return (steps, changed, leftOut);
    }

    /// <summary>When a folder is selected together with something inside it, the folder already covers it.</summary>
    private static IEnumerable<T> WithoutNested<T>(IEnumerable<T> requests, Func<T, string> path, Func<T, bool> isDirectory)
    {
        T[] all = [.. requests.DistinctBy(path, StringComparer.OrdinalIgnoreCase)];
        var folders = all.Where(isDirectory).Select(r => Path.TrimEndingDirectorySeparator(path(r))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(r =>
        {
            for (string? parent = Path.GetDirectoryName(path(r)); parent is not null; parent = Path.GetDirectoryName(parent))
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
