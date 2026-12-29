using SystemLens.App.ViewModels;

namespace SystemLens.App.Tests;

public class PerformancePageTests
{
    private static ActivityViewModel Open(ShellViewModel shell)
    {
        ActivityViewModel page = shell.Pages.OfType<ActivityViewModel>().Single();
        shell.SelectedPage = page;
        return page;
    }

    [Fact]
    public Task Every_part_has_its_own_charts_and_facts() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = Open(shell);
        Assert.False(services.Performance.IsValueCreated); // Nobody looks, so nothing is read.
        page.OpenPart("drive");
        await Ui.Until(() => page.Performance.Parts.Count > 0);
        Assert.Equal(["Processor", "Memory", "Disk C:", "Disk D:", "Ethernet", "Graphics"], page.Performance.Parts.Select(p => p.Title));
        Assert.Equal("Disk C:", page.Performance.Selected!.Title);

        PerformancePart processor = page.Performance.Parts[0];
        Assert.Equal(16, processor.Cores.Count);
        Assert.Contains(processor.Facts, f => f.ToString() == "Virtualization: On");
        Assert.Equal(["Reading", "Writing"], page.Performance.Parts[2].More.Select(m => m.Label));
        Assert.Contains(page.Performance.Parts[3].Facts, f => f.ToString() == "Kind: Hard disk, SATA");
        Assert.Contains(page.Performance.Parts[5].More, m => m.Label == "Playing video");

        // The next reading changes the same objects, so that the choice and the keyboard stay where they are.
        LiveFact fact = processor.Facts[0];
        PerformancePart selected = page.Performance.Selected;
        await page.Performance.ReadAsync();
        Assert.Same(fact, processor.Facts[0]);
        Assert.Same(selected, page.Performance.Selected);
    });

    [Fact]
    public Task Details_follow_a_process_and_keep_its_last_reading() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = Open(shell);
        await Ui.Until(() => page.Rows.Any(r => r.Name == "Photo Studio"));
        page.Selected = page.Rows.Single(r => r.Name == "Photo Studio");
        page.ShowDetails();
        ProcessDetailsViewModel details = shell.Details!;
        await details.Loading;
        void Feed(long? megabytes) => services.Monitor.Feed(services.Monitor.Samples.Latest! with
        {
            Processes = [.. services.Monitor.Processes.Where(p => megabytes is not null || p.Id != details.Selected.Process.Id)
                .Select(p => p.Id == details.Selected.Process.Id ? p with { PrivateWorkingSetBytes = megabytes!.Value << 20 } : p)],
        });
        string Memory() => details.Facts.Single(f => f.Label == "Memory").Value;

        Feed(777);
        Assert.StartsWith("777 MB", Memory(), StringComparison.Ordinal);
        Feed(null);
        Assert.StartsWith("777 MB", Memory(), StringComparison.Ordinal);
        Assert.Equal("It has ended. These are its last readings.", details.Note);
        Assert.Contains(details.Facts, f => f.Label == "Read and written");
    });

    [Fact]
    public Task Details_say_what_is_not_known() => Ui.WithDemo(async (shell, _) =>
    {
        ActivityViewModel page = Open(shell);
        await Ui.Until(() => page.Rows.Any(r => r.Name == "Web Browser"));
        page.Selected = page.Rows.Single(r => r.Name == "Web Browser");
        page.ShowDetails();
        ProcessDetailsViewModel details = shell.Details!;
        Assert.True(shell.HasLayer);
        await details.Loading;
        Assert.Equal(14, details.Choices.Count);
        Assert.Contains(details.Facts, f => f.ToString() == @"Account: EXAMPLE-PC\Alex");
        Assert.Null(details.Note);
        Assert.Contains("Priority: Normal", details.AsText(), StringComparison.Ordinal);
        details.Close();
        Assert.False(shell.HasLayer);

        page.Selected = page.Rows.Single(r => r.Key == "svchost.exe");
        page.ShowDetails();
        details = shell.Details!;
        await details.Loading;
        Assert.DoesNotContain(details.Facts, f => f.Label is "Account" or "Priority"); // Left out, and not guessed.
        Assert.NotNull(details.Note);
        details.Close();
    });
}
