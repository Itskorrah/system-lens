using Microsoft.Data.Sqlite;

namespace SystemLens.Core.History;

public sealed partial class HistoryStore
{
    public static readonly TimeSpan LoadRetention = TimeSpan.FromDays(30);

    private const string LoadTable = """
        CREATE TABLE IF NOT EXISTS load(at INTEGER PRIMARY KEY, covered REAL NOT NULL, cpu REAL, cpu_max REAL, core REAL, one_core REAL, speed REAL, memory REAL NOT NULL, available INTEGER NOT NULL,
            committed REAL NOT NULL, disk REAL, disk_ms REAL, disk_bytes REAL, gpu REAL, gpu_max REAL, gpu_memory INTEGER, network REAL) WITHOUT ROWID;
        """;

    /// <summary>The window and the background part can both see the same minute. The one that saw more of it stays.</summary>
    public void AddLoad(LoadRecord load) => Execute("""
        INSERT INTO load VALUES($a, $b, $c, $d, $e, $f, $g, $h, $i, $j, $k, $l, $m, $n, $o, $p, $q)
        ON CONFLICT(at) DO UPDATE SET covered = excluded.covered, cpu = excluded.cpu, cpu_max = excluded.cpu_max, core = excluded.core, one_core = excluded.one_core, speed = excluded.speed, memory = excluded.memory,
            available = excluded.available, committed = excluded.committed, disk = excluded.disk, disk_ms = excluded.disk_ms, disk_bytes = excluded.disk_bytes, gpu = excluded.gpu, gpu_max = excluded.gpu_max,
            gpu_memory = excluded.gpu_memory, network = excluded.network WHERE excluded.covered > covered
        """,
        load.Minute.ToUnixTimeSeconds(), load.Covered, load.CpuPercent, load.CpuHighest, load.BusiestCorePercent, load.OneCoreFullShare, load.CpuSpeedPercent, load.MemoryPercent, load.MemoryLeastAvailable,
        load.CommitHighest, load.DiskPercent, load.DiskMilliseconds, load.DiskBytesPerSecond, load.GpuPercent, load.GpuHighest, load.GpuMemoryHighest, load.NetworkBytesPerSecond);

    /// <summary>Oldest first. Minutes in which nobody looked are missing.</summary>
    public IReadOnlyList<LoadRecord> Loads(DateTimeOffset since, DateTimeOffset? until = null) =>
        Query("SELECT * FROM load WHERE at >= $a AND at <= $b ORDER BY at", ReadLoad, since.ToUnixTimeSeconds(), (until ?? DateTimeOffset.MaxValue).ToUnixTimeSeconds());

    private static LoadRecord ReadLoad(SqliteDataReader r) => new(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)))
    {
        Covered = r.GetDouble(1),
        CpuPercent = Real(r, 2),
        CpuHighest = Real(r, 3),
        BusiestCorePercent = Real(r, 4),
        OneCoreFullShare = Real(r, 5),
        CpuSpeedPercent = Real(r, 6),
        MemoryPercent = r.GetDouble(7),
        MemoryLeastAvailable = r.GetInt64(8),
        CommitHighest = r.GetDouble(9),
        DiskPercent = Real(r, 10),
        DiskMilliseconds = Real(r, 11),
        DiskBytesPerSecond = Real(r, 12),
        GpuPercent = Real(r, 13),
        GpuHighest = Real(r, 14),
        GpuMemoryHighest = r.IsDBNull(15) ? null : r.GetInt64(15),
        NetworkBytesPerSecond = Real(r, 16),
    };
}
