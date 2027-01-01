using System.Text.Json;
using SystemLens.Core.History;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Profiles;

/// <summary>What the user chose for one setting.</summary>
public sealed record OwnChoice(string Setting, int Value);

/// <summary>A profile that the user made. It names settings and choices of the list, and nothing else.</summary>
public sealed record OwnProfile(string Id, string Name, IReadOnlyList<OwnChoice> Choices)
{
    public const string Mark = "own-";
    public const int LongestName = 30;

    /// <summary>The words come from the list of settings, so they stay right when the list changes. Choices that are gone are left out.</summary>
    public Profile ToProfile(SettingsCatalog catalog) => new()
    {
        Id = Id,
        Name = Name,
        What = "A profile that you made.",
        Limits = "It switches these settings together. Whether the PC gets faster from it can be measured on the page Experiments.",
        Items = [.. Choices.Select(c => catalog.Find(c.Setting) is { } setting && setting.Choice(c.Value) is { } choice
            ? new ProfileItem(c.Setting, c.Value, choice.Effect, setting.Downside ?? "None that is known.") : null).OfType<ProfileItem>()],
        Links = [],
    };
}

/// <summary>Keeps the user's own profiles in the history file.</summary>
public sealed class OwnProfiles(HistoryStore store)
{
    public const int Most = 20;
    private const string Setting = "profiles.own";

    public IReadOnlyList<OwnProfile> Read()
    {
        try
        {
            return [.. (JsonSerializer.Deserialize<OwnProfile?[]>(store.GetSetting(Setting) ?? "[]") ?? []).OfType<OwnProfile>()
                .Where(p => p.Id?.StartsWith(OwnProfile.Mark, StringComparison.Ordinal) == true && p is { Name: not null, Choices: not null })];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Adds the profile, or replaces the one with the same id.</summary>
    /// <returns>Why it was not kept, or null.</returns>
    public string? Save(OwnProfile profile)
    {
        List<OwnProfile> all = [.. Read()];
        int at = all.FindIndex(p => p.Id == profile.Id);
        string name = profile.Name.Trim();
        if (name.Length is 0 or > OwnProfile.LongestName)
        {
            return $"Give it a name with up to {OwnProfile.LongestName} characters.";
        }

        if (profile.Choices.Count == 0)
        {
            return "Choose at least one setting.";
        }

        if (all.Any(p => p.Id != profile.Id && p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return "There is already a profile with this name.";
        }

        if (at < 0 && all.Count >= Most)
        {
            return $"SystemLens keeps up to {Most} profiles of your own. Delete one first.";
        }

        profile = profile with { Name = name, Choices = [.. profile.Choices.DistinctBy(c => c.Setting)] };
        if (at < 0)
        {
            all.Add(profile);
        }
        else
        {
            all[at] = profile;
        }

        store.SetSetting(Setting, JsonSerializer.Serialize(all));
        return null;
    }

    public void Delete(string id) => store.SetSetting(Setting, JsonSerializer.Serialize(Read().Where(p => p.Id != id)));

    /// <summary>What can be part of a profile: settings of this account that SystemLens changes itself and can put back.</summary>
    public static IEnumerable<WindowsSetting> Eligible(SettingsCatalog catalog) =>
        catalog.Settings.Where(s => s is { IsKept: true, OnlyInWindows: null, Scope: SettingScope.User } && s.Choices.Count(c => c.OnlyInWindows is null) > 1);
}
