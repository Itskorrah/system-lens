using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SystemLens.Core.Knowledge;

public sealed record TopicSource(string Title, string Url);

public sealed record Topic
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Summary { get; init; }
    /// <summary>Sentences with {placeholders} filled from this PC. A sentence with an unknown value is left out.</summary>
    public IReadOnlyList<string> OnThisPc { get; init; } = [];
    public required string Normal { get; init; }
    public IReadOnlyList<string> Options { get; init; } = [];
    public required string Technical { get; init; }
    public required IReadOnlyList<TopicSource> Sources { get; init; }
    public IReadOnlyList<string> Related { get; init; } = [];
    /// <summary>File names of the Windows processes this topic explains.</summary>
    public IReadOnlyList<string> Processes { get; init; } = [];
}

public sealed partial class KnowledgeBase
{
    private readonly Dictionary<string, Topic> _topics;
    private readonly Dictionary<string, Topic> _byProcess;

    private KnowledgeBase(int version, IEnumerable<Topic> topics)
    {
        Version = version;
        _topics = topics.ToDictionary(t => t.Id);
        _byProcess = _topics.Values.SelectMany(t => t.Processes.Select(p => (p, t))).ToDictionary(x => x.p, x => x.t, StringComparer.OrdinalIgnoreCase);
    }

    public int Version { get; }

    public IReadOnlyCollection<Topic> Topics => _topics.Values;

    public Topic? Find(string id) => _topics.GetValueOrDefault(id);

    /// <summary>Goes by name only, so it says what a process with this name normally is, not that this one is genuine.</summary>
    public Topic? ForProcess(string name) => _byProcess.GetValueOrDefault(name);

    /// <summary>Each area keeps its topics in a file of its own, such as topics-hardware.json. They are one knowledge base.</summary>
    public static KnowledgeBase Load()
    {
        var assembly = Assembly.GetExecutingAssembly();
        KnowledgeFile[] files = [.. assembly.GetManifestResourceNames().Where(n => n.StartsWith("topics", StringComparison.Ordinal)).Order(StringComparer.Ordinal).Select(name =>
        {
            using Stream stream = assembly.GetManifestResourceStream(name)!;
            return JsonSerializer.Deserialize<KnowledgeFile>(stream, JsonSerializerOptions.Web) ?? throw new InvalidOperationException($"The knowledge base {name} is empty.");
        })];
        return files.Length == 0 ? throw new InvalidOperationException("The knowledge base is missing from the build.") : new KnowledgeBase(files.Max(f => f.Version), files.SelectMany(f => f.Topics));
    }

    /// <summary>Fills in the sentences whose every placeholder has a value.</summary>
    public static IReadOnlyList<string> Personalise(Topic topic, IReadOnlyDictionary<string, string> values)
    {
        var sentences = new List<string>();
        foreach (string template in topic.OnThisPc)
        {
            bool complete = true;
            string text = Placeholder().Replace(template, match =>
            {
                if (values.TryGetValue(match.Groups[1].Value, out string? value))
                {
                    return value;
                }

                complete = false;
                return "";
            });
            if (complete)
            {
                sentences.Add(text);
            }
        }

        return sentences;
    }

    [GeneratedRegex(@"\{([a-z.]+)\}")]
    public static partial Regex Placeholder();

    private sealed record KnowledgeFile(int Version, IReadOnlyList<Topic> Topics);
}

/// <summary>Names of the live values topics may use. A test checks that every placeholder is one of these.</summary>
public static class LiveValues
{
    public const string CpuName = "cpu.name";
    public const string CpuPercent = "cpu.percent";
    public const string CpuThreads = "cpu.threads";
    public const string CpuTop = "cpu.top";
    public const string MemoryTotal = "memory.total";
    public const string MemoryInUse = "memory.inuse";
    public const string MemoryAvailable = "memory.available";
    public const string MemoryCached = "memory.cached";
    public const string MemoryCommitted = "memory.committed";
    public const string MemoryLimit = "memory.limit";
    public const string MemoryTop = "memory.top";
    public const string MemoryCompressed = "memory.compressed";
    public const string DiskActive = "disk.active";
    public const string GpuName = "gpu.name";
    public const string GpuPercent = "gpu.percent";
    public const string DriveFree = "drive.free";
    public const string DriveTotal = "drive.total";
    public const string StartupOn = "startup.on";
    public const string StartupTotal = "startup.total";
    public const string Uptime = "uptime";
    public const string WindowsVersion = "windows.version";
    public const string ScanExtraLinks = "scan.links";
    public const string ScanOnlineOnly = "scan.online";

    public static IReadOnlySet<string> All { get; } = typeof(LiveValues)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToHashSet();
}
