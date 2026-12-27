using System.IO;
using SystemLens.Core.Repositories;

namespace SystemLens.App.Demo;

/// <summary>Made-up answers for the made-up repositories on the demo drive.</summary>
internal sealed class DemoRepositories : IRepositoryReader
{
    private static readonly RepositoryRemote GitHub = new("origin", "github.com", null);

    public RepositoryState Read(string folder, CancellationToken cancellation)
    {
        var state = new RepositoryState(folder) { Uncommitted = new(0), Unpushed = new(0), Stashes = new(0), Remotes = [GitHub], KnowsServer = true, LastContact = DateTimeOffset.Now.AddDays(-4) };
        return Path.GetFileName(folder) switch
        {
            "shop-app" => state with { Uncommitted = new(7), NewFiles = 3, Unpushed = new(5), UnpushedBranches = ["checkout", "new-prices"], Stashes = new(2) },
            "ml-notes" => state with { Uncommitted = new(2), Unpushed = new(41), UnpushedBranches = ["main"], Remotes = [], KnowsServer = false, LastContact = null },
            "inventory" => state with { Uncommitted = new(1, "3 files could not be compared."), Remotes = [new("origin", "gitlab.com", null)], LastContact = DateTimeOffset.Now.AddDays(-34) },
            "old-portfolio" => state with { LastContact = DateTimeOffset.Now.AddDays(-610) },
            "recipes" => state with { Unpushed = new(1), UnpushedBranches = ["main"], Remotes = [new("backup", "Folder on D:", "D:")], LastContact = DateTimeOffset.Now.AddDays(-19) },
            _ => RepositoryState.Unknown(folder, "Part of it is only online, and reading it would download it.") with { Remotes = [GitHub] },
        };
    }
}
