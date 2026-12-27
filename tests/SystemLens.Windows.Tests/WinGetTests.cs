using System.Diagnostics;
using Microsoft.Management.Deployment;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Windows.Apps;

namespace SystemLens.Windows.Tests;

public class WinGetTests
{
    private const string PackageId = "jqlang.jq";

    /// <summary>Installs an old version of a small open-source tool, then updates it the way the app does.</summary>
    [DisposableMachineFact]
    public async Task A_real_app_is_found_updated_and_checked()
    {
        if (WinGet("install", "--id", PackageId, "--exact", "--version", "1.7", "--source", "winget", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity") is { } problem)
        {
            Assert.Skip("WinGet could not prepare the test: " + problem);
        }

        var source = new WinGetSource();
        AppUpdate update = Assert.Single(source.Check(default).Updates, u => u.PackageId == PackageId);
        Assert.Equal("1.7", update.InstalledVersion);

        var handler = new UpdateStepHandler(source);
        ActionPlan plan = new PlanFactory([handler]).Update([update]).Plan;
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        using (var history = new HistoryStore(Path.Combine(folder, "h.db")))
        using (var executor = new ActionExecutor([handler], history))
        {
            StepResult result = (await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;
            Assert.True(result.Status == StepStatus.Succeeded, result.Message);
        }

        Assert.Equal(update.NewVersion, source.InstalledVersion(PackageId));
        Directory.Delete(folder, true);
    }

    [Theory]
    [InlineData(PackageInstallerScope.System, ElevationRequirement.Unknown, PackageInstallerType.Wix, true)]
    [InlineData(PackageInstallerScope.User, ElevationRequirement.ElevatesSelf, PackageInstallerType.Inno, true)]
    [InlineData(PackageInstallerScope.User, ElevationRequirement.Unknown, PackageInstallerType.Inno, false)]
    [InlineData(PackageInstallerScope.User, ElevationRequirement.ElevationProhibited, PackageInstallerType.Exe, false)]
    [InlineData(PackageInstallerScope.Unknown, ElevationRequirement.Unknown, PackageInstallerType.Exe, true)]
    [InlineData(PackageInstallerScope.Unknown, ElevationRequirement.Unknown, PackageInstallerType.Portable, false)]
    public void Approval_is_announced_when_an_installer_asks_or_might(PackageInstallerScope scope, ElevationRequirement elevation, PackageInstallerType type, bool expected) =>
        Assert.Equal(expected, WinGetSource.AsksForAdmin(scope, elevation, type));

    /// <summary>Finds, reviews and installs a small open-source tool with nothing but SystemLens.</summary>
    [DisposableMachineFact]
    public async Task A_new_app_is_found_installed_and_checked()
    {
        const string Wanted = "junegunn.fzf";
        var source = new WinGetSource();
        AppSearch search = source.Find("fzf", default);
        Assert.Equal((Wanted, null), (search.Apps[0].PackageId, search.Apps[0].InstalledVersion));
        AppOffer offer = source.Describe(Wanted, default);
        Assert.True(offer is { FitsThisPc: true, NeedsAgreement: false, Publisher.Length: > 0, License.Length: > 0 }, offer.ToString());

        var handler = new InstallStepHandler(source);
        var factory = new PlanFactory([handler]);
        ActionPlan plan = factory.Install([offer]).Plan;
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        using (var history = new HistoryStore(Path.Combine(folder, "h.db")))
        using (var executor = new ActionExecutor([handler], history))
        {
            StepResult result = (await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;
            Assert.True(result.Status == StepStatus.Succeeded, result.Message);
        }

        Assert.Equal(offer.Version, source.InstalledVersion(Wanted));
        Assert.Equal(offer.Version, source.Find("fzf", default).Apps[0].InstalledVersion);
        Assert.Contains("already installed", Assert.Single(factory.Install([offer]).LeftOut).Reason);
        Directory.Delete(folder, true);
    }

    private static string? WinGet(params string[] arguments)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo("winget", arguments) { RedirectStandardOutput = true, CreateNoWindow = true })!;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0 ? null : $"code 0x{process.ExitCode:X8}. {output[^Math.Min(300, output.Length)..]}";
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return ex.Message;
        }
    }
}
