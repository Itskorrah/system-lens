using System.Diagnostics;
using System.Text;
using SystemLens.Core.Repositories;
using SystemLens.Core.Storage;
using SystemLens.Windows.Storage;

namespace SystemLens.Windows.Tests;

/// <summary>Changed and new files, compared with what git status says.</summary>
public sealed class RepositoryFileTests : GitSandbox
{
    [Fact]
    public void A_new_repository_is_empty_and_has_no_remote()
    {
        string repo = Create("empty");
        RepositoryState state = Same(repo);
        Assert.True(state is { HasNoRemote: true, HasWorkOnlyHere: false, HasUnknown: false, KnowsServer: false, LastContact: null });
    }

    [Fact]
    public void Every_kind_of_change_is_counted_once()
    {
        string repo = Create("work");
        foreach (string name in new[] { "same", "edited", "staged", "both", "deleted", "unstaged delete", "folder/deep/inner" })
        {
            Write(repo, name + ".txt", name);
        }

        Commit(repo);
        Assert.True(Same(repo).Uncommitted.IsNone);
        Write(repo, "edited.txt", "other");
        Write(repo, "staged.txt", "other");
        Write(repo, "both.txt", "one");
        Git(repo, "add", "staged.txt", "both.txt");
        Write(repo, "both.txt", "two");
        Git(repo, "rm", "-q", "deleted.txt");
        File.Delete(Path.Combine(repo, "unstaged delete.txt"));
        Write(repo, "new.txt", "new");
        Write(repo, "new folder/ünïcode ☃.txt", "new");
        Write(repo, "added.txt", "added");
        Git(repo, "add", "added.txt");
        Git(repo, "add", "-N", "new.txt");
        RepositoryState state = Same(repo);
        Assert.Equal((8, 1), (state.Uncommitted.Count!.Value, state.NewFiles));
    }

    [Fact]
    public void A_change_that_keeps_size_and_date_moments_apart_is_still_seen()
    {
        string repo = Create("racy");
        for (int i = 0; i < 20; i++)
        {
            Write(repo, "a.txt", "one" + i % 10);
            Git(repo, "add", ".");
            Write(repo, "a.txt", "two" + i % 10); // Same size, and often within the same tick as the list.
            Assert.Equal(1, Same(repo).Uncommitted.Count);
            Git(repo, "commit", "-qam", "x" + i);
        }
    }

    [Fact]
    public void Touching_a_file_or_changing_its_line_endings_is_no_change()
    {
        string repo = Create("lines");
        Git(repo, "config", "core.autocrlf", "true");
        string big = string.Concat(Enumerable.Range(0, 40_000).Select(i => $"line {i}\r\n"));
        Write(repo, "windows.txt", big);
        Write(repo, "unix.txt", "a\nb\n");
        Commit(repo);
        Touch(repo, "windows.txt");
        Touch(repo, "unix.txt");
        Assert.True(Same(repo).Uncommitted.IsNone);
        Write(repo, "windows.txt", big + "more\r\n");
        Assert.Equal(1, Same(repo).Uncommitted.Count);
    }

    [Fact]
    public void Ignored_files_follow_the_rules_of_Git()
    {
        string repo = Create("ignore");
        Write(repo, ".gitignore", """
            # remark
            *.log
            !keep.log
            /top.txt
            build/
            docs/**/draft?.md
            **/cache/*.bin
            [Tt]emp[0-9]
            a/*/z
            \#odd
            space\ 
            trailing   
            deep/**
            !deep/kept/
            **.tmp
            x[!a-c]y
            q[[:digit:]]
            broken[
            """.ReplaceLineEndings("\r\n"));
        Write(repo, "sub/.gitignore", "*\n!.gitignore\n!wanted.txt\n");
        Write(repo, ".git/info/exclude", "excluded\n");
        foreach (string name in new[]
        {
            "a.log", "keep.log", "x/b.log", "x/keep.log", "top.txt", "x/top.txt", "build/out.txt", "x/build/out.txt", "x/build2/out.txt", "docs/draft1.md", "docs/a/b/draft2.md", "docs/a/draft10.md",
            "cache/a.bin", "x/cache/b.bin", "x/cache/y/c.bin", "Temp1", "temp2", "tempx", "TEMP3", "a/b/z", "a/b/c/z", "#odd", "trailing", "deep/one", "deep/kept/two", "one.tmp", "x/two.tmp",
            "xay", "xdy", "q1", "qa", "broken[", "sub/other.txt", "sub/wanted.txt", "sub/more/wanted.txt", "excluded", "x/excluded", "BUILD/upper.txt",
        })
        {
            Write(repo, name, "x");
        }

        foreach (string ignoreCase in new[] { "true", "false" })
        {
            Git(repo, "config", "core.ignorecase", ignoreCase);
            Assert.InRange(Same(repo).NewFiles, 12, 30);
        }

        // A file Git already follows still counts when it lies in an ignored folder.
        Git(repo, "add", "-f", "build/out.txt");
        Git(repo, "commit", "-qm", "x");
        Write(repo, "build/out.txt", "changed");
        Same(repo);
    }

