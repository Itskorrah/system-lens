using System.Globalization;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Changes;

/// <summary>How well a change fits a problem that began after it. None of these means that it was the cause.</summary>
public enum Fit
{
    /// <summary>The app that fails is the one that changed.</summary>
    SameApp,
    /// <summary>It came before, and nothing else links the two.</summary>
    OnlyTiming,
    /// <summary>It may also have happened after the problem.</summary>
    OrderUnknown,
    /// <summary>The problem was recorded before this change as well.</summary>
    ProblemIsOlder,
}

/// <param name="Gap">How long before the problem, or null when the order is not known.</param>
/// <param name="Sureness">How sure this is, in words.</param>
public sealed record EarlierChange(Change Change, Fit Fit, string? Gap, string Sureness);

/// <summary>What is known about the days before a problem began.</summary>
/// <param name="Remark">What the timing is worth on this PC, or null when nothing depends on the timing alone.</param>
/// <param name="Checks">What the user can do to find out, for each kind of change in the list.</param>
/// <param name="Unknown">What could not be read or does not reach back far enough. Without it, an empty list could look like "nothing changed".</param>
/// <param name="Look">Where Windows shows the problem itself.</param>
public sealed record HappenedBefore(Problem Problem, IReadOnlyList<EarlierChange> Changes, string? Remark, IReadOnlyList<string> Checks, IReadOnlyList<string> Unknown, string Look)
{
    /// <summary>How long before a problem a change is still listed.</summary>
    public static readonly TimeSpan Lookback = TimeSpan.FromDays(3);

    /// <summary>A source of changes on this PC, as opposed to a source of problems.</summary>
    private static readonly ChangeSource[] ChangeSources = [ChangeSource.WindowsUpdate, ChangeSource.Installer, ChangeSource.AppRecords, ChangeSource.DriverRecords, ChangeSource.Memory, ChangeSource.SystemLens];

    public static HappenedBefore Of(Problem problem, Timeline timeline, TimeZoneInfo zone)
    {
        Change[] near = [.. timeline.Changes.Where(c => !c.IsRoutine && c.Kind != ChangeKind.Clock && c.When.MayBeBefore(problem.First) && c.When.To >= problem.First - Lookback)];
        EarlierChange[] judged = [.. near.Select(c => Judge(c, problem, zone)).OrderBy(c => c.Fit).ThenByDescending(c => c.Change.When.To)];
        ChangeKind[] timed = [.. judged.Where(c => c.Fit == Fit.OnlyTiming).Select(c => c.Change.Kind).Distinct()];
        return new HappenedBefore(
            problem,
            judged,
            timed.Length == 0 ? null : timed.All(k => IsRare(k, timeline)) ? "Where only the timing fits, nothing else links the change to the problem." : "Where only the timing fits, nothing else links the change to the problem. This PC changes every few days, so there is nearly always something that came before.",
            [.. judged.Select(c => c.Change.Kind).Distinct().Select(HowToCheck)],
            [.. WhatIsUnknown(problem, timeline, zone)],
            LookAt(problem, zone));
    }

    /// <summary>
    /// The problem that is most worth a look, with the change that came before it, or null when nothing stands out.
    /// Changes happen on most PCs every few days, so one before a problem is not remarkable by itself.
    /// </summary>
    public static (HappenedBefore Before, EarlierChange Change)? Standout(Timeline timeline, TimeZoneInfo zone) => timeline.Problems
        .Where(p => p.EarlierAt is null && p.First - p.RecordedSince >= TimelineBuilder.QuietTime)
        .Select(p => Of(p, timeline, zone))
        .Where(b => b.Changes.Count > 0)
        .Select(b => (Before: b, Change: b.Changes[0]))
        .Where(s => s.Before.Problem.Occurrences.Count > 1 && (s.Change.Fit == Fit.SameApp || (s.Change.Fit == Fit.OnlyTiming && IsRare(s.Change.Change.Kind, timeline))))
        .OrderBy(s => s.Change.Fit)
        .ThenByDescending(s => s.Before.Problem.Occurrences.Count)
        .ThenByDescending(s => s.Before.Problem.Last)
        .Select(s => ((HappenedBefore, EarlierChange)?)s)
        .FirstOrDefault();

    private static EarlierChange Judge(Change change, Problem problem, TimeZoneInfo zone)
    {
        bool sameApp = change.Apps.Any(a => (problem.App is { } program && ChangeNames.IsProgramOf(program, a)) || (problem.BelongsTo is { } owner && ChangeNames.AppKey(owner) == ChangeNames.AppKey(a)));
        Fit fit = !change.When.IsBefore(problem.First) ? Fit.OrderUnknown
            : problem.EarlierAt is not null ? Fit.ProblemIsOlder
            : sameApp ? Fit.SameApp
            : Fit.OnlyTiming;
        string same = sameApp ? "It is the same app. " : "";
        return new EarlierChange(change, fit, fit == Fit.OrderUnknown ? null : GapBefore(change, problem), fit switch
        {
            Fit.SameApp => "It is the same app, which is a good hint, but no proof.",
            Fit.OrderUnknown when change.When.Precision == TimePrecision.Day => same + "Only the date of this change is known, so it may have come after the problem.",
            Fit.OrderUnknown when change.When.Precision == TimePrecision.Exact => same + "It was still going on when the problem began.",
            Fit.OrderUnknown => same + "Noticed between two looks at the PC. The problem began in that time too, so either may have come first.",
            Fit.ProblemIsOlder => same + $"The problem was already recorded on {Date(problem.EarlierAt!.Value, zone)}, so this change probably did not start it.",
            _ => "Only the timing fits.",
        });
    }

