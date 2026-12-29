using System.Diagnostics;
using Microsoft.Management.Deployment;
using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Core.Machine;
using SystemLens.Windows.Apps;
using SystemLens.Windows.Machine;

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
        using var memory = new EagerMemoryCleanup();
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

        // And away again, from the list on the page Apps.
        InstalledApp app = Assert.Single(InstalledAppsReader.Read(), a => a.Name.Contains("fzf", StringComparison.OrdinalIgnoreCase));
        StepResult removed = await Uninstall(app, new DesktopApps());
        Assert.True(removed.Status == StepStatus.Succeeded, removed.Message);
        Assert.Null(source.InstalledVersion(Wanted));
        Directory.Delete(folder, true);
    }

    /// <summary>An uninstaller that starts a second program and ends at once, as many do, and one that leaves the app where it is.</summary>
    [DisposableMachineTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_uninstaller_of_the_app_runs_and_its_result_is_checked(bool works)
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SystemLensTest";
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        string late = Path.Combine(folder, "late.cmd"), first = Path.Combine(folder, "first.cmd");
        File.WriteAllText(late, $"ping -n 4 127.0.0.1 >nul\r\nreg delete \"HKCU\\{Key}\" /f\r\n");
        File.WriteAllText(first, works ? $"start \"\" /min cmd /c \"{late}\"\r\nexit /b 0\r\n" : "exit /b 0\r\n");
        using (RegistryKey key = Registry.CurrentUser.CreateSubKey(Key))
        {
            key.SetValue("DisplayName", "SystemLens Test App");
            key.SetValue("DisplayVersion", "1.2.3");
            key.SetValue("Publisher", "SystemLens");
            key.SetValue("UninstallString", $"cmd.exe /c \"{first}\"");
        }

        try
        {
            InstalledApp app = Assert.Single(InstalledAppsReader.Read(), a => a.Name == "SystemLens Test App");
            StepResult result = await Uninstall(app, new DesktopApps(works ? null : TimeSpan.FromSeconds(2)));
            Assert.True(result.Status == (works ? StepStatus.Succeeded : StepStatus.Unverified), result.Message);
            Assert.Equal(works, InstalledAppsReader.FindDesktop(app.Entry!) is null);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(Key, false);
        }
    }

    private static async Task<StepResult> Uninstall(InstalledApp app, DesktopApps desktop)
    {
        var handler = new UninstallStepHandler(desktop, new StorePackages(), PreinstalledCatalog.Load());
        ActionPlan plan = new PlanFactory([handler]).Uninstall(app).Plan;
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        using var history = new HistoryStore(Path.Combine(folder, "h.db"));
        using var executor = new ActionExecutor([handler], history);
        return (await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps[0].Result;
    }

    [Theory]
    [InlineData(@"ARP\Machine\X64\Tool", @"machine\tool", true)]
    [InlineData(@"ARP\Machine\X86\Tool", @"machine32\Tool", true)]
    [InlineData(@"ARP\User\X64\Tool", @"user\Tool", true)]
    [InlineData(@"ARP\Machine\X86\Tool", @"machine\Tool", false)]
    [InlineData(@"ARP\Machine\X64\Tool", @"user\Tool", false)]
    [InlineData(@"ARP\Machine\X64\Tool 2", @"machine\Tool", false)]
    [InlineData(@"MSIX\Tool", @"machine\Tool", false)]
    public void Only_the_very_same_entry_is_uninstalled(string packageId, string entry, bool same) =>
        Assert.Equal(same, WinGetSource.IsEntry(packageId, entry));

    /// <summary>Read-only: every entry on the list leads back to the same app.</summary>
    [Fact]
    public void Every_desktop_app_is_found_again_by_its_entry()
    {
        Assert.All(InstalledAppsReader.Read().Where(a => a.Kind == AppKind.Desktop), a => Assert.Equal((a.Name, a.Version), (InstalledAppsReader.FindDesktop(a.Entry!)?.Name, InstalledAppsReader.FindDesktop(a.Entry!)?.Version)));
        Assert.Null(InstalledAppsReader.FindDesktop(@"machine\"));
        Assert.Null(InstalledAppsReader.FindDesktop(@"elsewhere\Tool"));
        Assert.Null(InstalledAppsReader.FindDesktop(@"user\..\Run"));
    }

    /// <summary>The whole way between two PCs on one machine: save, compare, install what is missing, and let WinGet read the file as well.</summary>
    [DisposableMachineFact]
    public async Task A_list_is_saved_opened_and_installed()
    {
        const string Here = "sharkdp.hexyl";
        const string Missing = "sharkdp.hyperfine";
        if (WinGet("install", "--id", Here, "--exact", "--source", "winget", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity") is { } problem)
        {
            Assert.Skip("WinGet could not prepare the test: " + problem);
        }

        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        var source = new WinGetSource();
        IReadOnlyList<InstalledPackage> installed = source.Installed(default);
        Assert.Contains(installed, p => p is { PackageId: Here, IsInCatalogue: true, Version.Length: > 0 });
        Assert.All(installed.Where(p => p.IsInCatalogue), p => Assert.True(AppListFile.IsPackageId(p.PackageId), p.PackageId));

        string path = Path.Combine(folder, "Apps.json");
        AppListFile.Save(path, [Here, Missing, "SystemLens.DoesNotExist"], DateTimeOffset.UtcNow);
        IReadOnlyList<ListedApp> listed = AppListCheck.Compare(AppListFile.Load(path), source, null, default);
        Assert.Equal([(Missing, ListedState.CanInstall), ("SystemLens.DoesNotExist", ListedState.NotFound), (Here, ListedState.Installed)], listed.Select(a => (a.PackageId, a.State)));

        var handler = new InstallStepHandler(source);
        ActionPlan plan = new PlanFactory([handler]).Install([.. listed.Select(a => a.Offer).OfType<AppOffer>()]).Plan;
        using (var history = new HistoryStore(Path.Combine(folder, "h.db")))
        using (var executor = new ActionExecutor([handler], history))
        {
            StepResult result = Assert.Single((await executor.RunAsync(plan.Approve(plan.Fingerprint), null, default)).Steps).Result;
            Assert.True(result.Status == StepStatus.Succeeded, result.Message);
        }

        // Both ways with WinGet itself: it accepts our file, and we read the one it writes.
        AppListFile.Save(path, [Here, Missing], DateTimeOffset.UtcNow);
        Assert.Null(WinGet("import", "--import-file", path, "--no-upgrade", "--accept-source-agreements", "--accept-package-agreements", "--disable-interactivity"));
        string exported = Path.Combine(folder, "Exported.json");
        Assert.Null(WinGet("export", "--output", exported, "--source", "winget", "--include-versions", "--accept-source-agreements", "--disable-interactivity"));
        AppList theirs = AppListFile.Load(exported);
        Assert.Contains(Here, theirs.PackageIds);
        Assert.Contains(Missing, theirs.PackageIds);
        Assert.Equal(0, theirs.Unreadable);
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
