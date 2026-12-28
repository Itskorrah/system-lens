using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Settings;

public enum SettingGroup { Taskbar, Explorer, Privacy, Notifications, Power, Other }

/// <summary>Which part of Windows has to be told about a change before it shows.</summary>
public enum SettingListener { None, Taskbar, Explorer, Colours }

public enum PowerReading { Screen, Sleep }

public sealed record SettingChoice
{
    /// <summary>The number that Windows stores for this choice.</summary>
    public required int Data { get; init; }
    public required string Name { get; init; }

    /// <summary>What changes for someone who switches to it.</summary>
    public required string Effect { get; init; }

    /// <summary>Why SystemLens does not switch to it, or null. An undo can still lead back to it.</summary>
    public string? OnlyInWindows { get; init; }
}

/// <summary>A place where an administrator can take a setting out of the user's hands.</summary>
public sealed record SettingPolicy
{
    /// <summary>A Group Policy value, looked up for the whole PC and for the user.</summary>
    public string? Key { get; init; }
    public string? Value { get; init; }

    /// <summary>The same for device management, as "Area/Name" in Microsoft's Policy CSP reference.</summary>
    public string? Mdm { get; init; }

    /// <summary>The number that leaves the choice to the user, or null when every number decides for them.</summary>
    public int? Free { get; init; }
}

/// <summary>
/// One Windows setting, described completely. A change can only name a setting and a choice from this list,
/// so there is no way to write anything else.
/// </summary>
public sealed record WindowsSetting
{
    public required string Id { get; init; }
    public required SettingGroup Group { get; init; }
    public required string Name { get; init; }
    public required string What { get; init; }

    /// <summary>What the setting does not do, or what to watch out for.</summary>
    public string? Limits { get; init; }

    /// <summary>What an undo cannot bring back, or null.</summary>
    public string? UndoNote { get; init; }

    /// <summary>Where Windows keeps it for the current user. Null for a setting that only Windows Settings changes.</summary>
    public string? Key { get; init; }
    public string? Value { get; init; }

    /// <summary>What Windows uses when nothing is stored.</summary>
    public int? Default { get; init; }

    /// <summary>How a new Windows is set. Only needed where that is stored and differs from what "not set" means, or where nothing is known about the values.</summary>
    public string? DefaultText { get; init; }

    /// <summary>The oldest build on which SystemLens changes it.</summary>
    public int MinBuild { get; init; }
    public bool ShowsAtOnce { get; init; }
    public SettingListener Tells { get; init; }
    public IReadOnlyList<SettingChoice> Choices { get; init; } = [];
    public IReadOnlyList<SettingPolicy> Policies { get; init; } = [];
    public PowerReading? Reads { get; init; }

    /// <summary>Why it can only be changed in Windows Settings, or null.</summary>
    public string? OnlyInWindows { get; init; }

    /// <summary>The page in Windows Settings, or null when Windows Settings has none.</summary>
    public string? Page { get; init; }

    /// <summary>Where Microsoft describes it.</summary>
    public required string Source { get; init; }

    public SettingChoice? Choice(int? data) => Choices.FirstOrDefault(c => c.Data == data);
}

public sealed class SettingsCatalog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private readonly Dictionary<string, WindowsSetting> _settings;

    public SettingsCatalog(IEnumerable<WindowsSetting> settings)
    {
        Settings = [.. settings];
        _settings = Settings.ToDictionary(s => s.Id, StringComparer.Ordinal);
    }

    public IReadOnlyList<WindowsSetting> Settings { get; }

    public WindowsSetting? Find(string id) => _settings.GetValueOrDefault(id);

    public static SettingsCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("windows-settings.json")
            ?? throw new InvalidOperationException("The list of Windows settings is missing from the build.");
        CatalogFile file = JsonSerializer.Deserialize<CatalogFile>(stream, Options)
            ?? throw new InvalidOperationException("The list of Windows settings is empty.");
        return new SettingsCatalog(file.Settings);
    }

    private sealed record CatalogFile(int Version, IReadOnlyList<WindowsSetting> Settings);
}
