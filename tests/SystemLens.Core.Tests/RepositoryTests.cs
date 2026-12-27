using SystemLens.Core.Repositories;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Tests;

/// <summary>What needs no real Git. The Windows tests compare with Git itself.</summary>
public class RepositoryTests
{
    private const string Repo = @"C:\code\app";
    private const string Commit = "1111111111111111111111111111111111111111";
    private readonly FakeDisk _disk = new();

    private RepositoryState Read() => new RepositoryReader(_disk, _disk).Read(Repo, default);

    private void Text(string name, string text, FileAttributes attributes = 0) => _disk.File(Path.Combine(Repo, name), text.Length, content: System.Text.Encoding.UTF8.GetBytes(text), attributes: attributes);

    [Fact]
    public void Repositories_are_found_except_in_programs_and_downloads()
    {
        _disk.File(@"C:\code\app\.git\HEAD", 1).File(@"C:\code\app\libs\inner\.git", 1).File(@"C:\Users\me\.dotfiles\.git\HEAD", 1)
            .File(@"C:\Users\me\AppData\Local\tool\.git\HEAD", 1).File(@"C:\Program Files\x\.git\HEAD", 1).File(@"C:\code\app\node_modules\y\.git\HEAD", 1).File(@"C:\Users\me\.cargo\git\z\.git\HEAD", 1)
            .File(@"C:\code\app\.git\modules\inner\HEAD", 1).File(@"C:\code\leftover\.git\some.lock", 1).Folder(@"C:\code\closed\.git").Folder(@"C:\code\linked", FileAttributes.ReparsePoint, FakeDisk.Junction);
        _disk.Denied.Add(@"C:\code\closed\.git");
        Assert.Equal([@"C:\code\app", @"C:\code\app\libs\inner", @"C:\code\closed", @"C:\Users\me\.dotfiles"], RepositoryFinder.Find(_disk.Scan().Root));
    }

    [Fact]
    public void A_file_that_is_only_online_is_never_opened()
    {
        const FileAttributes online = (FileAttributes)0x0040_0000;
        Text(@".git\config", "[core]\n", online);
        Text(@".git\HEAD", "ref: refs/heads/main");
        Assert.Contains("only online", Read().Uncommitted.Problem);
        Assert.Empty(_disk.Opened);
    }

    [Fact]
    public void One_unreadable_part_leaves_the_others_known()
    {
        Text(@".git\config", "[remote \"origin\"]\n\turl = https://example.com/a\n");
        Text(@".git\HEAD", "ref: refs/heads/main");
        Text(@".git\refs\heads\main", Commit); // Its commit is missing.
        Text(@".git\refs\stash", Commit);
        Text(@".git\logs\refs\stash", "one\ntwo\n");
        RepositoryState state = Read();
        Assert.True(state is { Uncommitted.IsUnknown: true, Unpushed.IsUnknown: true, HasUnknown: true });
        Assert.Equal(2, state.Stashes.Count);
        Assert.Equal("example.com", Assert.Single(state.Remotes!).Host);
        Assert.Equal(["Unknown", "Unknown", "2 stashes"], [RepositoryText.Uncommitted(state), RepositoryText.Unpushed(state), RepositoryText.Stashes(state)]);
    }

    [Theory]
    [InlineData("[extensions]\n\tsomethingNew = 1\n")]
    [InlineData("[core]\n\trepositoryformatversion = 2\n")]
    [InlineData("[core]\n\trepositoryformatversion = 1\n[extensions]\n\trefStorage = reftable\n")]
    [InlineData("[core]\n\tbare = true\n")]
    [InlineData("[core\n")]
    [InlineData("= 1\n")]
    public void Unfamiliar_settings_make_the_files_unknown(string config)
    {
        Text(@".git\config", config);
        Text(@".git\HEAD", "ref: refs/heads/main");
        Assert.True(Read().Uncommitted.IsUnknown);
    }

