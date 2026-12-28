using SystemLens.App.Demo;
using SystemLens.App.ViewModels;
using SystemLens.Core.Connection;

namespace SystemLens.App.Tests;

public class ConnectionFlowTests
{
    private static Task WithNetwork(DemoNetwork network, Func<ShellViewModel, ConnectionViewModel, DemoConnection, Task> test) => Ui.WithDemo(async (shell, services) =>
    {
        var probe = (DemoConnection)services.Connection;
        probe.Network = network;
        probe.Wait = TimeSpan.Zero;
        shell.SelectedPage = shell.Connection;
        await shell.Connection.ReloadAsync();
        await test(shell, shell.Connection, probe);
    });

    private static string[] States(ConnectionViewModel view) => [.. view.Stations.Select(s => s.State)];

    [Fact]
    public Task Nothing_is_sent_before_the_button_and_the_list_is_there_first() => WithNetwork(DemoNetwork.WeakWiFi, async (_, view, probe) =>
    {
        Assert.Equal(0, probe.Sent);
        Assert.Equal(["Works", "NotTested", "NotTested", "NotTested"], States(view));
        Assert.Equal(4, view.Contacts.Count);
        Assert.Equal("Test the connection", view.TestLabel);
        await view.TestAsync();
        Assert.True(probe.Sent > 0);
        Assert.Equal(["Works", "Slow", "Works", "Works"], States(view));
        Assert.Equal("Test again", view.TestLabel);
        Assert.Contains(view.Detail, d => d.Label == "How sure");
        Assert.Null(view.Note);
    });

    [Theory]
    [InlineData("Fine", "No problem found")]
    [InlineData("NoNames", "names cannot be looked up")]
    [InlineData("Hotel", "sign in first")]
    [InlineData("Vpn", "in or behind the VPN")]
    public Task Each_network_gets_its_own_answer(string network, string title) => WithNetwork(Enum.Parse<DemoNetwork>(network), async (_, view, _) =>
    {
        await view.TestAsync();
        Assert.Contains(title, view.Heading, StringComparison.Ordinal);
        Assert.True(States(view).Count(s => s == "Stops") <= 1, "It can stop in one place only");
    });

    [Fact]
    public Task Without_an_adapter_there_is_no_test_and_the_way_leads_to_the_devices() => WithNetwork(DemoNetwork.NoAdapter, async (shell, view, probe) =>
    {
        Assert.False(view.TestCommand.CanExecute(null));
        Assert.True(view.CannotTest);
        Assert.Empty(view.Contacts);
        await view.TestAsync();
        Assert.Equal(0, probe.Sent);
        view.Go(view.Actions[0]);
        Assert.Same(shell.Maintenance, shell.SelectedPage);
    });

    [Fact]
    public Task Another_connection_shows_its_list_before_anything_is_sent() => WithNetwork(DemoNetwork.Fine, async (_, view, probe) =>
    {
        probe.Network = DemoNetwork.Vpn;
        await view.TestAsync();
        Assert.Equal(0, probe.Sent);
        Assert.Contains("nothing was sent", view.Note!, StringComparison.Ordinal);
        Assert.Contains(view.Contacts, c => c.Who.Contains("198.51.100.53", StringComparison.Ordinal));
        await view.TestAsync();
        Assert.True(probe.Sent > 0);
        probe.Network = DemoNetwork.Fine;
        await view.ReloadAsync();
        Assert.Contains("its result was removed", view.Note!, StringComparison.Ordinal);
        Assert.Contains("NotTested", States(view));
    });

    [Fact]
    public Task A_test_ends_when_it_is_stopped_or_the_page_is_left() => WithNetwork(DemoNetwork.Fine, async (shell, view, probe) =>
    {
        probe.Wait = TimeSpan.FromMinutes(5);
        Task test = view.TestAsync();
        await Ui.Until(() => probe.Sent > 0);
        Assert.True(view.StopCommand.CanExecute(null));
        view.Stop();
        await test;
        Assert.Equal("The test was stopped.", view.Note);
        Assert.False(view.IsTesting);

        int sent = probe.Sent;
        test = view.TestAsync();
        await Ui.Until(() => probe.Sent > sent);
        shell.SelectedPage = shell.Pages[0];
        await test;
        Assert.False(view.IsTesting);
        Assert.Contains("NotTested", States(view));
    });

    [Fact]
    public Task The_sign_in_page_opens_only_outside_the_demo() => WithNetwork(DemoNetwork.Hotel, async (shell, view, _) =>
    {
        await view.TestAsync();
        view.Go(view.Actions.Single(a => a.Destination == ConnectionReport.SignIn));
        Assert.Contains("demo", shell.Notice!, StringComparison.Ordinal);
    });

    [Fact]
    public Task Devices_that_need_something_come_first_and_old_dates_are_no_problem() => Ui.WithDemo((shell, _) =>
    {
        MaintenanceViewModel view = shell.Maintenance;
        Assert.Equal("1 device needs something", view.Headline);
        Assert.Equal("Example Card Reader", Assert.Single(view.Problems).Name);
        Assert.Equal("Turned off", Assert.Single(view.Quiet).State);
        Assert.DoesNotContain(view.Rows, r => r.From == "Comes with Windows");
        Assert.Contains("Example Desktop", view.Sources, StringComparison.Ordinal);
        view.List = DriverList.All;
        Assert.Contains(view.Rows, r => r.Name == "Example 8-Core Processor (16)" && r.Date.EndsWith("2006", StringComparison.Ordinal));
        Assert.Contains(shell.State.Diagnose(), f => f.RuleId == "devices.problem");
        Assert.NotEmpty(view.Signs);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_list_of_devices_that_could_not_be_read_is_not_good_news() => Ui.WithDemo(async (_, demo) =>
    {
        var shell = new ShellViewModel(demo.With(new FlowTests.BrokenMachine(demo.Machine)));
        await shell.State.RefreshAsync();
        Assert.Contains("did not give the list", shell.Maintenance.Headline, StringComparison.Ordinal);
        Assert.Empty(shell.Maintenance.Rows);
        Assert.Contains("Recent errors could not be read.", shell.Maintenance.Signs);
        Assert.Contains("devices", shell.State.Coverage().Missing);
    });

    [Fact]
    public Task System_files_are_explained_in_the_order_Microsoft_gives_and_nothing_starts_them() => Ui.WithDemo((shell, _) =>
    {
        Assert.Equal(["sfc /verifyonly", "DISM.exe /Online /Cleanup-image /Restorehealth", "sfc /scannow"], shell.Maintenance.Steps.Select(s => s.Command).OfType<string>());
        Assert.All(shell.Maintenance.Steps, s => Assert.All([s.Title, s.What, s.Time, s.Changes], Assert.NotEmpty));
        Assert.All(shell.Maintenance.Steps.Select(s => s.Action).OfType<Core.Diagnostics.FindingAction>(), a => Assert.StartsWith("ms-settings:", a.Destination, StringComparison.Ordinal));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Search_finds_the_new_pages_by_what_people_call_them() => Ui.WithDemo((shell, _) =>
    {
        foreach ((string words, string title) in new[] { ("slow internet", "Connection"), ("ping", "Connection"), ("device manager", "Drivers and devices"), ("sfc", "Check Windows’ system files") })
        {
            shell.Search.Query = words;
            Assert.Contains(shell.Search.Results, r => r.Title == title);
        }

        shell.Search.Accept();
        Assert.Equal(MaintenanceTab.SystemFiles, shell.Maintenance.Tab);
        return Task.CompletedTask;
    });
}
