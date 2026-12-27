using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using SystemLens.Core.Changes;
using SystemLens.Core.Machine;

namespace SystemLens.Windows.Machine;

public static class StabilityReader
{
    /// <summary>Returns null when the logs cannot be read. That is not the same as a clean record.</summary>
    public static IReadOnlyList<StabilityEvent>? Read(TimeSpan period) =>
        ReadAppFailures(period).Items is { } apps && ReadShutdowns(period).Items is { } shutdowns ? [.. apps.Concat(shutdowns).OrderByDescending(e => e.At)] : null;

    public static Reading<StabilityEvent> ReadAppFailures(TimeSpan period) => EventLogs.Read(
        "Application",
        "((Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002))",
        period,
        r => ReadApp(r, r.Id == 1000 ? StabilityKind.AppCrash : StabilityKind.AppHang));

    public static Reading<StabilityEvent> ReadShutdowns(TimeSpan period) =>
        EventLogs.Read("System", "Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41", period, ReadShutdown);

    /// <summary>A stop code of zero means Windows did not crash first, so power was lost or the PC was forced off.</summary>
    private static StabilityEvent ReadShutdown(EventLogRecord record)
    {
        ulong code = record.Properties.Count > 0 && record.Properties[0].Value is { } value ? Convert.ToUInt64(value, CultureInfo.InvariantCulture) : 0;
        return code == 0
            ? new StabilityEvent(EventLogs.When(record), StabilityKind.UnexpectedShutdown, null, null)
            : new StabilityEvent(EventLogs.When(record), StabilityKind.SystemCrash, null, "Stop code 0x" + code.ToString("X", CultureInfo.InvariantCulture));
    }

    private static StabilityEvent ReadApp(EventLogRecord record, StabilityKind kind)
    {
        string? name = record.Properties.Count > 0 ? record.Properties[0].Value as string : null;
        string? module = kind == StabilityKind.AppCrash && record.Properties.Count > 3 ? record.Properties[3].Value as string : null;
        int path = kind == StabilityKind.AppCrash ? 10 : 5;
        return new StabilityEvent(EventLogs.When(record), kind, name, module is { Length: > 0 } && module != "unknown" ? "Failed in " + module : null)
        {
            AppPath = record.Properties.Count > path ? record.Properties[path].Value as string : null,
        };
    }
}
