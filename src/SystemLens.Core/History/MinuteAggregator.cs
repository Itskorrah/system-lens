using SystemLens.Core.Telemetry;

namespace SystemLens.Core.History;

/// <summary>Turns live samples into one record per clock minute.</summary>
public sealed class MinuteAggregator
{
    private readonly List<SystemSample> _pending = [];
    private DateTimeOffset _minute;

    /// <summary>The same finished minute with more detail. Set whenever <see cref="Add"/> returns one.</summary>
    public LoadRecord? Load { get; private set; }

    /// <summary>How many seconds lie between two readings now.</summary>
    public double SecondsApart { get; set; } = 1;

    /// <summary>Returns the finished minute when this sample starts a new one.</summary>
    public MinuteRecord? Add(SystemSample sample)
    {
        DateTimeOffset utc = sample.At.ToUniversalTime();
        var minute = new DateTimeOffset(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, TimeSpan.Zero);
        MinuteRecord? finished = minute != _minute && _pending.Count > 0 ? Summarise() : null;
        if (minute != _minute)
        {
            _pending.Clear();
            _minute = minute;
        }

        _pending.Add(sample with { Processes = [] });
        return finished;
    }

    private MinuteRecord Summarise()
    {
        Load = LoadRecord.Of(_minute, _pending, (int)(60 / SecondsApart));
        return new MinuteRecord(_minute, Load.CpuPercent, Load.MemoryPercent, Load.DiskPercent, Load.GpuPercent);
    }
}
