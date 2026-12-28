using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Storage;
using SystemLens.Windows.Native;
using SystemLens.Windows.Storage;

namespace SystemLens.Windows.Actions;

/// <summary>Moves files and folders to the Recycle Bin, and back.</summary>
/// <param name="apps">Where installed apps are. Taking one away by hand breaks it and leaves its entry behind.</param>
public sealed class RecycleStepHandler(PathGuard guard, Func<IReadOnlyList<AppFolder>> apps) : IRecycleHandler
{
    private static readonly StepState Missing = new("missing", "Not there");

    public Type StepType => typeof(RecycleStep);

    /// <summary>Nothing under Windows or installed apps, and never a whole profile or one of its main folders.</summary>
    public static PathGuard CreateGuard()
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        return new PathGuard(
            [
                Folder(Environment.SpecialFolder.Windows),
                Folder(Environment.SpecialFolder.ProgramFiles),
                Folder(Environment.SpecialFolder.ProgramFilesX86),
                Folder(Environment.SpecialFolder.CommonApplicationData),
            ],
            KnownFolders.Essential());
    }

    public StepState Observe(PlanStep step) => Observe(((RecycleStep)step).Path);

    public static StepState Observe(string path)
    {
        var file = new FileInfo(path);
        if (file.Exists)
        {
            return new StepState(
                string.Create(CultureInfo.InvariantCulture, $"file|{file.Length}|{file.LastWriteTimeUtc.Ticks}"),
                $"{Format.Bytes(file.Length)}, changed {file.LastWriteTime:d}");
        }

        if (!Directory.Exists(path))
        {
            return Missing;
        }

        ScanResult scan = new StorageScanner(new WindowsDirectoryReader(), 2).Scan(path, null, CancellationToken.None);
        string incomplete = scan.Root.SelfAndDescendants().Any(d => d.Status is DirectoryStatus.AccessDenied or DirectoryStatus.Failed) ? ", and folders that could not be read"
            : scan.OnlineOnlyFiles > 0 || scan.Root.SelfAndDescendants().Any(d => d.Status == DirectoryStatus.OnlineOnly) ? ", some of it only online"
            : "";
        return new StepState(
            "folder|" + Fingerprint(scan.Root),
            $"{Format.Plural(scan.Root.FileCount, "file", "files")}, {Format.Bytes(scan.Root.AllocatedBytes)}{incomplete}");
    }

    /// <summary>Covers the name, size and write date of everything inside, so replacing one file with another counts as a change.</summary>
    private static string Fingerprint(DirectoryNode root)
    {
        var lines = new List<string>();
        foreach (DirectoryNode node in root.SelfAndDescendants())
        {
            string path = node.FullPath;
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{path}|{node.Status}"));
            lines.AddRange(node.Files.Select(f => string.Create(CultureInfo.InvariantCulture, $"{path}\\{f.Name}|{f.LogicalBytes}|{f.LastWriteUtcTicks}")));
        }

        lines.Sort(StringComparer.Ordinal);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string line in lines)
        {
            hash.AppendData(MemoryMarshal.AsBytes(line.AsSpan()));
            hash.AppendData([0, 0]);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public bool IsSatisfied(PlanStep step, StepState state) => state.Token == Missing.Token;

    public string? Refuse(PlanStep step)
    {
        var recycle = (RecycleStep)step;
        return guard.Check(recycle.Path)
            ?? (MoveRules.AppAt(recycle.Path, guard, apps()) is { } app ? $"{app} is installed here and could stop working. Uninstall it in Windows Settings instead." : null)
            ?? Links.Find(recycle.Path)
            ?? CheckRealPlace(recycle.Path, guard)
            ?? (recycle.KeptCopyPath is null ? null : Links.Find(recycle.KeptCopyPath) ?? CheckDuplicate(recycle));
    }

    /// <summary>A short name such as PROGRA~1, or a letter that stands for a folder, hides where a path leads.</summary>
    internal static string? CheckRealPlace(string path, PathGuard guard)
    {
        string folder = Path.GetDirectoryName(path)!;
        try
        {
            return Directory.Exists(folder) ? guard.Check(Path.Combine(Kernel32.RealPath(folder), Path.GetFileName(path))) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Windows did not say where this really is, so SystemLens will not move it.";
        }
    }

    public bool? GoesToBin(string path) => AsksForBin(path);

    /// <summary>Windows decides this for each item, from the drive, the size limit of its bin and the settings of the user.</summary>
    public static bool? AsksForBin(string path)
    {
        try
        {
            return OnStaThread(() => Shell32.WouldRecycle(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            return null;
        }
    }

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        string path = ((RecycleStep)step).Path;
        string recycled = OnStaThread(() => Shell32.Recycle(path));
        return new StepOutcome(JsonSerializer.Serialize(new RestoreInfo(path, recycled)));
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        RestoreInfo info = JsonSerializer.Deserialize<RestoreInfo>(restoreData) ?? throw new IOException("The record of where the item went is damaged.");
        string original = ((RecycleStep)step).Path;
        if (info.OriginalPath != original || guard.Check(original) is not null || !IsRecycledItem(info.RecycledPath))
        {
            throw new IOException("The record of where the item went does not match.");
        }

        if (!Path.Exists(info.RecycledPath) && Observe(original).Token == step.Before.Token)
        {
            return; // An earlier undo, or the user in File Explorer, already put it back.
        }

        if (Path.Exists(original))
        {
            throw new IOException("Something else is there now. Move it first, then try again.");
        }

        if (!Path.Exists(info.RecycledPath))
        {
            throw new IOException("It is no longer in the Recycle Bin.");
        }

        if (Links.Find(Path.GetDirectoryName(original)!) is { } link)
        {
            throw new IOException(link);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        if (Directory.Exists(info.RecycledPath))
        {
            Directory.Move(info.RecycledPath, original);
        }
        else
        {
            File.Move(info.RecycledPath, original);
        }

        // The bin keeps a small companion record per item. Leaving it would show an entry that cannot be opened.
        string record = Path.Combine(Path.GetDirectoryName(info.RecycledPath)!, "$I" + Path.GetFileName(info.RecycledPath)[2..]);
        try
        {
            File.Delete(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The item itself is back, which is what counts.
        }
    }

    /// <summary>Accepts only "X:\$Recycle.Bin\(user id)\$R(name)", because the path was read back from disk.</summary>
    internal static bool IsRecycledItem(string path)
    {
        string[] parts = path.Split('\\');
        return parts.Length == 4
            && parts[0].Length == 2 && char.IsAsciiLetter(parts[0][0]) && parts[0][1] == ':'
            && parts[1].Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase)
            && parts[2].StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)
            && parts[3].StartsWith("$R", StringComparison.OrdinalIgnoreCase) && parts[3].Length > 2
            && !parts[3].Contains("..", StringComparison.Ordinal) && !parts[3].Contains(':', StringComparison.Ordinal) && !parts[3].Contains('/', StringComparison.Ordinal);
    }


    private static string? CheckDuplicate(RecycleStep step)
    {
        if (string.Equals(step.Path, step.KeptCopyPath, StringComparison.OrdinalIgnoreCase))
        {
            return "The copy to keep is the same file.";
        }

        try
        {
            return Hash(step.KeptCopyPath!) != step.ContentSha256 ? "The copy you are keeping has changed, so this one was left alone."
                : Hash(step.Path) != step.ContentSha256 ? "This file no longer matches the copy you are keeping."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The copies could not be compared again: " + ex.Message;
        }
    }

    private static string Hash(string path)
    {
        using Stream stream = new SharedFileContent().Open(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>The shell's file operations require a single-threaded apartment.</summary>
    private static T OnStaThread<T>(Func<T> work)
    {
        T result = default!;
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = work();
            }
#pragma warning disable CA1031 // Rethrown on the calling thread below.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                error = ExceptionDispatchInfo.Capture(ex);
            }
        })
        { IsBackground = true, Name = "Shell operation" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
        return result;
    }

    internal sealed record RestoreInfo(string OriginalPath, string RecycledPath);
}
