using System.Globalization;
using SystemLens.Core.Formatting;
using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;

namespace SystemLens.App.ViewModels;

/// <summary>One game with everything that was played of it, as a line of the table.</summary>
public sealed record GameRow
{
    public required string Name { get; init; }

    /// <summary>What a decision about it is stored under. Null for a program that was only recorded by hand.</summary>
    public string? Place { get; init; }
    public required string Source { get; init; }
    public RecordMode? Mode { get; init; }
    public string? AntiCheat { get; init; }

    /// <summary>The user decided something about it, so that can be taken back.</summary>
    public bool IsDecided { get; init; }
    public required IReadOnlyList<SessionRow> Sessions { get; init; }

    public double SecondsValue => Sessions.Sum(s => s.LengthValue);
    public string PlayTime => Sessions.Count == 0 ? "Not yet" : Hours(SecondsValue);
    public double MonthValue => Sessions.Where(s => s.SortedAt > DateTimeOffset.Now.AddDays(-30)).Sum(s => s.LengthValue);
    public string Month => Sessions.Count == 0 ? "" : Hours(MonthValue);
    public int Count => Sessions.Count;
    public bool HasSessions => Count > 0;
    public DateTimeOffset LastValue => Sessions.Count == 0 ? DateTimeOffset.MinValue : Sessions.Max(s => s.SortedAt);
    public string Last => Sessions.Count == 0 ? "" : When.Short(LastValue);
    public string Recorded => Mode switch
    {
        RecordMode.Everything => "Everything",
        RecordMode.PlayTime => "Play time only",
        RecordMode.Nothing => "Nothing",
        _ => "By hand only",
    };

    /// <summary>What a screen reader calls the row.</summary>
    public override string ToString() => $"{Name}, {PlayTime}, {Recorded}";

    public static string Hours(double seconds) => seconds <= 0 ? "None" : seconds < 60 ? "Under 1 minute"
        : seconds < 3600 ? $"{seconds / 60:0} min"
        : $"{(int)(seconds / 3600)} h {((int)seconds / 60) % 60:00} min";

    /// <summary>Puts together what launchers say is installed, what the user decided and what was recorded.</summary>
    public static IReadOnlyList<GameRow> Build(IReadOnlyList<SessionRow> sessions, IReadOnlyList<FoundGame> found, IReadOnlyList<GameChoice> choices, GameJudge judge)
    {
        var bySession = sessions.GroupBy(s => s.Game, StringComparer.CurrentCultureIgnoreCase).ToDictionary(g => g.Key, g => (IReadOnlyList<SessionRow>)[.. g], StringComparer.CurrentCultureIgnoreCase);
        IReadOnlyList<SessionRow> Of(string name) => bySession.Remove(name, out IReadOnlyList<SessionRow>? mine) ? mine : [];
        var rows = new List<GameRow>();
        foreach (FoundGame game in found.DistinctBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            GameChoice? choice = choices.FirstOrDefault(c => c.Mode is not null && c.Place.Equals(game.Place, StringComparison.OrdinalIgnoreCase));
            (RecordMode usual, string? antiCheat) = judge.Usual(game);
            rows.Add(new GameRow { Name = game.Name, Place = game.Place, Source = game.Store, Mode = choice?.Mode ?? usual, AntiCheat = antiCheat, IsDecided = choice is not null, Sessions = Of(game.Name) });
        }

        foreach (GameChoice choice in choices.Where(c => c.Mode is not null && !found.Any(f => f.Place.Equals(c.Place, StringComparison.OrdinalIgnoreCase))))
        {
            rows.Add(new GameRow { Name = choice.Name, Place = choice.Place, Source = choice.Mode == RecordMode.Nothing ? "You said no game" : "Added by you", Mode = choice.Mode, IsDecided = true, Sessions = Of(choice.Name) });
        }

        rows.AddRange(bySession.Select(s => new GameRow { Name = s.Key, Source = "Recorded before", Sessions = s.Value }));
        return [.. rows.OrderByDescending(r => r.LastValue).ThenBy(r => r.Mode == RecordMode.Nothing).ThenBy(r => r.Name, StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true))];
    }
}

/// <summary>For the two lists above the sessions.</summary>
public sealed record SessionFilter(string Label, string? Game = null, int? Days = null)
{
    public override string ToString() => Label;
}