    [Fact]
    public void Settings_are_read_as_Git_writes_them()
    {
        GitConfig config = GitConfig.Parse(System.Text.Encoding.UTF8.GetBytes("""
            [Core] IgnoreCase ; remark
              longer = one \
            two   # remark
              quoted = "a # b\t\"c\"" d
            [remote "a \"b\"\\c"]
            url = x
            [remote "z"] url = first
              url = second
            """.ReplaceLineEndings("\r\n")));
        Assert.Equal(["true", "one two", "a # b\t\"c\" d"], [config.Value("core", "ignorecase"), config.Value("core", "longer"), config.Value("core", "quoted")]);
        Assert.Equal([("a \"b\"\\c", "x"), ("z", "first"), ("z", "second")], config.Named("remote", "url"));
    }

    [Fact]
    public void A_user_who_stops_is_not_told_that_something_is_unknown()
    {
        Text(@".git\config", "[core]\n");
        Assert.Throws<OperationCanceledException>(() => new RepositoryReader(_disk, _disk).Read(Repo, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void The_explanation_names_everything_that_would_be_lost()
    {
        var state = new RepositoryState(@"C:\code\app")
        {
            Uncommitted = new(5),
            NewFiles = 2,
            Unpushed = new(4),
            UnpushedBranches = ["fix", "main"],
            Stashes = new(1),
            Remotes = [new("origin", "example.com", null)],
            KnowsServer = true,
            LastContact = new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero),
        };
        IReadOnlyList<string> lines = RepositoryText.Explain(state);
        Assert.Equal("If this folder or its drive were gone, you would lose 5 files with changes that are not committed, 2 of them new; 4 commits on 2 branches (fix, main) that are not pushed; and 1 stash, which Git never pushes.", lines[0]);
        Assert.Contains("last heard from the remote, on 3", lines[^1]);

        RepositoryState alone = state with { Uncommitted = new(0), NewFiles = 0, Stashes = new(0), Remotes = [], KnowsServer = false, UnpushedBranches = ["main"] };
        Assert.Contains("the whole history of 4 commits on main.", RepositoryText.Explain(alone)[0]);
        Assert.Contains("no remote", RepositoryText.Explain(alone)[^1]);
        Assert.Equal("All 4 commits", RepositoryText.Unpushed(alone));
        Assert.Contains("same drive", RepositoryText.Explain(state with { Remotes = [new("origin", "Folder on C:", "C:")] })[^1]);
        Assert.Contains("no record", RepositoryText.Explain(state with { KnowsServer = false })[^1]);
    }

    [Fact]
    public void Unknown_never_reads_as_nothing_to_lose()
    {
        RepositoryState state = RepositoryState.Unknown(@"C:\code\app", "Why.");
        Assert.Equal("SystemLens cannot tell what is only here. Why.", RepositoryText.Explain(state)[0]);
        Assert.Equal("Whether it has a remote is unknown.", RepositoryText.Explain(state)[^1]);
        Assert.Equal("Unknown", RepositoryText.Remote(state));
        var partly = new Tally(0, "Two files could not be compared.");
        Assert.True(partly.IsUnknown);
        Assert.Equal("At least 3 files", RepositoryText.Uncommitted(state with { Uncommitted = new(3, "x") }));
        Assert.StartsWith("There may be more.", RepositoryText.Explain(state with { Uncommitted = new(3, "x"), Unpushed = new(0), Stashes = new(0) })[1]);
        Assert.DoesNotContain(RepositoryText.Explain(new RepositoryState("C:\\x") { Uncommitted = new(0), Unpushed = new(0), Stashes = new(0), Remotes = [new("o", "h", null)], KnowsServer = true }), l => l.Contains("safe", StringComparison.OrdinalIgnoreCase));
    }
}

public class PackageCacheTests
{
    private static readonly Dictionary<string, string> Known = new() { ["LocalAppData"] = @"C:\Users\me\AppData\Local", ["UserProfile"] = @"C:\Users\me" };

    private readonly FakeDisk _disk = new();

    private IReadOnlyList<PackageCache> Find(Func<string, string?>? variable = null) =>
        PackageCaches.Find(CleanupCatalog.Load(), new StorageScanner(_disk, 2), PackageCaches.WithToolFolders(Known, variable ?? (_ => null)), _disk.Scan().Root, default);

    [Fact]
    public void Caches_are_set_beside_the_projects_that_use_them()
    {
        _disk.File(@"C:\Users\me\AppData\Local\npm-cache\_cacache\a", 500).File(@"C:\Users\me\.nuget\packages\b\b.dll", 900).File(@"C:\Users\me\.gradle\caches\c", 100)
            .File(@"C:\code\shop\package-lock.json", 1).File(@"C:\code\blog\node_modules\.package-lock.json", 1).File(@"C:\code\api\Api.csproj", 1)
            .File(@"C:\code\shop\node_modules\dep\package-lock.json", 1).File(@"C:\code\ml\env\pyvenv.cfg", 1).File(@"C:\code\ml\env\Lib\p\requirements.txt", 1).File(@"C:\Program Files\x\y.csproj", 1);
        IReadOnlyList<PackageCache> found = Find();
        Assert.Equal(["nuget-packages", "npm-cache", "gradle-caches"], found.Select(c => c.Location.Id));
        Assert.Equal([900L, 500L, 100L], found.Select(c => c.Bytes!.Value));
        Assert.Equal([@"C:\code\api"], found[0].Projects);
        Assert.Equal([@"C:\code\blog", @"C:\code\shop"], found[1].Projects);
        Assert.Empty(found[2].Projects);
    }

    [Fact]
    public void A_cache_that_is_missing_or_closed_is_not_shown_as_empty()
    {
        _disk.File(@"C:\code\tool\go.mod", 1).Folder(@"C:\Users\me\AppData\Local\uv\cache").File(@"C:\Users\me\AppData\Local\pnpm\store\a", 10).Folder(@"C:\Users\me\AppData\Local\pnpm\store\closed");
        _disk.Denied.Add(@"C:\Users\me\AppData\Local\uv\cache");
        _disk.Denied.Add(@"C:\Users\me\AppData\Local\pnpm\store\closed");
        IReadOnlyList<PackageCache> found = Find();
        Assert.Equal(["uv-cache", "pnpm-store", "go-modules"], found.Select(c => c.Location.Id));
        Assert.True(found[0] is { IsFound: true, Bytes: null });
        Assert.True(found[1] is { Bytes: 10, IsPartlyRead: true });
        Assert.True(found[2] is { IsFound: false, Bytes: null, Folders: [@"C:\Users\me\go\pkg\mod"] });

        // The total must not count what is unknown as nothing.
        Assert.Equal("At least 10 B in 2 package caches, because 2 could not be read in full.", PackageCaches.Total(found));
        Assert.Equal("The size of 1 package cache is unknown, because Windows did not let SystemLens read it.", PackageCaches.Total([found[0]]));
        Assert.Equal("No package caches were found in their usual places.", PackageCaches.Total([found[2]]));
    }

    [Fact]
    public void A_variable_moves_a_cache_but_only_to_a_drive_of_this_PC()
    {
        _disk.File(@"C:\fast\nuget\a.dll", 7).File(@"C:\Users\me\.nuget\packages\old.dll", 9);
        Assert.Equal([@"C:\fast\nuget"], Assert.Single(Find(v => v == "NUGET_PACKAGES" ? "C:/fast/nuget/" : null)).Folders);
        Assert.Equal([@"C:\Users\me\.nuget\packages"], Assert.Single(Find(v => v == "NUGET_PACKAGES" ? @"\\server\share" : null)).Folders);
        Assert.Equal(@"C:\go\pkg\mod", PackageCaches.WithToolFolders(Known, v => v == "GOPATH" ? @"C:\go" : null)["GoModules"]);
    }

    [Fact]
    public void Package_caches_are_only_ever_explained() =>
        Assert.All(CleanupCatalog.Load().Locations.Where(l => l.ProjectFiles.Count > 0), l => Assert.Equal(CleanupDisposal.Guidance, l.Disposal));
}