    [Fact]
    public void The_users_own_ignore_list_counts()
    {
        string repo = Create("global");
        Write(repo, "notes.own", "x");
        Assert.Equal(1, Same(repo).NewFiles);
        File.WriteAllText(Path.Combine(_home, "my ignore"), "*.own\n");
        Git(repo, "config", "--global", "core.excludesFile", "~/my ignore");
        Assert.Equal(0, Same(repo).NewFiles);
    }
}

/// <summary>Commits, stashes, remotes and forms of storage, compared with Git.</summary>
public sealed class RepositoryHistoryTests : GitSandbox
{
    [Fact]
    public void Commits_count_until_they_are_pushed()
    {
        string server = Path.Combine(_home, "server.git");
        Git(_home, "init", "-q", "--bare", server);
        string repo = Create("pushed");
        Write(repo, "a.txt", "1");
        Commit(repo);
        Assert.True(Same(repo) is { HasNoRemote: true, Unpushed.Count: 1 });
        Git(repo, "remote", "add", "origin", server);
        Assert.True(Same(repo) is { HasNoRemote: false, KnowsServer: false, Unpushed.Count: 1, LastContact: null });
        Git(repo, "push", "-q", "origin", "main");
        RepositoryState pushed = Same(repo);
        Assert.True(pushed is { KnowsServer: true, HasWorkOnlyHere: false, HasUnknown: false });
        Assert.InRange(DateTimeOffset.UtcNow - pushed.LastContact!.Value, TimeSpan.FromSeconds(-5), TimeSpan.FromMinutes(2));

        Git(repo, "checkout", "-q", "-b", "feature/one");
        Commit(repo, 3);
        Git(repo, "checkout", "-q", "-b", "two", "main");
        Commit(repo, 2);
        Git(repo, "merge", "-q", "-m", "join", "feature/one");
        RepositoryState ahead = Same(repo);
        Assert.Equal(6, ahead.Unpushed.Count);
        Assert.Equal(["feature/one", "two"], ahead.UnpushedBranches);

        // The same answer from packs as from loose files.
        Git(repo, "gc", "-q");
        Assert.Equal(6, Same(repo).Unpushed.Count);
        Git(repo, "push", "-q", "origin", "two");
        Assert.True(Same(repo).Unpushed.IsNone);
        Git(repo, "checkout", "-q", "--detach");
        Commit(repo);
        Assert.Equal([""], Same(repo).UnpushedBranches);
    }

    [Fact]
    public void Wrong_commit_dates_do_not_change_the_count()
    {
        string server = Path.Combine(_home, "server.git");
        Git(_home, "init", "-q", "--bare", server);
        string repo = Create("dates");
        Git(repo, "remote", "add", "origin", server);
        for (int i = 0; i < 12; i++)
        {
            Git(repo, "-c", "user.name=x", "commit", "-q", "--allow-empty", "-m", "c" + i, "--date", "2020-01-01T00:00:00Z");
            if (i == 5)
            {
                Git(repo, "push", "-q", "origin", "main");
            }

            _clock = _clock.AddDays(i % 2 == 0 ? -400 : 90);
        }

        Assert.Equal(6, Same(repo).Unpushed.Count);
    }

