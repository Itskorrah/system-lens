using System.Globalization;
using Microsoft.Win32;
using SystemLens.Core.Actions;
using SystemLens.Core.Repair;
using SystemLens.Core.Services;
using SystemLens.Windows.Actions;

namespace SystemLens.Windows.Repair;

/// <summary>
/// Gives Windows Update empty folders to start from, the way Microsoft describes it: its services stop, the folders get
/// another name, and the services start again. The old folders stay, so that undo can give them their names back.
/// </summary>
public sealed class UpdateRepair : IRepair
{
    private const string Mark = ".before-reset-";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(40);

    /// <summary>In the order in which they stop. The third needs the last one.</summary>
    private static readonly string[] Services = ["wuauserv", "BITS", "AppIDSvc", "CryptSvc"];

    private readonly IServiceControl _services;
    private readonly string[] _folders;
    private readonly Func<bool> _mayRun;

    public UpdateRepair(IServiceControl services)
        : this(services, Environment.GetFolderPath(Environment.SpecialFolder.Windows), () => Environment.IsPrivilegedProcess)
    {
    }

    internal UpdateRepair(IServiceControl services, string windows, Func<bool> mayRun)
    {
        _services = services;
        _folders = [Path.Combine(windows, @"SoftwareDistribution\DataStore"), Path.Combine(windows, @"SoftwareDistribution\Download"), Path.Combine(windows, @"System32\catroot2")];
        _mayRun = mayRun;
    }

    public RepairKind Kind => RepairKind.WindowsUpdate;

    /// <summary>A new folder has another time of birth, which shows that the old one was put aside.</summary>
    public StepState Look() => new(string.Join('|', _folders.Select(f => Directory.Exists(f) ? Directory.GetCreationTimeUtc(f).Ticks.ToString(CultureInfo.InvariantCulture) : "none")), "In use");

    public bool IsDone(StepState before, StepState now) => before.Token.Split('|').Zip(now.Token.Split('|')).All(p => p.First == "none" || p.First != p.Second);

    public string? WhyNot() => !_mayRun() ? RepairStepHandler.NeedsRights
        : WaitsForRestart() ? "An update waits for a restart. Restart Windows first, because resetting now could spoil that update."
        : null;

    /// <summary>The ending of the names under which the old folders wait.</summary>
    public string? Save() => DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);

    public StepOutcome Run(string? saved, IProgress<string> activity, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Exchange(activity, () =>
        {
            var moved = new List<string>();
            try
            {
                foreach (string folder in _folders.Where(Directory.Exists))
                {
                    MoveWhenFree(folder, folder + Mark + saved);
                    moved.Add(folder);
                }
            }
            catch
            {
                foreach (string folder in moved)
                {
                    PutInPlace(folder, saved!);
                }

                throw;
            }
        });

        // Only the newest copy can be put back, so older ones are of no more use.
        foreach (string old in _folders.SelectMany(f => Directory.EnumerateDirectories(Path.GetDirectoryName(f)!, Path.GetFileName(f) + Mark + "*")).Where(d => !d.EndsWith(Mark + saved, StringComparison.Ordinal)).ToArray())
        {
            Delete(old);
        }

        return new StepOutcome(saved, "Windows Update starts anew. Search for updates now to see whether it helped.");
    }

    public void PutBack(string saved, IProgress<string> activity, CancellationToken cancellation)
    {
        if (saved.Length != 14 || !saved.All(char.IsAsciiDigit))
        {
            throw new InvalidOperationException("The record of this change is damaged, so SystemLens cannot undo it.");
        }

        if (WhyNot() is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        string[] kept = [.. _folders.Where(f => Directory.Exists(f + Mark + saved))];
        if (kept.Length == 0)
        {
            throw new InvalidOperationException("The old files of Windows Update are gone, so there is nothing to put back.");
        }

        Exchange(activity, () =>
        {
            foreach (string folder in kept)
            {
                PutInPlace(folder, saved);
            }
        });
    }

    /// <summary>The folder that Windows made since then goes only when the old one is back in its place.</summary>
    private void PutInPlace(string folder, string saved)
    {
        string old = folder + Mark + saved, since = folder + Mark + "undone";
        Delete(since);
        if (Directory.Exists(folder))
        {
            MoveWhenFree(folder, since);
        }

        Directory.Move(old, folder);
        Delete(since);
    }

    private void Exchange(IProgress<string> activity, Action exchange)
    {
        string[] ran = [.. Services.Where(s => _services.Read(s)?.State is ServiceState.Running or ServiceState.Starting)];
        try
        {
            activity.Report("Stopping Windows Update");
            Array.ForEach(ran, Stop);
            activity.Report("Changing the folders");
            exchange();
        }
        finally
        {
            activity.Report("Starting Windows Update");
            foreach (string service in ran.Reverse())
            {
                try
                {
                    _services.Start(service);
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or UnauthorizedAccessException)
                {
                    // Windows starts each of them by itself as soon as something needs it.
                }
            }
        }
    }

    private void Stop(string name)
    {
        for (long start = Environment.TickCount64; _services.Read(name) is { State: not ServiceState.Stopped } service; Thread.Sleep(100))
        {
            if (Environment.TickCount64 - start > Patience.TotalMilliseconds)
            {
                throw new InvalidOperationException($"The service {name} did not stop, so nothing was changed. An update may be running. Try again later.");
            }

            // One that is still starting takes no orders yet, so it is asked as soon as it runs.
            if (service is { State: ServiceState.Running, AcceptsStop: true })
            {
                try
                {
                    _services.Stop(name);
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // It changed its mind in between. The next look decides.
                }
            }
        }
    }

    /// <summary>Windows starts these services again whenever something asks for them, so one that came back is stopped again.</summary>
    private void MoveWhenFree(string from, string to)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < 8)
            {
                Thread.Sleep(500);
                Array.ForEach(Services, Stop);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Something still uses {from}. An update may be running. Try again later.", ex);
            }
        }
    }

    private static void Delete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left-over files do no harm, and the next reset tries again.
        }
    }

    private static bool WaitsForRestart()
    {
        using RegistryKey? update = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        using RegistryKey? servicing = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return update is not null || servicing is not null;
    }
}
