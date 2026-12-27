using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SystemLens.Core.Storage;

public enum CleanupDisposal
{
    /// <summary>SystemLens can move the contents to the Recycle Bin.</summary>
    Recycle,
    /// <summary>The owner of the data has its own supported way to clear it. SystemLens only explains it.</summary>
    Guidance,
}

public sealed record CleanupLocation
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    /// <summary>Path templates such as "{LocalAppData}\\Temp". Only the known folder names in braces are expanded.</summary>
    public required IReadOnlyList<string> Paths { get; init; }
    public required string What { get; init; }
    public required string Consequence { get; init; }
    public required CleanupDisposal Disposal { get; init; }
    /// <summary>Only items untouched for this long are offered, because newer ones may be in use.</summary>
    public int MinimumAgeDays { get; init; }
    public string? Guidance { get; init; }
    public string? SettingsUri { get; init; }

    /// <summary>For a package cache, the files that show a project uses it: a name, an ending such as "*.csproj", or a name in a folder of the project.</summary>
    public IReadOnlyList<string> ProjectFiles { get; init; } = [];
}

public sealed record CleanupItem(string Path, bool IsDirectory, long Bytes, long FileCount, DateTimeOffset LastTouched);

public sealed record CleanupOpportunity(CleanupLocation Location, IReadOnlyList<CleanupItem> Items, long HeldBackBytes, int HeldBackItems)
{
    public long Bytes { get; } = Items.Sum(i => i.Bytes);
}

public sealed class CleanupCatalog
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public required int Version { get; init; }
    public required IReadOnlyList<CleanupLocation> Locations { get; init; }

    public static CleanupCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("cleanup-catalog.json")
            ?? throw new InvalidOperationException("The cleanup catalog is missing from the build.");
        return JsonSerializer.Deserialize<CleanupCatalog>(stream, Json)
            ?? throw new InvalidOperationException("The cleanup catalog is empty.");
    }

    /// <summary>Measures each catalog folder. An item is offered only when everything inside it is older than the age limit.</summary>
    public IReadOnlyList<CleanupOpportunity> Measure(StorageScanner scanner, IReadOnlyDictionary<string, string> knownFolders, DateTimeOffset now, CancellationToken cancellation)
    {
        var found = new List<CleanupOpportunity>();
        foreach (CleanupLocation location in Locations)
        {
            var items = new List<CleanupItem>();
            long heldBytes = 0;
            int heldItems = 0;
            foreach (string template in location.Paths)
            {
                if (cancellation.IsCancellationRequested)
                {
                    return found;
                }

                if (Expand(template, knownFolders) is not { } path)
                {
                    continue;
                }

                ScanResult scan = scanner.Scan(path, null, cancellation);
                if (scan.WasCancelled)
                {
                    return found;
                }

                if (scan.Root.Status != DirectoryStatus.Read)
                {
                    continue; // Missing on this PC, a link, or not readable.
                }

                foreach (CleanupItem item in TopLevelItems(scan.Root))
                {
                    if (now - item.LastTouched >= TimeSpan.FromDays(location.MinimumAgeDays))
                    {
                        items.Add(item);
                    }
                    else
                    {
                        heldBytes += item.Bytes;
                        heldItems++;
                    }
                }
            }

            if (items.Count > 0 || heldItems > 0)
            {
                found.Add(new CleanupOpportunity(location, [.. items.OrderByDescending(i => i.Bytes)], heldBytes, heldItems));
            }
        }

        return [.. found.OrderByDescending(o => o.Bytes)];
    }

    /// <summary>Returns null when the template names a folder this PC does not have.</summary>
    public static string? Expand(string template, IReadOnlyDictionary<string, string> knownFolders)
    {
        int close = template.IndexOf('}', StringComparison.Ordinal);
        if (template[0] != '{' || close < 0)
        {
            throw new FormatException("A cleanup path must start with a known folder: " + template);
        }

        return knownFolders.TryGetValue(template[1..close], out string? folder) && folder.Length > 0
            ? Path.GetFullPath(folder + template[(close + 1)..])
            : null;
    }

    private static IEnumerable<CleanupItem> TopLevelItems(DirectoryNode root)
    {
        foreach (FileEntry file in root.Files)
        {
            if ((file.Traits & (FileTraits.Link | FileTraits.OnlineOnly)) == 0)
            {
                yield return new CleanupItem(Path.Combine(root.FullPath, file.Name), false, file.CountedBytes, 1, new DateTimeOffset(file.TouchedUtcTicks, TimeSpan.Zero));
            }
        }

        foreach (DirectoryNode directory in root.Directories)
        {
            // Anything that was not fully read could hide a recent file or a link, so it is left alone.
            bool fullyRead = directory.SelfAndDescendants().All(d => d.Status == DirectoryStatus.Read);
            if (fullyRead && directory.FileCount > 0)
            {
                yield return new CleanupItem(directory.FullPath, true, directory.AllocatedBytes, directory.FileCount, LastTouched(directory));
            }
        }
    }

    private static DateTimeOffset LastTouched(DirectoryNode directory)
    {
        long newest = 0;
        foreach (DirectoryNode node in directory.SelfAndDescendants())
        {
            newest = Math.Max(newest, node.TouchedUtcTicks);
            foreach (FileEntry file in node.Files)
            {
                newest = Math.Max(newest, file.TouchedUtcTicks);
            }
        }

        return new DateTimeOffset(newest, TimeSpan.Zero);
    }
}
