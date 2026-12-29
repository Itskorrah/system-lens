using SystemLens.App.Demo;
using SystemLens.App.ViewModels;
using SystemLens.Core.Features;
using SystemLens.Core.Repair;

namespace SystemLens.App.Tests;

public class ToolsFlowTests
{
    [Fact]
    public Task A_feature_is_reviewed_turned_on_and_put_back() => Ui.WithDemo(async (shell, services) =>
    {
        FeaturesViewModel view = shell.Maintenance.Features;
        await view.ReadAsync();
        FeatureRow Row(string id) => view.Rows.Single(r => r.State.Feature.Id == id);
        Assert.Equal("Not in this Windows", Row("nfs").Now);
        Assert.False(Row("nfs").CanTurnOn || Row("nfs").CanTurnOff);
        Assert.True(Row("media-player").CanTurnOff);
        await view.TurnOnAsync(Row("sandbox"));
        PlanDialogViewModel review = shell.Dialog!;
        Assert.Equal("Needs administrator rights.", review.Privileges);
        Assert.Equal("Takes effect after a restart.", review.Restart);
        await review.ConfirmAsync();
        Assert.Equal("Done and checked.", review.Summary);
        Assert.Contains("Restart Windows", review.Steps[0].Result!.Message, StringComparison.Ordinal);
        await review.UndoAsync();
        review.Cancel();
        await Ui.Until(() => Row("sandbox").Now == "Off");
        Assert.Equal(FeatureStatus.Off, services.FeatureList.Look(services.WindowsFeatures).Single(f => f.Feature.Id == "sandbox").Status);
    });

    [Fact]
    public Task Every_repair_is_reviewed_and_says_how_to_undo_it() => Ui.WithDemo(async (shell, _) =>
    {
        foreach (RepairInfo info in RepairInfo.All)
        {
            shell.Maintenance.Fixes.Review(info.Kind);
            PlanDialogViewModel review = shell.Dialog!;
            Assert.Equal(info.Loses, review.Plan.SideEffects);
            Assert.Equal(info.UsesInternet, review.Privileges.StartsWith("Uses the internet.", StringComparison.Ordinal));
            await review.ConfirmAsync();
            Assert.Equal("Done and checked.", review.Summary);
            Assert.Equal(info.Reversibility == Core.Actions.Reversibility.Full, review.CanUndo);
            review.Cancel();
        }
    });

    [Fact]
    public Task Name_servers_are_chosen_for_one_adapter_and_need_rights() => Ui.WithDemo(async (shell, services) =>
    {
        shell.SelectedPage = shell.Connection;
        shell.Connection.Tab = ConnectionTab.NameServers;
        NameServersViewModel view = shell.Connection.Names;
        await view.ReadAsync();
        Assert.Equal(["Wi-Fi: Automatic", "Ethernet, not connected: 192.0.2.53"], view.Adapters.Select(a => a.Text));
        Assert.Equal("automatic", view.Choice!.Id);
        view.Choice = view.Choices.Single(c => c.Id == "adguard");
        view.Review();
        await shell.Dialog!.ConfirmAsync();
        Assert.Equal("Done and checked.", shell.Dialog!.Summary);
        shell.Dialog.Cancel();
        await Ui.Until(() => view.Adapters[0].Now == "AdGuard");
        Assert.Equal("192.0.2.53|", services.NameServers.Read("cable")!.Token);

        ((DemoNameServers)services.NameServers).HasAdminRights = false;
        Assert.False(view.CanReview);
        Assert.True(view.LacksRights);
        ((DemoNameServers)services.NameServers).IsManaged = true;
        await view.ReadAsync();
        Assert.Contains("organisation", view.Problem!, StringComparison.Ordinal);
    });
}
