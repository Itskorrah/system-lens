using System.Runtime.InteropServices;
using SystemLens.Core.Actions;
using SystemLens.Core.Apps;
using SystemLens.Core.History;
using SystemLens.Windows.Apps;
using Windows.Foundation;
using Windows.Management.Deployment;

namespace SystemLens.Windows.Tests;

public class StorePackagesTests
{
    private const string AppInstaller = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";
    private static readonly PreinstalledCatalog Catalog = PreinstalledCatalog.Load();

    [Fact]
    public void Reading_tells_apps_shared_parts_and_windows_parts_apart()
    {
        var packages = new StorePackages();
        IReadOnlyList<StorePackage> all = packages.Read();
        Assert.True(all.Count > 5);
        Assert.Contains(all, p => p.Kind == StorePackageKind.WindowsPart);
        Assert.Contains(all, p => p.Kind == StorePackageKind.SharedPart);
        Assert.True(all.All(p => p.FullName.Length > 0 && p.Name.Length > 0 && p.Version.Count(c => c == '.') == 3));

        // A package that seems to need itself would never be offered.
        Assert.True(all.Where(p => p.Kind == StorePackageKind.App).All(p => !p.NeededBy.Contains(p.Name)));

        PreinstalledCheck check = PreinstalledCheck.Of(all, Catalog);
        Assert.True(check.Offered.All(a => a.Known is { WhyKept: null } && a.Package is { Kind: StorePackageKind.App, NeededBy.Count: 0, Problem: null }));
        foreach (StorePackage one in all.Where(p => p.Kind == StorePackageKind.App).Take(3))
        {
            StorePackage found = packages.Find(one.FamilyName)!;
            Assert.True(found.FullName == one.FullName && found.Kind == one.Kind && found.NeededBy.SequenceEqual(one.NeededBy));
            Assert.True(packages.Installed(one.FamilyName) == new StoreVersion(one.FullName, one.Version));
        }

        Assert.Null(packages.Find("SystemLens.DoesNotExist_8wekyb3d8bbwe"));
        Assert.Null(packages.Installed("SystemLens.DoesNotExist_8wekyb3d8bbwe"));
    }

