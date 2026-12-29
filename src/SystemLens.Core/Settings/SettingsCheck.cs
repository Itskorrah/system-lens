using System.Globalization;
using System.Security;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Settings;

public enum StoredKind
{
    /// <summary>Nothing is stored, so Windows uses its default.</summary>
    NotSet,
    Number,
    /// <summary>Something that the setting should not hold.</summary>
    Other,
    /// <summary>This PC does not have what the setting is about.</summary>
    NotHere,
}

public readonly record struct StoredValue(StoredKind Kind, int Number = 0)
{
    public static StoredValue NotSet => default;
}

/// <summary>Seconds without input, where 0 means never. Null when Windows did not say.</summary>
/// <param name="OnBattery">Null as well when the PC has no battery.</param>
public sealed record PowerTimes(int? PluggedIn, int? OnBattery, int? DefaultPluggedIn, int? DefaultOnBattery, bool HasBattery, bool IsManaged);

/// <summary>Settings of the current user and of the PC. Reading needs no administrator rights, and only changes for the whole PC do.</summary>
public interface IWindowsSettings
{
    /// <summary>The build number of Windows.</summary>
    int Build { get; }

    /// <summary>Whether settings of the whole PC can be changed.</summary>
    bool HasAdminRights { get; }

    StoredValue Read(WindowsSetting setting);

    /// <summary>Everything that is stored for this policy, for the PC and for the user.</summary>
    IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy);

    PowerTimes ReadPower(PowerReading reading);

    /// <summary>The registry keys that a write would have to make first, outermost first.</summary>
    IReadOnlyList<string> MissingKeys(WindowsSetting setting);

    /// <summary>Stores the number and returns the registry keys that had to be made for it, outermost first.</summary>
    IReadOnlyList<string> Write(WindowsSetting setting, int number);

    /// <summary>Removes the value, and then those of the given keys that are empty.</summary>
    void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys);
}

/// <summary>One setting as it is on this PC.</summary>
/// <param name="Current">The choice in effect. Null when that is not known.</param>
/// <param name="Reason">Why SystemLens leaves it alone, or null when it can be changed.</param>
public sealed record SettingState(WindowsSetting Setting, StoredValue Stored, SettingChoice? Current, string Now, string DefaultText, string? Reason)
{
    public bool CanChange => Reason is null;

    /// <summary>Only the rights are missing.</summary>
    public bool LacksRights => Reason == SettingsCheck.NeedsRights;

    /// <summary>The choices that SystemLens can switch to from here.</summary>
    public IEnumerable<SettingChoice> Offered => CanChange ? Setting.Choices.Where(c => c != Current && c.OnlyInWindows is null) : [];
}

public static class SettingsCheck
{
    public const string NeedsRights = "It applies to everyone who uses this PC, so Windows lets only administrators change it.";
    public const string NotOnThisPc = "This PC does not have it.";
    public const string Managed = "A policy decides this, usually one from an employer or school. SystemLens leaves it alone.";

    public static IReadOnlyList<SettingState> Of(SettingsCatalog catalog, IWindowsSettings windows) => [.. catalog.Settings.Select(s => Of(s, windows))];

    /// <summary>The one place that decides whether a setting may be changed. The step asks it again just before the change.</summary>
    public static SettingState Of(WindowsSetting setting, IWindowsSettings windows)
    {
        string normal = setting.DefaultText ?? setting.Choice(setting.Default)?.Name ?? "Not known";
        try
        {
            if (setting.Reads is { } reading)
            {
                PowerTimes times = windows.ReadPower(reading);
                return new SettingState(setting, StoredValue.NotSet, null, Describe(times.PluggedIn, times.OnBattery, times.HasBattery), Describe(times.DefaultPluggedIn, times.DefaultOnBattery, times.HasBattery), times.IsManaged ? Managed : setting.OnlyInWindows);
            }

            if (!setting.IsKept || setting.OnlyInWindows is not null)
            {
                return new SettingState(setting, StoredValue.NotSet, null, "Not read", normal, setting.OnlyInWindows ?? "SystemLens does not know enough about it.");
            }

            if (windows.Build < setting.MinBuild)
            {
                return new SettingState(setting, StoredValue.NotSet, null, "Not known", normal, "SystemLens changes this only on " + VersionName(setting.MinBuild) + " or later.");
            }

            StoredValue stored = windows.Read(setting);
            if (stored.Kind == StoredKind.NotHere)
            {
                return new SettingState(setting, stored, null, "Not on this PC", normal, NotOnThisPc);
            }

            if (setting.Policies.Any(p => windows.ReadPolicy(p).Any(v => Decides(p, v))))
            {
                return new SettingState(setting, stored, null, "Set by a policy", normal, Managed);
            }

            SettingChoice? current = stored.Kind switch
            {
                StoredKind.NotSet => setting.Choice(setting.Default),
                StoredKind.Number => setting.Stored(stored.Number),
                _ => null,
            };
            return new SettingState(setting, stored, current, Describe(setting, stored), normal,
                current is null ? "Windows holds a value here that SystemLens does not know, so it leaves it alone."
                    : setting.Scope == SettingScope.Pc && !windows.HasAdminRights ? NeedsRights : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new SettingState(setting, new StoredValue(StoredKind.Other), null, "Could not be read", normal, "Windows did not let SystemLens read it. " + ex.Message);
        }
    }

    public static string Describe(WindowsSetting setting, StoredValue stored) => stored.Kind switch
    {
        StoredKind.NotSet => (setting.Choice(setting.Default)?.Name ?? "Unknown") + " (not set)",
        StoredKind.NotHere => "Not on this PC",
        StoredKind.Number => setting.Stored(stored.Number)?.Name ?? string.Create(CultureInfo.InvariantCulture, $"Unknown value {stored.Number}"),
        _ => "Unknown value",
    };

    private static bool Decides(SettingPolicy policy, StoredValue value) =>
        value.Kind != StoredKind.NotSet && !(value.Kind == StoredKind.Number && policy.Free == value.Number);

    private static string Describe(int? pluggedIn, int? onBattery, bool hasBattery) =>
        hasBattery ? $"{Wait(pluggedIn)} plugged in, {Wait(onBattery).ToLowerInvariant()} on battery" : Wait(pluggedIn);

    private static string Wait(int? seconds) => seconds switch
    {
        null => "Not known",
        0 => "Never",
        < 60 => Format.Plural(seconds.Value, "second", "seconds"),
        >= 3600 when seconds % 3600 == 0 => Format.Plural(seconds.Value / 3600, "hour", "hours"),
        _ => Format.Plural(seconds.Value / 60, "minute", "minutes"),
    };

    private static string VersionName(int build) => build switch
    {
        22000 => "Windows 11",
        22621 => "Windows 11, version 22H2",
        22631 => "Windows 11, version 23H2",
        26100 => "Windows 11, version 24H2",
        _ => "build " + build.ToString(CultureInfo.InvariantCulture),
    };
}
