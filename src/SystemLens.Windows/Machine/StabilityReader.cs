using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using SystemLens.Core.Machine;

namespace SystemLens.Windows.Machine;

public static class StabilityReader
{
    /// <summary>Returns null when the logs cannot be read. That is not the same as a clean record.</summary>
    public static IReadOnlyList<StabilityEvent>? Read(TimeSpan period, int limit = 500)
    {
        string age = ((long)period.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
        try
        {
            var events = new List<StabilityEvent>();
            Collect("System", $"*[System[Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41 and TimeCreated[timediff(@SystemTime) <= {age}]]]", limit, events, ReadShutdown);
            Collect("Application", $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[timediff(@SystemTime) <= {age}]]]", limit, events, r => ReadApp(r, StabilityKind.AppCrash));
            Collect("Application", $"*[System[Provider[@Name='Application Hang'] and EventID=1002 and TimeCreated[timediff(@SystemTime) <= {age}]]]", limit, events, r => ReadApp(r, StabilityKind.AppHang));
            return [.. events.OrderByDescending(e => e.At)];
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Collect(string log, string query, int limit, List<StabilityEvent> into, Func<EventRecord, StabilityEvent> read)
    {
        using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true });
        for (int i = 0; i < limit && reader.ReadEvent() is { } record; i++)
        {
            using (record)
            {
                into.Add(read(record));
            }
        }
    }

    /// <summary>A stop code of zero means Windows did not crash first, so power was lost or the PC was forced off.</summary>
    private static StabilityEvent ReadShutdown(EventRecord record)
    {
        ulong code = record.Properties.Count > 0 && record.Properties[0].Value is { } value ? Convert.ToUInt64(value, CultureInfo.InvariantCulture) : 0;
        return code == 0
            ? new StabilityEvent(When(record), StabilityKind.UnexpectedShutdown, null, null)
            : new StabilityEvent(When(record), StabilityKind.SystemCrash, null, "Stop code 0x" + code.ToString("X", CultureInfo.InvariantCulture));
    }

    private static StabilityEvent ReadApp(EventRecord record, StabilityKind kind)
    {
        string? name = record.Properties.Count > 0 ? record.Properties[0].Value as string : null;
        string? module = kind == StabilityKind.AppCrash && record.Properties.Count > 3 ? record.Properties[3].Value as string : null;
        return new StabilityEvent(When(record), kind, name, module is { Length: > 0 } && module != "unknown" ? "Failed in " + module : null);
    }

    private static DateTimeOffset When(EventRecord record) => record.TimeCreated is { } at ? new DateTimeOffset(at) : DateTimeOffset.MinValue;
}
