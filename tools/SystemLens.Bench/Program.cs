// Read-only timings of the two costs users would notice: scanning and monitoring.
// Prints totals only, never names or paths, so results can be shared.
// "--updates" times the check for app updates instead. That one uses the internet, as it does in the app.
using System.Diagnostics;
using SystemLens.Core.Apps;
using SystemLens.Core.Storage;
using SystemLens.Windows.Apps;
using SystemLens.Windows.Storage;
using SystemLens.Windows.Telemetry;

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
