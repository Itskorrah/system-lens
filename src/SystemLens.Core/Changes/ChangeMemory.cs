using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Changes;

public enum StatePart { Apps, Startup, Settings }

public enum NoticedAct { Added, Removed, Updated, TurnedOn, TurnedOff, RunsOther, Changed }

/// <summary>One thing as SystemLens last saw it.</summary>
/// <param name="State">Compared to notice a change: a version, on or off, or the value of a setting.</param>
/// <param name="Shown">The same in words.</param>
public sealed record SeenItem(string Id, string Name, string State, string? Shown = null);

/// <summary>A difference between two looks at the PC. It happened somewhere between them.</summary>
public sealed record NoticedChange(StatePart Part, string Id, string Name, NoticedAct Act, string? Before, string? After, DateTimeOffset From, DateTimeOffset Until);

/// <summary>
/// Remembers how a few things on this PC looked the last time, because Windows keeps no record of when they change.
/// It holds the names and versions of apps, which startup entries are on, and the settings on the Windows settings page.
/// </summary>
public sealed class ChangeMemory(HistoryStore store)
{
    public const string OnSetting = "changes.remember";
    private const string SinceSetting = "changes.since";

    public bool IsOn
    {
        get => store.GetSetting(OnSetting) != "off";
        set => store.SetSetting(OnSetting, value ? "on" : "off");
    }

