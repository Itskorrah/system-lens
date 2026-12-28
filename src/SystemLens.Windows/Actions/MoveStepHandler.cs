using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SystemLens.Core.Actions;
using SystemLens.Core.Formatting;
using SystemLens.Core.Storage;
using SystemLens.Windows.Native;
using SystemLens.Windows.Storage;

namespace SystemLens.Windows.Actions;

/// <summary>
/// Moves and renames files and folders, and never replaces anything. Within a drive Windows changes only the
/// directory entry. Between drives the item is copied under a temporary name, written to disk and compared,
/// and only then does it get its real name and the original is removed.
/// </summary>
/// <param name="apps">Where installed apps are, so that none is moved by hand.</param>
/// <param name="isOtherDrive">Tests on a PC with one drive use this to take the copying path.</param>
public sealed class MoveStepHandler(PathGuard guard, Func<IReadOnlyList<AppFolder>> apps, Func<string, string, bool>? isOtherDrive = null) : IMoveHandler
{
    private const long LargestFileOnFat32 = uint.MaxValue;
    private static readonly JsonSerializerOptions WithoutEmpty = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public Type StepType => typeof(MoveStep);

    /// <summary>As for the Recycle Bin, plus the data that apps keep in the profile and look for by its exact place.</summary>
    public static PathGuard CreateGuard()
    {
        static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        string profile = Folder(Environment.SpecialFolder.UserProfile);
        return new PathGuard(
            [
                Folder(Environment.SpecialFolder.Windows),
                Folder(Environment.SpecialFolder.ProgramFiles),
                Folder(Environment.SpecialFolder.ProgramFilesX86),
                Folder(Environment.SpecialFolder.CommonApplicationData),
                profile.Length > 0 ? Path.Combine(profile, "AppData") : "",
            ],
            KnownFolders.Essential());
    }

    public bool Exists(string path) => Path.Exists(path);

    public bool IsOtherDrive(string path, string folder) => isOtherDrive?.Invoke(path, folder)
        ?? !string.Equals(Kernel32.VolumeOf(path), Kernel32.VolumeOf(folder), StringComparison.OrdinalIgnoreCase);

    public long FreeBytes(string folder) => Kernel32.FreeBytes(folder);

    public bool KeepsDetails(string folder) => Kernel32.FileSystemOf(folder) is "NTFS" or "ReFS";

    public string? WhyFixed(string path) => MoveRules.WhyFixed(path, guard, apps()) ?? Links.Find(path) ?? RecycleStepHandler.CheckRealPlace(path, guard);

    public long SpaceNeeded(MoveStep step) => SpaceNeeded(Read(step.Path), Path.GetDirectoryName(step.Destination)!);

    /// <summary>Covers both places, so a change at either end after the review stops the step.</summary>
    public StepState Observe(PlanStep step)
    {
        var move = (MoveStep)step;

        // When only the case of a name changes, both paths lead to the same item and its exact name tells which one it has.
        bool exact = string.Equals(move.Path, move.Destination, StringComparison.OrdinalIgnoreCase);
        Item? from = Read(move.Path, exact);
        Item? to = Read(move.Destination, exact);
        return new StepState(
            new Places(from?.Version, from?.Shape, to?.Version, to?.Shape).ToString(),
            from is null && to is null ? "Not there" : from is null ? "In the new place" : to is null ? from.Description : from.Description + ", and something is in the new place too");
    }

    /// <summary>Compares names and sizes only, because some drives round the time of a change.</summary>
    public bool IsSatisfied(PlanStep step, StepState state) =>
        Places.Parse(state.Token) is { FromShape: null, ToShape: { } arrived } && arrived == Places.Parse(step.Before.Token).FromShape;

