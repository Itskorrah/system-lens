using SystemLens.Core.Recovery;

namespace SystemLens.Core.History;

public sealed partial class HistoryStore
{
    /// <summary>A snapshot takes about 60 KB. When there are more than this, the user decides which one goes.</summary>
    public const int MostSnapshots = 40;

    private const string SnapshotTable = "CREATE TABLE IF NOT EXISTS snapshot(id INTEGER PRIMARY KEY AUTOINCREMENT, at INTEGER NOT NULL, data TEXT NOT NULL);";

    public Snapshot AddSnapshot(Snapshot snapshot)
    {
        lock (_gate)
        {
            Execute("INSERT INTO snapshot(at, data) VALUES($a, $b)", snapshot.At.ToUnixTimeSeconds(), snapshot.Write());
            return snapshot with { Id = Query("SELECT last_insert_rowid()", r => r.GetInt64(0))[0] };
        }
    }

    /// <summary>Newest first. One that cannot be read is left out.</summary>
    public IReadOnlyList<Snapshot> Snapshots() =>
        [.. Query("SELECT id, data FROM snapshot ORDER BY at DESC, id DESC", r => (Id: r.GetInt64(0), Data: r.GetString(1))).Select(r => Snapshot.Read(r.Data) is { } found ? found with { Id = r.Id } : null).OfType<Snapshot>()];

    public void DeleteSnapshot(long id) => Execute("DELETE FROM snapshot WHERE id = $a", id);
}
