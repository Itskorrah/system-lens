using Microsoft.Data.Sqlite;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Core.Profiles;
using SystemLens.Core.Settings;

namespace SystemLens.Core.Tests;

/// <summary>Opens a history that each released version wrote with its own code. See docs/TESTING.md for how the files were made.</summary>
public sealed class HistoryUpgradeTests : IDisposable
{
    private const string FeedbackHub = "Microsoft.WindowsFeedbackHub_8wekyb3d8bbwe";
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
    private static readonly string[] Kinds = ["recycle", "startup", "update", "startup", "startup", "install", "move", "remove-app", "setting", "setting", "delete"];
    private readonly string _folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;

    // Alpha.14 wrote the same as alpha.13.
    public static TheoryData<int> Alphas => [.. Enumerable.Range(2, 12), 15];

    private string File => Path.Combine(_folder, "history.db");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(int alpha)
    {
        using var reader = new StreamReader(typeof(HistoryUpgradeTests).Assembly.GetManifestResourceStream($"alpha.{alpha}")!);
        Sql(reader.ReadToEnd());
    }

    private void Sql(string text)
    {
        using var connection = new SqliteConnection($"Data Source={File};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = text;
        command.ExecuteNonQuery();
    }

    private HistoryStore Open() => HistoryStore.Open(File, Now, _ => throw new InvalidOperationException("The file is not damaged."));

    [Theory]
    [MemberData(nameof(Alphas))]
    public void Everything_an_older_version_kept_is_still_there(int alpha)
    {
        Write(alpha);
        using HistoryStore store = Open();
        ActionRun[] runs = [.. store.Recent(100).Reverse()];
        int expected = alpha switch { 2 => 5, 3 => 6, < 7 => 7, 7 => 8, < 11 => 9, < 15 => 10, _ => 11 };
        Assert.Equal(Kinds[..expected], runs.Select(r => PlanJson(r.Plan.Steps[0])));
        Assert.All(runs, r => Assert.True(r.IsReadable));
        Assert.All(runs, r => Assert.Equal(r.Plan.Steps.Count, r.Steps.Count));

        // What can be undone: the recycled file, both kinds of start-up change, and later the move, the app and the settings.
        Assert.Equal(new[] { true, true, false, false, false, false, true, true, true, true, false }[..expected], runs.Select(r => r.CanRestore));
        if (alpha >= 15)
        {
            Assert.Equal([StepStatus.Succeeded, StepStatus.Unverified], runs[10].Steps.Select(s => s.Result.Status));
            Assert.Contains("Still there: 2 files", runs[10].Steps[1].Result.Message);
        }

        Assert.Equal(RunStatus.Interrupted, runs[3].Status);

        Assert.Equal((12.5, null), (Assert.Single(store.Minutes(Now.AddDays(-2))).CpuPercent, store.Minutes(Now.AddDays(-2))[0].DiskActivePercent));
        Assert.Equal([400L, 300], store.Volumes(@"C:\").Select(v => v.FreeBytes));
        Assert.Equal(500, Assert.Single(store.PreviousScan(@"C:\", Now)).Bytes);
        Assert.Equal("Dark", store.GetSetting("theme"));
        Assert.Equal(alpha >= 9, store.GetSeen("Startup") is not null);
        Assert.Equal(alpha >= 10 ? ["Demo"] : [], store.Sessions().Select(s => s.Name));
    }

    [Theory]
    [MemberData(nameof(Alphas))]
    public async Task Changes_of_an_older_version_can_be_undone(int alpha)
    {
        Write(alpha);
        using HistoryStore store = Open();
        SettingsCatalog catalog = SettingsCatalog.Load();
        var windows = new SettingsTests.FakeSettings();
        var packages = new PreinstalledTests.FakePackages();
        using var executor = new ActionExecutor([new SettingStepHandler(windows, catalog), new RemoveAppStepHandler(packages, PreinstalledCatalog.Load())], store);
        foreach (ActionRun run in store.Recent(100).Where(r => r.Plan.Steps[0] is SettingStep or RemoveAppStep))
        {
            foreach (SettingStep step in run.Plan.Steps.OfType<SettingStep>())
            {
                windows.Values[step.SettingId] = new StoredValue(StoredKind.Number, step.Value);
            }

            Assert.False((await executor.RestoreAsync(run, null, default)).CanRestore);
        }

        Assert.Equal(alpha >= 7, packages.Find(FeedbackHub) is not null);
        if (alpha >= 8)
        {
            Assert.Equal(StoredValue.NotSet, windows.Values["explorer-extensions"]);
            Assert.Equal(new StoredValue(StoredKind.Number, 2), windows.Values["explorer-hidden-files"]);
        }

        Assert.All(store.Recent(100).Where(r => r.Plan.Steps[0] is SettingStep or RemoveAppStep), r => Assert.All(r.Steps, s => Assert.Equal(StepStatus.Restored, s.Result.Status)));
    }

    [Theory]
    [MemberData(nameof(Alphas))]
    public void A_profile_that_was_on_is_still_on(int alpha)
    {
        Write(alpha);
        using HistoryStore store = Open();
        SettingsCatalog catalog = SettingsCatalog.Load();
        var windows = new SettingsTests.FakeSettings();
        windows.Values["taskbar-labels"] = new StoredValue(StoredKind.Number, 2);
        using var executor = new ActionExecutor([new SettingStepHandler(windows, catalog)], store);
        ActiveProfile? active = new ProfileSwitch(store, executor, catalog, windows).Read();
        Assert.Equal(alpha >= 11 ? "Work" : null, active?.Name);
        Assert.Equal(alpha >= 11 ? 1 : 0, active?.Items.Count ?? 0);
    }

    [Theory]
    [InlineData("UPDATE run SET plan = replace(plan, '\"kind\":\"recycle\"', '\"kind\":\"from-the-future\"')", "Move 2 items to the Recycle Bin")]
    [InlineData("UPDATE run SET plan = substr(plan, 1, 40) WHERE id LIKE '00000001%'", "A change that cannot be shown")]
    [InlineData("UPDATE run SET status = 'Paused' WHERE id LIKE '00000001%'", "Move 2 items to the Recycle Bin")]
    [InlineData("UPDATE step SET result = '{' WHERE run LIKE '00000001%'", "Move 2 items to the Recycle Bin")]
    [InlineData("PRAGMA foreign_keys=OFF; INSERT INTO step SELECT run, 7, result FROM step WHERE run LIKE '00000001%' AND position = 0", "Move 2 items to the Recycle Bin")]
    public void A_record_that_cannot_be_read_hides_no_other_and_stays_in_the_file(string damage, string title)
    {
        Write(13);
        Sql(damage);
        using (HistoryStore store = Open())
        {
            IReadOnlyList<ActionRun> runs = store.Recent(100);
            Assert.Equal(10, runs.Count);
            ActionRun bad = Assert.Single(runs, r => !r.IsReadable);
            Assert.Equal((title, false, 1), (bad.Plan.Title, bad.CanRestore, bad.Id.ToByteArray()[0]));
            Assert.Equal(5, runs.Count(r => r.CanRestore));
        }

        using var connection = new SqliteConnection($"Data Source={File};Pooling=False");
        connection.Open();
        using SqliteCommand count = connection.CreateCommand();
        count.CommandText = "SELECT count(*) FROM run";
        Assert.Equal(10L, count.ExecuteScalar());
    }

    [Theory]
    [InlineData("status = 'Paused'")]
    [InlineData("plan = substr(plan, 1, 200)")]
    [InlineData("plan = ''")]
    public void An_unreadable_profile_change_is_not_taken_for_no_profile(string damage)
    {
        Write(13);
        Sql($"UPDATE run SET {damage} WHERE id LIKE '0000000a%'");
        using HistoryStore store = Open();
        SettingsCatalog catalog = SettingsCatalog.Load();
        var windows = new SettingsTests.FakeSettings();
        using var executor = new ActionExecutor([new SettingStepHandler(windows, catalog)], store);
        Assert.Throws<InvalidDataException>(() => new ProfileSwitch(store, executor, catalog, windows).Read());
        Assert.NotNull(store.GetSetting("profile.on"));

        // Another record that is fine is still found.
        Assert.Equal("Change 2 Windows settings", store.RunOf(new Guid(109, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1))?.Plan.Title);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_damaged_file_is_set_aside_only_when_the_user_agrees(bool cutShort)
    {
        Write(13);
        byte[] damaged = System.IO.File.ReadAllBytes(File);
        Array.Fill(damaged, (byte)0x5A, cutShort ? 4096 : 0, cutShort ? damaged.Length - 4096 : 4096);
        System.IO.File.WriteAllBytes(File, damaged);

        Assert.Throws<SqliteException>(() => HistoryStore.Open(File, Now, _ => false));
        Assert.Equal(damaged[100..], System.IO.File.ReadAllBytes(File)[100..]); // SQLite may count an open in its header.

        string name = "";
        using (HistoryStore store = HistoryStore.Open(File, Now, n => (name = n).Length > 0))
        {
            Assert.Empty(store.Recent(10));
            store.SetSetting("theme", "Light");
        }

        Assert.Equal("damaged history 2026-12-21 090000.db", name);
        Assert.Equal(damaged[100..], System.IO.File.ReadAllBytes(Path.Combine(_folder, name))[100..]);
        using HistoryStore again = Open();
        Assert.Equal("Light", again.GetSetting("theme"));
    }

    private static string PlanJson(PlanStep step) => System.Text.Json.JsonSerializer.SerializeToElement(step).GetProperty("kind").GetString()!;
}
