using SystemLens.Core.Formatting;

namespace SystemLens.Core.Storage;

/// <param name="Folders">Where the cache is on this PC, or where it would be when it was not found.</param>
/// <param name="Bytes">Null when it could not be read.</param>
/// <param name="Projects">Folders in the scan with a file that shows they use this cache.</param>
public sealed record PackageCache(CleanupLocation Location, IReadOnlyList<string> Folders, bool IsFound, long? Bytes, bool IsPartlyRead, IReadOnlyList<string> Projects);

/// <summary>Sets the caches of package managers beside the projects that use them. It only looks. Each package manager clears its own cache.</summary>
public static class PackageCaches
{
    /// <summary>Adds the places of each tool's cache, which a variable can move.</summary>
    public static IReadOnlyDictionary<string, string> WithToolFolders(IReadOnlyDictionary<string, string> known, Func<string, string?> variable)
    {
        var folders = new Dictionary<string, string>(known);
        void Add(string name, string variableName, string root, string usual)
        {
            if (variable(variableName) is { Length: > 3 } moved && char.IsAsciiLetter(moved[0]) && moved[1] == ':' && moved[2] is '\\' or '/')
            {
                folders[name] = Path.TrimEndingDirectorySeparator(Path.GetFullPath(moved));
            }
            else if (known.TryGetValue(root, out string? folder) && folder.Length > 0)
            {
                folders[name] = folder + usual;
            }
        }

        Add("NpmCache", "npm_config_cache", "LocalAppData", @"\npm-cache");
        Add("PipCache", "PIP_CACHE_DIR", "LocalAppData", @"\pip\cache");
        Add("UvCache", "UV_CACHE_DIR", "LocalAppData", @"\uv\cache");
        Add("YarnCache", "YARN_CACHE_FOLDER", "LocalAppData", @"\Yarn\Cache");
        Add("BunCache", "BUN_INSTALL_CACHE_DIR", "UserProfile", @"\.bun\install\cache");
        Add("NuGetPackages", "NUGET_PACKAGES", "UserProfile", @"\.nuget\packages");
        Add("CargoHome", "CARGO_HOME", "UserProfile", @"\.cargo");
        Add("GradleHome", "GRADLE_USER_HOME", "UserProfile", @"\.gradle");
        Add("GoPath", "GOPATH", "UserProfile", @"\go");
        folders["GoModules"] = folders.GetValueOrDefault("GoPath") is { } go ? go + @"\pkg\mod" : "";
        Add("GoModules", "GOMODCACHE", "GoPath", "");
        return folders;
    }

    /// <summary>Measures every package cache that is on this PC or that a project in the scan points to.</summary>
    public static IReadOnlyList<PackageCache> Find(CleanupCatalog catalog, StorageScanner scanner, IReadOnlyDictionary<string, string> knownFolders, DirectoryNode? projects, CancellationToken cancellation)
    {
        CleanupLocation[] caches = [.. catalog.Locations.Where(l => l.ProjectFiles.Count > 0)];
        Dictionary<string, List<string>> users = projects is null ? [] : Users(caches, projects);
        var found = new List<PackageCache>();
        foreach (CleanupLocation location in caches)
        {
            List<string> projectsHere = users.GetValueOrDefault(location.Id) ?? [];
            string[] usual = [.. location.Paths.Select(p => CleanupCatalog.Expand(p, knownFolders)).OfType<string>()];
            var folders = new List<string>();
            long bytes = 0;
            bool isUnknown = false;
            bool isPartlyRead = false;
            foreach (string folder in usual)
            {
                ScanResult scan = scanner.Scan(folder, null, cancellation);
                cancellation.ThrowIfCancellationRequested();
                if (scan.Root.Status == DirectoryStatus.Read)
                {
                    folders.Add(folder);
                    bytes += scan.Root.AllocatedBytes;
                    isPartlyRead |= scan.Root.UnreadableCount > 0;
                }
                else if (scan.Root.Status == DirectoryStatus.AccessDenied)
                {
                    folders.Add(folder);
                    isUnknown = true;
                }
            }

            if (folders.Count > 0 || projectsHere.Count > 0)
            {
                bool isFound = folders.Count > 0;
                found.Add(new PackageCache(location, isFound ? folders : usual, isFound, isFound && !isUnknown ? bytes : null, isPartlyRead, projectsHere));
            }
        }

        return [.. found.OrderByDescending(c => c.IsFound).ThenByDescending(c => c.Bytes ?? long.MaxValue)];
    }

    /// <summary>One sentence about all caches together. What could not be read makes the total a lowest value, never a smaller one.</summary>
    public static string Total(IReadOnlyList<PackageCache> caches)
    {
        PackageCache[] here = [.. caches.Where(c => c.IsFound)];
        string count = Format.Plural(here.Length, "package cache", "package caches");
        int unsure = here.Count(c => c.Bytes is null || c.IsPartlyRead);
        return here.Length == 0 ? "No package caches were found in their usual places."
            : here.All(c => c.Bytes is null) ? $"The size of {count} is unknown, because Windows did not let SystemLens read {(here.Length == 1 ? "it" : "them")}."
            : unsure == 0 ? $"{Format.Bytes(here.Sum(c => c.Bytes!.Value))} in {count}."
            : $"At least {Format.Bytes(here.Sum(c => c.Bytes ?? 0))} in {count}, because {Format.Count(unsure)} could not be read in full.";
    }

    private static Dictionary<string, List<string>> Users(CleanupLocation[] caches, DirectoryNode root)
    {
        var users = new Dictionary<string, List<string>>();
        if (root.FullPath.Split(Path.DirectorySeparatorChar).Any(DeveloperStorage.IsNotProject))
        {
            return users;
        }

        var folders = new Stack<DirectoryNode>([root]);
        while (folders.TryPop(out DirectoryNode? folder))
        {
            // A Python environment holds files of the packages in it, which are not projects of their own.
            if (folder.Files.Any(f => f.Name.Equals("pyvenv.cfg", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            foreach (CleanupLocation cache in caches.Where(c => c.ProjectFiles.Any(p => Has(folder, p))))
            {
                if (!users.TryGetValue(cache.Id, out List<string>? projects))
                {
                    users[cache.Id] = projects = [];
                }

                projects.Add(folder.FullPath);
            }

            foreach (DirectoryNode child in folder.Directories.Where(d => !DeveloperStorage.IsNotProject(d.Name)))
            {
                folders.Push(child);
            }
        }

        foreach (List<string> projects in users.Values)
        {
            projects.Sort(StringComparer.CurrentCultureIgnoreCase);
        }

        return users;
    }

    private static bool Has(DirectoryNode folder, string file)
    {
        if (file.Split('/') is [var inside, var name])
        {
            return Array.Find(folder.Directories, d => d.Name.Equals(inside, StringComparison.OrdinalIgnoreCase)) is { } inner && Has(inner, name);
        }

        return folder.Files.Any(f => file[0] == '*' ? f.Name.EndsWith(file[1..], StringComparison.OrdinalIgnoreCase) : f.Name.Equals(file, StringComparison.OrdinalIgnoreCase));
    }
}