    public string? Refuse(PlanStep step)
    {
        var move = (MoveStep)step;
        if (MoveRules.Check(move, guard, apps()) is { } reason)
        {
            return reason;
        }

        if (!Path.Exists(move.Path))
        {
            return "It is no longer there.";
        }

        return CheckPlaces(move.Path, move.Destination)
            ?? RecycleStepHandler.CheckRealPlace(move.Path, guard) ?? RecycleStepHandler.CheckRealPlace(move.Destination, guard)
            ?? (move.IsRename ? null
                : IsOtherDrive(move.Path, Path.GetDirectoryName(move.Destination)!) != move.Copies ? "The drives changed since you reviewed this."
                : CheckContent(move.Path, move.Destination, move.Copies));
    }

    /// <summary>An item arrives as it was reviewed, except that some drives round its times. Undo has to recognise it then as well.</summary>
    public string? Prepare(PlanStep step)
    {
        var move = (MoveStep)step;
        if (Places.Parse(step.Before.Token).FromVersion is not { } version)
        {
            return null;
        }

        long unit = move.Copies ? TimeUnit(Kernel32.FileSystemOf(Path.GetDirectoryName(move.Destination)!)) : 1;
        string[]? rounded = unit > 1 && Read(move.Path) is { } item && item.Version == version ? [item.RoundedVersion(unit, up: true), item.RoundedVersion(unit, up: false)] : null;
        return Save(new RestoreInfo(move.Path, move.Destination, version, rounded));
    }

    /// <summary>The steps in which a file system stores the time of a change. FAT32 keeps every second second, exFAT hundredths.</summary>
    private static long TimeUnit(string fileSystem) =>
        fileSystem.StartsWith("FAT", StringComparison.OrdinalIgnoreCase) ? 2 * TimeSpan.TicksPerSecond
        : fileSystem.Equals("exFAT", StringComparison.OrdinalIgnoreCase) ? 10 * TimeSpan.TicksPerMillisecond
        : 1;

    private static string Save(RestoreInfo info) => JsonSerializer.Serialize(info, WithoutEmpty);

    public StepOutcome Execute(PlanStep step, IProgress<string> activity, CancellationToken cancellation)
    {
        var move = (MoveStep)step;
        string? note = Transfer(move.Path, move.Destination, move.Copies, activity, cancellation);
        string arrived = Read(move.Destination)?.Version ?? throw new IOException("Windows reported no error, but the item is not in the new place.");
        return new StepOutcome(Save(new RestoreInfo(move.Path, move.Destination, arrived)), note);
    }

    public void Restore(PlanStep step, string restoreData, IProgress<string> activity, CancellationToken cancellation)
    {
        var move = (MoveStep)step;
        RestoreInfo info = JsonSerializer.Deserialize<RestoreInfo>(restoreData) ?? throw new IOException("The record of the move is damaged.");
        if (info.From != move.Path || info.To != move.Destination || guard.Check(move.Path) is not null || guard.Check(move.Destination) is not null)
        {
            throw new IOException("The record of the move does not match.");
        }

        Places now = Places.Parse(Observe(move).Token);
        Places before = Places.Parse(move.Before.Token);
        if (now.ToVersion is null && now.FromVersion is not null && (now.FromVersion == before.FromVersion || info.Fits(now.FromVersion)))
        {
            return; // An earlier undo, or the user in File Explorer, already put it back.
        }

        string? problem = now.ToVersion is null ? "It is no longer in " + Path.GetDirectoryName(move.Destination) + "."
            : !info.Fits(now.ToVersion) ? "It has changed since the move, so it was left where it is. You can move it yourself from Storage."
            : now.FromVersion is not null ? "Something else is in the old place now. Move that first, then try again."
            : null;
        if (problem is null)
        {
            string home = Path.GetDirectoryName(move.Path)!;
            problem = Links.Find(home) ?? Links.Find(move.Destination);
            if (problem is null)
            {
                Directory.CreateDirectory(home);
                bool copies = !move.IsRename && IsOtherDrive(move.Destination, home);
                problem = CheckPlaces(move.Destination, move.Path) ?? RecycleStepHandler.CheckRealPlace(move.Path, guard) ?? (move.IsRename ? null : CheckContent(move.Destination, move.Path, copies));
                if (problem is null && Transfer(move.Destination, move.Path, copies, activity, cancellation) is { } note)
                {
                    problem = "It is back in the old place. " + note;
                }
            }
        }

        if (problem is not null)
        {
            throw new IOException(problem);
        }
    }

