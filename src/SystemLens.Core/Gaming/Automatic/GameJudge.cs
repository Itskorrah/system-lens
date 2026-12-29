namespace SystemLens.Core.Gaming.Automatic;

/// <summary>What the user decided about a program or folder.</summary>
/// <param name="Mode">Null while the question "Is this a game?" waits for an answer.</param>
public sealed record GameChoice(string Place, string Name, RecordMode? Mode);

public enum JudgedAs { Unknown, NoGame, Game }

/// <param name="Place">What the decision is about: the folder of the game or the path of its program.</param>
/// <param name="Mode">What to record. The user's choice comes before what SystemLens would do.</param>
/// <param name="AntiCheat">Strict protection against cheating that is known for this game or lies beside it.</param>
public sealed record Judgement(JudgedAs As, string Name, string Place, RecordMode Mode, string? AntiCheat = null, string? Build = null);

/// <summary>Decides from the path of a program whether it is a game. Nothing is opened or run for that.</summary>
/// <param name="antiCheatIn">Finds the name of an anti-cheat in the folder of a game, or null.</param>
public sealed class GameJudge(GameCatalog catalog, Func<string, string?> antiCheatIn)
{
    public Judgement Judge(string path, IReadOnlyList<FoundGame> found, IReadOnlyList<GameChoice> choices)
    {
        string program = Path.GetFileName(path);
        string shortName = Path.GetFileNameWithoutExtension(path);
        FoundGame? game = found.Where(g => g.Holds(path)).MaxBy(g => g.Place.Length);
        CarefulGame? careful = catalog.FindCareful(program);
        GameChoice? choice = choices.Where(c => FoundGame.IsIn(c.Place, path)).MaxBy(c => c.Place.Length);
        bool isExact = choice is not null && !choice.Place.EndsWith('\\');
        if (!isExact && (catalog.IsKnownAsNoGame(program) || ((game ?? (object?)choice) is not null && careful is null && catalog.IsHelper(program))))
        {
            return new Judgement(JudgedAs.NoGame, shortName, path, RecordMode.Nothing);
        }

        string name = game?.Name ?? careful?.Name ?? choice?.Name ?? shortName;
        string place = game?.Place ?? choice?.Place ?? path;
        if (choice is not null)
        {
            return choice.Mode switch
            {
                null => new Judgement(JudgedAs.Unknown, name, place, RecordMode.Nothing),
                RecordMode.Nothing => new Judgement(JudgedAs.NoGame, name, place, RecordMode.Nothing),
                { } mode => new Judgement(JudgedAs.Game, name, place, mode, careful?.AntiCheat, game?.Build),
            };
        }

        if (game is null && careful is null)
        {
            return new Judgement(JudgedAs.Unknown, shortName, path, RecordMode.Nothing);
        }

        string? antiCheat = careful?.AntiCheat ?? (game is null ? null : AntiCheatOf(game));
        return new Judgement(JudgedAs.Game, name, place, antiCheat is null ? RecordMode.Everything : RecordMode.PlayTime, antiCheat, game?.Build);
    }

    /// <summary>For the list of games: what would be recorded if the user decides nothing.</summary>
    public (RecordMode Mode, string? AntiCheat) Usual(FoundGame game) => AntiCheatOf(game) is { } name ? (RecordMode.PlayTime, name) : (RecordMode.Everything, null);

    private string? AntiCheatOf(FoundGame game) => catalog.FindCareful(Path.GetFileName(game.Place))?.AntiCheat
        ?? catalog.Careful.FirstOrDefault(c => c.Name.Equals(game.Name, StringComparison.OrdinalIgnoreCase))?.AntiCheat
        ?? (game.Place.EndsWith('\\') ? antiCheatIn(game.Place) : null);
}
