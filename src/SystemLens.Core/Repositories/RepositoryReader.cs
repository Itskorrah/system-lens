using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Repositories;

/// <summary>
/// Reads what a Git repository holds, straight from its files. It never starts Git or any other program, never writes,
/// and never contacts a server. See docs/adr/0006.
/// </summary>
/// <param name="profile">The user's own folder, for the list of files that Git ignores everywhere. Null to leave that out.</param>
/// <param name="limit">How long one repository may take.</param>
public sealed class RepositoryReader(IDirectoryReader directories, IFileContent content, string? profile = null, TimeSpan? limit = null) : IRepositoryReader
{
    // Extensions that do not change how the files read here are stored. Anything else could, so it makes the repository unknown.
    private static readonly HashSet<string> Harmless = ["noop", "noop-v1", "objectformat", "partialclone", "preciousobjects", "relativeworktrees", "submodulepathconfig", "worktreeconfig"];

    private readonly Lazy<byte[]?> _ignoredEverywhere = new(() => ReadIgnoredEverywhere(directories, content, profile));

    public RepositoryState Read(string folder, CancellationToken cancellation)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        work.CancelAfter(limit ?? TimeSpan.FromSeconds(60));
        folder = Path.TrimEndingDirectorySeparator(folder);
        Layout layout;
        try
        {
            layout = Open(new PlainFiles(directories, content, folder, work.Token), folder);
        }
        catch (Exception ex) when (IsProblem(ex, cancellation))
        {
            return RepositoryState.Unknown(folder, Reason(ex));
        }

        using var objects = new GitObjects(layout.Files, Path.Combine(layout.Shared, "objects"), layout.HashBytes);
        var state = new RepositoryState(folder) { KeptIn = layout.IsExtraFolder ? MainFolder(layout.Shared) : null, Remotes = Remotes(layout.Config) };

        T Try<T>(Func<T> read, Func<string, T> unknown)
        {
            try
            {
                return read();
            }
            catch (Exception ex) when (IsProblem(ex, cancellation))
            {
                return unknown(Reason(ex));
            }
        }

