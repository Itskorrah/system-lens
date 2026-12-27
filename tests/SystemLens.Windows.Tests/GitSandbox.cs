using System.Diagnostics;
using System.Text;
using SystemLens.Core.Repositories;
using SystemLens.Core.Storage;
using SystemLens.Windows.Storage;

namespace SystemLens.Windows.Tests;

/// <summary>
/// Real Git with repositories in a temporary folder and settings of its own, so neither the user's repositories nor
/// their Git settings play a part. The test classes run side by side, because starting Git takes most of the time.
/// </summary>
public abstract class GitSandbox : IDisposable
{
    private protected readonly string _home = Directory.CreateTempSubdirectory("systemlens-git-").FullName;
    private protected readonly WatchedFiles _files = new();

    private readonly List<string> _links = [];

    public void Dispose()
    {
        _links.ForEach(Directory.Delete); // Only the links, so that nothing below reaches through them.
        foreach (string file in Directory.EnumerateFiles(_home, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal); // Git marks its objects as read-only.
        }

        Directory.Delete(_home, recursive: true);
    }

    /// <summary>Set to try other random work than the tests usually do.</summary>
    private protected static int Offset => int.TryParse(Environment.GetEnvironmentVariable("SYSTEMLENS_TEST_SEED"), out int offset) ? offset : 0;

    private protected DateTimeOffset _clock = new(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private protected RepositoryState Read(string repo) => new RepositoryReader(_files, _files, _home).Read(repo, default);

    private protected RepositoryState Same(string repo)
    {
        RepositoryState state = Read(repo);
        using Process statusRun = Start(repo, ["--no-optional-locks", "status", "--porcelain", "-z", "-uall", "--no-renames"]);
        using Process countRun = Start(repo, ["rev-list", "--count", "HEAD", "--branches", "--not", "--remotes"]);
        using Process stashRun = Start(repo, ["stash", "list"]);
        string[] status = Finish(statusRun, "", mustWork: true).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        int unpushed = int.TryParse(Finish(countRun, "", mustWork: false), out int count) ? count : 0; // Fails before the first commit.
        int stashes = Finish(stashRun, "", mustWork: true).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        Assert.Equal((new Tally(status.Length), status.Count(s => s.StartsWith("??", StringComparison.Ordinal))), (state.Uncommitted, state.NewFiles));
        Assert.Equal((new Tally(unpushed), new Tally(stashes)), (state.Unpushed, state.Stashes));
        return state;
    }

    private protected string Create(string name, params string[] options)
    {
        string repo = Path.Combine(_home, name);
        Git(_home, ["init", "-q", "-b", "main", .. options, repo]);
        return repo;
    }

    private protected void Commit(string repo, int count = 1)
    {
        Git(repo, "add", "-A");
        for (int i = 0; i < count; i++)
        {
            Git(repo, "commit", "-q", "--allow-empty", "-m", "commit " + _clock.Ticks);
        }
    }

    private protected static void Write(string folder, string name, string text)
    {
        string path = Path.Combine(folder, name.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private protected static void Touch(string folder, string name) => File.SetLastWriteTimeUtc(Path.Combine(folder, name), DateTime.UtcNow.AddMinutes(-7));

    private protected void Junction(string link, string target)
    {
        _links.Add(link);
        using Process process = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { RedirectStandardOutput = true, CreateNoWindow = true })!;
        process.WaitForExit();
        Assert.True(Directory.Exists(link));
    }

    private protected string Git(string folder, params string[] arguments) => Run(folder, arguments, "", mustWork: true);

    private protected string Run(string folder, string[] arguments, string input = "", bool mustWork = false)
    {
        _clock = _clock.AddMinutes(1);
        using Process process = Start(folder, arguments);
        return Finish(process, input, mustWork);
    }

    private Process Start(string folder, string[] arguments)
    {
        var start = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string name in start.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            start.Environment.Remove(name);
        }

        foreach ((string name, string value) in new[]
        {
            ("HOME", _home), ("USERPROFILE", _home), ("XDG_CONFIG_HOME", Path.Combine(_home, ".config")), ("GIT_CONFIG_NOSYSTEM", "1"), ("GIT_CEILING_DIRECTORIES", _home), ("GIT_TERMINAL_PROMPT", "0"),
            ("GIT_AUTHOR_NAME", "Test"), ("GIT_AUTHOR_EMAIL", "test@example.com"), ("GIT_COMMITTER_NAME", "Test"), ("GIT_COMMITTER_EMAIL", "test@example.com"), ("GIT_COMMITTER_DATE", _clock.ToUnixTimeSeconds() + " +0000"),
        })
        {
            start.Environment[name] = value;
        }

        return Process.Start(start)!;
    }

    private static string Finish(Process process, string input, bool mustWork)
    {
        Task<string> error = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(input);
        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(!mustWork || process.ExitCode == 0, $"git {string.Join(' ', process.StartInfo.ArgumentList)}: {error.Result}");
        return output;
    }

    /// <summary>The real file access, which also notes every path it is asked for.</summary>
    private protected sealed class WatchedFiles : IDirectoryReader, IFileContent
    {
        private readonly WindowsDirectoryReader _folders = new();
        private readonly SharedFileContent _content = new();

        public HashSet<string> Used { get; } = [];

        public void Read(string path, List<RawEntry> entries)
        {
            Used.Add(path);
            _folders.Read(path, entries);
        }

        public Stream Open(string path)
        {
            Used.Add(path);
            return _content.Open(path);
        }
    }
}
