using System.Text.Json;

namespace SystemLens.Core.Gaming.Automatic;

/// <summary>A game that a launcher says is installed.</summary>
/// <param name="Place">Its folder, ending with a backslash, or the full path of its program.</param>
/// <param name="Store">Who says so, such as Steam.</param>
public sealed record FoundGame(string Name, string Place, string Store)
{
    /// <summary>Changes with every update of the game, where the launcher keeps such a number.</summary>
    public string? Build { get; init; }

    public bool Holds(string path) => IsIn(Place, path);

    internal static bool IsIn(string place, string path) => place.EndsWith('\\') ? path.StartsWith(place, StringComparison.OrdinalIgnoreCase) : path.Equals(place, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads the files in which launchers keep what they installed. Text goes in and games come out. Anything unexpected is left out.</summary>
public static class GameLibrary
{
    /// <summary>The folders of all Steam libraries, from libraryfolders.vdf.</summary>
    public static IReadOnlyList<string> SteamFolders(string text) =>
        [.. Pairs(text).Where(p => p.Key.Equals("path", StringComparison.OrdinalIgnoreCase)).Select(p => p.Value)];

    /// <summary>One game, from its appmanifest file.</summary>
    /// <param name="library">The library folder that holds the file's folder "steamapps".</param>
    public static FoundGame? SteamGame(string text, string library, GameCatalog catalog)
    {
        string? name = null;
        string? folder = null;
        string? build = null;
        foreach ((string key, string value) in Pairs(text))
        {
            switch (key.ToLowerInvariant())
            {
                case "name": name ??= value; break;
                case "installdir": folder ??= value; break;
                case "buildid": build ??= value; break;
            }
        }

        return !IsUsable(name) || !IsFolderName(folder) || catalog.IsFolderOfNoGame(folder!) ? null
            : new FoundGame(name!, Path.Combine(library, "steamapps", "common", folder!) + "\\", "Steam") { Build = build is { Length: > 0 and <= 20 } && build.All(char.IsAsciiDigit) && build.Any(c => c != '0') ? build : null };
    }

    /// <summary>One game, from an .item file of the Epic Games Launcher.</summary>
    public static FoundGame? EpicGame(string text)
    {
        try
        {
            using JsonDocument file = JsonDocument.Parse(text);
            JsonElement root = file.RootElement;
            string? Text(string name) => root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            bool isGame = root.TryGetProperty("AppCategories", out JsonElement categories) && categories.ValueKind == JsonValueKind.Array
                && categories.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString()!.Equals("games", StringComparison.OrdinalIgnoreCase));
            return isGame && Text("DisplayName") is { } name && IsUsable(name) && Text("InstallLocation") is { } place && IsUsablePlace(place)
                ? new FoundGame(name, AsFolder(place), "Epic Games") { Build = Text("AppVersionString") is { Length: > 0 and <= 60 } version ? version : null }
                : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The games of Riot, from RiotClientInstalls.json.</summary>
    public static IReadOnlyList<FoundGame> RiotGames(string text)
    {
        try
        {
            using JsonDocument file = JsonDocument.Parse(text);
            if (!file.RootElement.TryGetProperty("associated_client", out JsonElement clients) || clients.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            var games = new List<FoundGame>();
            foreach (string place in clients.EnumerateObject().Select(c => c.Name).Where(IsUsablePlace).Select(AsFolder))
            {
                if (place.Contains(@"\League of Legends\", StringComparison.OrdinalIgnoreCase))
                {
                    games.Add(new FoundGame("League of Legends", place + @"Game\League of Legends.exe", "Riot Games"));
                }
                else if (place.Contains(@"\VALORANT\", StringComparison.OrdinalIgnoreCase))
                {
                    games.Add(new FoundGame("VALORANT", place + @"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe", "Riot Games"));
                }
            }

            return games;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    public static bool IsUsable(string? name) => name is { Length: > 0 and <= 200 } && !name.Any(char.IsControl);

    /// <summary>A real folder, and not a whole drive, which would make everything on it a game.</summary>
    public static bool IsUsablePlace(string? place) => place is { Length: > 3 and < 400 } && !place.Any(char.IsControl) && Path.IsPathFullyQualified(place) && place.Replace('/', '\\').TrimEnd('\\').Length > 3;

    public static string AsFolder(string place) => place.Replace('/', '\\').TrimEnd('\\') + "\\";

    private static bool IsFolderName(string? name) => IsUsable(name) && name is not ("." or "..") && name!.IndexOfAny(['\\', '/', ':', '"']) < 0;

    /// <summary>"key" "value" on one line, which is all that is needed from the files of Steam.</summary>
    private static IEnumerable<KeyValuePair<string, string>> Pairs(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            string[] parts = Quoted(line);
            if (parts.Length == 2)
            {
                yield return new(parts[0], parts[1]);
            }
        }
    }

    private static string[] Quoted(string line)
    {
        var parts = new List<string>();
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] != '"')
            {
                continue;
            }

            var part = new System.Text.StringBuilder();
            for (i++; i < line.Length && line[i] != '"'; i++)
            {
                i += line[i] == '\\' && i + 1 < line.Length ? 1 : 0; // The next character counts as it is.
                part.Append(line[i]);
            }

            parts.Add(part.ToString());
        }

        return [.. parts];
    }
}
