namespace SystemLens.Core.Telemetry;

/// <summary>Fixed-size, in-memory window of recent samples. Process lists are kept only on the latest one.</summary>
public sealed class SampleHistory(int capacity)
{
    private readonly SystemSample?[] _items = new SystemSample?[capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity))];
    private readonly Lock _gate = new();
    private int _next;
    private int _count;

    public int Capacity => _items.Length;

    public SystemSample? Latest { get; private set; }

    public void Add(SystemSample sample)
    {
        lock (_gate)
        {
            _items[_next] = sample with { Processes = [] };
            _next = (_next + 1) % _items.Length;
            _count = Math.Min(_count + 1, _items.Length);
            Latest = sample;
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<SystemSample> Snapshot()
    {
        lock (_gate)
        {
            var result = new SystemSample[_count];
            int start = (_next - _count + _items.Length) % _items.Length;
            for (int i = 0; i < _count; i++)
            {
                result[i] = _items[(start + i) % _items.Length]!;
            }

            return result;
        }
    }
}
