using SystemLens.Core.Telemetry;

namespace SystemLens.Core.History;

/// <summary>What one app has used while SystemLens was open.</summary>
/// <param name="Program">Its file name.</param>
/// <param name="Title">What its maker calls it, when that is known.</param>
/// <param name="Days">On how many days it was seen working.</param>
public sealed record AppUse(string Program, string? Title, TimeSpan ProcessorTime, long DiskBytes, int Days = 1);

/// <summary>Adds up what each program used from one reading to the next. Windows counts for each process since its start.</summary>
public sealed class AppUseCounter
{
    private readonly Dictionary<string, (long Ticks, long Bytes)> _sums = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<(int, DateTimeOffset?), (long Ticks, long Bytes)>? _previous;
    private DateTimeOffset _previousAt;

    public void Add(IReadOnlyList<ProcessReading> processes, DateTimeOffset at)
    {
        var now = new Dictionary<(int, DateTimeOffset?), (long Ticks, long Bytes)>(processes.Count);
        foreach (ProcessReading process in processes.Where(p => p.Id != 0))
        {
            (int, DateTimeOffset?) key = (process.Id, process.StartedAt);
            now[key] = (process.ProcessorTicks, process.IoBytes);

            // One that is new since the last reading did all of its work since then. One that was there before SystemLens did not.
            (long Ticks, long Bytes) before = default;
            if (_previous is null || (!_previous.TryGetValue(key, out before) && !(process.StartedAt >= _previousAt)))
            {
                continue;
            }

            (long ticks, long bytes) = (Math.Max(0, process.ProcessorTicks - before.Ticks), Math.Max(0, process.IoBytes - before.Bytes));
            if (ticks > 0 || bytes > 0)
            {
                (long Ticks, long Bytes) sum = _sums.GetValueOrDefault(process.Name);
                _sums[process.Name] = (sum.Ticks + ticks, sum.Bytes + bytes);
            }
        }

        (_previous, _previousAt) = (now, at);
    }

    /// <summary>What came together since the last call.</summary>
    /// <param name="titleOf">What the maker calls a program.</param>
    public IReadOnlyList<AppUse> Take(Func<string, string?> titleOf)
    {
        AppUse[] uses = [.. _sums.Select(s => new AppUse(s.Key, titleOf(s.Key), TimeSpan.FromTicks(s.Value.Ticks), s.Value.Bytes))];
        _sums.Clear();
        return uses;
    }
}
