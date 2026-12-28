using System.Globalization;
using SystemLens.Core.Devices;
using SystemLens.Core.Formatting;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Diagnostics.Rules;

/// <summary>Windows needs working room for updates, paging and temporary files, so a nearly full system drive causes real failures.</summary>
public sealed class LowDiskSpaceRule : IDiagnosticRule
{
    private const long Gigabyte = 1L << 30;

    public string Id => "storage.low-space";

    public string? Missing(SystemFacts facts) => facts.Machine.Volumes.Count == 0 ? "free space" : null;

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        foreach (VolumeInfo volume in facts.Machine.Volumes.Where(v => !v.IsRemovable))
        {
            // Both limits apply, because 5% of a large drive is still plenty of room.
            bool urgent = volume.FreePercent < 5 && volume.FreeBytes < 10 * Gigabyte;
            bool low = volume.FreePercent < 10 && volume.FreeBytes < 25 * Gigabyte;
            if (!urgent && !(low && volume.IsSystem))
            {
                continue;
            }

            string drive = volume.Root.TrimEnd('\\');
            yield return new Finding
            {
                RuleId = Id,
                Subject = drive,
                Level = urgent ? FindingLevel.Attention : FindingLevel.Opportunity,
                Confidence = Confidence.Measured,
                Title = $"{drive} has {Format.Bytes(volume.FreeBytes)} left",
                Meaning = volume.IsSystem
                    ? "Windows keeps updates, memory overflow and temporary files on this drive. When it runs out, updates fail and apps can stop saving."
                    : "Apps that save to this drive will start to fail when it fills up.",
                Evidence = [$"{Format.Bytes(volume.FreeBytes)} free of {Format.Bytes(volume.TotalBytes)} ({Format.Percent(volume.FreePercent)})"],
                Limits = "This is the space right now. It does not say how fast the drive is filling.",
                HowToCheck = "Free space on the Storage page rises after you empty the Recycle Bin.",
                TopicId = "free-space",
                Actions = [new FindingAction("See what is using space", "storage")],
            };
        }
    }
}

public sealed class DriveHealthRule : IDiagnosticRule
{
    public string Id => "storage.drive-health";

    public string? Missing(SystemFacts facts) => facts.Machine.Drives.Any(d => d.Health != DriveHealth.Unknown) ? null : "drive health";

    public IEnumerable<Finding> Evaluate(SystemFacts facts) =>
        facts.Machine.Drives
            .Where(d => d.Health is DriveHealth.Warning or DriveHealth.Unhealthy)
            .Select(d => new Finding
            {
                RuleId = Id,
                Subject = $"{d.Id}|{d.Model}|{d.Health}",
                Level = FindingLevel.Attention,
                Confidence = Confidence.Measured,
                Title = $"{d.Model} reports a problem",
                Meaning = "The drive's own monitoring says it may be failing. Copy anything you cannot replace to another drive before doing anything else.",
                Evidence = [$"Windows storage health for this drive: {d.Health}"],
                Limits = "Drives can fail without any warning, and some keep working for a long time after one.",
                HowToCheck = "Run the drive maker's diagnostic tool for a detailed report.",
                TopicId = "drive-health",
            });
}

/// <summary>Event 41 and 6008 are both written for the same power loss, so they are counted by restart, not by event.</summary>
public sealed class UnexpectedShutdownRule : IDiagnosticRule
{
    public string Id => "stability.unexpected-shutdown";

    public string? Missing(SystemFacts facts) => facts.Stability is null ? "recent errors" : null;

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        DateTimeOffset since = facts.Now.AddDays(-30);
        var shutdowns = (facts.Stability ?? []).Where(e => e.Kind == StabilityKind.UnexpectedShutdown && e.At >= since).OrderByDescending(e => e.At).ToList();
        var crashes = (facts.Stability ?? []).Where(e => e.Kind == StabilityKind.SystemCrash && e.At >= since).ToList();
        if (shutdowns.Count < 2 && crashes.Count == 0)
        {
            yield break;
        }