    [Fact]
    public void A_pushed_commit_stays_pushed_below_many_with_older_dates()
    {
        string repo = Create("older");
        string commits = "commit refs/remotes/origin/main\nmark :1\ncommitter a <a> 200000 +0000\ndata 1\nx\n"
            + string.Concat(Enumerable.Range(0, 1500).Select(i => $"commit refs/remotes/origin/main\ncommitter a <a> {100_000 + (i % 7)} +0000\ndata 1\nx\n"))
            + "reset refs/heads/main\nfrom :1\n";
        Run(repo, ["fast-import", "--quiet"], commits, mustWork: true);
        Assert.Equal(0, Read(repo).Unpushed.Count);
        Git(repo, "commit", "-q", "--allow-empty", "-m", "new");
        Assert.Equal(1, Read(repo).Unpushed.Count);
    }

    [Fact]
    public void Stashes_are_counted()
    {
        string repo = Create("stash");
        Write(repo, "a.txt", "1");
        Commit(repo);
        for (int i = 0; i < 3; i++)
        {
            Write(repo, "a.txt", "work " + i);
            Git(repo, "stash", "push", "-q", "-m", "s" + i);
        }

        Assert.Equal(3, Same(repo).Stashes.Count);
        Git(repo, "pack-refs", "--all");
        Assert.Equal(3, Same(repo).Stashes.Count);
        Git(repo, "stash", "clear");
        Assert.True(Same(repo).Stashes.IsNone);
    }
}

/// <summary>Packs with many versions of the same files, in each index format.</summary>
public sealed class RepositoryPackTests : GitSandbox
{
    [Theory]
    [InlineData("2")]
    [InlineData("4")]
    public void Large_histories_with_packed_changes_read_the_same(string indexVersion)
    {
        string repo = Create("packed");
        Git(repo, "config", "index.version", indexVersion);
        for (int i = 0; i < 300; i++)
        {
            Write(repo, $"src/part{i % 17}/some/longer name {i}.cs", string.Concat(Enumerable.Repeat($"line {i}\n", 50)));
        }

        Commit(repo);
        for (int i = 0; i < 12; i++)
        {
            Write(repo, $"src/part{i}/some/longer name {i}.cs", "changed " + i);
            Commit(repo);
        }

        Git(repo, "repack", "-adfq", "--depth=50", "--window=50");
        Git(repo, "update-index", "--index-version", indexVersion);
        Assert.True(Same(repo).Uncommitted.IsNone);
        Write(repo, "src/part3/some/longer name 3.cs", "again");
        Assert.Equal(1, Same(repo).Uncommitted.Count);
    }
}

/// <summary>Newer formats, partial copies, extra working folders and remotes.</summary>
public sealed class RepositoryLayoutTests : GitSandbox
{
    [Fact]
    public void Newer_hashes_are_read_and_newer_storage_is_unknown()
    {
        string repo = Create("sha256", "--object-format=sha256");
        Write(repo, "a.txt", "1");
        Commit(repo);
        Git(repo, "gc", "-q");
        Write(repo, "b.txt", "1");
        Assert.True(Same(repo) is { Unpushed.Count: 1, Uncommitted.Count: 1 });

        string tables = Create("tables", "--ref-format=reftable");
        Write(tables, "a.txt", "1");
        Commit(tables);
        RepositoryState state = Read(tables);
        Assert.True(state is { Uncommitted.IsUnknown: true, Unpushed.IsUnknown: true, Stashes.IsUnknown: true, HasWorkOnlyHere: false });
        Assert.Contains("newer form", state.Unpushed.Problem);
    }

    [Fact]
    public void Shallow_and_partial_clones_work_or_are_unknown_but_never_fetch()
    {
        string source = Create("source");
        for (int i = 0; i < 5; i++)
        {
            Write(source, $"f{i}/a.txt", "v" + i);
            Commit(source);
        }

        Git(source, "config", "uploadpack.allowFilter", "true");
        string address = "file:///" + source.Replace('\\', '/');
        string shallow = Path.Combine(_home, "shallow");
        Git(_home, "clone", "-q", "--depth", "2", address, shallow);
        Commit(shallow);
        Assert.Equal(1, Same(shallow).Unpushed.Count);

        string partial = Path.Combine(_home, "partial");
        Git(_home, "clone", "-q", "--no-checkout", "--filter=tree:0", address, partial);
        RepositoryState state = Read(partial);
        Assert.True(state.Unpushed.IsNone);
        Assert.True(state.Uncommitted.IsUnknown);
        Assert.Contains("not on this PC", state.Uncommitted.Problem);
    }

