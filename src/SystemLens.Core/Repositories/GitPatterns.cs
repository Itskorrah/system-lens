using System.Text;

namespace SystemLens.Core.Repositories;

/// <summary>One line of a .gitignore or .gitattributes file, matched by the rules on Git's gitignore page.</summary>
internal sealed class GitPattern
{
    /// <summary>Matching calls itself for each star, so a hostile line must not decide how deep that goes.</summary>
    private const int LongestPattern = 1000;

    /// <summary>More tries than any sensible pattern needs for one name.</summary>
    private const int MostTries = 200_000;
    private readonly string _text;
    private readonly bool _isAnchored;
    private readonly bool _isPlain;
    private readonly bool _isEnding;
    private readonly StringComparison _comparison;

    private GitPattern(string text, bool isNegated, bool isFolderOnly, bool isAnchored, bool ignoreCase)
    {
        _text = text;
        IsNegated = isNegated;
        IsFolderOnly = isFolderOnly;
        _isAnchored = isAnchored;
        _comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _isPlain = text.AsSpan().IndexOfAny("*?[\\") < 0;
        _isEnding = !isAnchored && text.Length > 1 && text[0] == '*' && text.AsSpan(1).IndexOfAny("*?[\\") < 0;
    }

    public bool IsNegated { get; }
    public bool IsFolderOnly { get; }

    public static IEnumerable<GitPattern> ParseIgnore(string text, bool ignoreCase) =>
        text.TrimStart('\uFEFF').Split('\n').Select(l => Parse(l, ignoreCase)).OfType<GitPattern>();

    public static GitPattern? Parse(string line, bool ignoreCase)
    {
        line = TrimEnd(line.EndsWith('\r') ? line[..^1] : line);
        if (line.Length == 0 || line[0] == '#')
        {
            return null;
        }

        bool isNegated = line[0] == '!';
        line = isNegated ? line[1..] : line;
        bool isFolderOnly = line.EndsWith('/');
        line = isFolderOnly ? line[..^1] : line;
        bool isAnchored = line.Contains('/', StringComparison.Ordinal);
        line = line.StartsWith('/') ? line[1..] : line;
        return line.Length is 0 or > LongestPattern ? null : new GitPattern(line, isNegated, isFolderOnly, isAnchored, ignoreCase);
    }

