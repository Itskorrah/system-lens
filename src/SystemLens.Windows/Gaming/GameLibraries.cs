using Microsoft.Win32;
using SystemLens.Core.Gaming.Automatic;

namespace SystemLens.Windows.Gaming;

/// <summary>Finds installed games in the files and entries that launchers keep. Nothing is written, and no launcher is started.</summary>
public sealed class GameLibraries(GameCatalog catalog)
{
    private const int MostFiles = 2000;
    private const int DeepestMark = 3;

    public IReadOnlyList<FoundGame> Read()
    {
        var games = new List<FoundGame>();
        foreach (Func<IEnumerable<FoundGame>> source in new Func<IEnumerable<FoundGame>>[] { Steam, Epic, Riot, Gog, Ubisoft, Xbox })
        {
            try
            {
                games.AddRange(source());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
            {
                // One launcher that cannot be read hides no other.
            }
        }

        return [.. games.DistinctBy(g => g.Place, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Looks at the names in the upper levels of a game's folder. Files are not opened.</summary>
    public string? AntiCheatIn(string folder)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = DeepestMark, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return catalog.AntiCheatIn(Directory.EnumerateFileSystemEntries(folder, "*", options).Take(20_000).Select(p => Path.GetFileName(p)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private List<FoundGame> Steam()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        string? home = (key?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        string list = Path.Combine(home ?? "", "steamapps", "libraryfolders.vdf");
        return home is null || !File.Exists(list) ? []
            : [.. GameLibrary.SteamFolders(File.ReadAllText(list)).Append(home).Select(f => f.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(folder => Files(Path.Combine(folder, "steamapps"), "appmanifest_*.acf").Select(file => GameLibrary.SteamGame(File.ReadAllText(file), folder, catalog)))
                .OfType<FoundGame>()];
    }

    private static IEnumerable<FoundGame> Epic() =>
        Files(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests"), "*.item").Select(f => GameLibrary.EpicGame(File.ReadAllText(f))).OfType<FoundGame>();

    private static IReadOnlyList<FoundGame> Riot()
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\RiotClientInstalls.json");
        return File.Exists(file) ? GameLibrary.RiotGames(File.ReadAllText(file)) : [];
    }

    private static List<FoundGame> Gog() => FromRegistry(@"SOFTWARE\WOW6432Node\GOG.com\Games", "GOG", game =>
        (game.GetValue("dependsOn") as string) is { Length: > 0 } ? (null, null, null) : (game.GetValue("gameName") as string, game.GetValue("path") as string, game.GetValue("buildId") as string)); // One that depends on another is an add-on.

    private static List<FoundGame> Ubisoft() => FromRegistry(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs", "Ubisoft Connect", game =>
        game.GetValue("InstallDir") is string place ? (Path.GetFileName(place.Replace('/', '\\').TrimEnd('\\')), place, null) : (null, null, null));

    /// <summary>Games of the Xbox app lie in this folder unless another one was chosen.</summary>
    private static IEnumerable<FoundGame> Xbox() => DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => Path.Combine(d.RootDirectory.FullName, "XboxGames")).Where(Directory.Exists)
        .SelectMany(Directory.EnumerateDirectories).Where(f => File.Exists(Path.Combine(f, @"Content\MicrosoftGame.config"))).Select(f => new FoundGame(Path.GetFileName(f), GameLibrary.AsFolder(f), "Xbox"));

    private static List<FoundGame> FromRegistry(string path, string store, Func<RegistryKey, (string? Name, string? Place, string? Build)> read)
    {
        using RegistryKey? all = Registry.LocalMachine.OpenSubKey(path);
        var games = new List<FoundGame>();
        foreach (string id in all?.GetSubKeyNames() ?? [])
        {
            using RegistryKey? game = all!.OpenSubKey(id);
            if (game is not null && read(game) is { Name: { } name, Place: { } place, Build: var build } && GameLibrary.IsUsable(name) && GameLibrary.IsUsablePlace(place))
            {
                games.Add(new FoundGame(name, GameLibrary.AsFolder(place), store) { Build = build });
            }
        }

        return games;
    }

    private static IEnumerable<string> Files(string folder, string pattern) => Directory.Exists(folder) ? Directory.EnumerateFiles(folder, pattern).Take(MostFiles) : [];
}
