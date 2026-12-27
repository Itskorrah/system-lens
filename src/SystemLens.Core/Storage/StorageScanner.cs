using System.Collections.Concurrent;
using System.Diagnostics;

namespace SystemLens.Core.Storage;

/// <summary>
/// Walks a folder tree in parallel, then totals it in one pass. It reads directory listings only
/// and never opens a file, so it cannot trigger a cloud download or be blocked by a locked file.
/// </summary>
public sealed class StorageScanner(IDirectoryReader reader, int? maxWorkers = null)
{
    // Windows attribute bits that .NET does not name.
    private const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    // Set on reparse tags that stand for another path: symbolic links and junctions. Cloud folders are not surrogates.
    private const uint NameSurrogate = 0x2000_0000;

    private readonly int _workers = Math.Max(1, maxWorkers ?? Math.Clamp(Environment.ProcessorCount / 2, 2, 8));

    public Task<ScanResult> ScanAsync(string rootPath, IProgress<ScanProgress>? progress, CancellationToken cancellation) =>
        Task.Factory.StartNew(() => Scan(rootPath, progress, cancellation), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>A cancelled scan returns what it has, marked as cancelled. Callers must not treat it as complete.</summary>
    public ScanResult Scan(string rootPath, IProgress<ScanProgress>? progress, CancellationToken cancellation)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var root = new DirectoryNode(rootPath, null);
        using var walk = new Walk(reader, progress, cancellation);
        walk.Run(root, _workers);

        // A folder that was queued but never read must not look like an empty one.
        bool cancelled = root.SelfAndDescendants().Any(d => d.Status == DirectoryStatus.Pending);
        var totals = new Totals();
        totals.Aggregate(root);
        return new ScanResult(root, startedAt, clock.Elapsed, cancelled)
        {
            ExtraHardLinkBytes = totals.ExtraLinkBytes,
            ExtraHardLinks = totals.ExtraLinks,
            OnlineOnlyBytes = totals.OnlineOnlyBytes,
            OnlineOnlyFiles = totals.OnlineOnlyFiles,
        };
    }

    private sealed class Walk(IDirectoryReader reader, IProgress<ScanProgress>? progress, CancellationToken cancellation) : IDisposable
    {
        // A stack keeps the queue short: finishing a branch is preferred over opening new ones.
        private readonly BlockingCollection<DirectoryNode> _queue = new(new ConcurrentStack<DirectoryNode>());
        private int _outstanding = 1;
        private long _files;
        private long _directories;
        private long _bytes;
        private long _nextReport;

        public void Run(DirectoryNode root, int workers)
        {
            _queue.Add(root, CancellationToken.None);
            var threads = new Thread[workers];
            for (int i = 0; i < workers; i++)
            {
                threads[i] = new Thread(Work) { IsBackground = true, Name = "Storage scan " + i, Priority = ThreadPriority.BelowNormal };
                threads[i].Start();
            }

            foreach (Thread thread in threads)
            {
                thread.Join();
            }

            progress?.Report(new ScanProgress(_files, _directories, _bytes, root.Name));
        }

        public void Dispose() => _queue.Dispose();

        private void Work()
        {
            var entries = new List<RawEntry>(256);
            foreach (DirectoryNode node in _queue.GetConsumingEnumerable())
            {
                if (!cancellation.IsCancellationRequested)
                {
                    ReadDirectory(node, entries);
                }

                if (Interlocked.Decrement(ref _outstanding) == 0)
                {
                    _queue.CompleteAdding();
                }
            }
        }

        private void ReadDirectory(DirectoryNode node, List<RawEntry> entries)
        {
            entries.Clear();
            string path = node.FullPath;
            try
            {
                reader.Read(path, entries);
            }
            catch (UnauthorizedAccessException ex)
            {
                node.Status = DirectoryStatus.AccessDenied;
                node.Error = ex.Message;
                return;
            }
            catch (IOException ex)
            {
                node.Status = DirectoryStatus.Failed;
                node.Error = ex.Message;
                return;
            }

            var directories = new List<DirectoryNode>();
            var files = new List<FileEntry>(entries.Count);
            long bytes = 0;
            foreach (RawEntry entry in entries)
            {
                bool isLink = (entry.Attributes & FileAttributes.ReparsePoint) != 0 && (entry.ReparseTag & NameSurrogate) != 0;
                if (entry.IsDirectory)
                {
                    var child = new DirectoryNode(entry.Name, node) { TouchedUtcTicks = Math.Max(entry.TouchedUtcTicks, entry.LastWriteUtcTicks) };
                    directories.Add(child);
                    child.Status = isLink ? DirectoryStatus.LinkNotFollowed
                        : (entry.Attributes & RecallOnOpen) != 0 ? DirectoryStatus.OnlineOnly
                        : DirectoryStatus.Pending;
                    continue;
                }

                FileTraits traits = FileTraits.None;
                if (isLink)
                {
                    traits |= FileTraits.Link;
                }

                if ((entry.Attributes & (RecallOnDataAccess | RecallOnOpen | FileAttributes.Offline)) != 0)
                {
                    traits |= FileTraits.OnlineOnly;
                }

                if ((entry.Attributes & FileAttributes.Compressed) != 0)
                {
                    traits |= FileTraits.Compressed;
                }

                files.Add(new FileEntry(entry.Name, entry.LogicalBytes, entry.AllocatedBytes, entry.LastWriteUtcTicks, Math.Max(entry.TouchedUtcTicks, entry.LastWriteUtcTicks), entry.FileId, traits));
                bytes += entry.AllocatedBytes;
            }

            node.Directories = [.. directories];
            node.Files = [.. files];
            node.Status = DirectoryStatus.Read;

            foreach (DirectoryNode child in directories)
            {
                if (child.Status == DirectoryStatus.Pending)
                {
                    Interlocked.Increment(ref _outstanding);
                    _queue.Add(child, CancellationToken.None);
                }
            }

            Interlocked.Add(ref _files, files.Count);
            Interlocked.Increment(ref _directories);
            Interlocked.Add(ref _bytes, bytes);
            Report(path);
        }