        var evidence = new List<string>();
        if (shutdowns.Count > 0)
        {
            evidence.Add($"{Format.Plural(shutdowns.Count, "restart", "restarts")} without a clean shutdown in the last 30 days, most recently {Format.Ago(shutdowns[0].At, facts.Now)}");
        }

        if (crashes.Count > 0)
        {
            evidence.Add($"{Format.Plural(crashes.Count, "stop error", "stop errors")} (blue screen) recorded");
        }
        else
        {
            evidence.Add("No stop errors (blue screens) recorded in the same period");
        }

        yield return new Finding
        {
            RuleId = Id,
            LatestEvent = shutdowns.Concat(crashes).Max(e => e.At),
            Level = FindingLevel.Attention,
            Confidence = crashes.Count > 0 ? Confidence.Measured : Confidence.Inferred,
            Title = crashes.Count > 0
                ? $"Windows crashed {Times(crashes.Count)} in the last 30 days"
                : $"This PC lost power or was forced off {Times(shutdowns.Count)} in 30 days",
            Meaning = crashes.Count > 0
                ? "Repeated stop errors usually come from a driver, faulty memory or overheating."
                : "With no crash recorded, the usual causes are holding the power button, a power cut, a freeze, or a power supply or overheating fault.",
            Evidence = evidence,
            Limits = "Windows records that it did not shut down cleanly, not why. If you switched it off yourself, this is expected.",
            HowToCheck = "The count stops rising. Reliability Monitor in Windows shows the same events by day.",
            TopicId = "unexpected-shutdown",
            Actions = [new FindingAction("See the events", "history")],
        };
    }

    private static string Times(int count) => count == 1 ? "once" : count == 2 ? "twice" : count.ToString(CultureInfo.CurrentCulture) + " times";
}

public sealed class RepeatedAppFailureRule : IDiagnosticRule
{
    private const int Threshold = 3;

    public string Id => "stability.app-failures";

    public string? Missing(SystemFacts facts) => facts.Stability is null ? "recent errors" : null;

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        DateTimeOffset since = facts.Now.AddDays(-14);
        return (facts.Stability ?? [])
            .Where(e => e.Kind is StabilityKind.AppCrash or StabilityKind.AppHang && e.At >= since && e.AppName is not null)
            .GroupBy(e => e.AppName!, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= Threshold)
            .OrderByDescending(g => g.Count())
            .Take(3)
            .Select(g => new Finding
            {
                RuleId = Id,
                Subject = g.Key.ToUpperInvariant(),
                LatestEvent = g.Max(e => e.At),
                Level = FindingLevel.Notice,
                Confidence = Confidence.Measured,
                Title = $"{g.Key} failed {Format.Count(g.Count())} times in two weeks",
                Meaning = "An app that keeps failing usually needs an update or a reinstall. If many different apps fail, look at memory or drivers instead.",
                Evidence =
                [
                    $"{Format.Plural(g.Count(e => e.Kind == StabilityKind.AppCrash), "crash", "crashes")}, {Format.Plural(g.Count(e => e.Kind == StabilityKind.AppHang), "hang", "hangs")}",
                    "Most recent: " + Format.Ago(g.Max(e => e.At), facts.Now),
                ],
                Limits = "Some background programs crash and restart without you noticing or losing anything.",
                HowToCheck = "Update the app, then see whether new failures appear in History.",
                TopicId = "app-crash",
                Actions = [new FindingAction("See the events", "history")],
            });
    }
}

/// <summary>
/// High memory use alone is normal. Pressure means little is available and the commit charge is close to
/// its limit, sustained over the observed window.
/// </summary>
public sealed class MemoryPressureRule : IDiagnosticRule
{
    private const int MinimumSamples = 30;