        state = Try(() => Changes(layout, objects, state), reason => state with { Uncommitted = new(null, reason) });
        state = Try(() => Commits(layout, objects, state), reason => state with { Unpushed = new(null, reason) });
        return state with
        {
            Stashes = layout.IsExtraFolder ? new(0) : Try(() => Stashes(layout), reason => new(null, reason)),
            LastContact = Try(() => LastContact(layout), _ => null),
        };
    }

    /// <summary>What the user cancelled is not a fact about the repository, so only that goes further up.</summary>
    private static bool IsProblem(Exception ex, CancellationToken cancellation) =>
        ex is not (OutOfMemoryException or StackOverflowException) && !(ex is OperationCanceledException && cancellation.IsCancellationRequested);

    private static string Reason(Exception ex) => ex switch
    {
        UnreadableException => ex.Message,
        OperationCanceledException => "Reading it took too long.",
        _ => GitObjects.Damaged().Message, // Malformed data shows up as many kinds of error.
    };

    /// <summary>Where the parts of a repository are. An extra working folder has its own list of files and shares the rest.</summary>
    private sealed record Layout(PlainFiles Files, string Folder, string Git, string Shared, GitConfig Config, int HashBytes)
    {
        public bool IsExtraFolder => !Git.Equals(Shared, StringComparison.OrdinalIgnoreCase);
        public bool IgnoresCase => Config.IsTrue("core", "ignorecase");
        public GitReferences References { get; } = new(Files, Shared, HashBytes);
    }

    private static Layout Open(PlainFiles files, string folder)
    {
        string git = Path.Combine(folder, ".git");
        if (files.Entry(git) is not { } entry)
        {
            throw new UnreadableException("It is no longer there. Scan again to update the list.");
        }

        if (!entry.IsDirectory)
        {
            string text = Encoding.UTF8.GetString(files.ReadAll(git, 1 << 16)!).Trim();
            git = text.StartsWith("gitdir:", StringComparison.Ordinal) ? PlainFiles.Resolve(folder, text[7..]) : throw GitObjects.Damaged();
            if (files.List(git) is null)
            {
                throw new UnreadableException("It belongs to another repository that is not where it used to be.");
            }
        }

        string shared = files.ReadAll(Path.Combine(git, "commondir"), 1 << 16) is { } common ? PlainFiles.Resolve(git, Encoding.UTF8.GetString(common)) : git;
        byte[] main = files.ReadAll(Path.Combine(shared, "config"), 4 << 20) ?? throw GitObjects.Damaged();
        var config = GitConfig.Parse(main);
        if (config.IsTrue("extensions", "worktreeconfig"))
        {
            config = GitConfig.Parse(main, files.ReadAll(Path.Combine(git, "config.worktree"), 4 << 20));
        }

        if (config.Value("extensions", "refstorage") is { } storage && !storage.Equals("files", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnreadableException("It keeps its branches in a newer form of Git's storage that SystemLens does not read yet.");
        }

        string hash = config.Value("extensions", "objectformat")?.ToLowerInvariant() ?? "sha1";
        if (config.Value("core", "repositoryformatversion") is not (null or "0" or "1") || hash is not ("sha1" or "sha256") || config.Keys("extensions").Any(k => !Harmless.Contains(k) && k != "refstorage"))
        {
            throw new UnreadableException("It uses a newer form of Git's storage that SystemLens does not read yet.");
        }

        return new Layout(files, folder, git, shared, config, hash == "sha1" ? 20 : 32);
    }

    private static string MainFolder(string shared) => Path.GetFileName(shared).Equals(".git", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(shared)! : shared;

    private static RepositoryState Commits(Layout layout, GitObjects objects, RepositoryState state)
    {
        IReadOnlyDictionary<string, ObjectId> remote = layout.References.Below("refs/remotes");
        (string? checkedOut, ObjectId? head) = layout.References.Head(layout.Git);

        // The branches of an extra working folder are counted with the main one, so only work that is on no branch is left.
        IReadOnlyDictionary<string, ObjectId> branches = layout.References.Below("refs/heads");
        var known = new HashSet<ObjectId>(remote.Values);
        var local = new Dictionary<string, ObjectId>();
        foreach ((string name, ObjectId id) in branches)
        {
            if (layout.IsExtraFolder)
            {
                known.Add(id);
            }
            else
            {
                local[name["refs/heads/".Length..]] = id;
            }
        }

        if (checkedOut is null && head is { } loose)
        {
            local[""] = loose;
        }

        var cutOff = new HashSet<ObjectId>();
        foreach (string line in Encoding.UTF8.GetString(layout.Files.ReadAll(Path.Combine(layout.Shared, "shallow"), 16 << 20) ?? []).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            cutOff.Add(ObjectId.Parse(line, layout.HashBytes) ?? throw GitObjects.Damaged());
        }

        (IReadOnlySet<ObjectId> only, bool isCut) = new GitHistory(objects, cutOff).OnlyIn(local.Values, known, layout.Files.Cancellation);
        const string tooLong = "Its history is too long to count in full.";
        return state with
        {
            KnowsServer = remote.Count > 0,
            Unpushed = !isCut ? new(only.Count) : known.Count == 0 ? new(only.Count, tooLong) : new(null, tooLong),
            UnpushedBranches = [.. local.Where(b => only.Contains(b.Value)).Select(b => Shown(b.Key)).Order(StringComparer.CurrentCultureIgnoreCase)],
        };
    }

    private static Tally Stashes(Layout layout)
    {
        if (layout.References.Find("refs/stash") is null)
        {
            return new(0);
        }

        // Each line of the log is one stash. The reference itself names only the newest.
        byte[] log = layout.Files.ReadAll(Path.Combine(layout.Shared, "logs", "refs", "stash"), 16 << 20) ?? [];
        return new(Math.Max(1, log.Count(b => b == '\n')));
    }

    /// <summary>Git notes a fetch in FETCH_HEAD, and a fetch or push that changed something in the remote-tracking branches and their logs.</summary>
    private static DateTimeOffset? LastContact(Layout layout)
    {
        long newest = layout.Files.Entry(Path.Combine(layout.Shared, "FETCH_HEAD")) is { LogicalBytes: > 0 } fetch ? fetch.LastWriteUtcTicks : 0;
        var folders = new Stack<string>([Path.Combine(layout.Shared, "refs", "remotes"), Path.Combine(layout.Shared, "logs", "refs", "remotes")]);
        while (folders.TryPop(out string? folder))
        {
            foreach (RawEntry entry in layout.Files.List(folder)?.Values ?? [])
            {
                if (entry.IsDirectory && !entry.IsLink)
                {
                    folders.Push(Path.Combine(folder, entry.Name));
                }
                else if (!entry.IsDirectory)
                {
                    newest = Math.Max(newest, entry.LastWriteUtcTicks);
                }
            }
        }

        return newest == 0 ? null : new DateTimeOffset(newest, TimeSpan.Zero);
    }

    private static List<RepositoryRemote>? Remotes(GitConfig config)
    {
        List<RepositoryRemote> found = [.. config.Named("remote", "url").DistinctBy(r => r.Name).Select(r => Remote(r.Name, r.Value))];
        return found.Count == 0 && config.IncludesOtherFiles ? null : found;
    }

    private static RepositoryRemote Remote(string name, string address)
    {
        name = Shown(name);
        int scheme = address.IndexOf("://", StringComparison.Ordinal);
        int colon = address.IndexOf(':', StringComparison.Ordinal);
        if (scheme > 0 && !address.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            // Everything before an @ can be a name and password.
            string host = address[(scheme + 3)..].Split('/', '\\', '?', '#')[0];
            return new(name, Server(host[(host.LastIndexOf('@') + 1)..]), null);
        }

        if (scheme < 0 && colon > 1 && address.AsSpan(0, colon).IndexOfAny('/', '\\') < 0)
        {
            return new(name, Server(address[(address.LastIndexOf('@', colon) + 1)..colon]), null);
        }

        string path = (scheme > 0 ? address[(scheme + 3)..] : address).Replace('/', '\\');
        if (scheme > 0 && path.Length > 0 && path[0] != '\\' && path.IndexOf(':', StringComparison.Ordinal) != 1)
        {
            path = @"\\" + path; // file://server/folder
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return new(name, Server(path[2..].Split('\\')[0]), null);
        }

        path = path.TrimStart('\\');
        return path.Length > 1 && path[1] == ':' && char.IsAsciiLetter(path[0])
            ? new(name, $"Folder on {char.ToUpperInvariant(path[0])}:", char.ToUpperInvariant(path[0]) + ":")
            : new(name, "Folder on this PC", "");
    }

    private static string Server(string host) => Shown(host) is { Length: > 0 } shown ? shown : "Unknown server";

    /// <summary>Names come from the repository, so characters that could disguise the text around them are taken out.</summary>
    private static string Shown(string name)
    {
        string plain = string.Concat(name.EnumerateRunes().Where(r => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)));
        return plain.Length > 80 ? plain[..80] + "…" : plain;
    }

    private RepositoryState Changes(Layout layout, GitObjects objects, RepositoryState state)
    {
        if (layout.Config.IsTrue("core", "bare"))
        {
            throw new UnreadableException("It is set up without files to work on.");
        }

        if (layout.Config.Value("core", "worktree") is { } elsewhere && !PlainFiles.Resolve(layout.Git, elsewhere).Equals(layout.Folder, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnreadableException("Its settings say that its files are in another folder.");
        }

        string indexPath = Path.Combine(layout.Git, "index");
        List<IndexEntry> entries = layout.Files.ReadAll(indexPath, 512 << 20) is { } index ? GitIndex.Parse(index, layout.HashBytes) : [];
        long indexWritten = layout.Files.Entry(indexPath)?.LastWriteUtcTicks ?? 0;
        var changed = new HashSet<string>();
        ObjectId? head = layout.References.Head(layout.Git).Commit;
        CompareWithCommit(objects, head is { } id ? objects.Commit(id).Tree : null, entries, changed, layout.Files.Cancellation);

        var working = new WorkingFolder(directories, content, layout.Files, layout.Folder, layout.HashBytes, layout.IgnoresCase);
        IgnoreRules rules = IgnoreRules.Add(null, "", _ignoredEverywhere.Value, layout.IgnoresCase);
        rules = IgnoreRules.Add(rules, "", layout.Files.ReadAll(Path.Combine(layout.Shared, "info", "exclude"), 4 << 20), layout.IgnoresCase);
        working.Compare(entries, indexWritten, rules, () => layout.Files.ReadAll(Path.Combine(layout.Shared, "info", "attributes"), 4 << 20), changed);
        return state with
        {
            Uncommitted = new(changed.Count + working.NewFiles, working.Problem),
            NewFiles = working.NewFiles,
        };
    }

    /// <summary>Adds the paths that are staged: the list of files says something else than the last commit.</summary>
    private static void CompareWithCommit(GitObjects objects, ObjectId? tree, List<IndexEntry> entries, HashSet<string> changed, CancellationToken cancellation)
    {
        const int most = 5_000_000;
        var listed = new Dictionary<string, IndexEntry>(entries.Count);
        foreach (IndexEntry entry in entries)
        {
            if (entry.IsConflict)
            {
                changed.Add(entry.Path);
            }
            else
            {
                listed[entry.Path] = entry;
            }
        }

        var budget = new TextBudget();
        var folders = new Stack<(string Path, ObjectId Id)>();
        if (tree is { } root)
        {
            folders.Push(("", root));
        }

        for (int seen = 0; folders.TryPop(out (string Path, ObjectId Id) folder);)
        {
            cancellation.ThrowIfCancellationRequested();
            foreach ((string name, uint mode, ObjectId id) in objects.Tree(folder.Id))
            {
                string path = folder.Path + name;
                budget.Spend(path.Length);
                if (++seen > most || path.Length > 32_000)
                {
                    throw new UnreadableException("It holds too many files to compare.");
                }

                if ((mode & 0xF000) == 0x4000)
                {
                    folders.Push((path + "/", id));
                }
                else if (!listed.Remove(path, out IndexEntry entry) || entry.Id != id || Kind(entry.Mode) != Kind(mode))
                {
                    changed.Add(path);
                }
            }
        }

        changed.UnionWith(listed.Keys);

        // Of the permissions, Git only follows whether a file can be run.
        static uint Kind(uint mode) => (mode & 0xF000) | ((mode & 0xF000) == 0x8000 ? mode & 0x40 : 0);
    }

    /// <summary>The user's own list of names to ignore in every repository. Without it more files count as new, never fewer.</summary>
    private static byte[]? ReadIgnoredEverywhere(IDirectoryReader directories, IFileContent content, string? profile)
    {
        if (profile is null)
        {
            return null;
        }

        try
        {
            var files = new PlainFiles(directories, content, profile, CancellationToken.None);
            string? chosen = GitConfig.Parse(files.ReadAll(Path.Combine(profile, ".gitconfig"), 4 << 20)).Value("core", "excludesfile");
            string path = chosen is null ? Path.Combine(profile, ".config", "git", "ignore")
                : PlainFiles.Resolve(profile, chosen.StartsWith("~/", StringComparison.Ordinal) ? chosen[2..] : chosen);
            return files.ReadAll(path, 4 << 20);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            return null;
        }
    }

    /// <summary>What HEAD of a repository inside another one stands for, to see whether it moved on.</summary>
    internal static ObjectId? InnerHead(PlainFiles files, string folder)
    {
        Layout inner = Open(files, folder);
        return inner.References.Head(inner.Git).Commit;
    }
}
