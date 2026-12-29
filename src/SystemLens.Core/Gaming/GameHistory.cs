using SystemLens.Core.Changes;

namespace SystemLens.Core.Gaming;

/// <summary>Driver is the graphics driver. Drivers of other devices are Device, because What changed does not say which one matters to a game.</summary>
public enum GameChangeKind { Driver, Windows, Game, Setting, Device, Other }

/// <summary>Something that became different between two sessions of a game.</summary>
/// <param name="From">It happened at this time or later.</param>
/// <param name="To">And at this time or before.</param>
public sealed record GameChange(GameChangeKind Kind, string Title, DateTimeOffset From, DateTimeOffset To);

/// <param name="Usual">What it was in most of the earlier sessions.</param>
public sealed record SetupDifference(string Label, string Now, string Usual);

/// <summary>What the sessions of one game say together. All lists of sessions are of that one game, in any order.</summary>
public static class GameHistory
{
    /// <summary>Older ones say more about an older PC.</summary>
    public const int MostRuns = 10;

    /// <summary>Two names for the same thing, or readings that are different each time.</summary>
    private static readonly HashSet<string> NotSetup = ["Play time"];

    /// <summary>The sessions that a session is measured against: the newest ones before it.</summary>
    public static IReadOnlyList<GameSession> Usual(GameSession session, IEnumerable<GameSession> ofGame) =>
        [.. ofGame.Where(s => s.Id != session.Id && s.StartedAt < session.StartedAt && RunComparison.IsUsable(s)).OrderByDescending(s => s.StartedAt).Take(MostRuns)];

    /// <summary>The sessions right before and right after a change.</summary>
    public static (IReadOnlyList<GameSession> Before, IReadOnlyList<GameSession> After) Around(GameChange change, IEnumerable<GameSession> ofGame)
    {
        GameSession[] usable = [.. ofGame.Where(RunComparison.IsUsable).OrderBy(s => s.StartedAt)];
        return ([.. usable.Where(s => s.StartedAt.AddSeconds(s.Seconds) <= change.From).TakeLast(MostRuns)], [.. usable.Where(s => s.StartedAt >= change.To).Take(MostRuns)]);
    }

    /// <summary>
    /// Drivers, Windows and the game itself, from what each session noted, and what the timeline knows about the last weeks.
    /// Only changes with sessions on both sides are given, the newest first.
    /// </summary>
    public static IReadOnlyList<GameChange> Changes(IEnumerable<GameSession> ofGame, Timeline? timeline)
    {
        GameSession[] sessions = [.. ofGame.OrderBy(s => s.StartedAt)];
        if (sessions.Length < 2)
        {
            return [];
        }

        var found = new List<GameChange>();
        void Compare(GameChangeKind kind, string what, Func<SessionContext, string?> read)
        {
            GameSession? last = null;
            foreach (GameSession session in sessions.Where(s => s.Context is { } c && read(c) is not null))
            {
                if (last is not null && read(last.Context!) != read(session.Context!))
                {
                    found.Add(new GameChange(kind, $"{what} {read(last.Context!)} became {read(session.Context!)}", last.StartedAt.AddSeconds(last.Seconds), session.StartedAt));
                }

                last = session;
            }
        }

        Compare(GameChangeKind.Driver, "Graphics driver", c => c.DriverVersion);
        Compare(GameChangeKind.Windows, "Windows", c => c.Windows);
        bool hasBuild = sessions.Any(s => s.Context?.GameBuild is not null);
        Compare(GameChangeKind.Game, hasBuild ? "Game build" : "Game version", c => hasBuild ? c.GameBuild : c.GameVersion);

        string app = sessions[^1].App;
        foreach (Change change in timeline?.Changes.Where(c => !c.IsRoutine) ?? [])
        {
            GameChangeKind kind = change.Kind switch
            {
                ChangeKind.Driver => GameChangeKind.Device,
                ChangeKind.WindowsUpdate => GameChangeKind.Windows,
                ChangeKind.Setting or ChangeKind.BySystemLens => GameChangeKind.Setting,
                _ => change.Apps.Append(change.Title).Any(name => ChangeNames.IsProgramOf(app, name)) ? GameChangeKind.Game : GameChangeKind.Other,
            };
            if (kind != GameChangeKind.Other)
            {
                found.Add(new GameChange(kind, change.Title, change.When.From, change.When.To));
            }
        }

        DateTimeOffset first = sessions[0].StartedAt.AddSeconds(sessions[0].Seconds);
        DateTimeOffset end = sessions[^1].StartedAt;
        return [.. found.Where(c => c.From >= first && c.To <= end).OrderByDescending(c => c.To).ThenBy(c => c.Kind)];
    }

    /// <summary>What else changed between the oldest and the newest of the sessions that are compared.</summary>
    public static IReadOnlyList<GameChange> SameTime(GameChange change, IReadOnlyList<GameChange> all, IReadOnlyList<GameSession> before, IReadOnlyList<GameSession> after)
    {
        if (before.Count == 0 || after.Count == 0)
        {
            return [];
        }

        DateTimeOffset from = before.Min(s => s.StartedAt);
        DateTimeOffset to = after.Max(s => s.StartedAt);
        return [.. all.Where(c => c != change && c.To >= from && c.From <= to)];
    }

    /// <summary>How the PC and the game were set up differently than in most of the other sessions.</summary>
    public static IReadOnlyList<SetupDifference> Differences(IReadOnlyList<GameSession> usual, IReadOnlyList<GameSession> now)
    {
        Dictionary<string, string> Most(IReadOnlyList<GameSession> sessions) => sessions
            .SelectMany(s => SessionReport.Setup(s).Lines.Where(l => !NotSetup.Contains(l.Label)).Select(l => (l.Label, Value: l.Value.Split(", battery")[0]))
                .Concat(Written(s)))
            .GroupBy(l => l.Label)
            .ToDictionary(g => g.Key, g => g.GroupBy(l => l.Value).OrderByDescending(v => v.Count()).First().Key);

        Dictionary<string, string> before = Most(usual);
        return [.. Most(now).Where(l => before.TryGetValue(l.Key, out string? was) && !was.Equals(l.Value, StringComparison.OrdinalIgnoreCase)).Select(l => new SetupDifference(l.Key, l.Value, before[l.Key]))];
    }

    private static IEnumerable<(string Label, string Value)> Written(GameSession session)
    {
        if (session.Notes?.Resolution is { Length: > 0 } resolution)
        {
            yield return ("Resolution in your notes", resolution);
        }

        if (session.Notes?.Settings is { Length: > 0 } settings)
        {
            yield return ("Graphics settings in your notes", settings);
        }
    }
}
