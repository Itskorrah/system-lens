using System.Buffers;
using System.Security.Cryptography;

namespace SystemLens.Core.Storage;

public sealed record DuplicateGroup(string Sha256, long FileBytes, IReadOnlyList<FoundFile> Files)
{
    /// <summary>Space held by every copy after the first.</summary>
    public long ReclaimableBytes => Files.Skip(1).Sum(f => f.Entry.AllocatedBytes);
}

public sealed record DuplicateProgress(int FilesChecked, int FilesToCheck, long BytesRead);

public sealed record DuplicateResult(IReadOnlyList<DuplicateGroup> Groups, int FilesSkipped, bool WasCancelled);

public interface IFileContent
{
    /// <summary>Opens for reading while letting other programs keep reading, writing and deleting.</summary>
    Stream Open(string path);
}

/// <summary>
/// Finds files with identical content. Size narrows the candidates, a sample of the start and end narrows
/// them again, and only a full SHA-256 match counts. Hard links and online-only files are excluded because
/// removing one frees nothing.
/// </summary>
public sealed class DuplicateFinder(IFileContent content)
{
    private const int SampleBytes = 64 * 1024;

    public DuplicateResult Find(DirectoryNode root, long minimumBytes, IProgress<DuplicateProgress>? progress, CancellationToken cancellation)
    {
        List<FoundFile>[] bySize = [.. Candidates(root, Math.Max(1, minimumBytes))
            .GroupBy(f => f.Entry.LogicalBytes)
            .Select(g => g.ToList())
            .Where(g => g.Count > 1)
            .OrderByDescending(g => g[0].Entry.LogicalBytes * g.Count)];

        int toCheck = bySize.Sum(g => g.Count);
        int done = 0;
        int skipped = 0;
        long read = 0;
        var groups = new List<DuplicateGroup>();
        foreach (List<FoundFile> sameSize in bySize)
        {
            if (cancellation.IsCancellationRequested)
            {
                break;
            }

            var bySample = new Dictionary<string, List<FoundFile>>();
            foreach (FoundFile file in sameSize)
            {
                Collect(bySample, file, full: false);
                progress?.Report(new DuplicateProgress(++done, toCheck, read));
            }

            foreach (List<FoundFile> sameSample in bySample.Values.Where(g => g.Count > 1))
            {
                var byHash = new Dictionary<string, List<FoundFile>>();
                foreach (FoundFile file in sameSample)
                {
                    Collect(byHash, file, full: true);
                    progress?.Report(new DuplicateProgress(done, toCheck, read));
                }

                groups.AddRange(byHash.Where(g => g.Value.Count > 1).Select(g => new DuplicateGroup(
                    g.Key,
                    g.Value[0].Entry.LogicalBytes,
                    [.. g.Value.OrderBy(f => f.Entry.LastWriteUtcTicks).ThenBy(f => f.FullPath, StringComparer.OrdinalIgnoreCase)])));
            }
        }

        return new DuplicateResult([.. groups.OrderByDescending(g => g.ReclaimableBytes)], skipped, cancellation.IsCancellationRequested);

        void Collect(Dictionary<string, List<FoundFile>> into, FoundFile file, bool full)
        {
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            try
            {
                string hash = Hash(file, full, ref read, cancellation);
                (into.TryGetValue(hash, out List<FoundFile>? list) ? list : into[hash] = []).Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skipped++;
            }
            catch (OperationCanceledException)
            {
                // The outer loop sees the token. A half-read file must not join a group.
            }
        }
    }

    private static IEnumerable<FoundFile> Candidates(DirectoryNode root, long minimumBytes)
    {
        const FileTraits excluded = FileTraits.HasOtherNames | FileTraits.OnlineOnly | FileTraits.Link;
        foreach (DirectoryNode node in root.SelfAndDescendants())
        {
            foreach (FileEntry file in node.Files)
            {
                if (file.LogicalBytes >= minimumBytes && (file.Traits & excluded) == 0)
                {
                    yield return new FoundFile(node, file);
                }
            }
        }
    }

    private string Hash(FoundFile file, bool full, ref long read, CancellationToken cancellation)
    {
        using Stream stream = content.Open(file.FullPath);
        if (stream.Length != file.Entry.LogicalBytes)
        {
            throw new IOException("The file changed size since the scan.");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(full ? 1024 * 1024 : SampleBytes);
        try
        {
            if (full)
            {
                long total = 0;
                int count;
                while ((count = stream.Read(buffer)) > 0)
                {
                    cancellation.ThrowIfCancellationRequested();
                    hash.AppendData(buffer.AsSpan(0, count));
                    total += count;
                    read += count;
                }

                if (total != file.Entry.LogicalBytes)
                {
                    throw new IOException("The file changed while it was being read.");
                }
            }
            else
            {
                AppendSample(stream, hash, buffer, ref read);
                if (stream.Length > SampleBytes)
                {
                    stream.Seek(-SampleBytes, SeekOrigin.End);
                    AppendSample(stream, hash, buffer, ref read);
                }
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void AppendSample(Stream stream, IncrementalHash hash, byte[] buffer, ref long read)
    {
        int count = stream.ReadAtLeast(buffer.AsSpan(0, SampleBytes), SampleBytes, throwOnEndOfStream: false);
        hash.AppendData(buffer.AsSpan(0, count));
        read += count;
    }
}
