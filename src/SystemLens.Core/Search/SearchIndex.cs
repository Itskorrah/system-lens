using System.Globalization;
using System.Text;

namespace SystemLens.Core.Search;

/// <summary>
/// Finds things by their name, by everyday words for them, and in spite of small typing mistakes. Everything is held in
/// memory, and each different word is compared only once for a search.
/// </summary>
public sealed class SearchIndex<T>
{
    // Where a word was found counts first, and how well it fits second.
    private const double InTitle = 100;
    private const double InWords = 70;
    private const double InAbout = 25;
    private const int LongestQuery = 200;

    /// <summary>Words that say nothing about what is wanted. They are left out while another word remains.</summary>
    private static readonly HashSet<string> Fillers = [.. "a an the to of in on my i is it do does how what why can for and with from me this that you your where when are be which turn set change make get see show find want at im off so use using uses".Split(' ')];

    private readonly List<Entry> _entries = [];

    private sealed record Entry(T Item, string Title, (string Word, double Place)[] Words, double Weight);

    public int Count => _entries.Count;

    /// <param name="words">What people may call it.</param>
    /// <param name="about">A longer text. A word in it counts little, and it is not searched for typing mistakes.</param>
    /// <param name="weight">Above 1 for what should come first when two fit equally well.</param>
    public void Add(T item, string title, string words = "", string about = "", double weight = 1)
    {
        string[] inTitle = Split(title);
        var all = new Dictionary<string, double>();
        foreach ((string word, double place) in inTitle.Select(w => (w, InTitle)).Append((string.Concat(inTitle), InTitle * 0.9)).Concat(Split(words).Select(w => (w, InWords))).Concat(Split(about).Select(w => (w, InAbout))))
        {
            if (word.Length > 0)
            {
                all.TryAdd(word, place); // The best place comes first.
            }
        }

        _entries.Add(new Entry(item, string.Join(' ', inTitle), [.. all.Select(a => (a.Key, a.Value))], weight));
    }

    /// <summary>The best first. Without a word to look for, everything in the order in which it was added.</summary>
    /// <param name="also">Searched together with this one, so that a half match there never stands beside a full match here.</param>
    public IReadOnlyList<T> Find(string query, SearchIndex<T>? also = null)
    {
        string[] typed = Split(query.Length > LongestQuery ? query[..LongestQuery] : query);
        if (typed.Length == 0)
        {
            return [.. _entries.Select(e => e.Item)];
        }

        string[] wanted = [.. typed.Where(w => !Fillers.Contains(w)).Distinct()];
        wanted = wanted.Length == 0 ? [.. typed.Distinct()] : wanted;
        string whole = string.Join(' ', typed);
        string start = string.Join(' ', wanted);
        var known = wanted.Select(_ => new Dictionary<string, (double Exact, double? Loose)>()).ToArray();
        var found = new List<(T Item, double Score, int Hits)>();
        foreach (Entry entry in also is null ? _entries : _entries.Concat(also._entries))
        {
            double score = 0;
            int hits = 0;
            for (int i = 0; i < wanted.Length; i++)
            {
                double best = 0;
                foreach ((string word, double place) in entry.Words)
                {
                    if (!known[i].TryGetValue(word, out (double Exact, double? Loose) fit))
                    {
                        known[i][word] = fit = (Fit(wanted[i], word), null);
                    }

                    // Mistakes are forgiven only in names. The same word may have been in a description before.
                    if (fit is (0, null) && place > InAbout)
                    {
                        known[i][word] = fit = (0, Mistyped(wanted[i], word));
                    }

                    best = Math.Max(best, place * (place > InAbout ? Math.Max(fit.Exact, fit.Loose ?? 0) : fit.Exact));
                }

                score += best;
                hits += best > 0 ? 1 : 0;
            }

            if (hits > 0)
            {
                score = (score / wanted.Length) + (entry.Title == whole ? 60 : entry.Title.StartsWith(start, StringComparison.Ordinal) ? 25 : 0) - (entry.Title.Length * 0.05); // A shorter name fits better.
                found.Add((entry.Item, score * entry.Weight, hits));
            }
        }

        // Every word has to fit. Only when nothing has them all, what fits at least half of them is better than nothing.
        int most = found.Count == 0 ? 0 : found.Max(f => f.Hits);
        return most * 2 < wanted.Length ? [] : [.. found.Where(f => f.Hits == most).OrderByDescending(f => f.Score).Select(f => f.Item)];
    }

    /// <summary>Lower case letters and digits without accents. "Wi-Fi" and "Windows’" become one word each.</summary>
    internal static string[] Split(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (char c in text.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                word.Append(char.ToLowerInvariant(c));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not ('-' or '\'' or '’') && word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }

        if (word.Length > 0)
        {
            words.Add(word.ToString());
        }

        return [.. words];
    }

    /// <summary>1 for the same word, less for the beginning, an ending more or a part of it, and 0 when it does not fit.</summary>
    private static double Fit(string typed, string word) =>
        word == typed ? 1
        : word.StartsWith(typed, StringComparison.Ordinal) ? 0.8
        : word.Length >= 4 && typed.StartsWith(word, StringComparison.Ordinal) && typed[word.Length..] is "s" or "es" or "d" or "ed" or "ing" ? 0.7
        : typed.Length >= 4 && word.Contains(typed, StringComparison.Ordinal) ? 0.45
        : 0;

    /// <summary>One wrong, missing, extra or swapped letter in a word of four or more, and two from seven on.</summary>
    private static double Mistyped(string typed, string word)
    {
        int allowed = typed.Length < 4 ? 0 : typed.Length < 7 ? 1 : 2;
        if (allowed == 0 || word.Length < typed.Length - allowed)
        {
            return 0;
        }

        // While someone is still typing, the beginning of a longer word is enough. For short words that fits too much.
        bool mayBeBeginning = typed.Length >= 5;
        if (!mayBeBeginning && word.Length > typed.Length + allowed)
        {
            return 0;
        }

        int mistakes = Distance(typed, word, mayBeBeginning);
        return mistakes > allowed ? 0 : 0.5 - (0.1 * mistakes);
    }

    /// <summary>How many letters are wrong, missing, extra or swapped with their neighbour.</summary>
    /// <param name="beginning">The end of the second word may be left out.</param>
    internal static int Distance(string a, string b, bool beginning = false)
    {
        int[] before = new int[b.Length + 1];
        int[] last = new int[b.Length + 1];
        int[] row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            last[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                row[j] = Math.Min(Math.Min(last[j], row[j - 1]) + 1, last[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    row[j] = Math.Min(row[j], before[j - 2] + 1);
                }
            }

            (before, last, row) = (last, row, before);
        }

        return beginning ? last.Min() : last[b.Length];
    }
}
