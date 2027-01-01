using System.Text.RegularExpressions;
using SystemLens.Core.Devices;
using SystemLens.Core.Diagnostics;
using SystemLens.Core.History;
using SystemLens.Core.Knowledge;
using SystemLens.Core.Machine;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.Tests;

public class DiagnosticsTests
{
    private const long GB = 1L << 30;
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private static MachineProfile Healthy => new()
    {
        OperatingSystem = new OperatingSystemInfo("Windows 11 Pro", "25H2", 26200, 1, "x64", null, Now.AddDays(-2)),
        TotalMemoryBytes = 32 * GB,
        MemoryModules = [new MemoryModule("A1", 16 * GB, 6000, 6000, null)],
        Displays = [new DisplayInfo("Main display", 2560, 1440, 165, 165, true)],
        Drives = [new PhysicalDrive("Disk", DriveMedia.SolidState, "NVMe", 1000 * GB, DriveHealth.Healthy)],
        Volumes = [new VolumeInfo(@"C:\", "", "NTFS", 1000 * GB, 400 * GB, true)],
    };

    [Fact]
    public void A_hidden_finding_comes_back_when_something_newer_happens_or_it_gets_worse()
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        using var history = new HistoryStore(Path.Combine(folder, "history.db"));
        var hidden = new HiddenFindings(history);
        var finding = new Finding
        {
            RuleId = "rule",
            Subject = "C:",
            LatestEvent = Now,
            Level = FindingLevel.Opportunity,
            Confidence = Confidence.Measured,
            Title = "8 times",
            Meaning = "",
            Evidence = [],
            Limits = "",
            HowToCheck = "",
        };

        hidden.Hide(finding);

        Assert.True(new HiddenFindings(history).Hides(finding));
        Assert.True(hidden.Hides(finding with { Title = "7 times" })); // Old events drop out of the count.
        Assert.False(hidden.Hides(finding with { LatestEvent = Now.AddSeconds(5) })); // A recorded event is new.
        Assert.True(hidden.Hides(finding with { LatestEvent = Now.AddSeconds(5), TimeIsEstimated = true })); // The start time moves a little.
        Assert.False(hidden.Hides(finding with { LatestEvent = Now.AddHours(1) }));
        Assert.False(hidden.Hides(finding with { Level = FindingLevel.Attention }));
        Assert.False(hidden.Hides(finding with { Subject = "D:" }));

        hidden.Show(finding);
        Assert.False(hidden.Hides(finding));
    }

    [Fact]
    public void Two_drives_of_one_model_are_hidden_one_at_a_time()
    {
        var drive = new PhysicalDrive("Disk", DriveMedia.SolidState, "NVMe", GB, DriveHealth.Warning, "one");
        MachineProfile machine = Healthy with { Drives = [drive, drive with { Id = "two" }] };

        string[] subjects = [.. Evaluate(Facts(machine)).Where(f => f.RuleId == "storage.drive-health").Select(f => f.Subject)];

        Assert.Equal(2, subjects.Distinct().Count());
    }

    private static IReadOnlyList<Finding> Evaluate(SystemFacts facts) => DiagnosticEngine.CreateDefault().Evaluate(facts);

    private static SystemFacts Facts(MachineProfile? machine = null) => new() { Now = Now, Machine = machine ?? Healthy };

    private static SystemSample Sample(double availableShare, double commitShare) => new()
    {
        At = Now,
        Memory = new MemoryReading(32 * GB, (long)(32 * GB * availableShare), (long)(40 * GB * commitShare), 40 * GB, GB),
    };

    [Fact]
    public void What_Windows_did_not_report_is_named_once_and_not_counted()
    {
        DiagnosticEngine engine = DiagnosticEngine.CreateDefault();
        (int all, IReadOnlyList<string> _) = engine.Coverage(Facts(Healthy) with { Stability = [] });
        (int some, IReadOnlyList<string> missing) = engine.Coverage(Facts(Healthy) with { Stability = null });
        Assert.Equal(all - 2, some);
        Assert.Contains("recent errors", missing);
        Assert.Equal(missing.Distinct(), missing);
    }

    [Fact]
    public void A_nearly_full_usb_stick_is_not_a_problem() =>
        Assert.Empty(Evaluate(Facts(Healthy with { Volumes = [new VolumeInfo(@"E:\", "", "FAT32", 8 * GB, GB / 10, false) { IsRemovable = true }] })));

    [Fact]
    public void A_healthy_pc_gets_no_findings() => Assert.Empty(Evaluate(Facts()));

    [Fact]
    public void Busy_but_healthy_memory_is_not_reported() =>
        Assert.Empty(Evaluate(Facts() with { Recent = [.. Enumerable.Repeat(Sample(0.05, 0.6), 60)] }));

    [Fact]
    public void Memory_pressure_needs_sustained_evidence()
    {
        Assert.Empty(Evaluate(Facts() with { Recent = [.. Enumerable.Repeat(Sample(0.03, 0.95), 5)] }));
        Assert.Empty(Evaluate(Facts() with { Recent = [.. Enumerable.Repeat(Sample(0.5, 0.5), 40), .. Enumerable.Repeat(Sample(0.03, 0.95), 20)] }));
        Assert.Equal("memory.pressure", Assert.Single(Evaluate(Facts() with { Recent = [.. Enumerable.Repeat(Sample(0.03, 0.95), 60)] })).RuleId);
    }

    [Theory]
    [InlineData(8000, 300, false)] // 4% of a very large drive is still 300 GB.
    [InlineData(1000, 20, true)]
    [InlineData(100, 4, true)]
    public void Low_space_considers_both_share_and_amount(long totalGb, long freeGb, bool expected) =>
        Assert.Equal(expected, Evaluate(Facts(Healthy with { Volumes = [new VolumeInfo(@"C:\", "", "NTFS", totalGb * GB, freeGb * GB, true)] })).Count == 1);

    [Fact]
    public void One_unclean_shutdown_is_ignored_and_old_ones_expire()
    {
        StabilityEvent At(int days) => new(Now.AddDays(-days), StabilityKind.UnexpectedShutdown, null, null);
        Assert.Empty(Evaluate(Facts() with { Stability = [At(1)] }));
        Assert.Empty(Evaluate(Facts() with { Stability = [At(40), At(50), At(60)] }));
        Finding finding = Assert.Single(Evaluate(Facts() with { Stability = [At(1), At(2)] }));
        Assert.Equal(Confidence.Inferred, finding.Confidence);
    }

    [Fact]
    public void Storage_trend_survives_one_large_install_and_needs_enough_days()
    {
        VolumeRecord Day(int day, long free) => new(DateOnly.FromDateTime(Now.DateTime).AddDays(day), @"C:\", 1000 * GB, free * GB);
        var stable = Enumerable.Range(0, 14).Select(d => Day(d, d < 7 ? 300 : 200)).ToList();
        Assert.Empty(Evaluate(Facts() with { SystemVolumeHistory = stable }));
        Assert.Empty(Evaluate(Facts() with { SystemVolumeHistory = [Day(0, 50), Day(1, 40), Day(2, 30)] }));

        var falling = Enumerable.Range(0, 14).Select(d => Day(d, 100 - (3 * d))).ToList();
        Assert.Equal("storage.trend", Assert.Single(Evaluate(Facts() with { SystemVolumeHistory = falling })).RuleId);
    }

    [Fact]
    public void Refresh_rate_ignores_rounding_between_59_and_60()
    {
        MachineProfile With(int now, int best) => Healthy with { Displays = [new DisplayInfo("Main display", 1920, 1080, now, best, true)] };
        Assert.Empty(Evaluate(Facts(With(59, 60))));
        Assert.Single(Evaluate(Facts(With(60, 144))));
    }

    [Fact]
    public void Every_finding_explains_itself_and_points_to_a_real_topic()
    {
        var knowledge = KnowledgeBase.Load();
        StabilityEvent[] events = [.. Enumerable.Range(1, 4).SelectMany(d => new[]
        {
            new StabilityEvent(Now.AddDays(-d), StabilityKind.UnexpectedShutdown, null, null),
            new StabilityEvent(Now.AddDays(-d), StabilityKind.AppCrash, "app.exe", null),
        })];
        var facts = new SystemFacts
        {
            Now = Now,
            Machine = Healthy with
            {
                Volumes = [new VolumeInfo(@"C:\", "", "NTFS", 100 * GB, 3 * GB, true)],
                Drives = [new PhysicalDrive("Disk", DriveMedia.SolidState, "NVMe", GB, DriveHealth.Warning)],
                Displays = [new DisplayInfo("Main display", 1920, 1080, 60, 144, true)],
                MemoryModules = [new MemoryModule("A1", GB, 6000, 4800, null)],
                Battery = new BatteryInfo(50, true, 50000, 30000),
            },
            Recent = [.. Enumerable.Repeat(Sample(0.03, 0.95), 60)],
            Stability = events,
            Startup = [new StartupEntry("Gone", @"C:\gone.exe", @"C:\gone.exe", null, StartupSource.UserRegistry, null) { TargetExists = false }],
            SystemVolumeHistory = [.. Enumerable.Range(0, 14).Select(d => new VolumeRecord(DateOnly.FromDateTime(Now.DateTime).AddDays(d), @"C:\", 100 * GB, (30 - (2 * d)) * GB))],
            RestartPending = true,
            Devices = [new DeviceInfo { Name = "Example Card Reader", Problem = 28 }],
        };

        IReadOnlyList<Finding> findings = Evaluate(facts);
        Assert.Equal(DiagnosticEngine.CreateDefault().RuleIds.Order(), findings.Select(f => f.RuleId).Order());
        Assert.All(findings, f =>
        {
            Assert.NotEmpty(f.Evidence);
            Assert.All([f.Title, f.Meaning, f.Limits, f.HowToCheck, .. f.Evidence], Assert.NotEmpty);
            Assert.NotNull(knowledge.Find(f.TopicId!));
        });
        Assert.Equal(findings.OrderBy(f => f.Level), findings);
    }
}

public partial class KnowledgeTests
{
    private readonly KnowledgeBase _knowledge = KnowledgeBase.Load();

    [Fact]
    public void Topics_only_use_known_values_real_links_and_official_sources() => Assert.All(_knowledge.Topics, topic =>
    {
        foreach (Match match in topic.OnThisPc.SelectMany(s => KnowledgeBase.Placeholder().Matches(s)))
        {
            Assert.Contains(match.Groups[1].Value, LiveValues.All);
        }

        Assert.All(topic.Related, id => Assert.NotNull(_knowledge.Find(id)));
        Assert.NotEmpty(topic.Sources);
        Assert.All(topic.Sources, s => Assert.Matches(OfficialSource(), s.Url));
    });

    [Fact]
    public void A_sentence_without_its_value_is_dropped_not_shown_half_filled()
    {
        Topic memory = _knowledge.Find("memory")!;
        Assert.Empty(KnowledgeBase.Personalise(memory, new Dictionary<string, string>()));
        string only = Assert.Single(KnowledgeBase.Personalise(memory, new Dictionary<string, string> { [LiveValues.MemoryTop] = "Editor" }));
        Assert.StartsWith("Editor is", only);
    }

    [Fact]
    public void Windows_processes_are_explained_by_name_in_any_case()
    {
        Assert.Equal("svchost", _knowledge.ForProcess("SVCHOST.EXE")?.Id);
        Assert.Equal("memory-compression", _knowledge.ForProcess("Memory Compression")?.Id);
        Assert.Null(_knowledge.ForProcess("svchost"));
    }

    [GeneratedRegex(@"^https://((learn|support|devblogs)\.microsoft\.com|git-scm\.com/docs|docs\.nvidia\.com|github\.com/GPUOpen-LibrariesAndSDKs|www\.itl\.nist\.gov/div898/handbook|docs\.(docker|python|astral|ollama|conda|npmjs)\.(com|org|sh|io)|nodejs\.org|doc\.rust-lang\.org|go\.dev/doc|pip\.pypa\.io|python-poetry\.org/docs|pnpm\.io|docs\.gradle\.org|maven\.apache\.org|www\.postgresql\.org/docs|dev\.mysql\.com/doc|www\.mongodb\.com/docs|redis\.io/docs|www\.sqlite\.org|huggingface\.co/docs|pytorch\.org/docs|github\.com/ggml-org)/")]
    private static partial Regex OfficialSource();
}
