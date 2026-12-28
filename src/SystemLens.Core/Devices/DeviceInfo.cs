namespace SystemLens.Core.Devices;

/// <summary>A device that is connected now, with the driver Windows uses for it.</summary>
public sealed record DeviceInfo
{
    public required string Name { get; init; }

    /// <summary>The name of the group in Device Manager, as Windows keeps it, such as "Net".</summary>
    public string? Class { get; init; }

    /// <summary>The number that Device Manager shows as "Code". 0 when the device works, null when Windows did not say.</summary>
    public required int? Problem { get; init; }

    /// <summary>Who made the device, as the driver says.</summary>
    public string? Maker { get; init; }

    public string? DriverVersion { get; init; }
    public DateOnly? DriverDate { get; init; }
    public string? DriverMaker { get; init; }

    /// <summary>The driver came with Windows and not with the device.</summary>
    public bool IsWindowsDriver { get; init; }

    public DateTimeOffset? InstalledAt { get; init; }

    /// <summary>Made up by software, such as the adapter of a VPN. Nobody can plug it in or repair it.</summary>
    public bool IsSoftware { get; init; }
}

public enum DeviceState
{
    Works,
    /// <summary>Windows did not say.</summary>
    Unknown,
    /// <summary>Normal for a while or on purpose, for example unplugged or being removed.</summary>
    Resting,
    /// <summary>Somebody turned it off.</summary>
    TurnedOff,
    NeedsRestart,
    NoDriver,
    Fault,
}

/// <param name="Title">What Windows reports, in a few words.</param>
/// <param name="Meaning">What it means and what helps. Empty for a device that works.</param>
public sealed record DeviceProblem(DeviceState State, string Title, string Meaning)
{
    public bool IsProblem => State is DeviceState.NoDriver or DeviceState.Fault;
}

/// <summary>Equal devices with the same driver, such as the cores of a processor, are one row.</summary>
public sealed record DeviceRow(DeviceInfo Device, int Count, DeviceProblem Problem);

/// <summary>Sorts devices into those that need something, those that do not work on purpose, and the drivers of the rest.</summary>
public sealed record DeviceReport(IReadOnlyList<DeviceRow> Problems, IReadOnlyList<DeviceRow> Quiet, IReadOnlyList<DeviceRow> All)
{
    public static DeviceReport Of(IReadOnlyList<DeviceInfo> devices)
    {
        DeviceRow[] rows =
        [
            .. devices.GroupBy(d => (d.Name, d.Class, d.Problem, d.DriverVersion, d.DriverDate, d.DriverMaker, d.IsWindowsDriver))
                .Select(g => new DeviceRow(g.First(), g.Count(), DeviceProblems.Explain(g.Key.Problem)))
                .OrderBy(r => r.Device.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
        return new DeviceReport(
            [.. rows.Where(r => r.Problem.IsProblem)],
            [.. rows.Where(r => r.Problem.State is DeviceState.TurnedOff or DeviceState.NeedsRestart)],
            rows);
    }
}

/// <summary>The codes of Device Manager in plain words. Microsoft explains them in "Error codes in Device Manager in Windows".</summary>
public static class DeviceProblems
{
    private const string TryUpdate = "Restart the PC first. If that does not help, it may need another driver.";
    private const string Reconnect = "Unplug it and plug it in again, if you can, or restart the PC. If that does not help, it may need another driver.";

    private static readonly DeviceProblem Works = new(DeviceState.Works, "Works", "");

    public static DeviceProblem Explain(int? code) => code switch
    {
        null => new(DeviceState.Unknown, "Not known", "Windows did not say whether this device works."),
        0 => Works,
        1 => Fault("It is not set up completely", TryUpdate),
        3 => Fault("Its driver may be damaged, or memory ran out", TryUpdate),
        9 => Fault("It does not identify itself correctly", "The device or its firmware gives Windows a name it cannot use. Only the maker can help."),
        10 => Fault("It cannot start", Reconnect),
        12 or 16 or 33 or 34 or 35 or 36 => Fault("It gets no free resources", "Two devices may want the same, or the firmware of the PC does not describe it completely. The maker of the PC may have newer firmware."),
        14 or 38 => new(DeviceState.NeedsRestart, "Needs a restart", "Its driver takes over after the next restart. Choose Restart, because shutting down does not always count."),
        18 or 32 or 37 or 39 or 40 or 41 => Fault("Its driver does not load", "The driver is damaged, missing or does not fit. " + TryUpdate),
        19 => Fault("Its settings in Windows are damaged", TryUpdate),
        21 or 46 => new(DeviceState.Resting, "Being removed", "Windows is just removing it."),
        22 => new(DeviceState.TurnedOff, "Turned off", "Someone or an app turned it off in Device Manager. That is no fault, and it can be turned on there again."),
        24 => Fault("It is missing or does not work", Reconnect),
        28 => new(DeviceState.NoDriver, "No driver", "Windows has no driver for it, so it cannot be used, or only partly."),
        29 => new(DeviceState.TurnedOff, "Turned off by the firmware", "The firmware of the PC, also called BIOS or UEFI, gives it nothing to work with. Often it was turned off there on purpose."),
        31 => Fault("Windows cannot load what it needs", TryUpdate),
        42 => Fault("Windows found the same device twice", "Restart the PC."),
        43 => Fault("It reported a fault and was stopped", Reconnect),
        44 => Fault("An app or service stopped it", "Restart the PC."),
        45 => new(DeviceState.Resting, "Not connected", "It was connected before and is not now."),
        47 => new(DeviceState.Resting, "Ready to be unplugged", "It was removed safely. Unplug it and plug it in again to use it."),
        48 => Fault("Windows blocks its driver", "This driver is known to cause problems with Windows. Get a newer one from Windows Update or the maker. Do not turn the block off."),
        49 => Fault("Windows has no room for its settings", "Usually many devices were connected over time that are gone now. Removing them in Device Manager helps."),
        50 => Fault("Windows cannot apply its settings", TryUpdate),
        51 => new(DeviceState.Resting, "Waiting for another device", "It starts as soon as the other device has started."),
        52 => Fault("Windows cannot verify who made its driver", "The driver has no valid signature. Get one from Windows Update or the maker. Do not turn the check off."),
        53 => new(DeviceState.Resting, "Used for debugging Windows", "A developer has set it aside for this."),
        54 => Fault("It failed and is being reset", "This normally ends by itself. If it stays, restart the PC."),
        _ => Fault("Windows reports a problem", TryUpdate),
    };

    private static DeviceProblem Fault(string title, string meaning) => new(DeviceState.Fault, title, meaning);
}