    private static string? CheckPlaces(string from, string to)
    {
        string folder = Path.GetDirectoryName(to)!;
        return Links.Find(from) ?? Links.Find(folder)
            ?? (Kernel32.IsNetworkDrive(from) || Kernel32.IsNetworkDrive(folder) ? "Network drives are not supported."
                : !Directory.Exists(folder) ? "The folder " + folder + " is not there."
                : !string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && Path.Exists(to) ? "Something with this name is already there."
                : null);
    }

    private static string? CheckContent(string from, string to, bool copies)
    {
        Item? item = Read(from);
        if (item is null)
        {
            return "It is no longer there.";
        }

        if (item.HasOnlineOnly)
        {
            return "Some of it is only online, and moving it would download it. Choose \"Always keep on this device\" in File Explorer first.";
        }

        if (!copies)
        {
            return null;
        }

        string folder = Path.GetDirectoryName(to)!;
        long needed = SpaceNeeded(item, folder);
        long free = Kernel32.FreeBytes(folder);
        return item.HasUnreadable ? "Some folders in it could not be read, so a copy would be incomplete."
            : item.HasLinks ? "It contains links to other places, which SystemLens does not copy to another drive."
            : item.LargestFile > LargestFileOnFat32 && Kernel32.FileSystemOf(folder).StartsWith("FAT", StringComparison.Ordinal) ? "It contains a file over 4 GB, which is too large for the file system of that drive."
            : needed > free ? $"It needs {Format.Bytes(needed)}, and only {Format.Bytes(free)} is free there."
            : null;
    }

    private static long SpaceNeeded(Item? item, string folder)
    {
        if (item is null)
        {
            return 0;
        }

        // Files fill whole clusters, and those can be much larger on the other drive.
        long cluster = Kernel32.ClusterBytes(folder);
        return item.Files.Sum(f => (f.Bytes + cluster - 1) / cluster * cluster) + (cluster * item.Folders.Count);
    }

    /// <returns>Something the user has to know although the move worked, or null.</returns>
    private static string? Transfer(string from, string to, bool copies, IProgress<string> activity, CancellationToken cancellation)
    {
        if (!copies)
        {
            cancellation.ThrowIfCancellationRequested();
            Kernel32.Move(from, to);
            return null;
        }

        Item item = Read(from) ?? throw new IOException("It is no longer there.");
        var copy = new DriveCopy(item, from, to, activity, cancellation);
        copy.Run();
        return copy.RemoveOriginal();
    }

    /// <summary>Everything the handler needs to know about one file or folder.</summary>
    internal static Item? Read(string path, bool exactName = false)
    {
        if (exactName && Path.GetDirectoryName(path) is { } parent
            && (!Directory.Exists(parent) || !new DirectoryInfo(parent).EnumerateFileSystemInfos().Any(i => i.Name == Path.GetFileName(path))))
        {
            return null;
        }

        var file = new FileInfo(path);
        if (file.Exists)
        {
            return new Item(
                [new ItemFile("", file.Length, file.LastWriteTimeUtc.Ticks)],
                [],
                $"{Format.Bytes(file.Length)}, changed {file.LastWriteTime:d}")
            {
                HasOnlineOnly = SharedFileContent.IsOnlineOnly(file.Attributes),
                HasLinks = file.LinkTarget is not null,
            };
        }

        if (!Directory.Exists(path))
        {
            return null;
        }

        DirectoryNode root = new StorageScanner(new WindowsDirectoryReader(), 2).Scan(path, null, CancellationToken.None).Root;
        var files = new List<ItemFile>();
        var folders = new List<string>();
        bool onlineOnly = false, links = false, unreadable = false;
        void Add(DirectoryNode node, string relative)
        {
            folders.Add(relative);
            onlineOnly |= node.Status == DirectoryStatus.OnlineOnly;
            links |= node.Status == DirectoryStatus.LinkNotFollowed;
            unreadable |= node.Status is DirectoryStatus.AccessDenied or DirectoryStatus.Failed;
            foreach (FileEntry entry in node.Files)
            {
                onlineOnly |= (entry.Traits & FileTraits.OnlineOnly) != 0;
                links |= (entry.Traits & FileTraits.Link) != 0;
                files.Add(new ItemFile(Path.Combine(relative, entry.Name), entry.LogicalBytes, entry.LastWriteUtcTicks));
            }

            foreach (DirectoryNode child in node.Directories)
            {
                Add(child, Path.Combine(relative, child.Name));
            }
        }

        Add(root, "");
        return new Item(files, folders, $"{Format.Plural(root.FileCount, "file", "files")}, {Format.Bytes(root.AllocatedBytes)}")
        {
            HasOnlineOnly = onlineOnly,
            HasLinks = links,
            HasUnreadable = unreadable,
        };
    }

