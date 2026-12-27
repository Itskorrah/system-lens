namespace SystemLens.Core.Storage;

public enum DeveloperKind { NodePackages, DotNetOutput, RustOutput, MavenOutput, GradleOutput, PythonEnvironment, DockerDisk, WslDisk }

/// <param name="Owner">The project folder, or the name of the Linux system or tool that owns a virtual disk.</param>
/// <param name="ProjectChangedTicks">When the project's own files last changed, leaving out everything that can be made again. Zero when unknown.</param>
public sealed record DeveloperItem(DeveloperKind Kind, string Owner, string FullPath, long Bytes, long ProjectChangedTicks)
{
    /// <summary>A virtual disk holds original data. Only what tools can make again may be moved.</summary>
    public bool CanBeMadeAgain => Kind is not (DeveloperKind.DockerDisk or DeveloperKind.WslDisk);
}

/// <summary>
/// Finds folders that development tools can make again, and the project each belongs to.
/// A folder name alone proves nothing, so the project's own file must be beside it: "bin" counts only next to a .NET project.
/// </summary>
public static class DeveloperStorage
{
    // Installed apps and tools keep the same kinds of folders. Theirs are part of the program and nothing rebuilds them.
    private static readonly HashSet<string> NotProjects = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "AppData", "$Recycle.Bin", "Windows.old", "node_modules",
    };

    public static IReadOnlyList<DeveloperItem> Find(DirectoryNode root)
    {
        var found = new List<DeveloperItem>();
        VirtualDisks(root, found);
        if (!root.FullPath.Split(Path.DirectorySeparatorChar).Any(IsNotProject))
        {
            Projects(root, found);
        }

        return [.. found.OrderByDescending(i => i.Bytes)];
    }

    public static string Label(DeveloperKind kind) => kind switch
    {
        DeveloperKind.NodePackages => "Node packages",
        DeveloperKind.DotNetOutput => ".NET build output",
        DeveloperKind.RustOutput => "Rust build output",
        DeveloperKind.MavenOutput => "Maven build output",
        DeveloperKind.GradleOutput => "Gradle build output",
        DeveloperKind.PythonEnvironment => "Python environment",
        DeveloperKind.DockerDisk => "Docker virtual disk",
        _ => "Linux virtual disk",
    };

    /// <summary>What happens without it, and how to get it back or make it smaller.</summary>
    public static string Explain(DeveloperKind kind) => kind switch
    {
        DeveloperKind.NodePackages => "Packages the project uses. The project does not run without them until you install them again, for example with \"npm install\". That needs the internet, and changes made by hand inside the folder are lost.",
        DeveloperKind.DotNetOutput => "Made by building the project. The next build makes it again and takes longer. Look inside first if you keep files of your own there.",
        DeveloperKind.RustOutput => "Made by building the project. The next \"cargo build\" makes it again, which can take a long time.",
        DeveloperKind.MavenOutput or DeveloperKind.GradleOutput => "Made by building the project. The next build makes it again and takes longer.",
        DeveloperKind.PythonEnvironment => "Python and the packages for one project. You have to create it again and reinstall the packages, so check that the project has a list of them, such as requirements.txt.",
        DeveloperKind.DockerDisk => "Holds every image, container and volume, including databases inside them. Do not delete it. Remove what you no longer need in Docker Desktop, which can also make the disk smaller.",
        _ => "Holds a whole Linux system with its files. Do not delete it. Clean up inside Linux instead. The disk usually does not get smaller by itself afterwards.",
    };

    private static void Projects(DirectoryNode node, List<DeveloperItem> found)
    {
        List<(DirectoryNode Folder, DeveloperKind Kind)> made = [];
        foreach (DirectoryNode child in node.Directories)
        {
            if (Identify(node, child) is { } kind)
            {
                made.Add((child, kind));
            }
            else if (!IsNotProject(child.Name))
            {
                Projects(child, found);
            }
        }

        if (made.Any(m => m.Folder.AllocatedBytes > 0))
        {
            long changed = ProjectChanged(node);
            string owner = node.FullPath;
            found.AddRange(made.Where(m => m.Folder.AllocatedBytes > 0).Select(m => new DeveloperItem(m.Kind, owner, m.Folder.FullPath, m.Folder.AllocatedBytes, changed)));
        }
    }

    private static DeveloperKind? Identify(DirectoryNode project, DirectoryNode folder)
    {
        if (folder.Status != DirectoryStatus.Read)
        {
            return null; // Links and folders that could not be read are not what they seem.
        }

        bool Has(params string[] names) => project.Files.Any(f => names.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        return folder.Name.ToUpperInvariant() switch
        {
            "NODE_MODULES" when Has("package.json") => DeveloperKind.NodePackages,
            "BIN" or "OBJ" when project.Files.Any(f => Path.GetExtension(f.Name).ToUpperInvariant() is ".CSPROJ" or ".FSPROJ" or ".VBPROJ") => DeveloperKind.DotNetOutput,
            "TARGET" when Has("Cargo.toml") => DeveloperKind.RustOutput,
            "TARGET" when Has("pom.xml") => DeveloperKind.MavenOutput,
            "BUILD" when Has("build.gradle", "build.gradle.kts") => DeveloperKind.GradleOutput,
            _ when folder.Files.Any(f => f.Name.Equals("pyvenv.cfg", StringComparison.OrdinalIgnoreCase)) => DeveloperKind.PythonEnvironment,
            _ => null,
        };
    }

    private static long ProjectChanged(DirectoryNode project)
    {
        long newest = 0;
        var stack = new Stack<DirectoryNode>([project]);
        while (stack.TryPop(out DirectoryNode? node))
        {
            foreach (FileEntry file in node.Files)
            {
                newest = Math.Max(newest, file.LastWriteUtcTicks);
            }

            foreach (DirectoryNode child in node.Directories.Where(c => Identify(node, c) is null))
            {
                stack.Push(child);
            }
        }

        return newest;
    }

    private static void VirtualDisks(DirectoryNode root, List<DeveloperItem> found)
    {
        foreach (DirectoryNode node in root.SelfAndDescendants())
        {
            foreach (FileEntry file in node.Files)
            {
                if (!file.Name.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase) || file.CountedBytes == 0)
                {
                    continue;
                }

                string[] folders = node.FullPath.Split(Path.DirectorySeparatorChar);
                bool docker = folders.Contains("Docker", StringComparer.OrdinalIgnoreCase);
                if (docker || file.Name.Equals("ext4.vhdx", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(new DeveloperItem(docker ? DeveloperKind.DockerDisk : DeveloperKind.WslDisk, docker ? "Docker Desktop" : LinuxName(folders), Path.Combine(node.FullPath, file.Name), file.CountedBytes, 0));
                }
            }
        }
    }

    /// <summary>Store packages are called "Publisher.Name_id". Other installs use a random folder name, which says nothing.</summary>
    private static string LinuxName(string[] folders)
    {
        int packages = Array.FindIndex(folders, f => f.Equals("Packages", StringComparison.OrdinalIgnoreCase));
        string name = packages >= 0 && packages + 1 < folders.Length ? folders[packages + 1].Split('_')[0] : "";
        return name.Contains('.', StringComparison.Ordinal) ? name[(name.IndexOf('.', StringComparison.Ordinal) + 1)..] : "Linux (WSL)";
    }

    internal static bool BelongsToPrograms(string name) => NotProjects.Contains(name);

    /// <summary>Tools keep plug-ins and shared data in folders that start with a dot.</summary>
    internal static bool IsNotProject(string name) => BelongsToPrograms(name) || (name.Length > 1 && name[0] == '.');
}
