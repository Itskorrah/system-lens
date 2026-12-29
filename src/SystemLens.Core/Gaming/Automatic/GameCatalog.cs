using System.Reflection;
using System.Text.Json;

namespace SystemLens.Core.Gaming.Automatic;

/// <summary>What is recorded of a game without being asked each time.</summary>
public enum RecordMode
{
    /// <summary>Not a game, or a game that should be left alone.</summary>
    Nothing,

    /// <summary>When it ran and how long it was in front. No event tracing, no readings about the game.</summary>
    PlayTime,
    Everything,
}

/// <param name="AntiCheat">The protection against cheating that it is known for.</param>
public sealed record CarefulGame(string Program, string Name, string AntiCheat);

/// <param name="Mark">How the name of a file or folder begins that shows this protection.</param>
public sealed record AntiCheatMark(string Mark, string AntiCheat);

/// <summary>What SystemLens knows about programs before it has seen them: which are no games, and which games have strict anti-cheat.</summary>
public sealed class GameCatalog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    private readonly HashSet<string> _notGames;
    private readonly HashSet<string> _notGameFolders;
    private readonly IReadOnlyList<string> _helperWords;

    private GameCatalog(CatalogFile file)
    {
        _notGames = new(file.NotGames, StringComparer.OrdinalIgnoreCase);
        _notGameFolders = new(file.NotGameFolders, StringComparer.OrdinalIgnoreCase);
        _helperWords = file.HelperWords;
        Careful = file.Careful;
        Marks = file.Marks;
    }

    public IReadOnlyList<CarefulGame> Careful { get; }
    public IReadOnlyList<AntiCheatMark> Marks { get; }

    public static GameCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("games.json")
            ?? throw new InvalidOperationException("The list of games is missing from the build.");
        return new GameCatalog(JsonSerializer.Deserialize<CatalogFile>(stream, Options) ?? throw new InvalidOperationException("The list of games is empty."));
    }

    /// <summary>Browsers, players, editors, launchers and parts of Windows.</summary>
    public bool IsKnownAsNoGame(string program) => _notGames.Contains(program);

    /// <summary>A launcher, an installer or a crash reporter that lies beside a game.</summary>
    public bool IsHelper(string program) => _helperWords.Any(w => program.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Something that a game store sells although it is no game, by the name of its folder.</summary>
    public bool IsFolderOfNoGame(string folder) => _notGameFolders.Contains(folder);

    public CarefulGame? FindCareful(string program) => Careful.FirstOrDefault(c => c.Program.Equals(program, StringComparison.OrdinalIgnoreCase));

    /// <param name="names">Names of files and folders of a game.</param>
    public string? AntiCheatIn(IEnumerable<string> names) => names.Select(n => Marks.FirstOrDefault(m => n.StartsWith(m.Mark, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(m => m is not null)?.AntiCheat;

    private sealed record CatalogFile(string[] NotGames, string[] HelperWords, string[] NotGameFolders, CarefulGame[] Careful, AntiCheatMark[] Marks);
}
