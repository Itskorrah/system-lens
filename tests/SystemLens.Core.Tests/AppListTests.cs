using System.Text;
using System.Text.Json;
using SystemLens.Core.Apps;

namespace SystemLens.Core.Tests;

public class AppListTests
{
    private const string Schema = "https://aka.ms/winget-packages.schema.2.0.json";
    private const string Catalogue = "Microsoft.Winget.Source_8wekyb3d8bbwe";

    private static AppList Read(string json) => AppListFile.Read(Encoding.UTF8.GetBytes(json));

    private static string Refusal(string json) => Assert.Throws<InvalidDataException>(() => Read(json)).Message;

    private static string File(string packages, string source = Catalogue, string schema = Schema) =>
        $$"""{ "$schema": "{{schema}}", "Sources": [{ "SourceDetails": { "Name": "winget", "Identifier": "{{source}}", "Argument": "x", "Type": "y" }, "Packages": [{{packages}}] }] }""";

    private static string Entry(string id) => $$"""{ "PackageIdentifier": {{JsonSerializer.Serialize(id)}} }""";

    [Fact]
    public void A_saved_list_reads_back_and_names_only_packages()
    {
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        string path = Path.Combine(folder, "Apps.json");
        System.IO.File.WriteAllText(path, "an older list");
        AppListFile.Save(path, ["Notepad++.Notepad++", "Git.Git", "git.git"], new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(1)));

        AppList list = AppListFile.Load(path);
        Assert.Equal(["Git.Git", "Notepad++.Notepad++"], list.PackageIds);
        Assert.Equal(2, list.Count);
        Assert.Equal([path], Directory.GetFiles(folder));

        // The names and nesting that WinGet requires. Without the exact schema address it refuses the file.
        using JsonDocument json = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        Assert.Equal(["$schema", "CreationDate", "Sources"], json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(Schema, json.RootElement.GetProperty("$schema").GetString());
        Assert.Equal("2026-12-27T09:00:00.000-00:00", json.RootElement.GetProperty("CreationDate").GetString());
        JsonElement source = Assert.Single(json.RootElement.GetProperty("Sources").EnumerateArray());
        Assert.Equal(["Argument", "Identifier", "Name", "Type"], source.GetProperty("SourceDetails").EnumerateObject().Select(p => p.Name));
        Assert.All(source.GetProperty("Packages").EnumerateArray(), p => Assert.Equal(["PackageIdentifier"], p.EnumerateObject().Select(x => x.Name)));
        Directory.Delete(folder, true);
    }

    [Fact]
    public void Only_package_ids_are_taken_from_a_file()
    {
        AppList list = Read(File("""
            { "PackageIdentifier": "Git.Git", "Version": "1.0", "Scope": "machine", "InitialOverrideArguments": "/run evil.exe", "InitialCustomSwitches": "/x", "Name": "Fake" },
            { "PackageIdentifier": "git.GIT" }
            """));
        Assert.Equal(["Git.Git"], list.PackageIds);
        Assert.Equal(["PackageIds", "FromElsewhere", "Unreadable", "Count"], typeof(AppList).GetProperties().Select(p => p.Name));
    }

    [Theory]
    [InlineData("Git.Git", true)]
    [InlineData("Notepad++.Notepad++", true)]
    [InlineData("Microsoft.VCRedist.2015+.x64", true)]
    [InlineData("a.b.c.d.e.f.g.h", true)]
    [InlineData("a.b.c.d.e.f.g.h.i", false)]
    [InlineData("NoPublisher", false)]
    [InlineData("", false)]
    [InlineData("Git.", false)]
    [InlineData(".Git", false)]
    [InlineData("Git Git.Git", false)]
    [InlineData("..\\..\\evil.exe", false)]
    [InlineData("https://example.com/a.exe", false)]
    [InlineData("Git.Git\"", false)]
    [InlineData("Git.G\u0000it", false)]
    [InlineData("Git.\u202Etxt.exe", false)] // Turns the direction of the text around.
    [InlineData("Git.G\u200Bit", false)] // Invisible.
    [InlineData("Git.abcdefghijklmnopqrstuvwxyz1234567", false)]
    public void Package_ids_follow_the_rules_of_the_catalogue(string id, bool expected)
    {
        Assert.Equal(expected, AppListFile.IsPackageId(id));
        AppList list = Read(File(Entry(id) + "," + Entry("Other.App")));
        Assert.Equal(expected ? (2, 0) : (1, 1), (list.PackageIds.Count, list.Unreadable));
    }

    [Fact]
    public void Entries_from_other_sources_are_kept_apart_and_odd_ones_are_only_counted()
    {
        AppList list = Read($$"""
            { "$schema": "{{Schema}}", "Sources": [
              { "SourceDetails": { "Name": "winget", "Identifier": "StoreEdgeFD" }, "Packages": [{{Entry("9NBLGGH4NNS1")}}, {{Entry("click here")}}] },
              { "Packages": [{{Entry("No.Source")}}] },
              { "SourceDetails": { "Name": "other", "Identifier": "{{Catalogue}}" }, "Packages": [{{Entry("Git.Git")}}, 7, {}, { "PackageIdentifier": 5 }] }
            ] }
            """);
        Assert.Equal(["Git.Git"], list.PackageIds);
        Assert.Equal(["9NBLGGH4NNS1", "No.Source"], list.FromElsewhere);
        Assert.Equal(4, list.Unreadable);
    }

