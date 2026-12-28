using System.IO;
using System.Text;
using SystemLens.Core.Storage;

namespace SystemLens.App.Demo;

/// <summary>A made-up drive with realistic proportions, including a hard link, online-only files and duplicates.</summary>
internal sealed class DemoDisk : IDirectoryReader, IFileContent
{
    public const string Profile = @"C:\Users\Alex";
    public const string LocalAppData = Profile + @"\AppData\Local";
    public const long FreeOnC = 368L << 30;
    public const long StickBytes = 58L << 30;
    private const long GB = 1L << 30;
    private const long MB = 1L << 20;
    private readonly Dictionary<string, List<RawEntry>> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hidden = new(StringComparer.OrdinalIgnoreCase);
    private readonly Random _random = new(3);
    private ulong _nextId = 1;
    private readonly Dictionary<char, long> _free = new() { ['C'] = FreeOnC, ['D'] = 1204L << 30, ['E'] = 41L << 30 };

    public DemoDisk()
    {
        Folder(@"C:\");
        Folder(@"D:\");
        Folder(@"E:\");
        Many(@"C:\Windows\System32", "module{0:000}.dll", 700, 12.6 * GB);
        Many(@"C:\Windows\WinSxS\Store", "component{0:000}.dll", 600, 9.1 * GB);
        Many(@"C:\Windows\Installer", "{0:x6}.msi", 60, 3.2 * GB);
        Many(@"C:\Windows\SoftwareDistribution\Download", "update{0}.cab", 14, 2.4 * GB);
        File(@"C:\pagefile.sys", 9 * GB, 0);
        File(@"C:\hiberfil.sys", (long)(12.8 * GB), 0);
        Many(@"C:\Program Files\Photo Studio", "library{0:00}.dll", 90, 3.8 * GB);
        Many(@"C:\Program Files\Code Editor", "resource{0:000}.pak", 60, 0.4 * GB);
        Many(@"C:\Program Files\Web Browser", "chunk{0:00}.pak", 30, 0.6 * GB);
        string games = @"C:\Games";
        Many(games + @"\Star Courier\Content", "world{0:00}.pak", 26, 86 * GB);
        Many(games + @"\Harbour Lights\data", "scene{0:00}.assets", 34, 41 * GB);
        Many(games + @"\Trail Runner\base", "pack{0}.vpk", 18, 27 * GB);
        Many(Profile + @"\Videos\Camera", "GX01{0:0000}.mp4", 44, 118 * GB);
        Many(Profile + @"\Videos\Edits", "project {0}.mov", 9, 63 * GB);
        Many(Profile + @"\Pictures\2025", "IMG_{0:0000}.dng", 820, 34 * GB);
        Many(Profile + @"\Pictures\2024", "IMG_{0:0000}.jpg", 1400, 11 * GB);
        Many(Profile + @"\Documents\Work", "report {0}.pdf", 180, 2.1 * GB);
        Many(Profile + @"\Music", "track {0:000}.flac", 420, 14 * GB);
        Many(Profile + @"\source\shop-app\node_modules", "bundle{0:000}.js", 600, 1.4 * GB);
        File(Profile + @"\source\shop-app\package.json", MB / 256, 9);
        File(Profile + @"\source\old-portfolio\package.json", MB / 256, 610);
        Many(Profile + @"\source\old-portfolio\node_modules", "module{0:000}.js", 300, 0.8 * GB);
        File(Profile + @"\source\inventory\Inventory.csproj", MB / 256, 34);
        Many(Profile + @"\source\inventory\bin", "output{0:00}.dll", 40, 0.6 * GB);
        Many(Profile + @"\source\inventory\obj", "part{0:00}.cache", 30, 0.2 * GB);
        File(Profile + @"\source\ml-notes\requirements.txt", MB / 256, 21);
        File(Profile + @"\source\ml-notes\.venv\pyvenv.cfg", MB / 256, 21);
        Many(Profile + @"\source\ml-notes\.venv\Lib", "package{0:00}.pyd", 50, 5.2 * GB);
        Many(Profile + @"\source\shop-app\.git\objects", "pack-{0:x8}.pack", 5, 0.9 * GB);
        Many(Profile + @"\source\ml-notes\models", "weights-{0}.safetensors", 3, 21 * GB);
        Many(LocalAppData + @"\Docker\wsl\disk", "docker_data{0}.vhdx", 1, 58 * GB);
        Many(LocalAppData + @"\npm-cache\_cacache\content-v2", "{0:x8}.tgz", 700, 3.6 * GB);
        Many(LocalAppData + @"\pip\cache\http-v2", "{0:x8}.whl", 60, 1.9 * GB);
        Many(LocalAppData + @"\D3DSCache\a81f", "shader{0}.val", 24, 0.7 * GB);
        Many(LocalAppData + @"\Temp\setup-7f21", "part{0}.cab", 8, 2.2 * GB, ageDays: 60);
        Many(LocalAppData + @"\Temp\preview-cache", "frame{0:000}.tmp", 300, 1.1 * GB, ageDays: 30);
        Many(LocalAppData + @"\Temp\active-session", "work{0}.tmp", 4, 0.3 * GB, ageDays: 0);
        Many(LocalAppData + @"\CrashDumps", "PhotoStudio.exe.{0}.dmp", 4, 1.6 * GB, ageDays: 12);
        for (int i = 0; i < 30; i++)
        {
            Add(Profile + @"\OneDrive\Shared", new RawEntry($"holiday {i:00}.mp4", false, (FileAttributes)0x400000, 0, (long)(0.8 * GB), 0, Ticks(200), _nextId++));
        }

        ulong shared = _nextId++;
        File(Profile + @"\Downloads\windows-image.iso", 1400 * MB, 140, shared);
        File(Profile + @"\Documents\Backups\windows-image.iso", 1400 * MB, 90);
        File(Profile + @"\Downloads\PhotoStudio-Setup.exe", 310 * MB, 160);
        File(Profile + @"\Downloads\PhotoStudio-Setup (1).exe", 310 * MB, 158);
        File(Profile + @"\Desktop\Install\PhotoStudio-Setup.exe", 310 * MB, 120);
        File(Profile + @"\Downloads\holiday-photos.zip", (long)(3.1 * GB), 75);
        Many(@"D:\Archive", "backup-{0:00}.7z", 12, 659 * GB);
        Many(@"E:\Trip photos", "P{0:0000}.jpg", 340, 2.6 * GB);
        Many(@"E:\Old backup", "part{0:00}.zip", 24, 13.4 * GB);
        File(@"E:\presentation.pptx", 38 * MB, 12);
        foreach ((string project, int age) in new[] { ("shop-app", 4), ("ml-notes", 21), ("inventory", 34), ("old-portfolio", 610), ("recipes", 19), ("trip-planner", 88) })
        {
            File($@"{Profile}\source\{project}\.git\HEAD", MB / 256, age);
        }

        File(Profile + @"\source\shop-app\package-lock.json", MB / 2, 9);
        File(Profile + @"\source\old-portfolio\package-lock.json", MB / 4, 610);
        File(Profile + @"\source\recipes\requirements.txt", MB / 256, 19);
        File(Profile + @"\source\trip-planner\pnpm-lock.yaml", MB / 4, 88);
        Many(Profile + @"\.nuget\packages\library", "{0:x8}.dll", 80, 2.7 * GB);
    }

    public void Hide(string path, bool hidden)
    {
        lock (_hidden)
        {
            _ = hidden ? _hidden.Add(path) : _hidden.Remove(path);
        }
    }

    public bool Exists(string path, bool exact = false)
    {
        lock (_hidden)
        {
            return !_hidden.Contains(path) && Path.GetDirectoryName(path) is { } parent
                && _folders.TryGetValue(parent, out List<RawEntry>? entries)
                && entries.Exists(e => e.Name.Equals(Path.GetFileName(path), exact ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        }
    }

    public long FreeBytes(string path)
    {
        lock (_hidden)
        {
            return _free.GetValueOrDefault(char.ToUpperInvariant(path[0]));
        }
    }

    public void Delete(string path, long bytes)
    {
        lock (_hidden)
        {
            _hidden.Add(path);
            _free[char.ToUpperInvariant(path[0])] += bytes;
        }
    }

    public void Move(string from, string to, long bytes)
    {
        lock (_hidden)
        {
            List<RawEntry> source = _folders[Path.GetDirectoryName(from)!];
            RawEntry entry = source.First(e => e.Name.Equals(Path.GetFileName(from), StringComparison.OrdinalIgnoreCase));
            source.Remove(entry);
            _folders[Path.GetDirectoryName(to)!].Add(entry with { Name = Path.GetFileName(to) });
            foreach (string folder in _folders.Keys.Where(k => k.Equals(from, StringComparison.OrdinalIgnoreCase) || k.StartsWith(from + '\\', StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _folders.Remove(folder, out List<RawEntry>? entries);
                _folders[to + folder[from.Length..]] = entries!;
            }

            if (from[0] != to[0])
            {
                _free[char.ToUpperInvariant(from[0])] += bytes;
                _free[char.ToUpperInvariant(to[0])] -= bytes;
            }
        }
    }

    public void Read(string path, List<RawEntry> entries)
    {
        lock (_hidden)
        {
            if (!_folders.TryGetValue(path, out List<RawEntry>? found))
            {
                throw new DirectoryNotFoundException(path);
            }

            entries.AddRange(found.Where(e => !_hidden.Contains(Path.Combine(path, e.Name))));
        }
    }

    /// <summary>Content depends on name and size, ignoring a "(1)" suffix, so the demo has true duplicates.</summary>
    public Stream Open(string path)
    {
        string name = Path.GetFileName(path).Replace(" (1)", "", StringComparison.Ordinal);
        long size = _folders[Path.GetDirectoryName(path)!].First(e => e.Name == Path.GetFileName(path)).LogicalBytes;
        return new PatternStream(Encoding.UTF8.GetBytes(name), size);
    }

    private static long Ticks(int ageDays) => DateTime.UtcNow.Date.AddDays(-ageDays).AddHours(ageDays == 0 ? DateTime.UtcNow.Hour : 9).Ticks;

    private void Many(string folder, string pattern, int count, double totalBytes, int? ageDays = null)
    {
        double[] weights = [.. Enumerable.Range(0, count).Select(_ => 0.15 + Math.Pow(_random.NextDouble(), 3))];
        double sum = weights.Sum();
        for (int i = 0; i < count; i++)
        {
            File(Path.Combine(folder, string.Format(System.Globalization.CultureInfo.InvariantCulture, pattern, i + 1)), (long)(totalBytes * weights[i] / sum), ageDays ?? _random.Next(20, 700));
        }
    }

    private void File(string path, long bytes, int ageDays, ulong? id = null) =>
        Add(Path.GetDirectoryName(path)!, new RawEntry(Path.GetFileName(path), false, FileAttributes.Normal, 0, bytes, (bytes + 4095) / 4096 * 4096, Ticks(ageDays), id ?? _nextId++));

    private void Add(string folder, RawEntry entry)
    {
        Folder(folder);
        _folders[folder].Add(entry);
    }

    private void Folder(string path)
    {
        if (_folders.TryAdd(path, []) && Path.GetDirectoryName(path) is { } parent)
        {
            Folder(parent);
            _folders[parent].Add(new RawEntry(Path.GetFileName(path), true, FileAttributes.Directory, 0, 0, 0, 0, 0));
        }
    }

    /// <summary>Repeats a short pattern at the start of each read, so equal names and sizes give equal content.</summary>
    private sealed class PatternStream(byte[] pattern, long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, length - Position);
            buffer.AsSpan(offset, n).Clear();
            pattern.AsSpan(0, Math.Min(n, pattern.Length)).CopyTo(buffer.AsSpan(offset, n));

            Position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => Position + offset, _ => length + offset };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
