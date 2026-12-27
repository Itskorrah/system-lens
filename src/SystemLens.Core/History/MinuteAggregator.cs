using SystemLens.Core.Telemetry;

namespace SystemLens.Core.History;

/// <summary>Turns live samples into one record per clock minute.</summary>
public sealed class MinuteAggregator
{
    private readonly List<SystemSample> _pending = [];
    private DateTimeOffset _minute;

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

    private MinuteRecord Summarise() => new(
        _minute,
        _pending.Average(s => s.CpuPercent),
        _pending.Average(s => s.Memory.InUsePercent),
        _pending.Average(s => s.DiskActivePercent),
        _pending.Average(s => s.GpuPercent));
}