    [Fact]
    public void Files_that_are_not_lists_are_refused_in_plain_words()
    {
        string[] notLists =
        [
            "", "{", "null", "[]", "7", "\"text\"", "{}", "MZ\u0090", File(Entry("Git.Git")) + "x",
            """{ "Sources": [] }""",
            $$"""{ "$schema": "{{Schema}}" }""",
            $$"""{ "$schema": "{{Schema}}", "Sources": {} }""",
            $$"""{ "$schema": "{{Schema}}", "Sources": [7] }""",
            $$"""{ "$schema": "{{Schema}}", "Sources": [{ "Packages": 7 }] }""",
            File("""{ "PackageIdentifier": "Git.\uD800" }"""),
            File(Entry("Git.Git"), schema: "https://example.com/other.json"),
            string.Concat(Enumerable.Repeat("[", 5000)),
        ];
        Assert.All(notLists, text => Assert.Contains("not an app list", Refusal(text)));
        Assert.Contains("version of the format", Refusal(File(Entry("Git.Git"), schema: "https://aka.ms/winget-packages.schema.9.0.json")));
        Assert.Contains("empty", Refusal(File("")));
        Assert.Contains("valid package name", Refusal(File(Entry("not an id") + ", {}")));
        Assert.Contains("more than", Refusal(File(string.Join(',', Enumerable.Range(0, AppListFile.MostApps + 1).Select(i => Entry("A.B" + i))))));
        Assert.Contains("too large", Refusal(File(Entry("Git.Git")) + new string(' ', AppListFile.MostBytes)));
        Assert.Single(Read("\uFEFF" + File(Entry("Git.Git"))).PackageIds);
    }

    [Fact]
    public void Comparing_says_what_is_here_what_can_come_and_why_the_rest_cannot()
    {
        var source = new Source();
        var steps = new List<LookedUp>();
        IReadOnlyList<ListedApp> apps = AppListCheck.Compare(new AppList(["here.app", "New.App", "Agree.App", "Arm.App", "Gone.App", "Offline.App"], ["9STORE"], 0), source, new Direct(steps), default);

        ListedApp Of(string id) => apps.Single(a => a.PackageId == id);
        Assert.Equal((ListedState.Installed, "Here", "1.5"), (Of("Here.App").State, Of("Here.App").Name, Of("Here.App").InstalledVersion));
        Assert.Equal((ListedState.CanInstall, "Name of New.App", null), (Of("New.App").State, Of("New.App").Name, Of("New.App").Reason));
        Assert.Equal(ListedState.NeedsAgreement, Of("Agree.App").State);
        Assert.Equal(ListedState.DoesNotFit, Of("Arm.App").State);
        Assert.Equal(ListedState.NotFound, Of("Gone.App").State);
        Assert.Equal((ListedState.NotRead, "No connection."), (Of("Offline.App").State, Of("Offline.App").Reason));
        Assert.Equal(ListedState.OtherSource, Of("9STORE").State);
        Assert.All(apps.Where(a => a.State is not (ListedState.CanInstall or ListedState.Installed)), a => Assert.NotEmpty(a.Reason!));
        Assert.Equal(("New.App", "Here.App"), (apps[0].PackageId, apps[^1].PackageId));
        Assert.DoesNotContain("here.app", source.Asked, StringComparer.OrdinalIgnoreCase); // Its details are not needed.
        Assert.Equal(new LookedUp(6, 6), steps.MaxBy(s => s.Done));
    }

    [Fact]
    public void Stopping_ends_a_long_list_early()
    {
        using var stop = new CancellationTokenSource();
        int asked = 0;
        var source = new Source
        {
            // The first lookup stops the work while the others are still under way, as a click on Stop does.
            OnAsk = () =>
            {
                if (Interlocked.Increment(ref asked) == 1)
                {
                    Thread.Sleep(5);
                    stop.Cancel();
                }

                stop.Token.WaitHandle.WaitOne();
            },
        };
        Assert.ThrowsAny<OperationCanceledException>(() => AppListCheck.Compare(new AppList([.. Enumerable.Range(0, 200).Select(i => "New.App" + i)], [], 0), source, null, stop.Token));
        Assert.InRange(source.Asked.Count, 1, 4);
    }

    private sealed class Direct(List<LookedUp> steps) : IProgress<LookedUp>
    {
        public void Report(LookedUp value)
        {
            lock (steps)
            {
                steps.Add(value);
            }
        }
    }

    private sealed class Source : IAppSource
    {
        public System.Collections.Concurrent.ConcurrentBag<string> Asked { get; } = [];
        public Action? OnAsk { get; init; }

        public IReadOnlyList<InstalledPackage> Installed(CancellationToken cancellation) =>
            [new("Here.App", "Here", "1.5", true), new(@"ARP\User\X64\New.App", "Local", "1", false)];

        public AppOffer Describe(string packageId, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Asked.Add(packageId);
            OnAsk?.Invoke();
            return packageId switch
            {
                "Gone.App" => throw new AppSourceException("It is not in the WinGet catalogue.") { IsNotFound = true },
                "Offline.App" => throw new AppSourceException("No connection."),
                _ => new AppOffer(packageId, "Name of " + packageId, "P", "2.0") { Agreements = packageId == "Agree.App" ? [new PublisherAgreement("Terms", "", "")] : [], FitsThisPc = packageId != "Arm.App" },
            };
        }

        public UpdateCheck Check(CancellationToken cancellation) => throw new NotSupportedException();
        public AppSearch Find(string words, CancellationToken cancellation) => throw new NotSupportedException();
        public string? InstalledVersion(string packageId) => throw new NotSupportedException();
        public string? Update(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation) => throw new NotSupportedException();
        public string? Install(string packageId, string version, IReadOnlyList<PublisherAgreement> agreed, IProgress<string> activity, CancellationToken cancellation) => throw new NotSupportedException();
    }
}
