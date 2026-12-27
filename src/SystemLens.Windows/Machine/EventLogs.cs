using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using SystemLens.Core.Changes;

namespace SystemLens.Windows.Machine;

/// <summary>Reads the event logs that every user may read. Windows overwrites the oldest entries when a log is full, so each answer says how far back it reaches.</summary>
internal static class EventLogs
{
    /// <summary>Far more than a PC writes in a month, so that one faulty program cannot make this slow.</summary>
    private const int Limit = 2000;

    /// <param name="which">The part of the query that names the provider and the event.</param>
    /// <param name="read">Returns null for an entry that does not count.</param>
    public static Reading<T> Read<T>(string log, string which, TimeSpan period, Func<EventLogRecord, T?> read) where T : class
    {
        try
        {
            string age = ((long)period.TotalMilliseconds).ToString(CultureInfo.InvariantCulture);
            var items = new List<T>();
            DateTimeOffset? since = Oldest(log);
            string? problem = null;
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, $"*[System[{which} and TimeCreated[timediff(@SystemTime) <= {age}]]]") { ReverseDirection = true });
            for (int count = 0; reader.ReadEvent() is { } record; count++)
            {
                using (record)
                {
                    if (count == Limit)
                    {
                        since = When(record);
                        problem = "There are more, and older ones are left out.";
                        break;
                    }

                    if (record is EventLogRecord entry && read(entry) is { } item)
                    {
                        items.Add(item);
                    }
                }
            }

            return new Reading<T>(items, since, problem);
        }
        catch (UnauthorizedAccessException)
        {
            return Reading.Missing<T>("Windows does not let this account read it.");
        }
        catch (Exception ex) when (ex is EventLogException or InvalidOperationException)
        {
            return Reading.Missing<T>("Windows could not read this log.");
        }
    }

    public static DateTimeOffset When(EventRecord record) => record.TimeCreated is { } at ? Utc(at) : DateTimeOffset.MinValue;

    /// <summary>A local time that comes twice in autumn still knows which one it is, but only until it is converted.</summary>
    public static DateTimeOffset Utc(DateTime at) => new(at.ToUniversalTime());

    /// <summary>The start of the log. An empty log says nothing about the time before now.</summary>
    private static DateTimeOffset Oldest(string log)
    {
        using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName));
        using EventRecord? first = reader.ReadEvent();
        return first is null ? DateTimeOffset.UtcNow : When(first);
    }
}
