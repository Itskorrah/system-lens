// Read-only timings of the two costs users would notice: scanning and monitoring.
// Prints totals only, never names or paths, so results can be shared.
// "--updates" times the check for app updates instead, and "--find words" a search for new apps. Both use the internet, as they do in the app.
// "--lists" makes an app list of this PC and compares it, together with any list files that follow.
// "--repositories [folder]" reads the Git repositories and package caches that a scan finds, and prints counts only.
// "--preinstalled" reads the packages of this account and prints how many would be offered, without names. It removes nothing.
// "--uninstall" compares the desktop apps on the page Apps with what WinGet could uninstall, and prints counts only. It uninstalls nothing.
// "--catalogue" asks WinGet whether it still has every app on the page Get apps, and compares how SystemLens and WinGet recognise those that are installed here. It installs nothing.
// "--settings" reads the Windows settings of this account and prints how many can be changed, without names or values. It changes nothing.
// "--profiles" reads how each profile would find this account and prints counts only. It never switches one on.
// "--changes" reads what Windows recorded about changes and problems, and prints counts only, without names or dates.
// "--connection" reads how this PC is connected and prints counts and yes or no, without names or addresses. It tests nothing and sends nothing.
// "--devices" reads the connected devices and their drivers, and prints counts only.
// "--frames" listens to presented frames for ten seconds, then records the app in front for twenty, and prints counts and costs, without names.
// "--watch" measures what waiting for a game costs, and counts the games that launchers have installed, without names. It records nothing.
// "--search" searches the names of the installed apps in memory, and prints counts and times, without names.
using System.Diagnostics;
using SystemLens.Core.Apps;
using SystemLens.Core.Changes;
using SystemLens.Core.Connection;
using SystemLens.Core.Devices;
using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.History;
using SystemLens.Core.Profiles;
using SystemLens.Core.Repositories;
using SystemLens.Core.Search;
using SystemLens.Core.Settings;
using SystemLens.Core.Storage;
using SystemLens.Windows.Apps;
using SystemLens.Windows.Connection;
using SystemLens.Windows.Gaming;
using SystemLens.Windows.Machine;
using SystemLens.Windows.Settings;
using SystemLens.Windows.Storage;
using SystemLens.Windows.Telemetry;

