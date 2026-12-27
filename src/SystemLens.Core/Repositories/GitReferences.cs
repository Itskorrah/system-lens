using System.Text;

namespace SystemLens.Core.Repositories;

/// <summary>Branches and what they point to, from loose files and the packed-refs list.</summary>
internal sealed class GitReferences(PlainFiles files, string shared, int hashBytes)
{
    private const int DeepestFolder = 64;
    private Dictionary<string, ObjectId>? _packed;

    /// <summary>What HEAD stands for. The branch is null when no branch is checked out, and the commit is null before the first one.</summary>
    public (string? Branch, ObjectId? Commit) Head(string gitFolder)
    {
        string text = Text(Path.Combine(gitFolder, "HEAD")) ?? throw GitObjects.Damaged();
        return Target(text) is { } branch ? (branch, Find(branch)) : (null, ObjectId.Parse(text, hashBytes) ?? throw GitObjects.Damaged());
    }

    public ObjectId? Find(string name)
    {
        for (int step = 0; step < 5; step++)
        {
            string path = PlainFiles.Below(shared, name) ?? throw GitObjects.Damaged();
            if (Text(path) is not { } text)
            {
                return Packed().TryGetValue(name, out ObjectId packed) ? packed : null;
            }

            if (Target(text) is not { } next)
            {
                return ObjectId.Parse(text, hashBytes) ?? throw GitObjects.Damaged();
            }

            name = next;
        }

        throw GitObjects.Damaged();
    }

    /// <summary>Every reference below a folder such as "refs/heads". One that only points to another name is left out, because the other is listed too.</summary>
    public IReadOnlyDictionary<string, ObjectId> Below(string prefix)
    {
        var found = Packed().Where(p => p.Key.StartsWith(prefix + "/", StringComparison.Ordinal)).ToDictionary();
        Collect(prefix, 0, found);
        return found;
    }

    private void Collect(string prefix, int depth, Dictionary<string, ObjectId> found)
    {
        string folder = Path.Combine([shared, .. prefix.Split('/')]);
        foreach ((string name, var entry) in files.List(folder) ?? new Dictionary<string, Storage.RawEntry>())
        {
            if (entry.IsDirectory && !entry.IsLink && depth < DeepestFolder)
            {
                Collect(prefix + "/" + name, depth + 1, found);
            }
            else if (!name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))
            {
                string text = Text(Path.Combine(folder, name)) ?? throw GitObjects.Damaged();
                if (Target(text) is null)
                {
                    found[prefix + "/" + name] = ObjectId.Parse(text, hashBytes) ?? throw GitObjects.Damaged();
                }
            }
        }
    }

    private Dictionary<string, ObjectId> Packed()
    {
        if (_packed is not null)
        {
            return _packed;
        }

        _packed = [];
        foreach (string line in Encoding.UTF8.GetString(files.ReadAll(Path.Combine(shared, "packed-refs"), 128 << 20) ?? []).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            // Lines with # are remarks, and lines with ^ say what the tag above them stands for.
            if (line[0] is not ('#' or '^'))
            {
                int space = line.IndexOf(' ', StringComparison.Ordinal);
                _packed[line[(space + 1)..]] = (space > 0 ? ObjectId.Parse(line.AsSpan(0, space), hashBytes) : null) ?? throw GitObjects.Damaged();
            }
        }

        return _packed;
    }

    private static string? Target(string text) => text.StartsWith("ref:", StringComparison.Ordinal) ? text[4..].Trim() : null;

    private string? Text(string path) => files.ReadAll(path, 1 << 16) is { } bytes ? Encoding.UTF8.GetString(bytes).Trim() : null;
}

/// <summary>Finds commits that can be reached from one set of starting points and not from another.</summary>
internal sealed class GitHistory(GitObjects objects, IReadOnlySet<ObjectId> cutOff)
{
    /// <summary>Enough for nearly every project. Beyond it the answer is "at least" or unknown.</summary>
    public const int MostCommits = 200_000;

    // Ordinary histories have one or two for each commit.
    private const int MostParents = 2_000_000;

    // Commit dates can be wrong, so the search goes on for a while after it looks finished. Git does the same with
    // 5 steps. Stopping too early can only make a pushed commit count as not pushed, never the other way round.
    private const int ExtraSteps = 10_000;

    /// <summary>Which commits only the local side has. IsCut means that counting stopped early.</summary>
    public (IReadOnlySet<ObjectId> Only, bool IsCut) OnlyIn(IEnumerable<ObjectId> local, IReadOnlyCollection<ObjectId> known, CancellationToken cancellation)
    {
        var seen = new Dictionary<ObjectId, Visit>();
        var waiting = new PriorityQueue<Visit, long>();
        int localWaiting = 0;
        int localSeen = 0;
        long oldestLocal = long.MaxValue;
        long parents = 0;

        void Add(ObjectId id, bool isKnown)
        {
            if (seen.TryGetValue(id, out Visit? visit))
            {
                if (isKnown)
                {
                    Mark(visit);
                }

                return;
            }

            cancellation.ThrowIfCancellationRequested();
            GitCommit commit = objects.Commit(id);
            if ((parents += commit.Parents.Count) > MostParents)
            {
                throw GitObjects.Damaged();
            }

            visit = new Visit(cutOff.Contains(id) ? [] : commit.Parents, commit.Date) { IsKnown = isKnown, IsWaiting = true };
            seen.Add(id, visit);
            waiting.Enqueue(visit, -visit.Date);
            localWaiting += isKnown ? 0 : 1;
            localSeen += isKnown ? 0 : 1;
        }

        // A commit the server has makes everything before it known as well, also what was already looked at.
        void Mark(Visit from)
        {
            var next = new Stack<Visit>([from]);
            while (next.TryPop(out Visit? visit))
            {
                if (visit.IsKnown)
                {
                    continue;
                }

                visit.IsKnown = true;
                localSeen--;
                localWaiting -= visit.IsWaiting ? 1 : 0;
                foreach (ObjectId parent in visit.Parents)
                {
                    if (seen.TryGetValue(parent, out Visit? earlier))
                    {
                        next.Push(earlier);
                    }
                }
            }
        }

        foreach (ObjectId id in known)
        {
            Add(id, isKnown: true);
        }

        foreach (ObjectId id in local)
        {
            Add(id, isKnown: false);
        }

        int extra = ExtraSteps;
        while (localSeen > 0 && waiting.TryDequeue(out Visit? visit, out _))
        {
            cancellation.ThrowIfCancellationRequested();
            if (localWaiting > 0 || visit.Date >= oldestLocal)
            {
                extra = ExtraSteps;
            }
            else if (extra-- == 0)
            {
                break;
            }

            visit.IsWaiting = false;
            if (!visit.IsKnown)
            {
                localWaiting--;
                oldestLocal = Math.Min(oldestLocal, visit.Date);
            }

            if (seen.Count > MostCommits)
            {
                return (Only(), true);
            }

            foreach (ObjectId parent in visit.Parents)
            {
                Add(parent, visit.IsKnown);
            }
        }

        return (Only(), false);

        HashSet<ObjectId> Only() => [.. seen.Where(s => !s.Value.IsKnown).Select(s => s.Key)];
    }

    private sealed class Visit(IReadOnlyList<ObjectId> parents, long date)
    {
        public IReadOnlyList<ObjectId> Parents { get; } = parents;
        public long Date { get; } = date;
        public bool IsKnown { get; set; }
        public bool IsWaiting { get; set; }
    }
}