    public string Id => "memory.pressure";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        SystemSample[] window = [.. facts.Recent.TakeLast(60)];
        if (window.Length < MinimumSamples)
        {
            yield break;
        }

        int pressed = window.Count(s => s.Memory.AvailableBytes < s.Memory.TotalBytes * 0.08 && s.Memory.CommitPercent > 85);
        if (pressed < window.Length * 0.8)
        {
            yield break;
        }

        MemoryReading now = window[^1].Memory;
        yield return new Finding
        {
            RuleId = Id,
            LatestEvent = facts.Machine.OperatingSystem.BootedAt,
            TimeIsEstimated = true,
            Level = FindingLevel.Attention,
            Confidence = Confidence.Measured,
            Title = "Memory is nearly exhausted",
            Meaning = "Windows is moving memory to disk to keep apps running. That makes everything feel slow. Closing the largest apps helps at once.",
            Evidence =
            [
                $"{Format.Bytes(now.AvailableBytes)} available of {Format.Bytes(now.TotalBytes)}",
                $"{Format.Bytes(now.CommittedBytes)} promised to apps of a {Format.Bytes(now.CommitLimitBytes)} limit",
            ],
            Limits = $"Based on the last {Format.Plural(window.Length, "reading", "readings")}. It may pass when a heavy task finishes.",
            HowToCheck = "Available memory on the Activity page rises after you close an app.",
            TopicId = "memory-pressure",
            Actions = [new FindingAction("See what is using memory", "activity")],
        };
    }
}

public sealed class RefreshRateRule : IDiagnosticRule
{
    public string Id => "display.refresh-rate";

    public string? Missing(SystemFacts facts) => facts.Machine.Displays.Count == 0 ? "displays" : null;

    public IEnumerable<Finding> Evaluate(SystemFacts facts) =>
        facts.Machine.Displays
            .Where(d => d.HighestRefreshHertzAtResolution >= d.RefreshHertz + 10 && d.RefreshHertz > 0)
            .Select(d => new Finding
            {
                RuleId = Id,
                Subject = d.Name,
                Level = FindingLevel.Opportunity,
                Confidence = Confidence.Measured,
                Title = $"{d.Name} runs at {d.RefreshHertz} Hz and can do {d.HighestRefreshHertzAtResolution} Hz",
                Meaning = "A higher refresh rate makes movement, scrolling and games look smoother. Windows does not always choose the highest one.",
                Evidence =
                [
                    $"Current mode: {d.Width} × {d.Height} at {d.RefreshHertz} Hz",
                    $"Highest mode offered at this resolution: {d.HighestRefreshHertzAtResolution} Hz",
                ],
                Limits = "You may have chosen the lower rate on purpose, for example to save battery. Windows Dynamic refresh rate can also show a lower number.",
                HowToCheck = "Settings shows the new rate, and moving a window looks smoother.",
                TopicId = "refresh-rate",
                Actions = [new FindingAction("Open advanced display settings", "ms-settings:display-advanced")],
            });
}

/// <summary>Memory rated above its running speed usually means the XMP or EXPO profile is off in firmware.</summary>
public sealed class MemorySpeedRule : IDiagnosticRule
{
    public string Id => "memory.speed";

    public string? Missing(SystemFacts facts) => facts.Machine.MemoryModules.Any(m => m is { RatedMegatransfers: > 0, ConfiguredMegatransfers: > 0 }) ? null : "memory speed";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        MemoryModule[] slow = [.. facts.Machine.MemoryModules.Where(m => m is { RatedMegatransfers: > 0, ConfiguredMegatransfers: > 0 } && m.ConfiguredMegatransfers < m.RatedMegatransfers * 0.95)];
        if (slow.Length == 0)
        {
            yield break;
        }

