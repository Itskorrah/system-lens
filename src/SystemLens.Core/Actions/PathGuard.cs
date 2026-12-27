namespace SystemLens.Core.Actions;

/// <summary>
/// Decides whether SystemLens may move a path at all. It runs when a plan is made and again just before
/// each step, and works on names only. The platform handler separately checks for links along the path.
/// </summary>
public sealed class PathGuard
{
    /// <summary>Names Windows owns at the top of any drive, whichever drive holds Windows.</summary>
    private static readonly HashSet<string> WindowsOwned = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys", "hiberfil.sys", "swapfile.sys", "bootmgr", "BOOTNXT", "DumpStack.log", "DumpStack.log.tmp",
        "$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI", "Config.Msi", "Windows.old",
        "$WinREAgent", "$Windows.~BT", "$Windows.~WS", "$SysReset", "WindowsApps", "WpSystem",
    };

    private readonly string[] _protectedTrees;
    private readonly string[] _protectedFolders;

    /// <param name="protectedTrees">Nothing at or below these may be touched, for example the Windows folder.</param>
    /// <param name="protectedFolders">These folders, and any folder containing them, may not be moved. Their contents may.</param>
    public PathGuard(IEnumerable<string> protectedTrees, IEnumerable<string> protectedFolders)
    {
        _protectedTrees = [.. protectedTrees.Where(p => p.Length > 0).Select(Normalise)];
        _protectedFolders = [.. protectedFolders.Where(p => p.Length > 0).Select(Normalise)];
    }

    /// <summary>Returns a reason to refuse, or null when the path is acceptable.</summary>
    public string? Check(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return "The path is empty or invalid.";
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return "Network and device paths are not supported.";
        }

        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
        {
            return "The path must be a full path on a local drive.";
        }

        // A second colon addresses a hidden data stream. Trailing dots and spaces are dropped by Windows,
        // so the path would name something other than what was shown.
        if (path.IndexOf(':', 2) >= 0
            || path.Contains('/', StringComparison.Ordinal)
            || path.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0
            || path[3..].Split('\\').SkipLast(path.EndsWith('\\') ? 1 : 0).Any(p => p.Length == 0 || p is "." or ".." || p[^1] is '.' or ' '))
        {
            return "The path is not in its plain form.";
        }

        string full = Normalise(path);
        if (full.Length <= 3)
        {
            return "A whole drive cannot be moved.";
        }

        if (WindowsOwned.Contains(full[3..].Split('\\')[0]))
        {
            return "Windows manages this itself, so SystemLens will not move it.";
        }

        if (_protectedTrees.Any(tree => IsSameOrInside(full, tree)))
        {
            return "This belongs to Windows or an installed app, so SystemLens will not move it.";
        }

        return _protectedTrees.Concat(_protectedFolders).Any(folder => IsSameOrInside(folder, full))
            ? "This folder is one that Windows or your profile depends on."
            : null;
    }

    internal static bool IsSameOrInside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder.EndsWith('\\') ? folder : folder + '\\', StringComparison.OrdinalIgnoreCase);

    private static string Normalise(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
