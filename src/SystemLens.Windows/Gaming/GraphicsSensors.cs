using System.Globalization;
using SystemLens.Core.Gaming;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Gaming;

/// <summary>
/// Clock speeds, temperature, fan and power of one graphics card. Windows gives some of it for every maker. The library that
/// came with an AMD or NVIDIA driver adds the rest. What neither gives stays unknown.
/// </summary>
internal sealed unsafe class GraphicsSensors : IDisposable
{
    private readonly AmdLibrary? _amd;
    private readonly NvidiaLibrary? _nvidia;
    private uint _adapter;

    private GraphicsSensors(uint adapter)
    {
        _adapter = adapter;
        GraphicsNative.Names names;
        Name = GraphicsNative.Ask(adapter, GraphicsNative.RegistryInfo, &names) ? new string(names.Adapter) : null;
        GraphicsNative.Address address;
        if (GraphicsNative.Ask(adapter, GraphicsNative.AdapterAddress, &address) && address.Bus < 256)
        {
            _amd = AmdLibrary.Open(address);
            _nvidia = _amd is null ? NvidiaLibrary.Open(address) : null;
        }
    }

    public string? Name { get; }

    /// <param name="card">The name that Windows gives the card in its counters, such as "luid_0x00000000_0x0000D1F5".</param>
    public static GraphicsSensors? Open(string card)
    {
        string[] parts = card.Split('_');
        if (parts is not ["luid", ['0', 'x', .. var high], ['0', 'x', .. var low]]
            || !int.TryParse(high, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int highPart)
            || !uint.TryParse(low, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint lowPart))
        {
            return null;
        }

        var open = new GraphicsNative.OpenAdapter { LuidLow = lowPart, LuidHigh = highPart };
        return GraphicsNative.D3DKMTOpenAdapterFromLuid(&open) == 0 ? new GraphicsSensors(open.Adapter) : null;
    }

    public LoadDetail Read(LoadDetail into)
    {
        // A driver leaves out what it does not measure by writing a zero, so a zero from Windows says nothing.
        static double? Above(double value) => value > 0 ? value : null;
        GraphicsNative.AdapterData card;
        if (GraphicsNative.Ask(_adapter, GraphicsNative.AdapterReadings, &card))
        {
            into = into with
            {
                GraphicsMemoryMegahertz = Above(card.MemoryFrequency / 1e6),
                Temperature = Above(card.Temperature / 10.0),
                FanRpm = Above(card.FanRpm),
                PowerPercent = Above(card.Power / 10.0),
            };
        }

        GraphicsNative.EngineData engine;
        if (GraphicsNative.Ask(_adapter, GraphicsNative.EngineReadings, &engine))
        {
            into = into with { GraphicsMegahertz = Above(engine.Frequency / 1e6) };
        }

        return _amd?.Read() is { } sensor ? FromAmd(into, sensor) : _nvidia is not null ? FromNvidia(into, _nvidia) : into;
    }

    /// <summary>The numbers of the sensors are those of ADL_PMLOG_SENSORS.</summary>
    internal static LoadDetail FromAmd(LoadDetail into, Func<int, int?> sensor)
    {
        int? held = sensor(35);
        return into with
        {
            GraphicsMegahertz = sensor(1) ?? into.GraphicsMegahertz,
            GraphicsMemoryMegahertz = sensor(2) ?? into.GraphicsMemoryMegahertz,
            Temperature = sensor(8) ?? into.Temperature,
            MemoryTemperature = sensor(9),
            HotSpot = sensor(27),
            FanRpm = sensor(14) ?? into.FanRpm,
            FanPercent = sensor(15),
            Watts = sensor(73) ?? sensor(23),
            Slowdown = held is { } bits ? ((bits & 1) != 0 ? Slowdown.Power : 0) | ((bits & 2) != 0 ? Slowdown.Heat : 0) | ((bits & 4) != 0 ? Slowdown.Current : 0) : null,
        };
    }

    internal static Slowdown FromNvidia(ulong reasons) =>
        ((reasons & 0x84) != 0 ? Slowdown.Power : 0) | ((reasons & 0x60) != 0 ? Slowdown.Heat : 0) | ((reasons & 0x08) != 0 && (reasons & 0xC0) == 0 ? Slowdown.Other : 0);

    public void Dispose()
    {
        _amd?.Dispose();
        _nvidia?.Dispose();
        uint adapter = _adapter;
        if (adapter != 0)
        {
            _ = GraphicsNative.D3DKMTCloseAdapter(&adapter);
            _adapter = 0;
        }
    }

    private static LoadDetail FromNvidia(LoadDetail into, NvidiaLibrary card)
    {
        double? watts = card.Milliwatts() / 1000.0;
        return into with
        {
            GraphicsMegahertz = card.Clock(NvidiaLibrary.GraphicsClock) ?? into.GraphicsMegahertz,
            GraphicsMemoryMegahertz = card.Clock(NvidiaLibrary.MemoryClock) ?? into.GraphicsMemoryMegahertz,
            Temperature = card.Temperature() ?? into.Temperature,
            FanPercent = card.FanPercent(),
            Watts = watts,
            PowerPercent = card.MostMilliwatts() is > 0 and var most && watts is { } now ? 100_000 * now / most : into.PowerPercent,
            Slowdown = card.SlowdownReasons() is { } reasons ? FromNvidia(reasons) : null,
        };
    }
}
