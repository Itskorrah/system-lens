using SystemLens.Core.Formatting;

namespace SystemLens.Core.Changes;

/// <summary>Says for every source what it shows, how far back it reaches and what it cannot show.</summary>
internal static class SourceReports
{
    private const string Minute = "To the second.";
    private const string LatestOnly = "Only the latest change of each";

    public static IReadOnlyList<SourceReport> Of(WindowsRecords windows, OwnRecords own, SlowCheck slow, DateTimeOffset from) =>
    [
        From(windows.Updates, ChangeSource.WindowsUpdate, "Windows Update", "Windows updates, drivers and Store apps that Windows Update installed", "Event Viewer, System log", Minute,
            "Updates that failed, that were removed, or that were installed from a file.", "update", "updates"),
        From(windows.Installers, ChangeSource.Installer, "Windows Installer", "Apps installed, patched or removed by an .msi file", "Event Viewer, Application log", Minute,
            "Apps with a setup program of their own. Those are many.", "entry", "entries"),
        From(windows.Apps, ChangeSource.AppRecords, "Records of installed apps", "When each app was last installed or updated", "The list behind Installed apps in Windows", "The date only. Store apps to the second.",
            "Earlier updates, removed apps, and apps that give no date.", "app", "apps", LatestOnly + " app"),
        From(windows.Drivers, ChangeSource.DriverRecords, "Records of devices", "When a device got its current driver", "Device Manager, the Events tab of a device", Minute,
            "Earlier drivers, removed devices, and drivers that come with Windows.", "device", "devices", LatestOnly + " device"),
        From(windows.AppFailures, ChangeSource.AppFailures, "App crashes", "Apps that crashed or stopped responding", "Event Viewer, Application log", Minute,
            "Apps that closed without an error report.", "entry", "entries"),
        From(windows.Shutdowns, ChangeSource.Shutdowns, "Unexpected shutdowns", "Times when Windows did not shut down cleanly", "Event Viewer, System log", "Recorded at the next start, so the shutdown itself was earlier.",
            "Why it happened. A power cut, a held power button and a crash can look the same.", "entry", "entries"),
        From(windows.Clock, ChangeSource.ClockEvents, "Clock changes", "Times when the clock was set to another time", "Event Viewer, System log", Minute,
            "Small corrections are left out.", "record", "records"),
        From(own.Noticed, ChangeSource.Memory, "What SystemLens noticed", "Startup entries, settings and apps that differ from the last look", "The history file of SystemLens", "Between two looks. SystemLens only looks while it is open.",
            "Changes that were reversed between two looks, and settings that are not on the Windows settings page.", "change", "changes"),
        From(own.Runs, ChangeSource.SystemLens, "What SystemLens did", "Changes you made with SystemLens", "History", Minute, "Nothing is left out.", "change", "changes", "Everything since SystemLens was first used"),
        Slow(own, slow, from),
    ];

    private static SourceReport From<T>(Reading<T> reading, ChangeSource source, string name, string shows, string place, string exactness, string limits, string one, string many, string reach = "") =>
        reading.Items is null || reading.IsOff
            ? new SourceReport(source, name, shows, place, reading.IsOff ? SourceState.Off : SourceState.Missing, reading.Since, "", exactness, limits, reading.Problem ?? "Could not be read.")
            : new SourceReport(source, name, shows, place, SourceState.Read, reading.Since, reach, exactness, limits, Format.Plural(reading.Items.Count, one, many) + " read." + (reading.Problem is null ? "" : " " + reading.Problem));

    private static SourceReport Slow(OwnRecords own, SlowCheck slow, DateTimeOffset from)
    {
        SourceReport report = From(own.Minutes, ChangeSource.Activity, "Slow periods", "Times when the processor, memory or disk was at its limit for ten minutes or more, which is unusual for this PC", "The history file of SystemLens", "To the minute.",
            "Any time when SystemLens was closed, and slowness with another reason, such as the internet connection or graphics.", "minute", "minutes");
        return report.State != SourceState.Read ? report
            : slow.JudgedFrom is { } judged ? report with { Since = judged > from ? judged : from }
            : report with
            {
                State = SourceState.Missing,
                Note = $"Not enough recorded yet to know what is usual here: {Format.Plural(slow.RecordedMinutes, "minute", "minutes")} on {Format.Plural(slow.RecordedDays, "day", "days")}. It takes {SlowPeriods.MinutesNeeded} minutes on {SlowPeriods.DaysNeeded} days, with SystemLens open.",
            };
    }
}
