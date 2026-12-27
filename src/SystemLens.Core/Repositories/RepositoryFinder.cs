using SystemLens.Core.Storage;

namespace SystemLens.Core.Repositories;

/// <summary>Finds the folders of a finished scan that hold a Git repository or an extra working folder of one.</summary>
public static class RepositoryFinder
{
    // Cargo keeps a full copy of every package that it takes from Git. Those are downloads, not someone's work.
    private static readonly HashSet<string> Downloads = new(StringComparer.OrdinalIgnoreCase) { ".git", ".cargo" };

    public static IReadOnlyList<string> Find(DirectoryNode root)
    {
        var found = new List<string>();
        var folders = new Stack<DirectoryNode>([root]);
        while (folders.TryPop(out DirectoryNode? folder))
        {
            if (folder.Directories.Any(IsGit) || folder.Files.Any(f => f.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)))
            {
                found.Add(folder.FullPath);
            }

            foreach (DirectoryNode child in folder.Directories)
            {
                if (child.Status == DirectoryStatus.Read && !Downloads.Contains(child.Name) && !DeveloperStorage.BelongsToPrograms(child.Name))
                {
                    folders.Push(child);
                }
            }
        }

        return [.. found.Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Some tools leave an empty .git folder behind. One that could not be listed may still be a repository.</summary>
    private static bool IsGit(DirectoryNode child) => child.Name.Equals(".git", StringComparison.OrdinalIgnoreCase)
        && (child.Status != DirectoryStatus.Read || child.Files.Any(f => f.Name.Equals("HEAD", StringComparison.OrdinalIgnoreCase)) || child.Directories.Any(d => d.Name.Equals("objects", StringComparison.OrdinalIgnoreCase)));
}
