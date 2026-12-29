using SystemLens.Core.Actions;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.Machine;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Native;

namespace SystemLens.Windows.Tests;

public class AutoRecordingTests
{
    [Fact]
    public void Programs_are_named_without_opening_them()
    {
        Assert.Equal(Environment.ProcessPath, GameWatch.PathOf(Environment.ProcessId), ignoreCase: true);
        Assert.Null(GameWatch.PathOf(int.MaxValue - 7));
        var watch = new GameWatch();
        var self = new ProgramInFront(Environment.ProcessId, Environment.ProcessPath!, false);
        Assert.Contains(Environment.ProcessId, watch.ProcessesOf(Path.GetFileName(self.Path)));
        Assert.True(watch.IsRunning(self));
        Assert.False(watch.IsRunning(self with { Path = @"C:\Other\Program.exe" })); // The number was given to another program.
        if (watch.InFront() is { } front)
        {
            Assert.True(Path.IsPathFullyQualified(front.Path));
        }
    }

    [Fact]
    public void Libraries_are_read_and_name_places_that_can_be_a_game()
    {
        var libraries = new GameLibraries(GameCatalog.Load());
        Assert.All(libraries.Read(), g =>
        {
            Assert.NotEmpty(g.Name);
            Assert.True(GameLibrary.IsUsablePlace(g.Place));
        });
        string folder = Directory.CreateTempSubdirectory("systemlens-test-").FullName;
        try
        {
            Assert.Null(libraries.AntiCheatIn(folder));
            Directory.CreateDirectory(Path.Combine(folder, "EasyAntiCheat"));
            Assert.Equal("Easy Anti-Cheat", libraries.AntiCheatIn(folder));
            Assert.Null(libraries.AntiCheatIn(Path.Combine(folder, "missing")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void A_name_is_held_once_and_can_be_woken()
    {
        string name = @"Local\SystemLens.Test." + Guid.NewGuid();
        Assert.False(Presence.Exists(name));
        Assert.False(Presence.Signal(name));
        using (EventWaitHandle first = Presence.Claim(name)!)
        {
            Assert.Null(Presence.Claim(name));
            Assert.True(Presence.Exists(name));
            Assert.True(Presence.Signal(name));
            Assert.True(first.WaitOne(0));
        }

        Assert.False(Presence.Exists(name));
    }

    [DisposableMachineFact]
    public void The_own_startup_entry_is_written_and_removed()
    {
        var startup = new OwnStartup(@"C:\Apps\SystemLens\SystemLens.exe");
        Assert.Null(startup.Read());
        var handler = new AutoStartStepHandler(startup);
        AutoStartStep on = new(true, startup.Command) { Before = new StepState("none", "") };
        string undo = handler.Prepare(on)!;
        handler.Execute(on, new Progress<string>(), CancellationToken.None);
        try
        {
            Assert.Equal(AutoStart.On, AutoStartStepHandler.StateOf(startup));
            Assert.Contains(StartupReader.Read(new RegistryStartupApprovals()), e => e.Command == startup.Command);
            new RegistryStartupApprovals().Write(StartupSource.UserRegistry, OwnStartup.Name, StartupApproval.Disabled(DateTimeOffset.UtcNow));
            Assert.Equal(AutoStart.SwitchedOff, AutoStartStepHandler.StateOf(startup));
            new RegistryStartupApprovals().Write(StartupSource.UserRegistry, OwnStartup.Name, null);
            handler.Restore(on, undo, new Progress<string>(), CancellationToken.None);
            Assert.Null(startup.Read());
        }
        finally
        {
            startup.Write(null);
        }
    }

    // Windows remembers every program that ever showed an icon, so this one stays off a real PC.
    [DisposableMachineFact]
    public void The_icon_runs_until_it_is_told_to_quit()
    {
        var owner = new Owner();
        using var ready = new ManualResetEventSlim();
        TrayIcon? icon = null;
        var thread = new Thread(() =>
        {
            using (icon = new TrayIcon(owner))
            {
                ready.Set();
                icon.Run();
            }
        });
        thread.Start();
        Assert.True(ready.Wait(5000));
        icon!.Refresh();
        icon.Tell("Title", "Text");
        icon.Quit();
        Assert.True(thread.Join(5000));
        Assert.True(owner.Tips > 0);
    }

    private sealed class Owner : ITrayOwner
    {
        public int Tips { get; private set; }

        public string Tip
        {
            get
            {
                Tips++;
                return new string('x', 500); // Longer than Windows has room for.
            }
        }

        public IReadOnlyList<TrayEntry> Menu() => [];

        public void Choose(int id)
        {
        }

        public void Open()
        {
        }

        public void SessionEnds()
        {
        }
    }
}
