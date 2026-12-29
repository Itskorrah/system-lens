using System.Diagnostics;
using SystemLens.Core.Actions;
using SystemLens.Core.Telemetry;
using SystemLens.Windows.Actions;
using SystemLens.Windows.Telemetry;

namespace SystemLens.Windows.Tests;

/// <summary>Changes only a process that the test itself has started.</summary>
public class WindowsTunerTests
{
    private readonly WindowsTuner _tuner = new();

    [Fact]
    public void Changes_a_process_and_puts_it_back()
    {
        using Process process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/q /k rem") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            var running = new RunningProcess(process.Id, process.StartTime.ToFileTimeUtc(), "cmd.exe");
            var handler = new TuneStepHandler(new WindowsTasks(), _tuner);
            ProcessPriorityClass started = process.PriorityClass; // Not always normal: a process takes over a low one from what started it.
            (TuneKind Kind, long Value, long Other)[] changes = [(TuneKind.Priority, (long)ProcessPriority.BelowNormal, (long)ProcessPriority.Idle), (TuneKind.Efficiency, 1, 0), .. _tuner.Processors > 1 ? [(TuneKind.Processors, 1L, 2L)] : Array.Empty<(TuneKind, long, long)>()];
            Assert.True(_tuner.MayChange(running));
            Assert.False(_tuner.MayChange(running with { StartedAt = 1 }));
            foreach ((TuneKind kind, long first, long other) in changes)
            {
                long? before = _tuner.Get(running, kind);
                Assert.NotNull(before);
                long value = before == first ? other : first;
                var step = new TuneStep("Test", [running], kind, value) { Before = handler.Observe(new TuneStep("Test", [running], kind, value) { Before = new StepState("", "") }) };
                string data = handler.Execute(step, new Progress<string>(), CancellationToken.None).RestoreData!;
                Assert.Equal(value, _tuner.Get(running, kind));
                process.Refresh();
                Assert.Equal(kind != TuneKind.Priority, started == process.PriorityClass);
                handler.Restore(step, data, new Progress<string>(), CancellationToken.None);
                Assert.Equal(before, _tuner.Get(running, kind));
            }

            // An app can ask Windows never to slow it down. Undo gives it exactly that back.
            _tuner.Set(running, TuneKind.Efficiency, 2);
            var thrifty = new TuneStep("Test", [running], TuneKind.Efficiency, 1) { Before = new StepState("2", "Off") };
            string asked = handler.Execute(thrifty, new Progress<string>(), CancellationToken.None).RestoreData!;
            Assert.Equal(1, _tuner.Get(running, TuneKind.Efficiency));
            handler.Restore(thrifty, asked, new Progress<string>(), CancellationToken.None);
            Assert.Equal(2, _tuner.Get(running, TuneKind.Efficiency));

            process.Refresh();
            Assert.Equal(started, process.PriorityClass);
            RunningProcess gone = running with { StartedAt = 1 };
            Assert.Null(_tuner.Get(gone, TuneKind.Priority));
            _tuner.Set(gone, TuneKind.Priority, (long)ProcessPriority.High); // The number belongs to another process now.
            process.Refresh();
            Assert.Equal(started, process.PriorityClass);
        }
        finally
        {
            process.Kill();
        }
    }

    [Fact]
    public void Knows_who_is_signed_in_and_what_belongs_to_them()
    {
        IReadOnlyList<UserSession>? users = new UserSessions().Read();
        Assert.NotNull(users);
        Assert.All(users, u => Assert.True(u.Name.Length > 0 && !(u.SignedInAt > DateTimeOffset.Now)));
        using var telemetry = new WindowsTelemetrySource();
        ProcessReading me = telemetry.Read(includeProcesses: true).Processes.Single(p => p.Id == Environment.ProcessId);
        using Process self = Process.GetCurrentProcess();
        Assert.Equal(self.SessionId, me.SessionId);
        Assert.True(me.ProcessorTicks > 0 && me.IoBytes > 0);
        if (users.FirstOrDefault(u => u.Session == me.SessionId) is { } user)
        {
            Assert.Equal(Environment.UserName, user.Name, ignoreCase: true);
        }
    }
}
