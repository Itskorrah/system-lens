using System.Text.Json;
using System.Text.Json.Serialization;
using SystemLens.Core.Apps;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Recovery;

/// <summary>A setting by its id, and the number of the choice. Nothing else from a file is believed.</summary>
public sealed record WantedSetting(string Id, int Value);

/// <summary>A tool that was on the other PC. Only for people to read.</summary>
public sealed record NotedTool(string Name, string Version);

/// <summary>
/// What a PC should be like, in a file that can be taken to another one. It only names things that SystemLens knows how to set.
/// It can hold no command, no path, no address, no password and no licence key, because there is no place for one.
/// </summary>
/// <param name="Checklist">What the user wants to remember, such as what to back up. Shown as text and never used for anything.</param>
public sealed record Workstation(string Name, IReadOnlyList<string> Apps, IReadOnlyList<WantedSetting> Settings, IReadOnlyList<NotedTool> Tools, IReadOnlyList<string> Checklist)
{
    public const int MostBytes = 1024 * 1024;
    public const int MostEntries = 1000;
    private const int LongestText = 200;
    private const string Kind = "systemlens-workstation";
    private const string NotOne = "This file is not a PC setup that SystemLens saved.";
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    private sealed record Document(string? Format, int? Version, string? Name, List<string?>? Apps, List<WantedSetting?>? Settings, List<NotedTool?>? Tools, List<string?>? Checklist);

    public bool IsEmpty => Apps.Count + Settings.Count + Tools.Count + Checklist.Count == 0;

    public string Write() => JsonSerializer.Serialize(new Document(Kind, 1, Name, [.. Apps], [.. Settings], [.. Tools], [.. Checklist]), Options);

    /// <exception cref="InvalidDataException">The message can be shown as it is.</exception>
    public static Workstation Read(ReadOnlySpan<byte> content)
    {
        if (content.Length > MostBytes)
        {
            throw new InvalidDataException("This file is too large to be a PC setup.");
        }

        Document? file;
        try
        {
            file = JsonSerializer.Deserialize<Document>(content.StartsWith("\uFEFF"u8) ? content[3..] : content, Options);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException(NotOne, ex);
        }

        if (file is not { Format: Kind })
        {
            throw new InvalidDataException(NotOne);
        }

        if (file.Version != 1)
        {
            throw new InvalidDataException("This setup was saved by a newer version of SystemLens. Update SystemLens first.");
        }

        if (new[] { file.Apps?.Count, file.Settings?.Count, file.Tools?.Count, file.Checklist?.Count }.Any(count => count > MostEntries))
        {
            throw new InvalidDataException("This setup has more entries than SystemLens reads.");
        }

        return new Workstation(
            Plain(file.Name) ?? "PC setup",
            [.. (file.Apps ?? []).Where(AppListFile.IsPackageId).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)],
            [.. (file.Settings ?? []).OfType<WantedSetting>().Where(s => s.Id is { Length: > 0 and <= 64 } && s.Id.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-')).DistinctBy(s => s.Id)],
            [.. (file.Tools ?? []).OfType<NotedTool>().Select(t => Plain(t.Name) is { } name ? new NotedTool(name, Plain(t.Version) ?? "") : null).OfType<NotedTool>()],
            [.. (file.Checklist ?? []).Select(Plain).OfType<string>()]);
    }

    /// <summary>One short line without control characters or signs that turn the reading direction around.</summary>
    private static string? Plain(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        string plain = new([.. text.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.Surrogate or System.Globalization.UnicodeCategory.PrivateUse)).Take(LongestText)]);
        return plain.Trim() is { Length: > 0 } left ? left : null;
    }
}

public enum WantedState { Same, CanChange, InWindows, Managed, NotHere }

/// <summary>What one wish of a setup means on this PC.</summary>
public sealed record WantedPreview(string Name, string Now, string Wanted, WantedState State, string? Reason, SettingState? Setting = null, SettingChoice? Choice = null)
{
    public override string ToString() => $"{Name}, {Now} now, {Wanted} in the setup";
}

public static class WorkstationPreview
{
    /// <summary>Compares the settings of a file with this PC. An id or a value that SystemLens does not know is never set.</summary>
    public static IReadOnlyList<WantedPreview> Settings(Workstation wanted, IReadOnlyList<SettingState> here)
    {
        Dictionary<string, SettingState> known = here.ToDictionary(s => s.Setting.Id);
        return [.. wanted.Settings.Select(w =>
        {
            if (!known.TryGetValue(w.Id, out SettingState? state) || state.Setting.Choices.FirstOrDefault(c => c.Data == w.Value) is not { } choice)
            {
                return new WantedPreview(state?.Setting.Name ?? w.Id, state?.Now ?? "Not known", "Not known", WantedState.NotHere, "This version of SystemLens does not know it, so it is left out.");
            }

            return state.Current == choice ? new WantedPreview(state.Setting.Name, state.Now, choice.Name, WantedState.Same, null, state, choice)
                : state.CanChange && choice.OnlyInWindows is null ? new WantedPreview(state.Setting.Name, state.Now, choice.Name, WantedState.CanChange, choice.Effect, state, choice)
                : new WantedPreview(state.Setting.Name, state.Now, choice.Name, state.Reason == SettingsCheck.Managed ? WantedState.Managed : state.LacksRights || choice.OnlyInWindows is not null ? WantedState.InWindows : WantedState.NotHere, choice.OnlyInWindows ?? state.Reason, state, choice);
        }).OrderBy(p => p.State == WantedState.CanChange ? 0 : p.State == WantedState.Same ? 2 : 1)];
    }

    /// <summary>The settings that differ from how Windows comes. Only these are worth taking along.</summary>
    public static IReadOnlyList<SettingState> WorthTaking(IReadOnlyList<SettingState> here) =>
        [.. here.Where(s => s.Stored.Kind == StoredKind.Number && s.Current is { OnlyInWindows: null } current && current.Data != s.Setting.Default)];

    /// <summary>Apps that the catalogue knows by name. It needs no internet, and misses apps with an unusual name.</summary>
    public static IReadOnlyList<CatalogueApp> Apps(AppCatalogue catalogue, IReadOnlyList<InstalledApp> installed)
    {
        IReadOnlyDictionary<string, InstalledApp> here = catalogue.On(installed);
        return [.. catalogue.Apps.Where(a => here.ContainsKey(a.Id)).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }
}

/// <summary>A setup that comes with SystemLens as a start. It is an ordinary setup, so it is shown and reviewed like one from a file.</summary>
public sealed record WorkstationTemplate(string What, Workstation Setup)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    private sealed record Entry(string Name, string What, IReadOnlyList<string> Apps, IReadOnlyList<WantedSetting> Settings, IReadOnlyList<string> Checklist);

    public static IReadOnlyList<WorkstationTemplate> Load()
    {
        using Stream stream = typeof(WorkstationTemplate).Assembly.GetManifestResourceStream("workstations.json") ?? throw new InvalidOperationException("The list of setups is missing from the build.");
        return [.. (JsonSerializer.Deserialize<Entry[]>(stream, Options) ?? []).Select(e => new WorkstationTemplate(e.What, new Workstation(e.Name, e.Apps, e.Settings, [], e.Checklist)))];
    }
}