        yield return new Finding
        {
            RuleId = Id,
            Level = FindingLevel.Notice,
            Confidence = Confidence.Inferred,
            Title = $"Memory runs at {slow[0].ConfiguredMegatransfers} MT/s and reports {slow[0].RatedMegatransfers} MT/s",
            Meaning = "The faster profile, called XMP or EXPO, may be off in your PC's firmware. Turning it on can help games and other work limited by the processor. Many people never notice the difference.",
            Evidence = [.. slow.Select(m => $"{m.Slot}: {m.ConfiguredMegatransfers} of {m.RatedMegatransfers} MT/s")],
            Limits = "The firmware reports these numbers and some report them wrongly. XMP and EXPO run memory beyond the standard speed, and not every system is stable with them.",
            HowToCheck = "The This PC page shows the new speed after a restart. Compare a benchmark you care about before and after.",
            TopicId = "memory-speed",
        };
    }
}

public sealed class StorageTrendRule : IDiagnosticRule
{
    public string Id => "storage.trend";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        var history = facts.SystemVolumeHistory;
        if (history.Count < 5 || history[^1].Day.DayNumber - history[0].Day.DayNumber < 7)
        {
            yield break;
        }

        // The median of the changes between neighbouring readings. One large install moves a single change,
        // so it cannot look like steady growth the way it would in a fitted line.
        var slopes = new List<double>();
        for (int i = 1; i < history.Count; i++)
        {
            slopes.Add((history[i].FreeBytes - history[i - 1].FreeBytes) / (double)(history[i].Day.DayNumber - history[i - 1].Day.DayNumber));
        }

        slopes.Sort();
        double perDay = slopes[slopes.Count / 2];
        long free = history[^1].FreeBytes;
        double daysLeft = perDay < 0 ? free / -perDay : double.PositiveInfinity;
        if (daysLeft > 60)
        {
            yield break;
        }

        int span = history[^1].Day.DayNumber - history[0].Day.DayNumber;
        yield return new Finding
        {
            RuleId = Id,
            Level = FindingLevel.Opportunity,
            Confidence = Confidence.Inferred,
            Title = $"The Windows drive could be full in about {Format.Plural(Math.Max(1, (long)Math.Round(daysLeft / 7)), "week", "weeks")}",
            Meaning = "Free space has been falling steadily. Finding out what is growing now is easier than making room in a hurry.",
            Evidence =
            [
                $"Typical change: {Format.Bytes((long)perDay)} per day over {Format.Plural(span, "day", "days")}",
                $"{Format.Plural(history.Count, "daily reading", "daily readings")} by SystemLens, {Format.Bytes(free)} free at the last one",
            ],
            Limits = "This is an estimate that assumes the recent pattern continues.",
            HowToCheck = "Scan the drive on the Storage page and look at what grew since the last scan.",
            TopicId = "free-space",
            Actions = [new FindingAction("See what is using space", "storage")],
        };
    }
}

public sealed class RestartPendingRule : IDiagnosticRule
{
    public string Id => "windows.restart-pending";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        if (!facts.RestartPending)
        {
            yield break;
        }

        yield return new Finding
        {
            RuleId = Id,
            LatestEvent = facts.Machine.OperatingSystem.BootedAt,
            TimeIsEstimated = true,
            Level = FindingLevel.Notice,
            Confidence = Confidence.Measured,
            Title = "Windows is waiting for a restart to finish an update",
            Meaning = "Some updated files are not in use until you restart, and that can include security fixes.",
            Evidence = ["Windows has marked a restart as required", $"Running for {Format.Duration(facts.Now - facts.Machine.OperatingSystem.BootedAt)}"],
            Limits = "Shutting down does not always count, because Fast Startup saves part of Windows. Choose Restart.",
            HowToCheck = "This message goes away after the restart.",
            TopicId = "restart",
            Actions = [new FindingAction("Open Windows Update", "ms-settings:windowsupdate")],
        };
    }
}

public sealed class MissingStartupTargetRule : IDiagnosticRule
{
    public string Id => "startup.missing-target";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        StartupEntry[] broken = [.. facts.Startup.Where(e => e is { IsEnabled: true, TargetExists: false })];
        if (broken.Length == 0)
        {
            yield break;
        }