if (args is ["--performance"])
{
    // What the Performance view costs each second while it is open.
    long opened = Stopwatch.GetTimestamp();
    using var parts = new WindowsPerformanceSource();
    parts.Read();
    Console.WriteLine($"opening it: {Stopwatch.GetElapsedTime(opened).TotalMilliseconds:N0} ms");
    var spent = new List<double>();
    for (int i = 0; i < 12; i++)
    {
        Thread.Sleep(500);
        long start = Stopwatch.GetTimestamp();
        parts.Read();
        spent.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    spent.Sort();
    SystemLens.Core.Telemetry.PerformanceReading last = parts.Read();
    Console.WriteLine($"one reading: median {spent[6]:N1} ms, slowest {spent[^1]:N1} ms, {last.Cores.Count} threads, {last.Drives.Count} drives, {last.Adapters.Count} adapters, {last.Cards.Count} graphics cards, speed {(last.Megahertz is null ? "unknown" : "known")}, card temperature {(last.Cards.Any(c => c.Temperature is not null) ? "known" : "unknown")}");
    return;
}

if (args is ["--updates"])
{
    var source = new WinGetSource();
    for (int run = 1; run <= 2; run++)
    {
        long start = Stopwatch.GetTimestamp();
        UpdateCheck check = source.Check(CancellationToken.None);
        AppUpdate? one = check.Updates.Count > 0 ? check.Updates[0] : null;
        bool same = one is null || source.InstalledVersion(one.PackageId) == one.InstalledVersion;
        Console.WriteLine($"updates {run}: {check.Installed} apps, {check.Known} in the catalogue, {check.Updates.Count} updates, {check.Updates.Count(u => u.NeedsAgreement)} need an agreement, {check.Updates.Count(u => u.AsksForAdmin)} may ask for approval, version read back {(same ? "matches" : "DIFFERS")}, {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s");
    }

    return;
}

if (args is ["--search"])
{
    long start = Stopwatch.GetTimestamp();
    var apps = InstalledAppsReader.Read();
    Console.WriteLine($"apps: {apps.Count} read in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
    foreach (int entries in new[] { apps.Count, 5000 })
    {
        var index = new SearchIndex<int>();
        start = Stopwatch.GetTimestamp();
        for (int i = 0; i < entries; i++)
        {
            index.Add(i, apps[i % apps.Count].Name + (i < apps.Count ? "" : " " + (char)(97 + (i % 26)) + i), "session game", apps[i % apps.Count].Publisher ?? "");
        }

        double built = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        string[] typed = ["m", "mic", "micro", "microsfot", "visual studoi code", "why is my computer so slow", "zzzzzzzz"];
        double[] times = [.. Enumerable.Range(0, 20).SelectMany(_ => typed).Select(t =>
        {
            long at = Stopwatch.GetTimestamp();
            _ = index.Find(t);
            return Stopwatch.GetElapsedTime(at).TotalMilliseconds;
        }).Skip(typed.Length).Order()];
        Console.WriteLine($"search in {entries} entries: built in {built:N0} ms, a search takes {times[times.Length / 2]:N2} ms, the slowest {times[^1]:N1} ms");
    }

    return;
}

if (args is ["--watch"])
{
    var catalog = GameCatalog.Load();
    var libraries = new GameLibraries(catalog);
    long start = Stopwatch.GetTimestamp();
    IReadOnlyList<FoundGame> games = libraries.Read();
    Console.WriteLine($"libraries: {games.Count} games from {games.Select(g => g.Store).Distinct().Count()} launchers, {games.Count(g => Directory.Exists(g.Place) || File.Exists(g.Place))} of them there, {games.Count(g => g.Build is not null)} with a build number, {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
    start = Stopwatch.GetTimestamp();
    var judge = new GameJudge(catalog, libraries.AntiCheatIn);
    Console.WriteLine($"careful with {games.Count(g => judge.Usual(g).Mode == RecordMode.PlayTime)} of them, {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
    var watch = new GameWatch();
    int seen = 0;
    TimeSpan before = Process.GetCurrentProcess().TotalProcessorTime;
    const int Looks = 720;
    for (int i = 0; i < Looks; i++)
    {
        seen += watch.InFront() is { } front && judge.Judge(front.Path, games, []) is not null ? 1 : 0;
    }

    double each = (Process.GetCurrentProcess().TotalProcessorTime - before).TotalMilliseconds / Looks;
    Console.WriteLine($"looking: {seen} of {Looks} looks named the program in front, {each:N3} ms each, so {each / AutoRecorder.LookEvery.TotalMilliseconds:P3} of one thread");
    start = Stopwatch.GetTimestamp();
    double use = watch.GraphicsUse(Environment.ProcessId);
    Console.WriteLine($"graphics use of one program: {(use >= 0 ? "read" : "MISSING")}, {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
    return;
}

if (args is ["--catalogue", .. var show])
{
    var apps = AppCatalogue.Load();
    IReadOnlyList<string> missing = WinGetSource.Missing(apps.Apps.Select(a => a.Id));
    Console.WriteLine($"catalogue: {apps.Apps.Count} apps, {missing.Count} missing" + (missing.Count == 0 ? "" : ": " + string.Join(", ", missing)));
    HashSet<string> byName = [.. apps.On(InstalledAppsReader.Read()).Keys];
    HashSet<string> byWinGet = [.. new WinGetSource().Installed(default).Select(p => apps.Find(p.PackageId)?.Id).OfType<string>()];
    Console.WriteLine($"installed here: {byName.Count} by name, {byWinGet.Count} by WinGet, {byName.Intersect(byWinGet).Count()} by both");
    if (show is ["names"])
    {
        Console.WriteLine($"  only by name: {string.Join(", ", byName.Except(byWinGet))}. Only by WinGet: {string.Join(", ", byWinGet.Except(byName))}."); // For your own eyes: it says what is installed.
    }

    Environment.ExitCode = missing.Count == 0 ? 0 : 1;
    return;
}

if (args is ["--uninstall"])
{
    var desktop = new DesktopApps();
    string[] entries = [.. InstalledAppsReader.Read().Where(a => a is { Kind: SystemLens.Core.Machine.AppKind.Desktop, IsSystemComponent: false }).Select(a => a.Entry!)];
    string[] free = [.. entries.Where(e => desktop.Find(e) is { Obstacle: null })];
    long start = Stopwatch.GetTimestamp();
    IReadOnlyList<string> known = WinGetSource.Knows(free);
    Console.WriteLine($"uninstall: {entries.Length} desktop apps, {entries.Length - free.Length} with an obstacle, {known.Count} of the other {free.Length} found by WinGet, {Stopwatch.GetElapsedTime(start).TotalSeconds:N2} s");
    foreach (IGrouping<string, string> place in free.Except(known).GroupBy(e => e.Split('\\')[0]))
    {
        Console.WriteLine($"  not found: {place.Count()} in {place.Key}");
    }

    return;
}

if (args is ["--preinstalled"])
{
    var packages = new StorePackages();
    PreinstalledCatalog catalog = PreinstalledCatalog.Load();
    for (int run = 1; run <= 2; run++)
    {
        long start = Stopwatch.GetTimestamp();
        PreinstalledCheck check = PreinstalledCheck.Of(packages.Read(), catalog);
        double read = Stopwatch.GetElapsedTime(start).TotalSeconds;
        start = Stopwatch.GetTimestamp();
        bool same = check.Offered is not [var first, ..] || packages.Find(first.Package.FamilyName)?.FullName == first.Package.FullName;
        Console.WriteLine($"preinstalled {run}: {check.Offered.Count} offered, {check.LeftOut.Count} left out ({check.LeftOut.Count(a => a.Known is null)} not known, {check.LeftOut.Count(a => a.Known is { WhyKept: null })} held back by their state), {check.WindowsParts} Windows parts, {check.SharedParts} shared parts, {read:N2} s. Finding one again {(same ? "matches" : "DIFFERS")}, {Stopwatch.GetElapsedTime(start).TotalSeconds:N2} s");
    }

    return;
}

if (args is ["--settings"])
{
    var windows = new WindowsSettings();
    var catalog = SettingsCatalog.Load();
    for (int run = 1; run <= 2; run++)
    {
        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<SettingState> states = SettingsCheck.Of(catalog, windows);
        double read = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        SettingState[] open = [.. states.Where(s => s.CanChange)];
        Console.WriteLine($"settings {run}: {states.Count} in the list, {open.Length} can be changed ({open.Count(s => s.Stored.Kind == StoredKind.NotSet)} not set, {open.Count(s => s.Current == s.Setting.Choice(s.Setting.Default))} as Windows has them by default), {states.Count(s => s.Reason == SettingsCheck.Managed)} managed, {states.Count(s => s.Setting.Key is not null && s.Reason is not null && s.Reason != SettingsCheck.Managed)} unknown or too old, {states.Count(s => s.Setting.OnlyInWindows is not null)} left to Windows Settings, {read:N0} ms");
    }

    foreach (PowerReading reading in Enum.GetValues<PowerReading>())
    {
        PowerTimes times = windows.ReadPower(reading);
        Console.WriteLine($"power times: {new[] { times.PluggedIn, times.OnBattery }.Count(t => t is not null)} read, {new[] { times.DefaultPluggedIn, times.DefaultOnBattery }.Count(t => t is not null)} defaults read, {(times.HasBattery ? 2 : 1)} expected of each");
    }

    return;
}

if (args is ["--profiles"])
{
    var windows = new WindowsSettings();
    var catalog = SettingsCatalog.Load();
    int total = 0;
    foreach (Profile profile in ProfileCatalog.Load().Profiles)
    {
        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<ProfileItemState> items = ProfileItemState.Of(profile, catalog, windows);
        double read = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        int Count(ProfileItemStatus status) => items.Count(i => i.Status == status);
        total += items.Count;
        Console.WriteLine($"{profile.Id}: {profile.Items.Count} settings, {Count(ProfileItemStatus.Offered)} would change, {Count(ProfileItemStatus.AlreadySo)} are so already, {Count(ProfileItemStatus.LeftAlone)} left alone, {items.Count(i => i.State.Stored.Kind == StoredKind.NotSet)} not set, {read:N1} ms");
    }

    WindowsSetting[] used = [.. ProfileCatalog.Load().Profiles.SelectMany(p => p.Items).Select(i => catalog.Find(i.Setting)!).Distinct()];
    Console.WriteLine($"all: {total} settings, {used.Length} different ones, {used.Sum(s => windows.MissingKeys(s).Count)} registry keys do not exist yet");
    return;
}

if (args is ["--connection"])
{
    for (int run = 1; run <= 2; run++)
    {
        var probe = new ConnectionProbe();
        long start = Stopwatch.GetTimestamp();
        ConnectionFacts facts = probe.Read();
        double read = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        string kinds = string.Join(", ", (facts.Links ?? []).GroupBy(l => l.Kind).Select(g => $"{g.Count()} {g.Key} ({g.Count(l => l.IsUp)} up)"));
        Console.WriteLine($"connection {run}: {facts.Links?.Count ?? -1} adapters: {kinds}. In use: {facts.Way?.Kind.ToString() ?? "none"}, near the PC {facts.Near?.Kind.ToString() ?? "none"}, families {string.Join("+", facts.Families)}, {read:N0} ms");
        Console.WriteLine($"  router {(facts.Router is null ? "none" : "known")}, in the network: {(facts.Router is { } router ? probe.IsInNetwork(router, facts.Near!.Id)?.ToString() ?? "not sure" : "-")}, {facts.Way?.NameServers.Count ?? 0} name servers, signal {(facts.Near?.SignalBars is null ? "none" : "read")}, speed {(facts.Near?.BitsPerSecond is null ? "none" : "read")}, counters {(facts.Way is { } way && probe.ReadTraffic(way.Id) is { Received: > 0 } ? "read" : "none")}");
        Console.WriteLine($"  Windows says {facts.Windows}, proxy {facts.Proxy?.Kind.ToString() ?? "not readable"}, verdict before a test {ConnectionReport.Of(facts, null).Verdict}, {ConnectionReport.Of(facts, null).AlsoSeen.Count} remarks, {ConnectionCheck.Contacts(facts).Count} places in the list");
    }

    return;
}

if (args is ["--devices"])
{
    for (int run = 1; run <= 2; run++)
    {
        long start = Stopwatch.GetTimestamp();
        IReadOnlyList<DeviceInfo>? devices = DeviceReader.Read();
        double read = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        if (devices is null)
        {
            Console.WriteLine("devices: Windows did not give the list");
            return;
        }

        DeviceReport report = DeviceReport.Of(devices);
        Console.WriteLine($"devices {run}: {devices.Count} connected in {report.All.Count} rows, {devices.Count(d => !d.IsWindowsDriver)} with a driver from a maker, {devices.Count(d => d.IsSoftware)} made by software, {read:N0} ms");
        Console.WriteLine($"  {report.Problems.Count} with a problem, {report.Quiet.Count} turned off or waiting, codes: {string.Join(", ", devices.Where(d => d.Problem != 0).GroupBy(d => d.Problem).Select(g => $"{g.Key?.ToString() ?? "unknown"} x{g.Count()}"))}");
        Console.WriteLine($"  missing: version {devices.Count(d => d.DriverVersion is null)}, date {devices.Count(d => d.DriverDate is null)}, driver maker {devices.Count(d => d.DriverMaker is null)}, class {devices.Count(d => d.Class is null)}, date before 2007 {devices.Count(d => d.DriverDate?.Year < 2007)}, no name {devices.Count(d => d.Name == "A device without a name")}");
        Console.WriteLine($"  years of drivers from makers: {string.Join(", ", devices.Where(d => !d.IsWindowsDriver && d.DriverDate is not null).GroupBy(d => d.DriverDate!.Value.Year).OrderBy(g => g.Key).Select(g => $"{g.Key} x{g.Count()}"))}");
    }

    return;
}

if (args is ["--frames"])
{
    var recorder = new GameRecorder();
    Console.WriteLine($"frames: this account {(recorder.CheckAccess().IsAllowed ? "may" : "may NOT")} record them");
    static double Processor() => Process.GetCurrentProcess().TotalProcessorTime.TotalMilliseconds;
    long began = Stopwatch.GetTimestamp();
    try
    {
        using FrameTrace trace = FrameTrace.Start([], began);
        double startMs = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        double busy = Processor();
        Thread.Sleep(10_000);
        busy = Processor() - busy;
        double seconds = Stopwatch.GetElapsedTime(began).TotalSeconds;
        (IReadOnlyList<Frame> frames, long lost) = trace.Stop();
        Console.WriteLine($"all apps: started in {startMs:N0} ms, {frames.Count} records in {seconds:N1} s, {lost} lost, {busy / seconds / 10:N2}% of one thread");
        foreach (var source in frames.GroupBy(f => f.Source))
        {
            double[] rates = [.. source.GroupBy(f => (f.ProcessId, f.Surface)).Select(s => s.Count() / seconds).OrderDescending()];
            Console.WriteLine($"  {source.Key}: {source.Select(f => f.ProcessId).Distinct().Count()} apps, {rates.Length} surfaces, busiest {string.Join(", ", rates.Take(4).Select(r => r.ToString("N1")))} a second");
        }
    }
    catch (LiveTraceException ex)
    {
        Console.WriteLine("all apps: " + ex.Message);
    }

    using (var windows = new WindowsTelemetrySource())
    {
        windows.Read(includeProcesses: true);
        Thread.Sleep(1000);
        IReadOnlyList<RunningApp> apps = RunningApp.From(recorder.ProcessesWithWindow(), windows.Read(includeProcesses: true).Processes);
        Console.WriteLine($"apps with a window: {apps.Count}, {apps.Count(a => a.GraphicsPercent >= 1)} use the graphics card");
        if (apps.Count > 0)
        {
            // Any of them could be in front, so all of them are recorded as if they were one app.
            var all = new RunningApp("any", [.. apps.SelectMany(a => a.ProcessIds)], 0);
            using IRecording recording = recorder.Start(all, SystemLens.Windows.Machine.MachineProfileReader.Read());
            Thread.Sleep(1000);
            double busy = Processor();
            Thread.Sleep(19_000);
            busy = Processor() - busy;
            RawSession raw = recording.Stop();
            GameSession session = SessionBuilder.Build(raw);
            Console.WriteLine($"recording: {raw.Seconds:N1} s, {raw.InFront.Sum(s => s.To - s.From):N1} s in front, {raw.Frames?.Count ?? -1} frames, {raw.LostRecords} lost, {busy / 190:N2}% of one thread");
            Console.WriteLine($"  read in {raw.Load.Count} readings: graphics {raw.Load.Count(l => l.GraphicsPercent is not null)}, thread {raw.Load.Count(l => l.BusiestThreadPercent is not null)}, processor {raw.Load.Count(l => l.ProcessorPercent is not null)}, pages {raw.Load.Count(l => l.PagesReadPerSecond is not null)}, graphics memory {raw.Load.Count(l => l.VideoMemoryUsedBytes is not null)}, refresh rate {raw.Load.Count(l => l.RefreshHertz is not null)}");
            Console.WriteLine($"  busiest thread at most {raw.Load.Max(l => l.BusiestThreadPercent):N0}%, average {session.Frames?.AverageRate:N1} frames a second, {LimitReport.Of(session).Limit}");
            Console.WriteLine($"  other apps: read {raw.Load.Count(l => l.Others is not null)} times, at most {raw.Load.Max(l => l.Others?.Count)} busy at once, {session.Others?.Count.ToString() ?? "no"} names would be kept for {session.Stutters?.Count ?? 0} stutters");
            foreach (System.Reflection.PropertyInfo part in typeof(LoadDetail).GetProperties())
            {
                double[] values = [.. raw.Load.Select(l => l.Detail is { } d && part.GetValue(d) is { } v ? Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) : (double?)null).OfType<double>()];
                Console.WriteLine($"  {part.Name}: {values.Length} readings{(values.Length > 0 ? $", {values.Min():N1} to {values.Max():N1}" : "")}");
            }

            Console.WriteLine($"  context: {typeof(SessionContext).GetProperties().Count(p => p.GetValue(raw.Context) is not null)} of {typeof(SessionContext).GetProperties().Length} known, missing {string.Join(", ", typeof(SessionContext).GetProperties().Where(p => p.GetValue(raw.Context) is null).Select(p => p.Name))}");
            if (raw.Frames is { Count: > 0 } seen)
            {
                Console.WriteLine($"  frames: {string.Join(", ", seen.GroupBy(f => (f.Source, f.Fate, f.Path)).Select(g => $"{g.Key.Source} {g.Key.Fate} {g.Key.Path} x{g.Count()}"))}");
                Console.WriteLine($"  delay to the screen: {seen.Average(f => f.DelayMilliseconds):N1} ms, in the call {seen.Average(f => f.CallMilliseconds):N2} ms");
            }
        }
    }

    // Finding the busy ones among all processes is the only new work while recording.
    using (var windows = new WindowsTelemetrySource())
    {
        windows.Read(includeProcesses: true);
        Thread.Sleep(1000);
        IReadOnlyList<SystemLens.Core.Telemetry.ProcessReading> processes = windows.Read(includeProcesses: true).Processes;
        began = Stopwatch.GetTimestamp();
        for (int i = 0; i < 10_000; i++)
        {
            OtherUse.Busy(processes, "example.exe");
        }

        double each = Stopwatch.GetElapsedTime(began).TotalMilliseconds / 10_000;
        Console.WriteLine($"busy apps among {processes.Count} processes: {each * 1000:N0} microseconds, once a second, so {each / 10:N4}% of one thread");
    }

    // What half an hour takes in the history file, with readings that change as much as real ones.
    var random = new Random(1);
    var made = new RawSession
    {
        App = "example.exe",
        StartedAt = DateTimeOffset.UtcNow,
        Seconds = 1800,
        InFront = [new Stretch(0, 1800)],
        Frames = [.. Enumerable.Range(0, 180_000).Select(i => new Frame((i / 100.0) + (random.NextDouble() / 400) + (i / 600 * 0.05), 1, 1, FrameSource.Dxgi, 0))], // With 300 stutters.
        Load = [.. Enumerable.Range(0, 1800).Select(i => new LoadReading { At = i, GraphicsPercent = 90 + (random.NextDouble() * 10), AppGraphicsPercent = 88 + (random.NextDouble() * 10), ProcessorPercent = 20 + (random.NextDouble() * 20), BusiestThreadPercent = 60 + (random.NextDouble() * 30), MemoryAvailableBytes = (8L << 30) + random.Next(1 << 28), MemoryTotalBytes = 32L << 30, PagesReadPerSecond = random.NextDouble() * 50, VideoMemoryUsedBytes = (6L << 30) + random.Next(1 << 28), RefreshHertz = 144, Detail = Example(random), Others = [.. Enumerable.Range(0, random.Next(4)).Select(a => new OtherUse($"app {a}.exe", 5 + (random.NextDouble() * 20), 0, random.NextDouble() * 100))] })],
        VideoMemoryTotalBytes = 12L << 30,
    };
    began = Stopwatch.GetTimestamp();
    GameSession half = SessionBuilder.Build(made);
    double built = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
    Console.WriteLine($"{half.Stutters!.Count} stutters with other apps add {(SessionData.Write(half).Length - SessionData.Write(half with { Others = null }).Length) / 1024.0:N1} KB");
    Console.WriteLine($"half an hour at 100 frames a second: {180_000.0 * System.Runtime.CompilerServices.Unsafe.SizeOf<Frame>() / (1 << 20):N0} MB in memory while recording, worked out in {built:N0} ms, {SessionData.Write(half).Length / 1024.0:N0} KB kept");
    return;
}

if (args is ["--changes"])
{
    TimeSpan period = TimelineBuilder.Period;
    for (int run = 1; run <= 2; run++)
    {
        long start = Stopwatch.GetTimestamp();
        WindowsRecords windows = ChangeReader.Read(period);
        double read = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var none = new OwnRecords { Runs = new([]), Minutes = new([]), Noticed = Reading.Missing<NoticedChange>("Not read here.") };
        Timeline timeline = TimelineBuilder.Build(windows, none, now, TimeZoneInfo.Local);
        HappenedBefore[] before = [.. timeline.Problems.Select(p => HappenedBefore.Of(p, timeline, TimeZoneInfo.Local))];
        Console.WriteLine($"changes {run}: read in {read:N0} ms, put together in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
        if (run == 1)
        {
            continue;
        }

        Console.WriteLine($"  updates {windows.Updates.OrEmpty.Count} ({windows.Updates.OrEmpty.Count(u => u.FromStore)} from the Store), installers {string.Join(", ", windows.Installers.OrEmpty.CountBy(i => i.Act))}, apps {windows.Apps.OrEmpty.Count} ({windows.Apps.OrEmpty.Count(a => a.InstalledAt is not null)} exact, {windows.Apps.OrEmpty.Count(a => a.InstalledAt is null && a.InstalledOn is not null)} date only), drivers {windows.Drivers.OrEmpty.Count}, clock {windows.Clock.OrEmpty.Count}, app failures {string.Join(", ", windows.AppFailures.OrEmpty.CountBy(e => e.Kind))}, shutdowns {string.Join(", ", windows.Shutdowns.OrEmpty.CountBy(e => e.Kind))}");
        foreach (SourceReport source in timeline.Sources)
        {
            Console.WriteLine($"  {source.Source}: {source.State}{(source.Since is { } since ? $", reaches back {(now - since).TotalDays:N0} days" : "")}");
        }

        Console.WriteLine($"  timeline: {string.Join(", ", timeline.Changes.CountBy(c => (c.Kind, c.IsRoutine ? "routine" : "shown")))}");
        Console.WriteLine($"  {timeline.Changes.Count(c => c.Parts.Count > 0)} hold several ({timeline.Changes.Sum(c => c.Parts.Count)} in all), {timeline.Changes.Count(c => c.Sources.Count > 1)} seen by two sources, precision {string.Join(", ", timeline.Changes.CountBy(c => c.When.Precision))}, {timeline.Changes.Count(c => !c.IsRoutine) / period.TotalDays:N1} shown a day");
        Console.WriteLine($"  problems: {string.Join(", ", timeline.Problems.Select(p => $"{p.Kind} x{p.Occurrences.Count}{(p.EarlierAt is null ? "" : " again")}"))}");
        Console.WriteLine($"  before them: {string.Join(", ", before.SelectMany(b => b.Changes).CountBy(c => c.Fit))}, stands out: {HappenedBefore.Standout(timeline, TimeZoneInfo.Local)?.Change.Fit.ToString() ?? "nothing"}");
    }

    // Two looks in a row must find nothing different. The history file for this is a new one that is deleted again.
    string folder = Directory.CreateTempSubdirectory("systemlens-bench-").FullName;
    string file = Path.Combine(folder, "history.db");
    using (var history = new HistoryStore(file))
    {
        var memory = new ChangeMemory(history);
        for (int look = 1; look <= 2; look++)
        {
            long start = Stopwatch.GetTimestamp();
            var seen = new Dictionary<StatePart, IReadOnlyList<SeenItem>>
            {
                [StatePart.Apps] = ChangeMemory.Apps(InstalledAppsReader.Read()),
                [StatePart.Startup] = ChangeMemory.Startup(StartupReader.Read(new RegistryStartupApprovals())),
                [StatePart.Settings] = ChangeMemory.Settings(SettingsCatalog.Load(), new WindowsSettings()),
            };
            memory.Look(seen, DateTimeOffset.UtcNow.AddMinutes(look - 2));
            Console.WriteLine($"look {look}: {string.Join(", ", seen.Select(s => $"{s.Value.Count} {s.Key}"))}, {memory.Read(DateTimeOffset.UtcNow.AddDays(-1)).OrEmpty.Count} noticed, {seen.Keys.Sum(k => history.GetSeen(k.ToString())!.Value.State.Length) / 1024.0:N0} KB, {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
        }
    }

    Directory.Delete(folder, true);

    return;
}

if (args is ["--find", .. var searches])
{
    var source = new WinGetSource();
    foreach (string words in searches)
    {
        long start = Stopwatch.GetTimestamp();
        AppSearch search = source.Find(words, CancellationToken.None);
        Console.WriteLine($"\"{words}\": {search.Apps.Count} apps{(search.IsCut ? ", more left out" : "")}, {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s. First: " + string.Join(", ", search.Apps.Take(8).Select(a => a.PackageId)) + $". Installed here: {search.Apps.Count(a => a.InstalledVersion is not null)}");
        if (search.Apps is [var first, ..])
        {
            start = Stopwatch.GetTimestamp();
            AppOffer offer = source.Describe(first.PackageId, CancellationToken.None);
            Console.WriteLine($"  {offer.Name} {offer.Version} by {offer.Publisher}, {offer.License}, {offer.HomePage}, approval {offer.AsksForAdmin}, agreement {offer.NeedsAgreement}, fits {offer.FitsThisPc}, {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s. {offer.Description}");
        }
    }

    return;
}

if (args is ["--lists", .. var files])
{
    // Makes a list of this PC in memory and compares it, then does the same with any list files that are given.
    var source = new WinGetSource();
    long start = Stopwatch.GetTimestamp();
    IReadOnlyList<InstalledPackage> installed = source.Installed(CancellationToken.None);
    string[] known = [.. installed.Where(p => p.IsInCatalogue).Select(p => p.PackageId)];
    Console.WriteLine($"installed: {installed.Count} apps, {known.Length} in the catalogue, {known.Count(id => !AppListFile.IsPackageId(id))} with an ID that would be refused, {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s");
    foreach ((string name, AppList list) in files.Select(f => ("file", AppListFile.Load(f))).Prepend(("this PC", AppListFile.Read(AppListFile.Write(known, DateTimeOffset.UtcNow)))))
    {
        start = Stopwatch.GetTimestamp();
        IReadOnlyList<ListedApp> listed = AppListCheck.Compare(list, source, null, CancellationToken.None);
        Console.WriteLine($"{name}: {list.PackageIds.Count} apps, {list.FromElsewhere.Count} from elsewhere, {list.Unreadable} unreadable. " + string.Join(", ", listed.GroupBy(a => a.State).Select(g => $"{g.Count()} {g.Key}")) + $", {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s");
    }

    return;
}

if (args is ["--repositories", .. var places])
{
    var directories = new WindowsDirectoryReader();
    DirectoryNode scanned = new StorageScanner(directories).Scan(places is [var place, ..] ? place : Path.GetPathRoot(Environment.SystemDirectory)!, null, CancellationToken.None).Root;
    long start = Stopwatch.GetTimestamp();
    IReadOnlyList<string> found = RepositoryFinder.Find(scanned);
    Console.WriteLine($"{found.Count} repositories, found in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:N0} ms");
    var reader = new RepositoryReader(directories, new SharedFileContent(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    var states = new List<RepositoryState>();
    var took = new List<double>();
    foreach (string repository in found)
    {
        start = Stopwatch.GetTimestamp();
        states.Add(reader.Read(repository, CancellationToken.None));
        took.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    Console.WriteLine($"{states.Count(s => s.HasWorkOnlyHere)} hold work that is only here, {states.Count(s => s.HasNoRemote)} have no remote, {states.Count(s => s.HasUnknown)} could not be read in full. {took.Sum():N0} ms in all, slowest {took.DefaultIfEmpty().Max():N0} ms");
    start = Stopwatch.GetTimestamp();
    IReadOnlyList<PackageCache> caches = PackageCaches.Find(CleanupCatalog.Load(), new StorageScanner(directories), KnownFolders.ForCatalog(), scanned, CancellationToken.None);
    Console.WriteLine($"package caches in {Stopwatch.GetElapsedTime(start).TotalSeconds:N1} s: " + string.Join(", ", caches.Select(c => $"{c.Location.Id} {(c.Bytes is { } bytes ? $"{bytes / 1e9:N1} GB" : c.IsFound ? "unknown" : "not found")} for {c.Projects.Count} projects")));
    return;
}

string root = args.Length > 0 ? args[0] : Path.GetPathRoot(Environment.SystemDirectory)!;
var self = Process.GetCurrentProcess();
for (int run = 1; run <= 2; run++)
{
    TimeSpan cpu = self.TotalProcessorTime;
    ScanResult scan = new StorageScanner(new WindowsDirectoryReader()).Scan(root, null, CancellationToken.None);
    self.Refresh();
    double seconds = scan.Elapsed.TotalSeconds;
    if (run == 1)
    {
        long find = Stopwatch.GetTimestamp();
        IReadOnlyList<DeveloperItem> made = DeveloperStorage.Find(scan.Root);
        Console.WriteLine($"developer folders in {Stopwatch.GetElapsedTime(find).TotalMilliseconds:N0} ms: " + string.Join(", ", made.GroupBy(i => i.Kind).Select(g => $"{g.Count()} {g.Key} {g.Sum(i => i.Bytes) / 1e9:N1} GB")));
    }

    Console.WriteLine($"scan {run}: {scan.Root.FileCount:N0} files, {scan.Root.AllocatedBytes / 1e9:N1} GB, {seconds:N2} s, {scan.Root.FileCount / seconds:N0} files/s, {(self.TotalProcessorTime - cpu).TotalSeconds:N1} s of processor time, {self.WorkingSet64 / 1048576.0:N0} MB");
}

using var telemetry = new WindowsTelemetrySource();
foreach (bool processes in new[] { false, true })
{
    telemetry.Read(processes);
    var times = new List<double>();
    long allocated = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 40; i++)
    {
        Thread.Sleep(50);
        long start = Stopwatch.GetTimestamp();
        telemetry.Read(processes);
        times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }

    times.Sort();
    Console.WriteLine($"sample {(processes ? "with processes" : "totals only")}: median {times[20]:N2} ms, slowest {times[^1]:N2} ms, {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 40 / 1024} KB allocated each");
}

/// <summary>Readings that change as much from second to second as real ones.</summary>
static LoadDetail Example(Random random)
{
    double Around(double value, double spread) => value + ((random.NextDouble() - 0.5) * spread);
    return new LoadDetail
    {
        GraphicsMegahertz = Around(2600, 200),
        GraphicsMemoryMegahertz = 2400,
        Temperature = Around(65, 4),
        HotSpot = Around(80, 6),
        MemoryTemperature = Around(78, 3),
        FanRpm = Around(1400, 60),
        FanPercent = Around(44, 2),
        Watts = Around(210, 25),
        PowerPercent = Around(90, 10),
        Slowdown = Slowdown.Power,
        VideoMemoryMegabytes = Around(9000, 100),
        SharedMemoryMegabytes = Around(500, 10),
        AppVideoMemoryMegabytes = Around(8000, 100),
        AppSharedMemoryMegabytes = Around(200, 6),
        AppProcessorPercent = Around(25, 10),
        ProcessorMegahertz = Around(4800, 200),
        BusiestCorePercent = Around(80, 30),
        BusyCores = random.Next(3),
        SecondThreadPercent = Around(40, 20),
        AppMemoryMegabytes = Around(9000, 60),
        AvailableMegabytes = Around(12000, 200),
        CommitPercent = Around(55, 2),
        DiskActivePercent = Around(5, 8),
        DiskReadMegabytes = Around(10, 20),
        DiskWriteMegabytes = Around(1, 2),
        DiskReadMilliseconds = Around(0.5, 0.6),
        AppDiskMegabytes = Around(9, 18),
        ReceivedKilobytes = Around(60, 40),
        SentKilobytes = Around(20, 10),
    };
}