    [Fact]
    public void Extra_working_folders_and_inner_repositories_have_their_own_rows()
    {
        string inner = Create("inner");
        Write(inner, "i.txt", "1");
        Commit(inner);
        string repo = Create("main");
        Write(repo, "a.txt", "1");
        Commit(repo);
        Git(repo, "-c", "protocol.file.allow=always", "submodule", "add", "-q", inner, "libs/inner");
        Commit(repo);
        string extra = Path.Combine(_home, "extra");
        Git(repo, "worktree", "add", "-q", "-b", "side", extra);
        Write(extra, "new.txt", "1");
        Write(repo, "libs/clone/.git/HEAD", "ref: refs/heads/main");
        Directory.Delete(Path.Combine(repo, "libs", "clone"), recursive: true);

        Assert.Equal([extra, inner, repo, Path.Combine(repo, "libs", "inner")], RepositoryFinder.Find(new StorageScanner(new WindowsDirectoryReader()).Scan(_home, null, default).Root));
        RepositoryState side = Read(extra);
        Assert.True(side is { Uncommitted.Count: 1, NewFiles: 1, Unpushed.Count: 0, Stashes.Count: 0 });
        Assert.Equal(repo, side.KeptIn);
        Assert.True(Same(repo).Uncommitted.IsNone);

        string module = Path.Combine(repo, "libs", "inner");
        Assert.True(Same(module) is { HasWorkOnlyHere: false, KeptIn: null });
        Commit(module);
        Assert.Equal(1, Same(module).Unpushed.Count);
        Assert.Equal(1, Same(repo).Uncommitted.Count); // The inner repository moved on.
        Git(extra, "checkout", "-q", "--detach");
        Commit(extra);
        Assert.Equal(1, Read(extra).Unpushed.Count);
    }

    [Theory]
    [InlineData("https://user:secret@example.com/a/b.git", "example.com", null)]
    [InlineData("https://example.com:8443/a", "example.com:8443", null)]
    [InlineData("git@example.com:a/b.git", "example.com", null)]
    [InlineData("ssh://git@example.com/a", "example.com", null)]
    [InlineData(@"\\server\share\a.git", "server", null)]
    [InlineData("file://server/share", "server", null)]
    [InlineData("file:///E:/backup/a.git", "Folder on E:", "E:")]
    [InlineData("E:/backup/a.git", "Folder on E:", "E:")]
    [InlineData("../a.git", "Folder on this PC", "")]
    [InlineData("https://token@", "Unknown server", null)]
    public void An_address_is_shown_without_names_or_passwords(string address, string host, string? drive)
    {
        string repo = Create("remote");
        Git(repo, "config", "remote.origin.url", address);
        Assert.Equal(new RepositoryRemote("origin", host, drive), Assert.Single(Read(repo).Remotes!));
    }

    [Fact]
    public void Settings_in_another_file_leave_the_remote_unknown()
    {
        string repo = Create("include");
        Git(repo, "config", "include.path", "elsewhere");
        Assert.Null(Read(repo).Remotes);
    }
}

/// <summary>Repositories made to do harm, and damaged ones.</summary>
public sealed class HostileRepositoryTests : GitSandbox
{
    [Fact]
    public void Nothing_that_a_repository_names_is_ever_started()
    {
        string repo = Create("hostile");
        Write(repo, "a.txt", "1");
        Commit(repo);
        string marker = Path.Combine(_home, "started").Replace('\\', '/');
        string trap = $"echo x >> '{marker}'; cat";
        Write(repo, ".gitattributes", "*.txt filter=trap diff=trap\n");
        foreach ((string key, string value) in new[]
        {
            ("core.fsmonitor", trap), ("core.pager", trap), ("core.sshCommand", trap), ("filter.trap.clean", trap), ("filter.trap.smudge", trap), ("filter.trap.process", trap), ("diff.trap.textconv", trap),
        })
        {
            Git(repo, "config", key, value);
        }

        foreach (string hook in new[] { "post-index-change", "fsmonitor-watchman", "pre-commit", "reference-transaction" })
        {
            Write(repo, ".git/hooks/" + hook, "#!/bin/sh\n" + trap + "\n");
        }

        Write(repo, "a.txt", "2");
        RepositoryState state = Read(repo);
        Assert.False(File.Exists(marker));
        Assert.Equal(1, state.NewFiles);
        Assert.Equal("One file could not be compared.", state.Uncommitted.Problem);
        Assert.True(state.Uncommitted.IsAtLeast);

        // The trap is real: Git itself falls into it.
        Run(repo, ["status"]);
        Assert.True(File.Exists(marker));
    }