    private static string GapBefore(Change change, Problem problem)
    {
        TimeSpan gap = problem.First - change.When.To;
        return change.When.Precision == TimePrecision.Exact ? Format.Duration(gap) + " before"
            : gap >= TimeSpan.FromDays(1) ? $"at least {Format.Plural(gap.Days, "day", "days")} before"
            : change.When.Precision == TimePrecision.Day ? "the day before"
            : $"less than {Format.Duration(TimeSpan.FromHours(Math.Ceiling((problem.First - change.When.From).TotalHours)))} before";
    }

    /// <summary>True when most stretches of three days have no such change, so that one shortly before a problem means something.</summary>
    private static bool IsRare(ChangeKind kind, Timeline timeline)
    {
        Change[] same = [.. timeline.Changes.Where(c => c.Kind == kind && !c.IsRoutine)];
        int days = (int)(timeline.Now - timeline.From).TotalDays;
        int covered = Enumerable.Range(1, days).Select(d => timeline.From.AddDays(d)).Count(d => same.Any(c => c.When.To <= d && c.When.To > d - Lookback));
        return covered * 3 <= days;
    }

    private static string HowToCheck(ChangeKind kind) => kind switch
    {
        ChangeKind.App => "Look on the maker's website for known problems of this version and for a newer one. If the problem stays away while the app is closed or removed, that speaks for a link.",
        ChangeKind.WindowsUpdate => "Look up the KB number on Microsoft's website, which lists the known problems of each update. Windows Update history also has \"Uninstall updates\" for those that can be removed.",
        ChangeKind.Driver => "In Device Manager, open the device and then its Driver tab. \"Roll Back Driver\" is available when Windows kept the previous one. If the problem then stays away, that speaks for a link.",
        ChangeKind.Startup => "Turn the entry off under Startup apps, restart, and see whether the problem stays away.",
        ChangeKind.Setting => "Switch the setting back and see whether the problem stays away.",
        _ => "If it can be undone in History, undo it and see whether the problem stays away.",
    };

    private static IEnumerable<string> WhatIsUnknown(Problem problem, Timeline timeline, TimeZoneInfo zone)
    {
        DateTimeOffset start = problem.First - Lookback;
        foreach (SourceReport source in timeline.Sources.Where(s => ChangeSources.Contains(s.Source)))
        {
            if (source.State != SourceState.Read)
            {
                yield return $"{source.Name}: {source.Note}";
            }
            else if (source.Since > start)
            {
                yield return $"{source.Name}: the record only begins on {Date(source.Since.Value, zone)}.";
            }
        }

        if (problem.EarlierAt is null && problem.First - problem.RecordedSince < TimelineBuilder.QuietTime)
        {
            yield return $"The problem may be older. Anything before {Date(problem.RecordedSince, zone)} is not in the record.";
        }

        if (timeline.Changes.Any(c => c.Kind == ChangeKind.Clock && c.When.To >= start && c.When.From <= problem.First + Lookback))
        {
            yield return "The clock of this PC was changed around that time, so the order may be wrong.";
        }
    }

    private static string LookAt(Problem problem, TimeZoneInfo zone)
    {
        string at = TimeZoneInfo.ConvertTime(problem.First, zone).ToString("d MMM yyyy, ", CultureInfo.CurrentCulture) + TimeZoneInfo.ConvertTime(problem.First, zone).ToString("t", CultureInfo.CurrentCulture);
        return problem.Kind switch
        {
            ProblemKind.UnexpectedShutdown or ProblemKind.SystemCrash => $"Event Viewer, Windows Logs, System: event 41 from Kernel-Power, {at}.",
            ProblemKind.AppCrash => $"Event Viewer, Windows Logs, Application: event 1000 from Application Error, {at}.",
            ProblemKind.AppHang => $"Event Viewer, Windows Logs, Application: event 1002 from Application Hang, {at}.",
            _ => "If you were doing something big at that time, such as a copy or an update, this is normal. The next time it is slow, open Activity here or Task Manager and see which app is at the top.",
        };
    }

    private static string Date(DateTimeOffset at, TimeZoneInfo zone) => TimeZoneInfo.ConvertTime(at, zone).ToString("d MMMM", CultureInfo.CurrentCulture);
}
