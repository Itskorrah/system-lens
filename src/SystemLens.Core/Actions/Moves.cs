using SystemLens.Core.Storage;

namespace SystemLens.Core.Actions;

public sealed record MoveRequest(string Path, bool IsDirectory, long Bytes);

/// <param name="Folder">Where the app says it is installed.</param>
public readonly record struct AppFolder(string Name, string Folder);

/// <summary>What planning a move has to know about the disk. Nothing here changes anything.</summary>
public interface IMoveHandler : IStepHandler
{
    bool Exists(string path);

    /// <summary>True when the content has to be copied, because the two places are on different drives.</summary>
    bool IsOtherDrive(string path, string folder);

    /// <summary>Space a copy of the item takes on the drive that holds the folder.</summary>
    long SpaceNeeded(MoveStep step);

    long FreeBytes(string folder);

    /// <summary>False for drives such as FAT32 and exFAT, which cannot hold everything Windows stores with a file.</summary>
    bool KeepsDetails(string folder);

    /// <summary>Why the item has to stay where it is, whatever the destination. Null when it may go.</summary>
    string? WhyFixed(string path);
}

/// <summary>Rules for a move that need only names, so every handler applies the same ones.</summary>
public static class MoveRules
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM\u00B9", "COM\u00B2", "COM\u00B3",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3",
    };

    /// <summary>Returns why Windows would not accept this as a file or folder name, or null.</summary>
    public static string? CheckName(string name) =>
        string.IsNullOrWhiteSpace(name) ? "Type a name."
        : name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 ? "A name cannot contain \\ / : * ? \" < > or |."
        : name.Any(char.IsControl) ? "A name cannot contain control characters."
        : name[^1] is '.' or ' ' ? "A name cannot end with a dot or a space."
        : name.Length > 255 ? "A name can have at most 255 characters."
        : DeviceNames.Contains(name.Split('.')[0].TrimEnd()) ? "Windows keeps this name for itself."
        : null;

    /// <summary>Returns why the item may not go there, or null when the names allow it.</summary>
    public static string? Check(MoveStep step, PathGuard guard, IEnumerable<AppFolder> apps)
    {
        if (WhyFixed(step.Path, guard, apps) is { } from)
        {
            return from;
        }

        if (CheckName(Path.GetFileName(step.Destination)) is { } name)
        {
            return name;
        }

        if (guard.Check(step.Destination) is { } to)
        {
            return "It cannot go to " + Path.GetDirectoryName(step.Destination) + ". " + to;
        }

        if (step.Path == step.Destination)
        {
            return "It is already there.";
        }

        if (step.IsDirectory && PathGuard.IsSameOrInside(step.Destination, step.Path) && step.Destination.Length != step.Path.Length)
        {
            return "A folder cannot go inside itself.";
        }

        return null;
    }

    /// <summary>Returns why the item has to stay where it is, or null.</summary>
    public static string? WhyFixed(string path, PathGuard guard, IEnumerable<AppFolder> apps) =>
        guard.Check(path)
        ?? (AppAt(path, guard, apps) is { } app
            ? $"{app} is installed here and would stop working. To move an app, use Windows Settings or the app's own launcher, or install it again elsewhere."
            : null);

    /// <summary>The name of an installed app that the path is, holds or belongs to, or null.</summary>
    public static string? AppAt(string path, PathGuard guard, IEnumerable<AppFolder> apps)
    {
        foreach (AppFolder app in apps)
        {
            string folder = Path.TrimEndingDirectorySeparator(app.Folder.Replace('/', '\\'));

            // Some installers register a whole drive or the profile. Such an entry says nothing about where the app is.
            if (guard.Check(folder) is null && (PathGuard.IsSameOrInside(path, folder) || PathGuard.IsSameOrInside(folder, path)))
            {
                return app.Name;
            }
        }

        return null;
    }

    /// <summary>The name itself when it is free, otherwise the first free one with a number, as File Explorer does.</summary>
    public static string FreePath(string folder, string name, bool isDirectory, Func<string, bool> isTaken)
    {
        string wanted = Path.Combine(folder, name);
        string ending = isDirectory ? "" : Path.GetExtension(name);
        string stem = name[..^ending.Length];
        if (stem.Length == 0)
        {
            (stem, ending) = (name, ""); // A name such as .gitignore has no ending.
        }

        for (int number = 2; isTaken(wanted); number++)
        {
            string suffix = $" ({number})" + ending;
            wanted = Path.Combine(folder, stem[..Math.Min(stem.Length, 255 - suffix.Length)] + suffix);
        }

        return wanted;
    }
}
