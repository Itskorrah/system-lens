namespace SystemLens.Core.Repositories;

/// <summary>A number of things found, a reason why it is not complete, or both. Without a count it is unknown, which is not the same as zero.</summary>
public readonly record struct Tally(int? Count, string? Problem = null)
{
    public bool IsUnknown => Count is null || (Count == 0 && Problem is not null);
    public bool IsAtLeast => Count > 0 && Problem is not null;
    public bool HasSome => Count > 0;
    public bool IsNone => Count == 0 && Problem is null;
}

/// <param name="Host">The server's name, or a description of a place on this PC. Never the whole address, which can hold a password.</param>
/// <param name="Drive">Set when the remote is a folder on one of this PC's drives, which is no copy elsewhere.</param>
public sealed record RepositoryRemote(string Name, string Host, string? Drive);

/// <summary>What one Git repository holds that may exist nowhere else.</summary>
public sealed record RepositoryState(string Folder)
{
    /// <summary>Files that differ from the last commit, including new ones.</summary>
    public Tally Uncommitted { get; init; }

    /// <summary>How many of those Git has never followed.</summary>
    public int NewFiles { get; init; }

    /// <summary>Commits that no remote-tracking branch contains, compared with the last time Git spoke to the server.</summary>
    public Tally Unpushed { get; init; }

    /// <summary>Where the commits that are not pushed are. Empty names nothing when they are on no branch.</summary>
    public IReadOnlyList<string> UnpushedBranches { get; init; } = [];
    public Tally Stashes { get; init; }

    /// <summary>Null when unknown.</summary>
    public IReadOnlyList<RepositoryRemote>? Remotes { get; init; }

    /// <summary>False when Git has never noted what a server holds, so every commit counts as not pushed.</summary>
    public bool KnowsServer { get; init; }
    public DateTimeOffset? LastContact { get; init; }

    /// <summary>Set for an extra working folder. Its branches and stashes are kept in this other repository.</summary>
    public string? KeptIn { get; init; }

    public bool HasNoRemote => Remotes is { Count: 0 };

    /// <summary>No remote now, and no trace of an earlier one.</summary>
    public bool WasNeverPushed => HasNoRemote && !KnowsServer;
    public bool HasWorkOnlyHere => Uncommitted.HasSome || Unpushed.HasSome || Stashes.HasSome;
    public bool HasUnknown => Uncommitted.Problem is not null || Unpushed.Problem is not null || Stashes.Problem is not null || Remotes is null;

    public static RepositoryState Unknown(string folder, string reason) =>
        new(folder) { Uncommitted = new(null, reason), Unpushed = new(null, reason), Stashes = new(null, reason) };
}

public interface IRepositoryReader
{
    /// <summary>Never throws for what a repository contains. Whatever cannot be read is unknown, with the reason.</summary>
    RepositoryState Read(string folder, CancellationToken cancellation);
}
