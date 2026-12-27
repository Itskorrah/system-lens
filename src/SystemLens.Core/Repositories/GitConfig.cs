using System.Text;

namespace SystemLens.Core.Repositories;

/// <summary>Reads a Git settings file as plain facts. Nothing in it is carried out, and other files it names are not opened.</summary>
internal sealed class GitConfig
{
    private readonly List<(string Section, string Name, string Key, string Value)> _entries = [];

    /// <summary>Other files can hold settings that are missing here.</summary>
    public bool IncludesOtherFiles => _entries.Any(e => e.Section is "include" or "includeif");

    public static GitConfig Parse(params byte[]?[] files)
    {
        var config = new GitConfig();
        foreach (byte[] file in files.OfType<byte[]>())
        {
            config.Add(Encoding.UTF8.GetString(file).TrimStart('\uFEFF'));
        }

        return config;
    }

    /// <summary>The last value wins, as in Git.</summary>
    public string? Value(string section, string key) => _entries.LastOrDefault(e => e.Section == section && e.Name.Length == 0 && e.Key == key).Value;

    public bool IsTrue(string section, string key) => Value(section, key)?.ToUpperInvariant() is "TRUE" or "YES" or "ON" or "1";

    public IEnumerable<string> Keys(string section) => _entries.Where(e => e.Section == section).Select(e => e.Key).Distinct();

    /// <summary>Values by the quoted name of their section, such as the address of each remote.</summary>
    public IEnumerable<(string Name, string Value)> Named(string section, string key) =>
        _entries.Where(e => e.Section == section && e.Name.Length > 0 && e.Key == key).Select(e => (e.Name, e.Value));

    private void Add(string text)
    {
        string section = "";
        string name = "";
        int at = 0;
        while (at < text.Length)
        {
            char c = text[at];
            if (char.IsWhiteSpace(c))
            {
                at++;
            }
            else if (c is '#' or ';')
            {
                at = LineEnd(text, at);
            }
            else if (c == '[')
            {
                at = Header(text, at + 1, out section, out name);
            }
            else
            {
                int start = at;
                while (at < text.Length && (char.IsAsciiLetterOrDigit(text[at]) || text[at] == '-'))
                {
                    at++;
                }

                if (at == start)
                {
                    throw new UnreadableException("Its settings file is damaged.");
                }

                string key = text[start..at].ToLowerInvariant();
                while (at < text.Length && text[at] is ' ' or '\t')
                {
                    at++;
                }

                string value = "true"; // A key on its own means yes.
                if (at < text.Length && text[at] == '=')
                {
                    at = ReadValue(text, at + 1, out value);
                }

                _entries.Add((section, name, key, value));
            }
        }
    }

    private static int Header(string text, int at, out string section, out string name)
    {
        var quoted = new StringBuilder();
        int start = at;
        while (at < text.Length && text[at] is not (']' or '"' or '\n'))
        {
            at++;
        }

        section = text[start..at].Trim().ToLowerInvariant();
        if (at < text.Length && text[at] == '"')
        {
            for (at++; at < text.Length && text[at] is not ('"' or '\n'); at++)
            {
                at += text[at] == '\\' && at + 1 < text.Length ? 1 : 0;
                quoted.Append(text[at]);
            }

            at++;
        }

        name = quoted.ToString();
        if (at >= text.Length || text[at] != ']')
        {
            throw new UnreadableException("Its settings file is damaged.");
        }

        return at + 1;
    }

    private static int ReadValue(string text, int at, out string value)
    {
        var read = new StringBuilder();
        bool isQuoted = false;
        int keep = 0;
        for (; at < text.Length && text[at] != '\n'; at++)
        {
            char c = text[at];
            if (c == '\\' && at + 1 < text.Length)
            {
                at++;
                at += text[at] == '\r' && at + 1 < text.Length ? 1 : 0;
                if (text[at] != '\n')
                {
                    read.Append(text[at] switch { 'n' => '\n', 't' => '\t', 'b' => '\b', var other => other });
                    keep = read.Length;
                }
            }
            else if (c == '"')
            {
                isQuoted = !isQuoted;
                keep = read.Length;
            }
            else if (!isQuoted && c is '#' or ';')
            {
                at = LineEnd(text, at);
                break;
            }
            else if (read.Length > 0 || isQuoted || !char.IsWhiteSpace(c))
            {
                read.Append(c);
                keep = isQuoted || !char.IsWhiteSpace(c) ? read.Length : keep;
            }
        }

        value = read.ToString(0, keep);
        return at;
    }

    private static int LineEnd(string text, int at) => text.IndexOf('\n', at) is >= 0 and var end ? end : text.Length;
}