        yield return new Finding
        {
            RuleId = Id,
            Subject = string.Join(';', broken.Select(e => e.Name).Order(StringComparer.Ordinal)),
            Level = FindingLevel.Notice,
            Confidence = Confidence.Measured,
            Title = $"{Format.Plural(broken.Length, "startup entry points", "startup entries point")} to a program that is gone",
            Meaning = "These are usually left by an uninstalled app. They do no harm and barely affect sign-in time.",
            Evidence = [.. broken.Take(5).Select(e => $"{e.Name}: {e.ExecutablePath}")],
            Limits = "A program on a drive that is not connected also looks missing.",
            HowToCheck = "The entry shows as off on the Startup apps page.",
            TopicId = "startup-apps",
            Actions = [new FindingAction("Review startup apps", "startup")],
        };
    }
}

public sealed class BatteryWearRule : IDiagnosticRule
{
    public string Id => "battery.wear";

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        if (facts.Machine.Battery?.HealthPercent is not { } health || health >= 70)
        {
            yield break;
        }

        yield return new Finding
        {
            RuleId = Id,
            Level = FindingLevel.Notice,
            Confidence = Confidence.Measured,
            Title = $"The battery holds {Format.Percent(health)} of its original charge",
            Meaning = "All batteries lose capacity with age. Expect shorter time away from the charger. A replacement restores it.",
            Evidence = [$"Full charge {facts.Machine.Battery.FullCapacityMilliwattHours / 1000.0:0.0} Wh, designed for {facts.Machine.Battery.DesignCapacityMilliwattHours / 1000.0:0.0} Wh"],
            Limits = "The battery reports its own numbers, which can drift.",
            HowToCheck = "Run \"powercfg /batteryreport\" in a terminal to see the trend Windows has recorded.",
            TopicId = "battery",
        };
    }
}

/// <summary>Devices that Windows itself marks. The age of a driver is no reason, because an old one can be the right one.</summary>
public sealed class DeviceProblemRule : IDiagnosticRule
{
    public string Id => "devices.problem";

    public string? Missing(SystemFacts facts) => facts.Devices is null ? "devices" : null;

    public IEnumerable<Finding> Evaluate(SystemFacts facts)
    {
        // A device made by software belongs to an app. A fault there says nothing about the PC.
        DeviceRow[] rows = [.. DeviceReport.Of([.. (facts.Devices ?? []).Where(d => !d.IsSoftware)]).Problems];
        if (rows.Length == 0)
        {
            yield break;
        }

        bool onlyDrivers = rows.All(r => r.Problem.State == DeviceState.NoDriver);
        int count = rows.Sum(r => r.Count);
        yield return new Finding
        {
            RuleId = Id,
            Subject = string.Join(';', rows.Select(r => $"{r.Device.Name}|{r.Problem.State}").Order(StringComparer.Ordinal)),
            Level = FindingLevel.Opportunity,
            Confidence = Confidence.Measured,
            Title = onlyDrivers ? Format.Plural(count, "device has no driver", "devices have no driver") : Format.Plural(count, "device reports a problem", "devices report a problem"),
            Meaning = onlyDrivers
                ? "Windows found the hardware but does not know how to use it. If nothing is missing for you, it can stay like this."
                : "Windows found the hardware but cannot use it, or not completely.",
            Evidence = [.. rows.Take(5).Select(r => $"{r.Device.Name}: {r.Problem.Title}, code {r.Device.Problem}")],
            Limits = "Windows names the kind of problem and not its cause. A device that was just plugged in can show up here for a moment.",
            HowToCheck = "Right-click the Start button, choose Device Manager, and look for a yellow sign.",
            TopicId = "drivers",
            Actions = [new FindingAction("See the state of your devices", "maintenance")],
        };
    }
}
