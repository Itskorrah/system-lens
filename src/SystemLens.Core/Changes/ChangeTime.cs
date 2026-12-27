namespace SystemLens.Core.Changes;

public enum TimePrecision
{
    /// <summary>Windows recorded the moment. Several changes in a row have a first and a last moment.</summary>
    Exact,
    /// <summary>Only the date is known.</summary>
    Day,
    /// <summary>Somewhere between two looks at the PC.</summary>
    Between,
}

/// <summary>When something happened, as far as that is known. It never pretends to be more exact than its source.</summary>
public sealed record ChangeTime(DateTimeOffset From, DateTimeOffset To, TimePrecision Precision)
{
    public static ChangeTime At(DateTimeOffset at) => new(at, at, TimePrecision.Exact);

    /// <summary>A date has no time zone of its own. It means the day as the clock on the wall showed it, which can last 23 or 25 hours.</summary>
    public static ChangeTime On(DateOnly day, TimeZoneInfo zone) => new(StartOf(day, zone), StartOf(day.AddDays(1), zone), TimePrecision.Day);

    /// <summary>In any order, because the clock may have been set back between the two looks.</summary>
    public static ChangeTime Between(DateTimeOffset one, DateTimeOffset other) => new(one < other ? one : other, one < other ? other : one, TimePrecision.Between);

    public bool IsBefore(DateTimeOffset at) => Precision == TimePrecision.Exact ? To < at : To <= at;

    /// <summary>Also true when the order cannot be told.</summary>
    public bool MayBeBefore(DateTimeOffset at) => From < at;

    public bool Overlaps(ChangeTime other, TimeSpan slack = default) => From - slack <= other.To && To + slack >= other.From;

    /// <summary>Two sources that saw the same change narrow each other down.</summary>
    public ChangeTime Narrow(ChangeTime other)
    {
        if (Precision == TimePrecision.Exact || other.Precision == TimePrecision.Exact)
        {
            return Precision == TimePrecision.Exact ? this : other;
        }

        DateTimeOffset from = From > other.From ? From : other.From;
        DateTimeOffset to = To < other.To ? To : other.To;
        if (from >= to || (from == From && to == To))
        {
            return this;
        }

        return from == other.From && to == other.To ? other : new ChangeTime(from, to, TimePrecision.Between);
    }

    internal static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        DateTime start = day.ToDateTime(TimeOnly.MinValue);

        // Some places skip midnight when summer time begins, so the day starts later.
        while (zone.IsInvalidTime(start))
        {
            start = start.AddMinutes(15);
        }

        // Where midnight comes twice, the day starts with the first one.
        TimeSpan offset = zone.IsAmbiguousTime(start) ? zone.GetAmbiguousTimeOffsets(start).Max() : zone.GetUtcOffset(start);
        return new DateTimeOffset(start, offset);
    }
}