        private void Report(string path)
        {
            if (progress is null)
            {
                return;
            }

            long now = Environment.TickCount64;
            long due = Interlocked.Read(ref _nextReport);
            if (now >= due && Interlocked.CompareExchange(ref _nextReport, now + 100, due) == due)
            {
                progress.Report(new ScanProgress(Interlocked.Read(ref _files), Interlocked.Read(ref _directories), Interlocked.Read(ref _bytes), path));
            }
        }
    }

    private sealed class Totals
    {
        /// <summary>Files with more than one name, with the largest size listed for any of them. Windows refreshes only the name that was used to write.</summary>
        private readonly Dictionary<ulong, (long Allocated, long Logical, bool Counted)> _shared = [];

        public long ExtraLinkBytes { get; private set; }
        public long ExtraLinks { get; private set; }
        public long OnlineOnlyBytes { get; private set; }
        public long OnlineOnlyFiles { get; private set; }

        /// <summary>
        /// Runs after the walk, in path order, so the same tree always gives the same answer about
        /// which name of a hard-linked file owns the space.
        /// </summary>
        public void Aggregate(DirectoryNode root)
        {
            FindSharedFiles(root);
            var order = new List<DirectoryNode>();
            foreach (DirectoryNode node in OrderedPreorder(root))
            {
                order.Add(node);
                AddFiles(node);
            }

            for (int i = order.Count - 1; i >= 0; i--)
            {
                DirectoryNode node = order[i];
                if (node.Status is DirectoryStatus.AccessDenied or DirectoryStatus.Failed)
                {
                    node.UnreadableCount++;
                }

                if (node.Parent is { } parent && i > 0)
                {
                    parent.AllocatedBytes += node.AllocatedBytes;
                    parent.LogicalBytes += node.LogicalBytes;
                    parent.FileCount += node.FileCount;
                    parent.UnreadableCount += node.UnreadableCount;
                }
            }

            foreach (DirectoryNode node in order)
            {
                Array.Sort(node.Directories, static (a, b) => b.AllocatedBytes.CompareTo(a.AllocatedBytes));
                Array.Sort(node.Files, static (a, b) => b.CountedBytes.CompareTo(a.CountedBytes));
            }
        }

        private static IEnumerable<DirectoryNode> OrderedPreorder(DirectoryNode root)
        {
            var stack = new Stack<DirectoryNode>();
            stack.Push(root);
            while (stack.TryPop(out DirectoryNode? node))
            {
                Array.Sort(node.Directories, static (a, b) => string.CompareOrdinal(b.Name, a.Name));
                Array.Sort(node.Files, static (a, b) => string.CompareOrdinal(a.Name, b.Name));
                yield return node;
                foreach (DirectoryNode child in node.Directories)
                {
                    stack.Push(child);
                }
            }
        }

        private void FindSharedFiles(DirectoryNode root)
        {
            var seen = new HashSet<ulong>();
            foreach (FileEntry file in root.SelfAndDescendants().SelectMany(d => d.Files))
            {
                // File id 0 means the file system does not supply one (FAT, some network shares).
                if (file.FileId != 0 && !seen.Add(file.FileId))
                {
                    _shared[file.FileId] = default;
                }
            }

            if (_shared.Count == 0)
            {
                return;
            }

            foreach (FileEntry file in root.SelfAndDescendants().SelectMany(d => d.Files))
            {
                if (_shared.TryGetValue(file.FileId, out var largest))
                {
                    _shared[file.FileId] = (Math.Max(largest.Allocated, file.AllocatedBytes), Math.Max(largest.Logical, file.LogicalBytes), false);
                }
            }
        }

        private void AddFiles(DirectoryNode node)
        {
            for (int i = 0; i < node.Files.Length; i++)
            {
                ref FileEntry file = ref node.Files[i];

                if (_shared.TryGetValue(file.FileId, out var shared))
                {
                    file = file with { AllocatedBytes = shared.Allocated, LogicalBytes = shared.Logical, Traits = file.Traits | FileTraits.HasOtherNames };
                    if (shared.Counted)
                    {
                        file = file with { Traits = file.Traits | FileTraits.ExtraHardLink };
                        ExtraLinkBytes += file.AllocatedBytes;
                        ExtraLinks++;
                    }

                    _shared[file.FileId] = shared with { Counted = true };
                }

                if ((file.Traits & FileTraits.OnlineOnly) != 0)
                {
                    OnlineOnlyBytes += Math.Max(0, file.LogicalBytes - file.AllocatedBytes);
                    OnlineOnlyFiles++;
                }

                node.AllocatedBytes += file.CountedBytes;
                node.LogicalBytes += file.LogicalBytes;
                node.FileCount++;
            }
        }
    }
}
