namespace SystemLens.Core.Telemetry;

/// <summary>Every part of the PC by itself, for the moment somebody looks at it. A null value was not reported, and is never zero.</summary>
public sealed record PerformanceReading
{
    public required DateTimeOffset At { get; init; }

    /// <summary>How busy each logical processor was. Empty when Windows does not say, and the first time.</summary>
    public IReadOnlyList<double> Cores { get; init; } = [];
    public double? Megahertz { get; init; }
    public int? Processes { get; init; }
    public int? Threads { get; init; }
    public int? Handles { get; init; }
    public long? PagedPoolBytes { get; init; }
    public long? NonpagedPoolBytes { get; init; }
    public IReadOnlyList<DriveLoad> Drives { get; init; } = [];
    public IReadOnlyList<AdapterLoad> Adapters { get; init; } = [];
    public IReadOnlyList<CardLoad> Cards { get; init; } = [];
}

/// <param name="Number">As Windows counts the drives, from 0.</param>
/// <param name="Letters">Such as "C: D:". Empty when it holds no volume with a letter.</param>
/// <param name="Milliseconds">How long one request took on average. Null when there was none.</param>
public sealed record DriveLoad(int Number, string Letters, double? ActivePercent, double? ReadBytesPerSecond, double? WriteBytesPerSecond, double? Milliseconds)
{
    /// <summary>From the name of a counter, such as "0 C: D:". Null for the total and for anything else.</summary>
    public static (int Number, string Letters)? Parse(string counter)
    {
        string[] parts = counter.Split(' ', 2);
        return int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) ? (number, parts.Length > 1 ? parts[1] : "") : null;
    }
}

public enum AdapterKind { Other, Ethernet, WiFi, Mobile }

public sealed record AdapterLoad(string Id, string Name, string Device, AdapterKind Kind, long? BitsPerSecond, double? ReceivedBytesPerSecond, double? SentBytesPerSecond)
{
    public IReadOnlyList<string> Addresses { get; init; } = [];
}

/// <param name="Engines">The busiest engine of each kind, such as "3D" or "VideoDecode". They work side by side. Empty when Windows does not say.</param>
public sealed record CardLoad(string Id, string Name, IReadOnlyDictionary<string, double> Engines, long? DedicatedBytes, long? SharedBytes)
{
    public double? Megahertz { get; init; }
    public double? MemoryMegahertz { get; init; }
    public double? Temperature { get; init; }
    public double? Watts { get; init; }
    public double? FanRpm { get; init; }

    /// <summary>As Task Manager counts it: the busiest engine speaks for the card. Null when Windows does not say.</summary>
    public double? BusyPercent => Engines.Count == 0 ? null : Math.Min(100, Engines.Values.Max());

    /// <summary>Adds up what all processes do on each engine, and keeps the busiest engine of each kind.</summary>
    /// <param name="counters">By names such as "pid_1234_luid_0x0_0xD1F5_phys_0_eng_3_engtype_3D".</param>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> ByCard(IEnumerable<KeyValuePair<string, double>> counters)
    {
        var engines = new Dictionary<(string Card, string Kind, string Engine), double>();
        foreach ((string name, double percent) in counters)
        {
            int card = name.IndexOf("luid_", StringComparison.Ordinal);
            int end = name.IndexOf("_phys_", StringComparison.Ordinal);
            int engine = name.IndexOf("_eng_", StringComparison.Ordinal);
            int kind = name.IndexOf("_engtype_", StringComparison.Ordinal);
            if (card >= 0 && end > card && engine > end && kind > engine)
            {
                (string, string, string) key = (name[card..end], name[(kind + 9)..], name[(engine + 5)..kind]);
                engines[key] = engines.GetValueOrDefault(key) + percent;
            }
        }

        return engines.GroupBy(e => e.Key.Card).ToDictionary(c => c.Key, IReadOnlyDictionary<string, double> (c) => c.GroupBy(e => e.Key.Kind).ToDictionary(k => k.Key, k => Math.Min(100, k.Max(e => e.Value))));
    }
}

public interface IPerformanceSource : IDisposable
{
    /// <summary>Rates cover the time since the call before, so the first one has none. Not safe to call twice at once.</summary>
    PerformanceReading Read();

    /// <summary>What was read before anybody looked. Only the demo has some.</summary>
    IReadOnlyList<PerformanceReading> Before() => [];
}

/// <summary>Drivers name the engines of a graphics card. These are the names people see.</summary>
public static class EngineNames
{
    public static bool IsUsual(string engine) => engine is "3D" or "Copy" or "VideoDecode" or "VideoEncode";

    public static string Of(string engine) => engine switch
    {
        "3D" => "3D",
        "VideoDecode" => "Playing video",
        "VideoEncode" => "Recording video",
        "VideoProcessing" => "Editing video",
        "Copy" => "Copying",
        _ => engine.Replace('_', ' ').Trim(),
    };
}
