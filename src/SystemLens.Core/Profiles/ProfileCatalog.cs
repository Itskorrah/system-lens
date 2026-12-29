using System.Reflection;
using System.Text.Json;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Profiles;

/// <summary>One setting that a profile switches, with what that is good for and what it costs.</summary>
/// <param name="Setting">An entry of the list of Windows settings.</param>
/// <param name="Value">The number that stands for the choice in that list.</param>
public sealed record ProfileItem(string Setting, int Value, string Gain, string Loss);

/// <summary>Something that would fit the profile, but that only Windows Settings changes for one account.</summary>
public sealed record ProfileLink(string Name, string Why, string Page);

public sealed record Profile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string What { get; init; }

    /// <summary>What not to expect from it, in plain words.</summary>
    public required string Limits { get; init; }
    public required IReadOnlyList<ProfileItem> Items { get; init; }
    public required IReadOnlyList<ProfileLink> Links { get; init; }
}

/// <summary>The profiles that come with SystemLens. They only name settings and choices from the list of Windows settings.</summary>
public sealed class ProfileCatalog(IReadOnlyList<Profile> profiles)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };

    public IReadOnlyList<Profile> Profiles { get; } = profiles;

    public Profile? Find(string id) => Profiles.FirstOrDefault(p => p.Id == id);

    public static ProfileCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("profiles.json")
            ?? throw new InvalidOperationException("The list of profiles is missing from the build.");
        return new ProfileCatalog(JsonSerializer.Deserialize<CatalogFile>(stream, Options)?.Profiles
            ?? throw new InvalidOperationException("The list of profiles is empty."));
    }

    private sealed record CatalogFile(int Version, IReadOnlyList<Profile> Profiles);
}

public enum ProfileItemStatus
{
    /// <summary>SystemLens can switch it.</summary>
    Offered,
    AlreadySo,
    /// <summary>A policy, an unknown value or an older Windows, with the reason.</summary>
    LeftAlone,
}

/// <summary>One line of a profile on this PC, as it is now.</summary>
public sealed record ProfileItemState(ProfileItem Item, SettingState State, SettingChoice Choice)
{
    public ProfileItemStatus Status => !State.CanChange ? ProfileItemStatus.LeftAlone : State.Current == Choice ? ProfileItemStatus.AlreadySo : ProfileItemStatus.Offered;

    /// <param name="ending">The profile that would end first, or null. The states are then those after that.</param>
    public static IReadOnlyList<ProfileItemState> Of(Profile profile, SettingsCatalog catalog, IWindowsSettings windows, ActiveProfile? ending = null)
    {
        IWindowsSettings then = ending is null ? windows : new SettingsAfter(windows, ending);
        return [.. profile.Items.Select(i => catalog.Find(i.Setting) is { } setting && setting.Choice(i.Value) is { } choice ? new ProfileItemState(i, SettingsCheck.Of(setting, then), choice) : null).OfType<ProfileItemState>()];
    }

    /// <summary>Reads the PC as it will be once a profile has ended. It cannot change anything.</summary>
    private sealed class SettingsAfter(IWindowsSettings now, ActiveProfile ending) : IWindowsSettings
    {
        private readonly Dictionary<string, StoredValue> _back = ending.Items.Where(i => i.Status == ActiveItemStatus.On).ToDictionary(i => i.Step.SettingId, i => SettingStepHandler.Parse(i.Step.Before.Token));

        public int Build => now.Build;

        public bool HasAdminRights => now.HasAdminRights;

        public StoredValue Read(WindowsSetting setting) => _back.TryGetValue(setting.Id, out StoredValue value) ? value : now.Read(setting);

        public IReadOnlyList<StoredValue> ReadPolicy(SettingPolicy policy) => now.ReadPolicy(policy);

        public PowerTimes ReadPower(PowerReading reading) => now.ReadPower(reading);

        public IReadOnlyList<string> MissingKeys(WindowsSetting setting) => throw new NotSupportedException();

        public IReadOnlyList<string> Write(WindowsSetting setting, int number) => throw new NotSupportedException();

        public void Clear(WindowsSetting setting, IReadOnlyList<string> madeKeys) => throw new NotSupportedException();
    }
}
