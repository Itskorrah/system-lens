using System.Text.RegularExpressions;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.Formatting;
using SystemLens.Core.Machine;

namespace SystemLens.Core.Changes;

/// <summary>Puts the records of all sources on one timeline. The same change seen by two sources becomes one entry.</summary>
public static partial class TimelineBuilder
{
    public static readonly TimeSpan Period = TimeSpan.FromDays(30);

    /// <summary>A problem that returns after this long counts as having started again.</summary>
    public static readonly TimeSpan QuietTime = TimeSpan.FromDays(7);

    /// <summary>Changes this close together were most likely one session, such as an evening of updates.</summary>
    private static readonly TimeSpan SameSession = TimeSpan.FromMinutes(30);
    private const int ManyApps = 4;

    /// <summary>Microsoft gives every update of its virus definitions this number.</summary>
    private const string VirusDefinitions = "KB2267602";

    public static Timeline Build(WindowsRecords windows, OwnRecords own, DateTimeOffset now, TimeZoneInfo zone)
    {
        DateTimeOffset from = now - Period;
        ActionRun[] runs = [.. own.Runs.OrEmpty.Where(r => r.Steps.Any(s => s.Result.Status is StepStatus.Succeeded or StepStatus.Unverified or StepStatus.Restored || s.Result.CanRestore))];
        NoticedChange[] noticed = [.. own.Noticed.OrEmpty.Where(n => !runs.Any(r => Made(r, n)))];
        SlowCheck slow = SlowPeriods.Find(own.Minutes.OrEmpty, zone);

        Change[] drivers = [.. Drivers(windows.Drivers.OrEmpty)];
        var changes = new List<Change>();
        changes.AddRange(Apps(windows, noticed, runs, zone));
        changes.AddRange(Updates(windows, drivers, zone));
        changes.AddRange(Batches(drivers, SameSession, 2, n => $"{n} drivers were installed"));
        changes.AddRange(noticed.Where(n => n.Part != StatePart.Apps).Select(Describe));
        changes.AddRange(runs.Select(Describe));
        changes.AddRange(windows.Clock.OrEmpty.Where(IsRealClockChange).Select(Describe));

        // A date in the future is a mistake of whoever wrote it, so nothing can be said about it.
        DateTimeOffset end = ChangeTime.On(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime), zone).To;
        return new Timeline
        {
            From = from,
            Now = now,
            Changes = [.. changes.Where(c => c.When.To >= from && c.When.To <= end).OrderByDescending(c => c.When.To).ThenByDescending(c => c.When.From)],
            Problems = [.. Problems(windows, slow, from).OrderByDescending(p => p.Last)],
            Sources = SourceReports.Of(windows, own, slow, from),
        };
    }

    // Problems.

    private static IEnumerable<Problem> Problems(WindowsRecords windows, SlowCheck slow, DateTimeOffset from)
    {
        IEnumerable<Problem> Of(Reading<StabilityEvent> reading, ChangeSource source) => reading.OrEmpty
            .GroupBy(e => (e.Kind, App: e.AppName?.ToUpperInvariant()))
            .SelectMany(g => Episodes([.. g.OrderBy(e => e.At).Select(e => new Occurrence(e.At, e.Detail))], new Problem
            {
                Kind = Kind(g.Key.Kind),
                Title = Title(g.First()),
                App = g.First().AppName,
                BelongsTo = g.Select(e => Owner(e.AppPath, windows.Apps.OrEmpty)).FirstOrDefault(o => o is not null),
                Occurrences = [],
                Source = source,
                RecordedSince = Later(reading.Since, from),
            }));

        return Of(windows.AppFailures, ChangeSource.AppFailures)
            .Concat(Of(windows.Shutdowns, ChangeSource.Shutdowns))
            .Concat(slow.Periods.GroupBy(p => p.Measure).SelectMany(g => Episodes([.. g.Select(p => new Occurrence(p.From, Describe(p)))], new Problem
            {
                Kind = ProblemKind.Slow,
                Title = "Probably slow: " + Limit(g.Key),
                Occurrences = [],
                Source = ChangeSource.Activity,
                RecordedSince = Later(slow.JudgedFrom, from),
            })));
    }

    /// <summary>The app in whose folder a program is. Many programs have a name that says nothing about their app.</summary>
    private static string? Owner(string? path, IEnumerable<InstalledApp> apps)
    {
        if (path is null)
        {
            return null;
        }

        if (StoreFolder().Match(path) is { Success: true } store)
        {
            string family = store.Groups[1].Value + "_" + store.Groups[2].Value;
            return apps.FirstOrDefault(a => a.Kind == AppKind.Store && a.Id.Equals(family, StringComparison.OrdinalIgnoreCase))?.Name;
        }

        // The deepest folder wins, because the folder of a maker can hold several apps.
        return apps.Where(a => a.InstallLocation?.TrimEnd('\\') is { Length: > 3 } folder && !SharedFolder().IsMatch(folder) && path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)).MaxBy(a => a.InstallLocation!.Length)?.Name;
    }

    private static IEnumerable<Problem> Episodes(IReadOnlyList<Occurrence> all, Problem like)
    {
        int start = 0;
        for (int i = 1; i <= all.Count; i++)
        {
            if (i == all.Count || all[i].At - all[i - 1].At >= QuietTime)
            {
                yield return like with { Occurrences = [.. all.Skip(start).Take(i - start)], EarlierAt = start > 0 ? all[start - 1].At : null };
                start = i;
            }
        }
    }

    private static DateTimeOffset Later(DateTimeOffset? one, DateTimeOffset other) => one > other ? one.Value : other;

    private static ProblemKind Kind(StabilityKind kind) => kind switch
    {
        StabilityKind.UnexpectedShutdown => ProblemKind.UnexpectedShutdown,
        StabilityKind.SystemCrash => ProblemKind.SystemCrash,
        StabilityKind.AppCrash => ProblemKind.AppCrash,
        _ => ProblemKind.AppHang,
    };

    public static string Title(StabilityEvent e) => e.Kind switch
    {
        StabilityKind.UnexpectedShutdown => "Windows did not shut down cleanly",
        StabilityKind.SystemCrash => "Windows crashed",
        StabilityKind.AppCrash => (e.AppName ?? "An app") + " crashed",
        _ => (e.AppName ?? "An app") + " stopped responding",
    };

    private static string Limit(Measure measure) => measure switch { Measure.Processor => "processor at its limit", Measure.Memory => "memory nearly full", _ => "disk busy without a pause" };

    private static string Describe(SlowPeriod p) => p.Measure == Measure.Disk
        ? $"Busy {Format.Percent(p.Average)} of the time for {Format.Duration(p.Length)}, usually below {Format.Percent(p.Usual)}"
        : $"{Format.Percent(p.Average)} in use for {Format.Duration(p.Length)}, usually below {Format.Percent(p.Usual)}";

    // Apps. Four sources can see the same change: the installer, the app's own record, the Store and SystemLens.

    private enum AppAct { InstalledOrUpdated, Installed, Updated, Removed }

    /// <summary>An app is recognised by its name, because an installer, the Store and the list of apps each use another ID for it.</summary>
    private sealed record AppFact(string Name, AppAct Act, ChangeTime When, ChangeSource Source, string? Before = null, string? After = null)
    {
        public string Key { get; } = ChangeNames.AppKey(Name);
        public bool IsSharedPart { get; init; }
        public IReadOnlyList<ChangeSource> Sources { get; init; } = [Source];

        public string Title => Act switch
        {
            AppAct.Installed => $"{Name} was installed" + (After is null ? "" : $", version {After}"),
            AppAct.Removed => $"{Name} was removed",
            AppAct.Updated when Before is not null && After is not null => $"{Name} was updated from {Before} to {After}",
            AppAct.Updated => $"{Name} was updated" + (After is null ? "" : $" to {After}"),
            _ => $"{Name} was installed or updated" + (After is null ? "" : $", now version {After}"),
        };
    }

    private static IEnumerable<Change> Apps(WindowsRecords windows, IReadOnlyList<NoticedChange> noticed, IReadOnlyList<ActionRun> runs, TimeZoneInfo zone)
    {
        InstalledApp[] apps = [.. windows.Apps.OrEmpty];
        List<AppFact> facts = InstallerFacts(windows.Installers.OrEmpty);
        facts.AddRange(windows.Updates.OrEmpty.Where(u => u.FromStore).Select(u => StoreFact(u, apps)));
        foreach (InstalledApp app in apps.Where(a => !a.IsSystemComponent))
        {
            if ((app.InstalledAt is { } at ? ChangeTime.At(at) : app.InstalledOn is { } day ? ChangeTime.On(day, zone) : null) is { } when)
            {
                Add(facts, new AppFact(app.Name, AppAct.InstalledOrUpdated, when, ChangeSource.AppRecords, null, app.Version) { IsSharedPart = app.Kind == AppKind.Store && SharedPart().IsMatch(app.Id) });
            }
        }

        foreach (NoticedChange change in noticed.Where(n => n.Part == StatePart.Apps))
        {
            AppAct act = change.Act switch { NoticedAct.Added => AppAct.Installed, NoticedAct.Removed => AppAct.Removed, _ => AppAct.Updated };
            Add(facts, new AppFact(change.Name, act, new ChangeTime(change.From, change.Until, TimePrecision.Between), ChangeSource.Memory, change.Before, change.After));
        }

        // What SystemLens did itself is listed with its way back.
        facts.RemoveAll(f => runs.Any(r => f.When.Overlaps(new ChangeTime(r.StartedAt, r.FinishedAt ?? r.StartedAt, TimePrecision.Between), TimeSpan.FromMinutes(2)) && r.Steps.Any(s => Made(s, f))));

        // The Store does not say whether an app was new. If it was there before, it was not.
        for (int i = 0; i < facts.Count; i++)
        {
            if (facts[i].Act == AppAct.InstalledOrUpdated && facts.Where(f => f.Key == facts[i].Key && f.When.To < facts[i].When.From).MaxBy(f => f.When.To) is { Act: not AppAct.Removed })
            {
                facts[i] = facts[i] with { Act = AppAct.Updated };
            }
        }

        IEnumerable<Change> Single(Func<AppFact, bool> which) => facts.Where(which).Select(f => new Change
        {
            Kind = ChangeKind.App,
            When = f.When,
            Title = f.Title,
            Apps = [f.Name],
            Sources = f.Sources,
            IsRoutine = f.IsSharedPart,
            Action = new FindingAction("Open Apps", "apps"),
        });

        string Many(int count) => $"{count} apps were installed, updated or removed";
        return Single(f => f.IsSharedPart).Concat(Batches(Single(f => !f.IsSharedPart && f.When.Precision == TimePrecision.Exact), SameSession, ManyApps, Many))
            .Concat(Single(f => !f.IsSharedPart && f.When.Precision != TimePrecision.Exact).GroupBy(c => c.When).SelectMany(g => Batches(g, SameSession, ManyApps, Many)));
    }

    /// <summary>Adds a fact, or joins it with one that describes the same change.</summary>
    private static void Add(List<AppFact> facts, AppFact fact)
    {
        // Installers write the date and the event a moment apart, which can be on both sides of midnight.
        TimeSpan slack = TimeSpan.FromMinutes(10);
        int same = facts.FindLastIndex(f => f.Key == fact.Key && f.When.Overlaps(fact.When, slack) && Agree(f, fact));
        if (same < 0)
        {
            facts.Add(fact);
            return;
        }

        AppFact known = facts[same];
        bool clearer = known.Act == AppAct.InstalledOrUpdated && fact.Act != AppAct.InstalledOrUpdated;
        facts[same] = (clearer ? fact : known) with
        {
            Before = known.Before ?? fact.Before,
            After = fact.After ?? known.After,
            When = known.When.Narrow(fact.When),
            Sources = [.. known.Sources.Union(fact.Sources)],
        };
    }

    private static bool Agree(AppFact one, AppFact other) =>
        one.Act == other.Act
        || (one.Act == AppAct.InstalledOrUpdated && other.Act != AppAct.Removed)
        || (other.Act == AppAct.InstalledOrUpdated && one.Act != AppAct.Removed)
        || (one.Act != AppAct.Removed && other.Act != AppAct.Removed && one.Source != other.Source);

    /// <summary>
    /// Most installers replace a version by installing the new one and removing the old one, in either order. The same
    /// version removed again is a real removal.
    /// </summary>
    private static List<AppFact> InstallerFacts(IEnumerable<InstallerRecord> records)
    {
        var facts = new List<AppFact>();
        foreach (InstallerRecord record in records.OrderBy(r => r.At))
        {
            bool removed = record.Act == InstallerAct.Removed;
            var fact = new AppFact(record.Name, removed ? AppAct.Removed : record.Act == InstallerAct.Installed ? AppAct.Installed : AppAct.Updated, ChangeTime.At(record.At), ChangeSource.Installer, removed ? record.Version : null, removed ? null : record.Version);
            int last = facts.FindLastIndex(f => f.Key == fact.Key && record.At - f.When.To < TimeSpan.FromMinutes(10));
            AppFact? known = last < 0 ? null : facts[last];
            if (known is { Act: AppAct.Removed } && !removed)
            {
                facts[last] = known.Before == fact.After ? fact : fact with { Act = AppAct.Updated, Before = known.Before };
            }
            else if (known is { Act: AppAct.Installed or AppAct.Updated } && removed && known.After != fact.Before)
            {
                facts[last] = known with { Act = AppAct.Updated, Before = known.Before ?? fact.Before };
            }
            else if (known?.Title != fact.Title)
            {
                facts.Add(fact);
            }
        }

        return facts;
    }

    /// <summary>The Store names an update by product ID and package name, such as "9NBLGGH4NNS1-Microsoft.DesktopAppInstaller".</summary>
    private static AppFact StoreFact(UpdateRecord update, IReadOnlyList<InstalledApp> apps)
    {
        string package = StoreTitle().Replace(update.Title, "");
        InstalledApp? app = apps.FirstOrDefault(a => a.Kind == AppKind.Store && a.Id.StartsWith(package + "_", StringComparison.OrdinalIgnoreCase));
        return new AppFact(app?.Name ?? package, AppAct.InstalledOrUpdated, ChangeTime.At(update.At), ChangeSource.WindowsUpdate) { IsSharedPart = SharedPart().IsMatch(package) };
    }

    // Windows and drivers.

    private static IEnumerable<Change> Updates(WindowsRecords windows, IReadOnlyList<Change> drivers, TimeZoneInfo zone)
    {
        var history = new FindingAction("Open Windows Update history", "ms-settings:windowsupdate-history");
        if (windows.WindowsSetUpAt is { } setUp)
        {
            yield return new Change { Kind = ChangeKind.WindowsUpdate, When = ChangeTime.At(setUp), Title = "This version of Windows was installed", Sources = [ChangeSource.WindowsUpdate] };
        }

        UpdateRecord[] updates = [.. windows.Updates.OrEmpty.Where(u => !u.FromStore).OrderBy(u => u.At)];
        foreach (UpdateRecord update in updates.Where(u => !u.Title.Contains(VirusDefinitions, StringComparison.OrdinalIgnoreCase)))
        {
            bool isDriver = DriverTitle().IsMatch(update.Title);
            Match version = VersionAtEnd().Match(update.Title);
            if (isDriver && version.Success && drivers.Any(d => d.Title.EndsWith("version " + version.Value, StringComparison.Ordinal) && (d.When.From - update.At).Duration() < TimeSpan.FromDays(1)))
            {
                continue; // The record of the device says which one it was.
            }

            yield return new Change
            {
                Kind = isDriver ? ChangeKind.Driver : ChangeKind.WindowsUpdate,
                When = ChangeTime.At(update.At),
                Title = update.Title + (isDriver ? " was installed by Windows Update" : " was installed"),
                Sources = [ChangeSource.WindowsUpdate],
                Action = history,
            };
        }

        foreach (var day in updates.Where(u => u.Title.Contains(VirusDefinitions, StringComparison.OrdinalIgnoreCase)).GroupBy(u => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(u.At, zone).DateTime)))
        {
            yield return new Change
            {
                Kind = ChangeKind.WindowsUpdate,
                When = ChangeTime.At(day.Last().At),
                Title = "Virus definitions of Microsoft Defender were updated" + (day.Count() > 1 ? $" {day.Count()} times that day" : ""),
                Sources = [ChangeSource.WindowsUpdate],
                IsRoutine = true,
                Action = history,
            };
        }
    }

    /// <summary>Several devices often share one driver package, so a package is one entry.</summary>
    private static IEnumerable<Change> Drivers(IEnumerable<DriverRecord> records) => records.GroupBy(r => (r.Package.ToUpperInvariant(), r.Version)).Select(package =>
    {
        DriverRecord latest = package.MaxBy(r => r.InstalledAt)!;
        bool isNew = package.All(r => r.FirstInstalledAt is { } first && r.InstalledAt - first < TimeSpan.FromMinutes(10));
        int others = package.Select(r => r.Device).Distinct().Count() - 1;
        return new Change
        {
            Kind = ChangeKind.Driver,
            When = ChangeTime.At(latest.InstalledAt),
            Title = latest.Device + (others > 0 ? $" and {Format.Plural(others, "more device", "more devices")}" : "") + (isNew ? " set up for the first time" : " got a new driver") + (latest.Version is null ? "" : $", version {latest.Version}"),
            Sources = [ChangeSource.DriverRecords],
        };
    });

    /// <summary>After sleep Windows takes the time from the hardware clock, which looks like a jump ahead. That is not a change.</summary>
    internal static bool IsRealClockChange(ClockRecord clock) =>
        (clock.After - clock.Before).Duration() >= TimeSpan.FromMinutes(5) && (clock.BySoftware || clock.After < clock.Before);

    private static Change Describe(ClockRecord clock) => new()
    {
        Kind = ChangeKind.Clock,
        When = ChangeTime.At(clock.After),
        Title = $"The clock was set {(clock.After < clock.Before ? "back" : "ahead")} by {Format.Duration((clock.After - clock.Before).Duration())}",
        Sources = [ChangeSource.ClockEvents],
    };

    // What SystemLens noticed or did.

    private static Change Describe(NoticedChange n) => new()
    {
        Kind = n.Part == StatePart.Startup ? ChangeKind.Startup : ChangeKind.Setting,
        When = new ChangeTime(n.From, n.Until, TimePrecision.Between),
        Title = n.Act switch
        {
            NoticedAct.Added => $"{n.Name} was added to the apps that start with Windows",
            NoticedAct.Removed => $"{n.Name} no longer starts with Windows, because its entry is gone",
            NoticedAct.TurnedOn => $"{n.Name} was turned on at sign-in",
            NoticedAct.TurnedOff => $"{n.Name} was turned off at sign-in",
            NoticedAct.RunsOther => $"{n.Name} starts something else at sign-in than before",
            _ => $"{n.Name} changed from {n.Before} to {n.After}",
        },
        Apps = n.Part == StatePart.Startup ? [n.Name] : [],
        Sources = [ChangeSource.Memory],
        Action = n.Part == StatePart.Startup ? new FindingAction("Open Startup apps", "startup") : new FindingAction("Open Windows settings", "windows-settings"),
    };

    private static Change Describe(ActionRun run) => new()
    {
        Kind = ChangeKind.BySystemLens,
        When = ChangeTime.At(run.StartedAt),
        Title = "SystemLens: " + run.Plan.Title + (run.Steps.All(s => s.Result.Status is not (StepStatus.Succeeded or StepStatus.Unverified or StepStatus.Started)) ? ", put back later" : ""),
        Parts = run.Steps.Count > 1 ? [.. run.Steps.Select(s => s.Step.Target)] : [],
        Apps = [.. AppsOf(run)],
        Sources = [ChangeSource.SystemLens],
        Action = new FindingAction(run.CanRestore ? "Undo it in History" : "Open History", "history"),
    };

    private static IEnumerable<string> AppsOf(ActionRun run) => run.Steps.SelectMany<StepRecord, string>(s => s.Step switch
    {
        UpdateStep update => [update.Name],
        InstallStep install => [install.Name],
        RemoveAppStep remove => [remove.Name, remove.FamilyName],
        UninstallStep uninstall => [uninstall.Name, uninstall.Entry],
        StartupStep startup => [startup.Name],
        _ => [],
    });

    /// <summary>True when the step may have changed something. A skipped or failed one explains nothing.</summary>
    private static bool Took(StepRecord step) => step.Result.Status is not (StepStatus.NotRun or StepStatus.SkippedChanged or StepStatus.Failed);

    /// <summary>True when this step is what happened to the app. Switching its startup entry is not.</summary>
    private static bool Made(StepRecord step, AppFact fact)
    {
        (string[] names, bool removes) = step.Step switch
        {
            UpdateStep update => ([update.Name], false),
            InstallStep install => ([install.Name], false),
            RemoveAppStep remove => ([remove.Name, remove.FamilyName], true),
            UninstallStep uninstall => ([uninstall.Name, uninstall.Entry], true),
            _ => (Array.Empty<string>(), false),
        };
        return Took(step) && removes == (fact.Act == AppAct.Removed) && names.Any(n => ChangeNames.AppKey(n) == fact.Key);
    }

    /// <summary>True when this run explains what was noticed, so it is not listed twice.</summary>
    private static bool Made(ActionRun run, NoticedChange n) => run.StartedAt <= n.Until && run.Steps.Where(Took).Any(s =>
    {
        bool putBack = s.Result.Status == StepStatus.Restored;
        bool inTime = run.StartedAt >= n.From - TimeSpan.FromMinutes(1);
        return (s.Step, n.Part) switch
        {
            (SettingStep setting, StatePart.Settings) => setting.SettingId == n.Id && ((inTime && setting.Choice == n.After) || (putBack && setting.Choice == n.Before)),
            (StartupStep startup, StatePart.Startup) => startup.Source + "/" + startup.Name == n.Id && ((inTime && n.Act == Switched(startup.Enable)) || (putBack && n.Act == Switched(!startup.Enable))),
            _ => false, // Apps are compared with the other sources of apps first.
        };
    });

    private static NoticedAct Switched(bool on) => on ? NoticedAct.TurnedOn : NoticedAct.TurnedOff;

    private static IEnumerable<Change> Batches(IEnumerable<Change> changes, TimeSpan apart, int least, Func<int, string> title)
    {
        var batch = new List<Change>();
        foreach (Change change in changes.OrderBy(c => c.When.From).ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            if (batch.Count > 0 && change.When.From - batch[^1].When.To > apart)
            {
                foreach (Change done in Join(batch, least, title))
                {
                    yield return done;
                }

                batch.Clear();
            }

            batch.Add(change);
        }

        foreach (Change done in Join(batch, least, title))
        {
            yield return done;
        }
    }

    private static IEnumerable<Change> Join(List<Change> batch, int least, Func<int, string> title) => batch.Count < least ? [.. batch] :
    [
        batch[0] with
        {
            When = batch[0].When with { To = batch[^1].When.To },
            Title = title(batch.Count),
            Parts = [.. batch.Select(c => c.Title)],
            Apps = [.. batch.SelectMany(c => c.Apps).Distinct()],
            Sources = [.. batch.SelectMany(c => c.Sources).Distinct()],
        },
    ];

    [GeneratedRegex("^[0-9A-Z]{12}-")]
    private static partial Regex StoreTitle();

    /// <summary>Parts that apps share. They come with the apps that need them.</summary>
    [GeneratedRegex(@"^Microsoft\.(VCLibs|NET\.Native|UI\.Xaml|WindowsAppRuntime|DirectXRuntime|Services\.Store\.Engagement|Winget\.Source)")]
    private static partial Regex SharedPart();

    /// <summary>Some installers state the folder of all programs as their own.</summary>
    [GeneratedRegex(@"\\(Program Files( \(x86\))?|ProgramData|Users|Windows|System32|SysWOW64)$", RegexOptions.IgnoreCase)]
    private static partial Regex SharedFolder();

    [GeneratedRegex(@"\\WindowsApps\\([^_\\]+)_[^\\]*_([a-z0-9]{13})\\", RegexOptions.IgnoreCase)]
    private static partial Regex StoreFolder();

    /// <summary>Windows Update names drivers "Maker - Class - Version" or "Maker ... Driver Update (Version)", in every language.</summary>
    [GeneratedRegex(@" - [^-]+ - \d+(\.\d+)+$|Driver Update \(\d+(\.\d+)+\)$")]
    private static partial Regex DriverTitle();

    [GeneratedRegex(@"\d+(\.\d+)+(?=\)?$)")]
    private static partial Regex VersionAtEnd();
}