    [Theory]
    [InlineData(".git", "gitdir: \\\\stranger\\share\\repo")]
    [InlineData(".git", "gitdir: //stranger/share/repo")]
    [InlineData(".git", "gitdir: \\\\?\\UNC\\stranger\\share")]
    [InlineData(".git", "gitdir: \\\\.\\pipe\\x")]
    [InlineData(".git/commondir", "//stranger/share")]
    [InlineData(".git/objects/info/alternates", "//stranger/share/objects\n")]
    [InlineData(".git/HEAD", "ref: //stranger/share/x")]
    [InlineData(".git/HEAD", "ref: refs/../../../outside")]
    [InlineData(".git/HEAD", "ref: C:/outside")]
    [InlineData(".git/config", "[core]\n\tworktree = //stranger/share\n")]
    [InlineData(".git/config", "[core]\n\tworktree = ../../outside\n[remote \"origin\"]\n\turl = //stranger/share\n")]
    [InlineData(".git/config", "[core]\n\texcludesFile = //stranger/share/x\n\tattributesFile = //stranger/share/y\n[include]\n\tpath = //stranger/share/z\n")]
    public void A_repository_cannot_point_SystemLens_at_other_places(string file, string text)
    {
        string repo = Create("pointing");
        Write(repo, "a.txt", "1");
        Commit(repo);
        Write(_home, "outside", "secret");
        if (file == ".git")
        {
            string git = Path.Combine(repo, ".git");
            Directory.Move(git, Path.Combine(_home, "moved"));
        }

        Write(repo, file, text);
        Touch(repo, "a.txt");
        new RepositoryReader(_files, _files).Read(repo, default);
        Assert.NotEmpty(_files.Used);
        Assert.All(_files.Used, p => Assert.StartsWith(repo, p, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Links_inside_a_repository_are_not_followed()
    {
        string repo = Create("linked");
        Write(repo, "a.txt", "1");
        Commit(repo);
        string outside = Path.Combine(_home, "outside");
        Write(outside, "secret.txt", "x");
        Junction(Path.Combine(repo, "link"), outside);
        Read(repo);
        string objects = Path.Combine(repo, ".git", "objects");
        Directory.Move(objects, Path.Combine(_home, "objects"));
        Junction(objects, Path.Combine(_home, "objects"));
        RepositoryState state = Read(repo);
        Assert.True(state.Unpushed.IsUnknown);
        Assert.Contains("link", state.Unpushed.Problem);
        Assert.All(_files.Used, p => Assert.False(p.StartsWith(outside, StringComparison.OrdinalIgnoreCase) || p.Contains("secret", StringComparison.Ordinal), p));
    }

    [Fact]
    public void Damaged_files_make_a_repository_unknown_and_never_fail()
    {
        string repo = Create("damaged");
        for (int i = 0; i < 40; i++)
        {
            Write(repo, $"d{i % 5}/f{i}.txt", string.Concat(Enumerable.Repeat($"text {i}\n", 30)));
        }

        Commit(repo, 5);
        Git(repo, "gc", "-q");
        Write(repo, "a.txt", "1");
        Commit(repo);
        var random = new Random(5);
        string[] targets = [.. Directory.GetFiles(Path.Combine(repo, ".git"), "*", SearchOption.AllDirectories).Where(f => !f.Contains("hooks", StringComparison.Ordinal))];
        int unknown = 0;
        for (int i = 0; i < 400; i++)
        {
            string target = targets[random.Next(targets.Length)];
            byte[] before = File.ReadAllBytes(target);
            File.SetAttributes(target, FileAttributes.Normal);
            byte[] after = random.Next(4) == 0 ? before[..random.Next(before.Length + 1)] : [.. before];
            for (int flips = random.Next(1, 6); flips > 0 && after.Length > 0; flips--)
            {
                after[random.Next(3) == 0 ? random.Next(Math.Min(64, after.Length)) : random.Next(after.Length)] = (byte)random.Next(256);
            }

            File.WriteAllBytes(target, after);
            unknown += Read(repo).HasUnknown ? 1 : 0;
            File.WriteAllBytes(target, before);
        }

        Assert.InRange(unknown, 20, 400);
        File.WriteAllBytes(Path.Combine(repo, ".git", "HEAD"), []); // What a power cut can leave behind.
        Assert.True(Read(repo).Unpushed.IsUnknown);
    }

    [Fact]
    public void A_hostile_repository_cannot_keep_SystemLens_busy()
    {
        string repo = Create("busy");
        Write(repo, ".gitignore", string.Concat(Enumerable.Repeat("*a", 400)) + "b\n" + new string('*', 200_000) + "\n" + string.Concat(Enumerable.Repeat("**/", 300)) + "b\n");
        Write(repo, new string('a', 120), "x");
        long start = Stopwatch.GetTimestamp();
        Assert.Equal(2, Read(repo).NewFiles);

        // A folder that holds itself ten times over, eleven deep.
        string blob = Git(repo, "hash-object", "-w", ".gitignore").Trim();
        string tree = Run(repo, ["mktree"], $"100644 blob {blob}\ta\n").Trim();
        for (int depth = 0; depth < 11; depth++)
        {
            tree = Run(repo, ["mktree"], string.Concat(Enumerable.Range(0, 10).Select(i => $"040000 tree {tree}\td{i}\n"))).Trim();
        }

        string commit = Git(repo, "commit-tree", tree, "-m", "x").Trim();
        Git(repo, "update-ref", "refs/heads/main", commit);
        Assert.True(new RepositoryReader(_files, _files, limit: TimeSpan.FromSeconds(2)).Read(repo, default).Uncommitted.IsUnknown);
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalSeconds, 0, 40);
    }

    [Fact]
    public void Reading_leaves_every_file_as_it_was()
    {
        string repo = Create("untouched");
        Write(repo, "a.txt", "1");
        Commit(repo);
        Touch(repo, "a.txt");
        Write(repo, "b.txt", "1");
        string Snapshot() => string.Join("\n", Directory.EnumerateFileSystemEntries(repo, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => f + File.GetLastWriteTimeUtc(f).Ticks + (File.Exists(f) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f))) : "")));
        string before = Snapshot();
        Read(repo);
        Assert.Equal(before, Snapshot());
    }
}