    /// <param name="path">Relative to the folder of the file that holds the pattern, with forward slashes.</param>
    public bool Matches(string path, bool isFolder)
    {
        if (IsFolderOnly && !isFolder)
        {
            return false;
        }

        ReadOnlySpan<char> subject = _isAnchored ? path : path.AsSpan(path.LastIndexOf('/') + 1);
        return _isPlain ? subject.Equals(_text, _comparison)
            : _isEnding ? subject.EndsWith(_text.AsSpan(1), _comparison)
            : Wild(_text, subject, _comparison == StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Spaces at the end do not count, unless a backslash stands before them.</summary>
    private static string TrimEnd(string line)
    {
        int end = line.Length;
        while (end > 0 && line[end - 1] == ' ' && !(end > 1 && line[end - 2] == '\\'))
        {
            end--;
        }

        return line[..end];
    }

    /// <summary>Remembers which pairs of positions failed, so that a pattern full of stars cannot take forever.</summary>
    private static bool Wild(string pattern, ReadOnlySpan<char> text, bool ignoreCase) =>
        Wild(pattern, 0, text, 0, ignoreCase, new HashSet<(int, int)>());

    private static bool Wild(string pattern, int p, ReadOnlySpan<char> text, int t, bool ignoreCase, HashSet<(int, int)> failed)
    {
        for (; p < pattern.Length; p++, t++)
        {
            char c = pattern[p];
            if (c == '*')
            {
                return Star(pattern, p, text, t, ignoreCase, failed);
            }

            if (t >= text.Length)
            {
                return false;
            }

            if (c == '?')
            {
                if (text[t] == '/')
                {
                    return false;
                }
            }
            else if (c == '[')
            {
                int close = Set(pattern, p, text[t], ignoreCase, out bool isIn);
                if (close < 0 || !isIn || text[t] == '/')
                {
                    return false;
                }

                p = close;
            }
            else
            {
                if (c == '\\' && ++p >= pattern.Length)
                {
                    return false;
                }

                if (!Same(pattern[p], text[t], ignoreCase))
                {
                    return false;
                }
            }
        }

        return t == text.Length;
    }

    private static bool Star(string pattern, int p, ReadOnlySpan<char> text, int t, bool ignoreCase, HashSet<(int, int)> failed)
    {
        if (!failed.Add((p, t)))
        {
            return false; // A success would have ended the search.
        }

        if (failed.Count > MostTries)
        {
            throw new UnreadableException("Its list of files to ignore is too complicated.");
        }

        int after = p;
        while (after < pattern.Length && pattern[after] == '*')
        {
            after++;
        }

        // Two stars cross folders only when they stand alone between slashes.
        bool isDeep = after - p > 1 && (p == 0 || pattern[p - 1] == '/') && (after == pattern.Length || pattern[after] == '/');
        if (after == pattern.Length)
        {
            return isDeep || text[t..].IndexOf('/') < 0;
        }

        if (isDeep && Wild(pattern, after + 1, text, t, ignoreCase, failed))
        {
            return true;
        }

        for (int i = t; i <= text.Length; i++)
        {
            if (Wild(pattern, after, text, i, ignoreCase, failed))
            {
                return true;
            }

            if (i < text.Length && text[i] == '/' && !isDeep)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>Returns where the set ends, or -1 when it never does.</summary>
    private static int Set(string pattern, int open, char subject, bool ignoreCase, out bool isIn)
    {
        isIn = false;
        int at = open + 1;
        bool isNegated = at < pattern.Length && pattern[at] is '!' or '^';
        at += isNegated ? 1 : 0;
        for (bool isFirst = true; at < pattern.Length; at++, isFirst = false)
        {
            char low = pattern[at];
            if (low == ']' && !isFirst)
            {
                isIn ^= isNegated;
                return at;
            }

            if (low == '[' && at + 1 < pattern.Length && pattern[at + 1] == ':' && pattern.IndexOf(":]", at + 2, StringComparison.Ordinal) is > 0 and var end)
            {
                isIn |= IsKind(pattern[(at + 2)..end], subject, ignoreCase);
                at = end + 1;
                continue;
            }

            if (low == '\\' && at + 1 < pattern.Length)
            {
                low = pattern[++at];
            }

            char high = low;
            if (at + 2 < pattern.Length && pattern[at + 1] == '-' && pattern[at + 2] != ']')
            {
                at += 2;
                high = pattern[at];
                if (high == '\\' && at + 1 < pattern.Length)
                {
                    high = pattern[++at];
                }
            }

            isIn |= (subject >= low && subject <= high)
                || (ignoreCase && ((char.ToLowerInvariant(subject) >= low && char.ToLowerInvariant(subject) <= high) || (char.ToUpperInvariant(subject) >= low && char.ToUpperInvariant(subject) <= high)));
        }

        return -1;
    }

    private static bool IsKind(string kind, char c, bool ignoreCase) => kind switch
    {
        "alnum" => char.IsAsciiLetterOrDigit(c),
        "alpha" => char.IsAsciiLetter(c),
        "blank" => c is ' ' or '\t',
        "cntrl" => c is < ' ' or '\x7F',
        "digit" => char.IsAsciiDigit(c),
        "graph" => c is > ' ' and < '\x7F',
        "lower" => char.IsAsciiLetterLower(c) || (ignoreCase && char.IsAsciiLetter(c)),
        "print" => c is >= ' ' and < '\x7F',
        "punct" => char.IsAscii(c) && (char.IsPunctuation(c) || char.IsSymbol(c)),
        "space" => c is ' ' or (>= '\t' and <= '\r'),
        "upper" => char.IsAsciiLetterUpper(c) || (ignoreCase && char.IsAsciiLetter(c)),
        "xdigit" => char.IsAsciiHexDigit(c),
        _ => false,
    };

    private static bool Same(char a, char b, bool ignoreCase) => a == b || (ignoreCase && char.ToUpperInvariant(a) == char.ToUpperInvariant(b));
}

/// <summary>The ignore rules that apply in one folder, with those of the folders above it. The nearest file and its last line win.</summary>
internal sealed record IgnoreRules(IgnoreRules? Above, string Folder, IReadOnlyList<GitPattern> Patterns)
{
    /// <param name="path">Relative to the repository, with forward slashes.</param>
    public bool Ignores(string path, bool isFolder, CancellationToken cancellation)
    {
        for (IgnoreRules? rules = this; rules is not null; rules = rules.Above)
        {
            string within = path[rules.Folder.Length..];
            for (int i = rules.Patterns.Count - 1; i >= 0; i--)
            {
                cancellation.ThrowIfCancellationRequested();
                if (rules.Patterns[i].Matches(within, isFolder))
                {
                    return !rules.Patterns[i].IsNegated;
                }
            }
        }

        return false;
    }

    /// <param name="folder">Empty for the repository itself, otherwise ending in a slash.</param>
    public static IgnoreRules Add(IgnoreRules? above, string folder, byte[]? file, bool ignoreCase) =>
        file is null && above is not null ? above : new IgnoreRules(above, folder, file is null ? [] : [.. GitPattern.ParseIgnore(Encoding.UTF8.GetString(file), ignoreCase)]);
}

/// <summary>Finds files whose content Git changes on its way in, with a program, a keyword or another text encoding. Only Git can say whether those changed.</summary>
internal sealed class ConversionRules(bool ignoreCase)
{
    private static readonly string[] Converting = ["filter", "ident", "working-tree-encoding"];
    private readonly List<(string Folder, GitPattern Pattern, string[] Attributes)> _lines = [];
    private readonly HashSet<string> _macros = [];

    /// <summary>Later files win, so add the ones closest to the repository's root first.</summary>
    public void Add(string folder, byte[]? file)
    {
        foreach (string line in file is null ? [] : Encoding.UTF8.GetString(file).TrimStart('\uFEFF').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int end = line[0] == '"' ? line.IndexOf('"', 1) + 1 : line.AsSpan().IndexOfAny(' ', '\t');
            if (end <= 0 || line[0] is '#' or '!')
            {
                continue;
            }

            string[] attributes = line[end..].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (line.StartsWith("[attr]", StringComparison.Ordinal))
            {
                if (attributes.Any(IsConversion))
                {
                    _macros.Add(line[6..end]);
                }
            }
            else if (GitPattern.Parse(line[..end].Trim('"'), ignoreCase) is { IsFolderOnly: false } pattern)
            {
                _lines.Add((folder, pattern, attributes));
            }
        }
    }

    public bool Converts(string path, CancellationToken cancellation)
    {
        var set = new HashSet<string>();
        foreach ((string folder, GitPattern pattern, string[] attributes) in _lines)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !pattern.Matches(path[folder.Length..], isFolder: false))
            {
                continue;
            }

            foreach (string attribute in attributes)
            {
                string name = attribute.TrimStart('-', '!').Split('=')[0];
                if (IsConversion(attribute) || _macros.Contains(attribute))
                {
                    set.Add(name);
                }
                else if (attribute[0] is '-' or '!')
                {
                    set.Remove(name);
                }
            }
        }

        return set.Count > 0;
    }

    private static bool IsConversion(string attribute) => attribute[0] is not ('-' or '!') && Converting.Contains(attribute.Split('=')[0]);
}
