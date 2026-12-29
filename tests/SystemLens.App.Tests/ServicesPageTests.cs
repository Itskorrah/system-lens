using SystemLens.App.Demo;
using SystemLens.App.ViewModels;
using SystemLens.Core.Actions;
using SystemLens.Core.Services;

namespace SystemLens.App.Tests;

public class ServicesPageTests
{
    private static async Task<ActivityViewModel> Shown(ShellViewModel shell)
    {
        ActivityViewModel page = shell.Pages.OfType<ActivityViewModel>().Single();
        shell.SelectedPage = page;
        page.Tab = ActivityTab.Services;
        await Ui.Until(() => page.Services.Rows.Count > 0);
        return page;
    }

    [Fact]
    public Task A_service_is_explained_and_stops_and_starts_after_a_review() => Ui.WithDemo(async (shell, services) =>
    {
        ServicesViewModel page = (await Shown(shell)).Services;
        await page.FindAsync("AudioEndpointBuilder");
        Assert.Equal("Finds speakers, headphones and microphones.", page.What);
        Assert.Equal("Windows Audio", page.NeededBy);
        Assert.Null(page.WhyNot);
        ServiceRow row = page.Selected!;

        page.Stop();
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal(["Windows Audio (Audiosrv)", "Windows Audio Endpoint Builder (AudioEndpointBuilder)"], services.Plans.StopService(row.Entry, services.ServiceControl.Read()!, null).Plan.Steps.Select(s => s.Target));
        await review.ConfirmAsync();
        review.Cancel();
        await Ui.Until(() => !row.IsRunning);
        Assert.Same(row, page.Selected);
        Assert.True(page.StartCommand.CanExecute(null));
        Assert.False(page.StopCommand.CanExecute(null));
        Assert.Equal("Stop Windows Audio Endpoint Builder", services.History.Recent(1)[0].Plan.Title);
        Assert.Equal(StepStatus.Succeeded, services.History.Recent(1)[0].Steps[1].Result.Status);

        page.Kind = ServiceKind.Stopped;
        Assert.Contains(row, page.Rows);
        page.Kind = ServiceKind.Running;
        Assert.DoesNotContain(row, page.Rows);
    });

    [Fact]
    public Task What_protects_the_PC_cannot_be_stopped() => Ui.WithDemo(async (shell, _) =>
    {
        ServicesViewModel page = (await Shown(shell)).Services;
        await page.FindAsync("mpssvc");
        Assert.Equal("It protects your PC, so SystemLens does not stop it.", page.WhyNot);
        Assert.False(page.StopCommand.CanExecute(null));
        Assert.False(page.RestartCommand.CanExecute(null));
        await page.FindAsync("RemoteRegistry");
        Assert.False(page.StartCommand.CanExecute(null));
    });

    [Fact]
    public Task Without_the_rights_the_page_offers_them() => Ui.WithDemo(async (shell, services) =>
    {
        ((DemoServices)services.ServiceControl).MayChange = false;
        ServicesViewModel page = (await Shown(shell)).Services;
        await page.FindAsync("Spooler");
        Assert.True(page.NeedsRights && page.ShowsOffer);
        Assert.False(page.ShowsStop || page.StopCommand.CanExecute(null));
        await page.FindAsync("mpssvc");
        Assert.False(page.NeedsRights); // They would not help.
        await page.FindAsync("CloudDriveUpdate");
        Assert.Equal("In the words of its maker", page.WhoSays);
        await page.FindAsync("PhotoLicence");
        Assert.Equal("Its maker does not say what it does.", page.What);
    });

    [Fact]
    public Task A_service_leads_to_its_process_and_back() => Ui.WithDemo(async (shell, services) =>
    {
        ActivityViewModel page = await Shown(shell);
        await page.Services.FindAsync("WSearch");
        page.Services.ShowProcess();
        Assert.Equal((ActivityTab.Processes, "SearchIndexer.exe"), (page.Tab, page.Selected?.Key));
        page.ShowDetails();
        await shell.Details!.Loading;
        Assert.Contains(shell.Details.Facts, f => f.ToString() == "Services in it: Windows Search");
        shell.Details.Close();

        page.Filter = "";
        page.SortBy(ProcessSort.Network, descending: true);
        Assert.Equal("CloudDrive.exe", page.Rows[0].Key);
        Assert.Contains("/s", page.Rows[0].Network, StringComparison.Ordinal);
        Assert.True(services.Monitor.WantsNetwork);
        shell.Navigate("overview");
        Assert.False(services.Monitor.WantsNetwork); // Nobody looks any more.
    });
}