    /// <summary>The whole way with real apps: remove, check, undo from the copy Windows kept, and then the same without such a copy.</summary>
    [DisposableMachineFact]
    public async Task Real_apps_are_removed_put_back_and_missed_when_no_copy_is_left()
    {
        using var memory = new EagerMemoryCleanup();
        var packages = new StorePackages();
        PreinstalledCheck check = PreinstalledCheck.Of(packages.Read(), Catalog);
        PreinstalledApp[] offered = [.. check.Offered.Take(6)];
        string leftOut = string.Join("\n", check.LeftOut.Select(a => a.Package.FullName + ": " + a.Reason));
        Assert.True(check.LeftOut.All(a => a.Known is not { WhyKept: null }), "An app that could be removed was left out.\n" + leftOut);
        if (offered.Length == 0)
        {
            Assert.Skip($"This machine came without any app that SystemLens offers to remove. It has {check.WindowsParts} parts of Windows, {check.SharedParts} shared parts and:\n" + leftOut);
        }

        TestContext.Current.SendDiagnosticMessage("Removing " + string.Join(", ", offered.Select(a => a.Name)));
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        var handler = new RemoveAppStepHandler(packages, Catalog);
        var factory = new PlanFactory([handler]);
        using (var history = new HistoryStore(Path.Combine(folder, "h.db")))
        using (var executor = new ActionExecutor([handler], history))
        {
            string[] marks = [.. offered.Select(a => Mark(a.Package.FamilyName))];
            ProposedPlan proposed = factory.RemoveApps([.. offered.Select(a => a.Known!)]);
            Assert.Empty(proposed.LeftOut);
            ActionRun run = await executor.RunAsync(proposed.Plan.Approve(proposed.Plan.Fingerprint), null, default);
            Assert.All(run.Steps, s => Assert.True(s.Result.Status == StepStatus.Succeeded, s.Step.Target + ": " + s.Result.Message));
            Assert.All(offered, a => Assert.Null(packages.Installed(a.Package.FamilyName)));
            Assert.All(marks, m => Assert.False(File.Exists(m), "The review says that the app's own data is deleted."));

            run = await executor.RestoreAsync(history.Recent(1)[0], null, default);
            Assert.All(run.Steps, s => Assert.True(s.Result.Status == StepStatus.Restored, s.Step.Target + ": " + s.Result.Message));
            Assert.All(offered, a => Assert.NotNull(packages.Installed(a.Package.FamilyName)));
            Assert.All(marks, m => Assert.False(File.Exists(m), "The review says that the data does not come back."));

            KnownApp last = offered[0].Known!;
            ActionPlan again = factory.RemoveApps([last]).Plan;
            run = await executor.RunAsync(again.Approve(again.Fingerprint), null, default);
            Assert.True(run.Status == RunStatus.Completed, run.Steps[0].Result.Message);

            // Windows holds on to its copy for longer than it needs, so take it away as an administrator would.
            // It can refuse while it is busy, and it can clear the copy itself in between. Only what is left at the end counts.
            var manager = new PackageManager();
            string answers = "";
            for (int attempt = 0; attempt < 20 && manager.FindPackages(last.FamilyName).Any(); attempt++)
            {
                await Task.Delay(attempt == 0 ? 0 : 1000, TestContext.Current.CancellationToken);
                try
                {
                    answers += "\nDeprovision: " + await Answer(manager.DeprovisionPackageForAllUsersAsync(last.FamilyName));
                    foreach (string copy in manager.FindPackages(last.FamilyName).Select(p => p.Id.FullName).ToArray())
                    {
                        answers += "\nRemove: " + await Answer(manager.RemovePackageAsync(copy, RemovalOptions.RemoveForAllUsers));
                    }
                }
                catch (COMException refusal)
                {
                    answers += "\nRefused: " + refusal.Message;
                }
            }

            Assert.True(!manager.FindPackages(last.FamilyName).Any(), "Windows kept its copy of " + last.Name + "." + answers);
            TestContext.Current.SendDiagnosticMessage("Taking the copy away:" + answers);
            StepResult undo = (await executor.RestoreAsync(run, null, default)).Steps[0].Result;
            Assert.Equal(StepStatus.Succeeded, undo.Status);
            Assert.True(undo.Message.StartsWith(ActionExecutor.UndoFailed + "Windows ", StringComparison.Ordinal) && undo.Message.EndsWith(RemoveAppStep.StoreHint, StringComparison.Ordinal) && !undo.Message.Contains("0x"), undo.Message);
            var problem = Assert.Throws<AppSourceException>(() => packages.PutBack("SystemLens.DoesNotExist_8wekyb3d8bbwe", new Quiet()));
            Assert.EndsWith(RemoveAppStep.StoreHint, problem.Message); // Windows Server says that there is no copy, Windows 11 only that it failed.
            Assert.Null(packages.Installed(last.FamilyName));
        }

        Directory.Delete(folder, true);
    }

    [DisposableMachineFact]
    public void Windows_itself_also_refuses_to_remove_its_parts()
    {
        var packages = new StorePackages();
        StoreVersion before = packages.Installed(AppInstaller)!;
        var problem = Assert.Throws<AppSourceException>(() => packages.Remove(before.FullName, new Quiet()));
        Assert.Contains("does not allow", problem.Message);
        Assert.Equal(before, packages.Installed(AppInstaller));
    }

    private static async Task<string> Answer(IAsyncOperationWithProgress<DeploymentResult, DeploymentProgress> operation)
    {
        string text = (await operation).ErrorText;
        GC.KeepAlive(operation);
        return text;
    }

    /// <summary>Puts a file where the app keeps its own data.</summary>
    private static string Mark(string familyName)
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", familyName, "LocalState", "systemlens-test.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
        return path;
    }

    private sealed class Quiet : IProgress<string>
    {
        public void Report(string value) { }
    }
}