public abstract class RandomRepositoryTests(int seed) : GitSandbox
{
    /// <summary>Works on a repository at random and asks both sides after each step.</summary>
    [Fact]
    public void Random_work_gives_the_same_answers_as_Git()
    {
        var random = new Random(seed + Offset);
        string server = Path.Combine(_home, "server.git");
        Git(_home, "init", "-q", "--bare", server);
        string repo = Create("random");
        Git(repo, "remote", "add", "origin", server);
        Write(repo, "start.txt", "x");
        Commit(repo);
        string[] folders = ["", "src/", "src/deep/", "out/", "Docs/"];
        string[] endings = [".txt", ".log", ".cs"];
        string Any() => folders[random.Next(folders.Length)] + (char)('a' + random.Next(6)) + endings[random.Next(endings.Length)];
        for (int step = 0; step < 30; step++)
        {
            string branch = "b" + random.Next(4);
            switch (random.Next(13))
            {
                case 0 or 1 or 2: Write(repo, Any(), "v" + random.Next(4)); break;
                case 3 when File.Exists(Path.Combine(repo, Any())): File.Delete(Path.Combine(repo, Any())); break;
                case 4: Run(repo, ["add", "-A"]); break;
                case 5 or 6: Commit(repo); break;
                case 7: Run(repo, ["checkout", "-q", "-B", branch]); break;
                case 8: Run(repo, ["merge", "-q", "-m", "m", branch]); break;
                case 9: Run(repo, ["push", "-q", "--force", "origin", "HEAD"]); break;
                case 10: Run(repo, ["stash", "push", "-q", "-u"]); break;
                case 11: Write(repo, random.Next(2) == 0 ? ".gitignore" : "src/.gitignore", random.Next(3) switch { 0 => "*.log\n", 1 => "out/\n!a.log\n", _ => "deep\n/a.*\n" }); break;
                default: Run(repo, random.Next(2) == 0 ? ["gc", "-q"] : ["pack-refs", "--all"]); break;
            }

            Same(repo);
        }
    }
}

public sealed class RandomRepositoryTests1() : RandomRepositoryTests(1);

public sealed class RandomRepositoryTests2() : RandomRepositoryTests(2);

public sealed class RandomRepositoryTests3() : RandomRepositoryTests(3);
