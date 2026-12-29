using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Settings;

/// <summary>The last two are tweaks. They say what they cost and whether they are known to make anything faster.</summary>
public enum SettingGroup { Taskbar, Explorer, Privacy, Notifications, Power, Other, Input, Recommended, Advanced }

public enum SettingScope { User, Pc }

/// <summary>Settings that Windows keeps behind a function of its own instead of a documented place.</summary>
public enum SystemParameter { Pointer, StickyKeys, Snap, Animations, MenuDelay, WindowContents, Hibernation }

/// <summary>What has to happen before a change can be seen, where that is more than waiting.</summary>
public enum SettingTakes { Nothing, App, Explorer, SignOut, Restart }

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

    /// <summary>What is stored for it where Windows keeps text. Null when that is the number.</summary>
    public string? Text { get; init; }

    /// <summary>Choosing it removes what is stored, as with a policy that is no longer there. Its number is never written.</summary>
    public bool IsUnset { get; init; }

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

    /// <summary>What someone loses who switches a tweak. Null for ordinary settings.</summary>
    public string? Downside { get; init; }

    /// <summary>What is known about speed, for tweaks.</summary>
    public string? Speed { get; init; }

    /// <summary>Whether it belongs to the current user or to everyone who uses the PC. The second needs administrator rights.</summary>
    public SettingScope Scope { get; init; }

    /// <summary>Where Windows keeps it in the registry. A setting has this, a parameter or a service, or only Windows Settings changes it.</summary>
    public string? Key { get; init; }
    public string? Value { get; init; }

    public SystemParameter? Parameter { get; init; }

    /// <summary>The service whose start this is: 2 with Windows, 12 shortly after it, 3 when needed, 4 never.</summary>
    public string? Service { get; init; }

    /// <summary>Windows keeps text there instead of a number.</summary>
    public bool IsText { get; init; }

    /// <summary>The key alone already has an effect, even without the value.</summary>
    public bool KeyCounts { get; init; }

    /// <summary>Known from use, and not from Microsoft's documentation.</summary>
    public bool Undocumented { get; init; }

    /// <summary>What Windows uses when nothing is stored.</summary>
    public int? Default { get; init; }

    /// <summary>How a new Windows is set. Only needed where that is stored and differs from what "not set" means, or where nothing is known about the values.</summary>
    public string? DefaultText { get; init; }

    /// <summary>The oldest build on which SystemLens changes it.</summary>
    public int MinBuild { get; init; }
    public bool ShowsAtOnce { get; init; }
    public SettingListener Tells { get; init; }
    public SettingTakes Takes { get; init; }
    public IReadOnlyList<SettingChoice> Choices { get; init; } = [];
    public IReadOnlyList<SettingPolicy> Policies { get; init; } = [];
    public PowerReading? Reads { get; init; }

    /// <summary>Why it can only be changed in Windows Settings, or null.</summary>
    public string? OnlyInWindows { get; init; }

    /// <summary>The page in Windows Settings, or null when Windows Settings has none.</summary>
    public string? Page { get; init; }

    /// <summary>Where it is described, by Microsoft unless it is marked as undocumented.</summary>
    public required string Source { get; init; }

    public bool IsTweak => Group is SettingGroup.Recommended or SettingGroup.Advanced;

    /// <summary>SystemLens knows where it is kept, so it can read and change it.</summary>
    public bool IsKept => Key is not null || Parameter is not null || Service is not null;

    /// <summary>Windows takes it as a rule for the whole PC, and then calls the PC managed.</summary>
    public bool IsPolicy => Scope == SettingScope.Pc && Key?.Contains(@"\Policies\", StringComparison.OrdinalIgnoreCase) == true;

    public SettingChoice? Choice(int? data) => Choices.FirstOrDefault(c => c.Data == data);

    /// <summary>The choice that a stored number stands for. Choices that store nothing have none.</summary>
    public SettingChoice? Stored(int number) => Choices.FirstOrDefault(c => c.Data == number && !c.IsUnset);

    /// <summary>What Windows keeps for a choice of a setting that is text.</summary>
    public string TextOf(int number) => Choice(number)?.Text ?? number.ToString(CultureInfo.InvariantCulture);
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