    /// <summary>The first look, or null when nothing is remembered.</summary>
    public DateTimeOffset? Since => store.GetSetting(SinceSetting) is { } text && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds) ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;

    /// <summary>Compares the PC with the last look and remembers it as it is now. A part that could not be read is left out, so it cannot look as if everything was removed.</summary>
    public void Look(IReadOnlyDictionary<StatePart, IReadOnlyList<SeenItem>> now, DateTimeOffset at)
    {
        store.Batch(() =>
        {
            // Asked inside, so that turning it off or erasing never crosses a look that is under way.
            if (!IsOn)
            {
                return;
            }

            foreach ((StatePart part, IReadOnlyList<SeenItem> items) in now)
            {
                if (store.GetSeen(part.ToString()) is { } last)
                {
                    foreach (NoticedChange change in Compare(part, JsonSerializer.Deserialize<SeenItem[]>(last.State) ?? [], items, last.At, at))
                    {
                        store.AddNoticed(at, JsonSerializer.Serialize(change));
                    }
                }

                store.SetSeen(part.ToString(), at, JsonSerializer.Serialize(items));
            }

            if (Since is null)
            {
                store.SetSetting(SinceSetting, at.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            }
        });
    }

    public Reading<NoticedChange> Read(DateTimeOffset since)
    {
        DateTimeOffset? first = Since;
        NoticedChange[]? changes = first is null ? null : [.. store.Noticed(since).Select(t => JsonSerializer.Deserialize<NoticedChange>(t)!)];
        return !IsOn ? Reading.Off(changes, first, "Turned off in Settings, so nothing new is noticed.")
            : changes is null ? Reading.Missing<NoticedChange>("SystemLens has not looked yet.")
            : new Reading<NoticedChange>(changes, first);
    }

    public void Erase() => store.Batch(() =>
    {
        store.ClearSeen();
        store.RemoveSetting(SinceSetting);
    });

    public static IReadOnlyList<SeenItem> Apps(IEnumerable<InstalledApp> apps) =>
        [.. Unique(apps.Where(a => !a.IsSystemComponent).Select(a => new SeenItem(a.Kind + "/" + a.Id, a.Name, a.Version ?? "", a.Version)))];

    /// <summary>What an entry runs can hold personal paths, so only a fingerprint of it is kept.</summary>
    public static IReadOnlyList<SeenItem> Startup(IEnumerable<StartupEntry> entries) =>
        [.. Unique(entries.Select(e => new SeenItem(e.Source + "/" + e.Name, e.Source is StartupSource.UserFolder or StartupSource.MachineFolder ? Path.GetFileNameWithoutExtension(e.Name) : e.Name, (e.IsEnabled ? "on " : "off ") + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(e.Command)), 0, 8))))];

    /// <summary>Settings that are unknown or that a policy decides are left out.</summary>
    public static IReadOnlyList<SeenItem> Settings(SettingsCatalog catalog, IWindowsSettings windows)
    {
        var items = new List<SeenItem>();
        foreach (WindowsSetting setting in catalog.Settings)
        {
            SettingState state = SettingsCheck.Of(setting, windows);
            if (setting.Reads is { } reading)
            {
                PowerTimes times = windows.ReadPower(reading);
                if (times.PluggedIn is not null)
                {
                    items.Add(new SeenItem(setting.Id, setting.Name, string.Create(CultureInfo.InvariantCulture, $"{times.PluggedIn} {times.OnBattery}"), state.Now));
                }
            }
            else if (state.Current is { } current)
            {
                // What counts is the choice in effect. Storing the default where nothing was stored changes nothing.
                items.Add(new SeenItem(setting.Id, setting.Name, current.Data.ToString(CultureInfo.InvariantCulture), current.Name));
            }
        }

        return items;
    }

    internal static IEnumerable<NoticedChange> Compare(StatePart part, IReadOnlyList<SeenItem> before, IReadOnlyList<SeenItem> now, DateTimeOffset seenAt, DateTimeOffset at)
    {
        ChangeTime when = ChangeTime.Between(seenAt, at);
        NoticedChange Change(SeenItem item, NoticedAct act, string? old, string? current) => new(part, item.Id, item.Name, act, old, current, when.From, when.To);

        Dictionary<string, SeenItem> earlier = before.ToDictionary(i => i.Id);
        var gone = before.ExceptBy(now.Select(i => i.Id), i => i.Id).ToList();
        foreach (SeenItem item in now)
        {
            if (earlier.TryGetValue(item.Id, out SeenItem? old))
            {
                if (old.State != item.State)
                {
                    yield return Change(item, Describe(part, old.State, item.State), old.Shown, item.Shown);
                }
            }
            else if (part != StatePart.Settings) // A setting that was not remembered was unknown before, not different.
            {
                // Many installers register each version under a new ID.
                int same = part == StatePart.Apps ? gone.FindIndex(g => ChangeNames.AppKey(g.Name) == ChangeNames.AppKey(item.Name)) : -1;
                if (same < 0)
                {
                    yield return Change(item, NoticedAct.Added, null, item.Shown);
                }
                else
                {
                    if (gone[same].State != item.State)
                    {
                        yield return Change(item, NoticedAct.Updated, gone[same].Shown, item.Shown);
                    }

                    gone.RemoveAt(same);
                }
            }
        }

        if (part != StatePart.Settings)
        {
            foreach (SeenItem item in gone)
            {
                yield return Change(item, NoticedAct.Removed, item.Shown, null);
            }
        }
    }

    private static NoticedAct Describe(StatePart part, string before, string now) => part switch
    {
        StatePart.Apps => NoticedAct.Updated,
        StatePart.Settings => NoticedAct.Changed,
        _ when before.Split(' ')[0] == now.Split(' ')[0] => NoticedAct.RunsOther,
        _ => now.StartsWith("on ", StringComparison.Ordinal) ? NoticedAct.TurnedOn : NoticedAct.TurnedOff,
    };

    /// <summary>The same product can be registered twice under one ID, for the PC and for the user.</summary>
    private static IEnumerable<SeenItem> Unique(IEnumerable<SeenItem> items) => items.GroupBy(i => i.Id).SelectMany(g =>
        g.Count() == 1 ? g : g.DistinctBy(i => i.Name).Select((i, n) => n == 0 ? i : i with { Id = i.Id + "/" + i.Name }));
}
