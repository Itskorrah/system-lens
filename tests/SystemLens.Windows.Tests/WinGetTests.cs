using System.Diagnostics;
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