    /// <param name="Rounded">What the item looks like on a drive that rounds times. Only there until the move has finished, because then the real times are known.</param>
    internal sealed record RestoreInfo(string From, string To, string Version, string[]? Rounded = null)
    {
        public bool Fits(string version) => version == Version || Rounded?.Contains(version) == true;
    }

    /// <param name="Name">Path inside the moved folder, or empty when the item itself is a file.</param>
    internal readonly record struct ItemFile(string Name, long Bytes, long WrittenTicks);

    /// <param name="Folders">Paths inside the item, parents first. The empty path is the item itself, and a file has none.</param>
    internal sealed record Item(IReadOnlyList<ItemFile> Files, IReadOnlyList<string> Folders, string Description)
    {
        public bool HasOnlineOnly { get; init; }
        public bool HasLinks { get; init; }
        public bool HasUnreadable { get; init; }
        public long LargestFile => Files.Count == 0 ? 0 : Files.Max(f => f.Bytes);

        /// <summary>Changes with any name, size or write time.</summary>
        public string Version { get; } = Fingerprint(Files, Folders, withTimes: true);

        /// <summary>Names and sizes, which stay the same on every kind of drive.</summary>
        public string Shape { get; } = Fingerprint(Files, Folders, withTimes: false);

        /// <summary>What <see cref="Version"/> becomes on a drive that stores times in larger steps.</summary>
        public string RoundedVersion(long unit, bool up) =>
            Fingerprint([.. Files.Select(f => f with { WrittenTicks = (f.WrittenTicks + (up ? unit - 1 : 0)) / unit * unit })], Folders, withTimes: true);

        private static string Fingerprint(IReadOnlyList<ItemFile> files, IReadOnlyList<string> folders, bool withTimes)
        {
            IEnumerable<string> lines = folders.Select(f => "d|" + f)
                .Concat(files.Select(f => string.Create(CultureInfo.InvariantCulture, $"f|{f.Name}|{f.Bytes}|{(withTimes ? f.WrittenTicks : 0)}")))
                .Order(StringComparer.Ordinal);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (string line in lines)
            {
                hash.AppendData(MemoryMarshal.AsBytes(line.AsSpan()));
                hash.AppendData([0, 0]);
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
    }

    /// <summary>What is at the old and the new place, as one token. Null means nothing is there.</summary>
    private readonly record struct Places(string? FromVersion, string? FromShape, string? ToVersion, string? ToShape)
    {
        public override string ToString() => string.Join('|', FromVersion, FromShape, ToVersion, ToShape);

        public static Places Parse(string token)
        {
            string?[] parts = [.. token.Split('|').Select(p => p.Length == 0 ? null : p)];
            return parts.Length == 4 ? new Places(parts[0], parts[1], parts[2], parts[3]) : default;
        }
    }
}
