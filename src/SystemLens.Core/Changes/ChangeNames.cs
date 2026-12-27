using System.Text.RegularExpressions;

namespace SystemLens.Core.Changes;

/// <summary>Recognises one app under the different names that Windows, installers and crash reports use for it.</summary>
internal static partial class ChangeNames
{
    /// <summary>Words that many programs share, so on their own they do not say which app is meant.</summary>
    private static readonly HashSet<string> Vague = ["agent", "application", "bootstrapper", "client", "desktop", "engine", "game", "helper", "host", "installer", "launcher", "manager", "microsoft", "player", "runtime", "server", "service", "setup", "studio", "system", "tool", "tools", "uninstall", "update", "updater", "windows"];

    /// <summary>The name without version numbers and notes in brackets, for comparing.</summary>
    public static string AppKey(string name)
    {
        string[] words = Words(Bracketed().Replace(name, " "));
        string[] plain = [.. words.Where(w => !Version().IsMatch(w))];
        return string.Join(' ', plain.Length > 0 ? plain : words);
    }

    /// <summary>
    /// True when the file name of a program is made of whole words from the name of an app, such as PhotoStudio.exe and
    /// "Photo Studio 15". Short and vague names do not count, because a wrong match would point at the wrong app.
    /// </summary>
    public static bool IsProgramOf(string program, string app)
    {
        string file = program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program[..^4] : program;
        string wanted = string.Concat(Words(file));
        if (wanted.Length < 4 || Vague.Contains(wanted))
        {
            return false;
        }

        string[] words = Words(app);
        for (int start = 0; start < words.Length; start++)
        {
            string joined = "";
            for (int end = start; end < words.Length && joined.Length < wanted.Length; end++)
            {
                joined += words[end];
                if (joined == wanted)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string[] Words(string text) => [.. Word().Matches(text).Select(m => m.Value.ToLowerInvariant())];

    // Letters and digits of any language. A dot or plus stays inside, so "7.0.2" and "C++" remain one word.
    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}.+]*")]
    private static partial Regex Word();

    [GeneratedRegex(@"^v?\d+(\.\d+)*$")]
    private static partial Regex Version();

    [GeneratedRegex(@"\([^)]*\)|\[[^\]]*\]")]
    private static partial Regex Bracketed();
}
