using System.Globalization;
using SystemLens.Core.Formatting;

namespace SystemLens.Core.Repositories;

/// <summary>Says in plain words what a repository holds that may exist nowhere else. It never calls one safe.</summary>
public static class RepositoryText
{
    public static string Uncommitted(RepositoryState state) => Cell(state.Uncommitted, "file", "files");

    public static string Unpushed(RepositoryState state) =>
        state is { WasNeverPushed: true, KeptIn: null, Unpushed: { HasSome: true, IsAtLeast: false } } ? "All " + Format.Plural(state.Unpushed.Count!.Value, "commit", "commits") : Cell(state.Unpushed, "commit", "commits");

    public static string Stashes(RepositoryState state) => state.KeptIn is null ? Cell(state.Stashes, "stash", "stashes") : "";

    public static string Remote(RepositoryState state) => state.Remotes switch
    {
        null => "Unknown",
        [] => "None",
        [var one] => one.Host,
        [var one, ..] => one.Host + " and " + Format.Count(state.Remotes.Count - 1) + " more",
    };

    /// <summary>One line for each thing that would go with the folder or the drive, then what could not be read, then what the answer rests on.</summary>
    public static IReadOnlyList<string> Explain(RepositoryState state)
    {
        var lines = new List<string>();
        List<string> lost = [.. Lost(state)];
        if (lost.Count > 0)
        {
            lines.Add("If this folder or its drive were gone, you would lose " + Join(lost) + ".");
        }

        string[] problems = [.. new[] { state.Uncommitted.Problem, state.Unpushed.Problem, state.Stashes.Problem }.OfType<string>().Distinct()];
        if (problems.Length > 0)
        {
            lines.Add((lost.Count > 0 ? "There may be more. " : "SystemLens cannot tell what is only here. ") + string.Join(" ", problems));
        }
        else if (lost.Count == 0)
        {
            lines.Add(state is { WasNeverPushed: true, KeptIn: null } ? "Nothing has been committed here yet, and no files are waiting." : "Nothing was found that is only here, apart from files that Git ignores.");
        }

        if (state.KeptIn is { } main)
        {
            lines.Add($"This is an extra working folder of {main}. Its branches and stashes are kept and counted there.");
        }

        lines.Add(Basis(state));
        return lines;
    }

    private static IEnumerable<string> Lost(RepositoryState state)
    {
        if (state.Uncommitted is { HasSome: true, Count: { } files })
        {
            string few = state.NewFiles == 0 ? "" : state.NewFiles == files ? (files == 1 ? ", which is new" : ", all of them new") : $", {Format.Count(state.NewFiles)} of them new";
            yield return Format.Plural(files, "file", "files") + " with changes that are not committed" + few;
        }

        if (state.Unpushed is { HasSome: true, Count: { } commits })
        {
            string where = state.UnpushedBranches.Where(b => b.Length > 0).ToList() switch
            {
                [] when state.UnpushedBranches.Count > 0 => " on no branch",
                [var one] => " on " + one,
                { Count: > 1 } many => " on " + Format.Count(many.Count) + " branches (" + string.Join(", ", many.Take(3)) + (many.Count > 3 ? " and more" : "") + ")",
                _ => "",
            };
            bool isAll = state is { WasNeverPushed: true, KeptIn: null };
            yield return (isAll ? "the whole history of " : "") + Format.Plural(commits, "commit", "commits") + where + (isAll ? "" : commits == 1 ? " that is not pushed" : " that are not pushed");
        }

        if (state.Stashes is { HasSome: true, Count: { } stashes })
        {
            yield return Format.Plural(stashes, "stash", "stashes") + ", which Git never pushes";
        }
    }

    private static string Basis(RepositoryState state)
    {
        if (state.Remotes is null)
        {
            return "Whether it has a remote is unknown.";
        }

        if (state.HasNoRemote)
        {
            return "It has no remote, so Git keeps no copy anywhere else. SystemLens does not know about backups you make in other ways.";
        }

        string? sameDrive = state.Remotes.Select(r => r.Drive).FirstOrDefault(d => d is not null && (d.Length == 0 || state.Folder.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
        string local = state.Remotes.All(r => r.Drive is not null)
            ? sameDrive is { Length: > 0 } ? " Its remote is a folder on the same drive, so losing the drive would take both." : " Its remote is a folder on this PC, not another computer."
            : "";
        string compared = !state.KnowsServer ? "Git has no record of what the remote holds, so every commit counts as not pushed."
            : state.LastContact is { } at ? $"Pushed and not pushed are compared with what Git last heard from the remote, on {at.LocalDateTime.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}. SystemLens does not contact it."
            : "Pushed and not pushed are compared with what Git last heard from the remote, at a time it did not note. SystemLens does not contact it.";
        return compared + local;
    }

    private static string Cell(Tally tally, string one, string many) =>
        tally.IsUnknown ? "Unknown" : tally.IsNone ? "None" : (tally.IsAtLeast ? "At least " : "") + Format.Plural(tally.Count!.Value, one, many);

    private static string Join(List<string> parts) => parts.Count == 1 ? parts[0] : string.Join("; ", parts[..^1]) + "; and " + parts[^1];
}
