using System.Text;
using SystemLens.Core.Storage;

namespace SystemLens.Core.Tests;

/// <summary>An in-memory folder tree, so odd file system cases need no real disk.</summary>
internal sealed class FakeDisk : IDirectoryReader, IFileContent
{
    public const uint Junction = 0xA000_0003;
    public const uint CloudFolder = 0x9000_001A;
    private readonly Dictionary<string, List<RawEntry>> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, byte[]> _contents = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Denied { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Opened { get; } = [];
    public Action<string>? OnRead { get; set; }

    public FakeDisk Folder(string path, FileAttributes attributes = 0, uint tag = 0)
    {
        _folders.TryAdd(path, []);
        if (Path.GetDirectoryName(path) is { } parent)
        {
            if (!_folders.ContainsKey(parent))
            {
                Folder(parent);
            }

            _folders[parent].Add(new RawEntry(Path.GetFileName(path), true, FileAttributes.Directory | attributes, tag, 0, 0, 0, 0));
        }

        return this;
    }

    public FakeDisk File(string path, long size, ulong id = 0, FileAttributes attributes = 0, long? allocated = null, byte[]? content = null, long writtenTicks = 0, long touchedTicks = 0)
    {
        string parent = Path.GetDirectoryName(path)!;
        if (!_folders.ContainsKey(parent))
        {
            Folder(parent);
        }

        _folders[parent].Add(new RawEntry(Path.GetFileName(path), false, attributes, 0, size, allocated ?? size, writtenTicks, id, touchedTicks));
        if (content is not null)
        {
            _contents[path] = content;
        }

        return this;
    }

    public void Replace(string path, byte[] content) => _contents[path] = content;

    public void Read(string path, List<RawEntry> entries)
    {
        OnRead?.Invoke(path);
        if (Denied.Contains(path))
        {
            throw new UnauthorizedAccessException("denied");
        }

        entries.AddRange(_folders.TryGetValue(path, out var found) ? found : throw new DirectoryNotFoundException(path));
    }

    public Stream Open(string path)
    {
        lock (Opened)
        {
            Opened.Add(path);
        }

        return _contents.TryGetValue(path, out byte[]? content) ? new MemoryStream(content) : throw new IOException("locked");
    }

    public ScanResult Scan(string root = @"C:\") => new StorageScanner(this, 4).Scan(root, null, CancellationToken.None);
}

public class ScannerTests
{
    [Fact]
    public void Totals_roll_up_and_sort_largest_first()
    {
        ScanResult scan = new FakeDisk().File(@"C:\small\a.txt", 10).File(@"C:\big\deep\b.txt", 500).File(@"C:\c.txt", 1).Scan();

        Assert.Equal(511, scan.Root.AllocatedBytes);
        Assert.Equal(3, scan.Root.FileCount);
        Assert.Equal(["big", "small"], scan.Root.Directories.Select(d => d.Name));
        Assert.Equal(@"C:\big\deep", scan.Root.Find(@"c:\BIG\deep\")!.FullPath);
        Assert.Null(scan.Root.Find(@"C:\bigger"));
    }

    [Fact]
    public void Hard_links_count_once_and_the_same_name_owns_them_every_time()
    {
        var disk = new FakeDisk();
        for (int i = 0; i < 50; i++)
        {
            disk.File($@"C:\sys\f{i}", 100, id: (ulong)i + 1).File($@"C:\win\f{i}", 100, id: (ulong)i + 1);
        }

        for (int run = 0; run < 20; run++)
        {
            ScanResult scan = disk.Scan();
            Assert.Equal(5000, scan.Root.AllocatedBytes);
            Assert.Equal(5000, scan.ExtraHardLinkBytes);
            Assert.Equal(50, scan.ExtraHardLinks);
            Assert.Equal(0, scan.Root.Find(@"C:\win")!.AllocatedBytes);
        }
    }

    [Fact]
    public void A_file_with_two_names_counts_at_its_largest_listed_size()
    {
        // Windows refreshes the listing only for the name that was used to write.
        ScanResult scan = new FakeDisk().File(@"C:\a", 0, id: 7, allocated: 4096).File(@"C:\b", 3_000_000, id: 7).Scan();
        Assert.Equal(3_000_000, scan.Root.AllocatedBytes);
    }

    [Fact]
    public void Files_without_an_id_are_never_taken_for_hard_links() =>
        Assert.Equal(20, new FakeDisk().File(@"D:\a", 10).File(@"D:\b", 10).Scan(@"D:\").Root.AllocatedBytes);

    [Fact]
    public void Junctions_are_not_followed_but_cloud_folders_are()
    {
        ScanResult scan = new FakeDisk()
            .Folder(@"C:\loop", FileAttributes.ReparsePoint, FakeDisk.Junction).File(@"C:\loop\never", 999)
            .Folder(@"C:\OneDrive", FileAttributes.ReparsePoint, FakeDisk.CloudFolder).File(@"C:\OneDrive\real", 7)
            .Scan();

        Assert.Equal(7, scan.Root.AllocatedBytes);
        Assert.Equal(DirectoryStatus.LinkNotFollowed, scan.Root.Find(@"C:\loop")!.Status);
    }

    [Fact]
    public void Denied_folders_are_reported_and_the_rest_is_still_counted()
    {
        var disk = new FakeDisk().File(@"C:\ok\a", 5).File(@"C:\secret\b", 5);
        disk.Denied.Add(@"C:\secret");
        ScanResult scan = disk.Scan();

        Assert.False(scan.WasCancelled);
        Assert.Equal(5, scan.Root.AllocatedBytes);
        Assert.Equal(1, scan.Root.UnreadableCount);
        Assert.Equal(DirectoryStatus.AccessDenied, scan.Root.Find(@"C:\secret")!.Status);
    }

    [Fact]
    public void A_denied_root_is_a_result_not_a_crash()
    {
        var disk = new FakeDisk().Folder(@"C:\");
        disk.Denied.Add(@"C:\");
        Assert.Equal(1, disk.Scan().Root.UnreadableCount);
    }

    [Fact]
    public void Cancelling_stops_and_marks_the_result_incomplete()
    {
        var disk = new FakeDisk();
        for (int i = 0; i < 500; i++)
        {
            disk.File($@"C:\d{i}\f", 1);
        }

        using var stop = new CancellationTokenSource();
        int reads = 0;
        disk.OnRead = _ =>
        {
            if (Interlocked.Increment(ref reads) == 20)
            {
                stop.Cancel();
            }
        };
        ScanResult scan = new StorageScanner(disk, 2).Scan(@"C:\", null, stop.Token);

        Assert.True(scan.WasCancelled);
        Assert.InRange(reads, 20, 30);
    }

    [Fact]
    public void Online_only_files_use_no_space_and_are_totalled_separately()
    {
        ScanResult scan = new FakeDisk().File(@"C:\cloud.mp4", 1000, attributes: (FileAttributes)0x400000, allocated: 0).Scan();
        Assert.Equal(0, scan.Root.AllocatedBytes);
        Assert.Equal(1000, scan.OnlineOnlyBytes);
    }

    [Fact]
    public void Largest_files_matches_a_full_sort()
    {
        var disk = new FakeDisk();
        var random = new Random(7);
        var sizes = new List<long>();
        for (int i = 0; i < 400; i++)
        {
            long size = random.Next(1, 100_000);
            sizes.Add(size);
            disk.File($@"C:\d{i % 17}\f{i}", size);
        }

        Assert.Equal(sizes.OrderDescending().Take(25), StorageQueries.LargestFiles(disk.Scan().Root, 25).Select(f => f.Entry.AllocatedBytes));
    }
}

public class TreemapTests
{
    [Theory]
    [InlineData(800, 600)]
    [InlineData(50, 900)]
    [InlineData(3, 3)]
    public void Areas_are_proportional_fill_the_box_and_do_not_overlap(double width, double height)
    {
        double[] weights = [600, 600, 400, 300, 200, 200, 100, 1];
        Box[] boxes = Treemap.Squarify(weights, new Box(5, 5, width, height));

        double total = weights.Sum();
        for (int i = 0; i < weights.Length; i++)
        {
            Assert.Equal(width * height * weights[i] / total, boxes[i].Width * boxes[i].Height, 3);
            Assert.True(boxes[i].X >= 4.999 && boxes[i].Y >= 4.999 && boxes[i].Right <= 5.001 + width && boxes[i].Bottom <= 5.001 + height);
            for (int j = i + 1; j < weights.Length; j++)
            {
                double x = Math.Min(boxes[i].Right, boxes[j].Right) - Math.Max(boxes[i].X, boxes[j].X);
                double y = Math.Min(boxes[i].Bottom, boxes[j].Bottom) - Math.Max(boxes[i].Y, boxes[j].Y);
                Assert.True(x < 1e-6 || y < 1e-6, $"{i} overlaps {j}");
            }
        }
    }

    [Fact]
    public void Small_items_fold_into_one_remainder_that_keeps_the_total()
    {
        var disk = new FakeDisk().File(@"C:\big", 1_000_000);
        for (int i = 0; i < 1000; i++)
        {
            disk.File($@"C:\t{i}", 10);
        }

        var cells = Treemap.Layout(disk.Scan().Root, new Box(0, 0, 400, 300));
        Assert.Equal(2, cells.Count);
        Assert.True(cells[^1].Rest);
        Assert.Equal(400 * 300, cells.Sum(c => c.Bounds.Width * c.Bounds.Height), 1);
    }

    [Fact]
    public void Empty_and_degenerate_input_gives_no_cells()
    {
        DirectoryNode root = new FakeDisk().Folder(@"C:\").Scan().Root;
        Assert.Empty(Treemap.Layout(root, new Box(0, 0, 100, 100)));
        Assert.Empty(Treemap.Layout(new FakeDisk().File(@"C:\a", 5).Scan().Root, new Box(0, 0, 0, 100)));
    }
}

public class DuplicateTests
{
    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    private static DuplicateResult Find(FakeDisk disk) => new DuplicateFinder(disk).Find(disk.Scan().Root, 1, null, CancellationToken.None);

    [Fact]
    public void Only_identical_content_counts_and_the_oldest_comes_first()
    {
        var disk = new FakeDisk()
            .File(@"C:\new", 4, content: Text("same"), writtenTicks: 20)
            .File(@"C:\old", 4, content: Text("same"), writtenTicks: 10)
            .File(@"C:\other", 4, content: Text("diff"));
        DuplicateGroup group = Assert.Single(Find(disk).Groups);
        Assert.Equal([@"C:\old", @"C:\new"], group.Files.Select(f => f.FullPath));
        Assert.Equal(4, group.ReclaimableBytes);
    }

    [Fact]
    public void A_difference_in_the_middle_of_a_large_file_is_noticed()
    {
        byte[] one = new byte[400_000];
        byte[] two = new byte[400_000];
        two[200_000] = 1;
        Assert.Empty(Find(new FakeDisk().File(@"C:\a", one.Length, content: one).File(@"C:\b", two.Length, content: two)).Groups);
    }

    [Fact]
    public void Hard_links_and_online_only_files_are_never_opened()
    {
        var disk = new FakeDisk()
            .File(@"C:\a", 4, id: 1, content: Text("same")).File(@"C:\link", 4, id: 1, content: Text("same"))
            .File(@"C:\cloud", 4, id: 2, attributes: (FileAttributes)0x400000, allocated: 0, content: Text("same"));
        Assert.Empty(Find(disk).Groups);
        Assert.Empty(disk.Opened);
    }

    [Fact]
    public void A_file_with_two_names_is_not_offered_even_when_a_separate_copy_exists()
    {
        var disk = new FakeDisk()
            .File(@"C:\a", 4, id: 1, content: Text("same")).File(@"C:\b", 4, id: 1, content: Text("same")).File(@"C:\c", 4, id: 2, content: Text("same"));
        Assert.Empty(Find(disk).Groups);
    }

    [Fact]
    public void Locked_or_resized_files_are_skipped_and_counted()
    {
        var disk = new FakeDisk()
            .File(@"C:\a", 4, content: Text("same")).File(@"C:\b", 4, content: Text("same"))
            .File(@"C:\locked", 4).File(@"C:\grew", 4, content: Text("same and more"));
        DuplicateResult result = Find(disk);
        Assert.Equal(2, Assert.Single(result.Groups).Files.Count);
        Assert.Equal(2, result.FilesSkipped);
    }
}

public class CleanupTests
{
    [Fact]
    public void Every_catalog_path_starts_at_a_known_folder_and_expands()
    {
        IReadOnlyDictionary<string, string> folders = PackageCaches.WithToolFolders(new Dictionary<string, string> { ["LocalAppData"] = @"C:\u\l", ["UserProfile"] = @"C:\u", ["Windows"] = @"C:\W", ["SystemDrive"] = "C:" }, _ => null);
        foreach (CleanupLocation location in CleanupCatalog.Load().Locations)
        {
            Assert.All(location.Paths, p => Assert.StartsWith("C:", CleanupCatalog.Expand(p, folders)));
            Assert.False(location.Disposal == CleanupDisposal.Guidance && location.Guidance is null, location.Id + " needs guidance");
            Assert.False(location.Disposal == CleanupDisposal.Recycle && location.MinimumAgeDays < 7, location.Id + " needs an age limit");
        }
    }

    [Fact]
    public void Freshly_unpacked_files_with_old_dates_are_held_back()
    {
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        long old = now.AddYears(-3).UtcTicks;
        var disk = new FakeDisk()
            .File(@"C:\Local\Temp\new.tmp", 5, writtenTicks: old, touchedTicks: now.AddMinutes(-1).UtcTicks)
            .File(@"C:\Local\Temp\setup\part.cab", 5, writtenTicks: old, touchedTicks: now.AddMinutes(-1).UtcTicks)
            .File(@"C:\Local\Temp\old.tmp", 5, writtenTicks: old);
        CleanupOpportunity temp = CleanupCatalog.Load().Measure(new StorageScanner(disk), new Dictionary<string, string> { ["LocalAppData"] = @"C:\Local" }, now, default).Single();
        Assert.Equal(@"C:\Local\Temp\old.tmp", Assert.Single(temp.Items).Path);
        Assert.Equal(2, temp.HeldBackItems);
    }

    [Fact]
    public void Unknown_or_missing_folders_are_refused()
    {
        Assert.Throws<FormatException>(() => CleanupCatalog.Expand(@"C:\anything", new Dictionary<string, string>()));
        Assert.Null(CleanupCatalog.Expand(@"{Nope}\x", new Dictionary<string, string>()));
        Assert.Null(CleanupCatalog.Expand(@"{Empty}\x", new Dictionary<string, string> { ["Empty"] = "" }));
    }
}
