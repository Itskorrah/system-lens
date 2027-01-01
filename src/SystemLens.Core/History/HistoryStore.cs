using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SystemLens.Core.Actions;
using SystemLens.Core.Gaming;
using SystemLens.Core.Gaming.Automatic;
using SystemLens.Core.Telemetry;

namespace SystemLens.Core.History;

/// <summary>Averages over one minute while SystemLens was open. Gaps mean it was closed, not that the PC was idle.</summary>
public sealed record MinuteRecord(DateTimeOffset Minute, double? CpuPercent, double MemoryPercent, double? DiskActivePercent, double? GpuPercent);

public sealed record VolumeRecord(DateOnly Day, string Root, long TotalBytes, long FreeBytes);

public sealed record FolderRecord(DateTimeOffset ScannedAt, string Path, long Bytes);

/// <summary>Everything SystemLens remembers, in one SQLite file in the user's profile. Nothing leaves the PC.</summary>
public sealed partial class HistoryStore : IActionJournal, IDisposable
{
    public static readonly TimeSpan MinuteRetention = TimeSpan.FromDays(30);
    public static readonly TimeSpan VolumeRetention = TimeSpan.FromDays(730);
    public static readonly TimeSpan NoticedRetention = TimeSpan.FromDays(30);
    public const int ScansKeptPerRoot = 20;

    /// <summary>After this only the summary of a session stays, unless the user wants to keep all of it.</summary>
    public static readonly TimeSpan SecondsRetention = TimeSpan.FromDays(30);

    private const int SchemaVersion = 1;
    private const int Damaged = 11;
    private const int NotADatabase = 26;
    private readonly SqliteConnection _connection;
    private readonly Lock _gate = new();

    public HistoryStore(string databasePath)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
        try
        {
            _connection.Open();

            // FULL makes each commit reach the disk, which the write-ahead promise of the action journal needs.
            Execute("PRAGMA busy_timeout=3000; PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;");
            Migrate();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// What a start does: opens the file, marks what a crash cut off and applies the limits. A damaged file is never deleted.
    /// It is put aside under another name, and only when <paramref name="mayStartAnew"/> agrees to that name.
    /// </summary>
    public static HistoryStore Open(string databasePath, DateTimeOffset now, Func<string, bool> mayStartAnew)
    {
        try
        {
            return OpenReady(databasePath, now);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is Damaged or NotADatabase)
        {
            string aside = Path.Combine(Path.GetDirectoryName(databasePath)!, string.Create(CultureInfo.InvariantCulture, $"damaged history {now.UtcDateTime:yyyy-MM-dd HHmmss}.db"));
            if (!mayStartAnew(Path.GetFileName(aside)))
            {
                throw;
            }

            // The main file goes last. If one of these fails, the next start finds the same damaged file and asks again.
            foreach (string part in new[] { "-wal", "-shm", "" })
            {
                if (File.Exists(databasePath + part))
                {
                    File.Move(databasePath + part, aside + part);
                }
            }

            return OpenReady(databasePath, now);
        }
    }

    private static HistoryStore OpenReady(string databasePath, DateTimeOffset now)
    {
        var store = new HistoryStore(databasePath);
        try
        {
            store.MarkInterruptedRuns();
            store.Prune(now);
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    /// <summary>Waits for a write that another thread is in the middle of.</summary>
    /// <summary>The last moment to write. For changes that wait a little before they are saved.</summary>
    public event Action? Closing;

    public void Dispose()
    {
        Closing?.Invoke();
        lock (_gate)
        {
            _connection.Dispose();
        }
    }

    /// <summary>Groups many writes into one trip to the disk. Keeps all of them or none.</summary>
    public void Batch(Action write)
    {
        lock (_gate)
        {
            Execute("BEGIN");
            try
            {
                write();
                Execute("COMMIT");
            }
            catch
            {
                Execute("ROLLBACK");
                throw;
            }
        }
    }

    public void AddMinute(MinuteRecord record) =>
        Execute("INSERT OR REPLACE INTO minute(at, cpu, memory, disk, gpu) VALUES($a, $b, $c, $d, $e)",
            record.Minute.ToUnixTimeSeconds(), record.CpuPercent, record.MemoryPercent, record.DiskActivePercent, record.GpuPercent);

    public IReadOnlyList<MinuteRecord> Minutes(DateTimeOffset since) =>
        Query("SELECT at, cpu, memory, disk, gpu FROM minute WHERE at >= $a ORDER BY at",
            r => new MinuteRecord(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), Real(r, 1), r.GetDouble(2), Real(r, 3), Real(r, 4)),
            since.ToUnixTimeSeconds());

    /// <summary>Adds to what the same programs used earlier that day.</summary>
    public void AddAppUses(DateOnly day, IReadOnlyList<AppUse> uses) => Batch(() =>
    {
        foreach (AppUse use in uses)
        {
            Execute("INSERT INTO app_use(day, program, title, ticks, bytes) VALUES($a, $b, $c, $d, $e) ON CONFLICT DO UPDATE SET title = COALESCE(excluded.title, title), ticks = ticks + excluded.ticks, bytes = bytes + excluded.bytes",
                Day(day), use.Program, use.Title, use.ProcessorTime.Ticks, use.DiskBytes);
        }
    });

    /// <summary>One entry for each program, over all days since then.</summary>
    public IReadOnlyList<AppUse> AppUses(DateOnly since) =>
        Query("SELECT program, MAX(title), SUM(ticks), SUM(bytes), COUNT(*) FROM app_use WHERE day >= $a GROUP BY program",
            r => new AppUse(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), TimeSpan.FromTicks(r.GetInt64(2)), r.GetInt64(3), r.GetInt32(4)), Day(since));

    public void AddVolume(VolumeRecord record) =>
        Execute("INSERT OR REPLACE INTO volume(day, root, total, free) VALUES($a, $b, $c, $d)",
            Day(record.Day), record.Root, record.TotalBytes, record.FreeBytes);

    public IReadOnlyList<VolumeRecord> Volumes(string root) =>
        Query("SELECT day, root, total, free FROM volume WHERE root = $a ORDER BY day",
            r => new VolumeRecord(DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture), r.GetString(1), r.GetInt64(2), r.GetInt64(3)),
            root);

    /// <summary>Saves folder totals of one complete scan, so a later scan of the same place can show what grew.</summary>
    public void AddScan(string root, DateTimeOffset at, IEnumerable<(string Path, long Bytes)> folders)
    {
        lock (_gate)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            long when = at.ToUnixTimeSeconds();
            foreach ((string path, long bytes) in folders)
            {
                Run(transaction, "INSERT OR REPLACE INTO folder(root, at, path, bytes) VALUES($a, $b, $c, $d)", root, when, path, bytes);
            }

            Run(transaction, "DELETE FROM folder WHERE root = $a AND at NOT IN (SELECT DISTINCT at FROM folder WHERE root = $a ORDER BY at DESC LIMIT $b)", root, ScansKeptPerRoot);
            transaction.Commit();
        }
    }

    /// <summary>Folder totals from the most recent scan of this root before the given time.</summary>
    public IReadOnlyList<FolderRecord> PreviousScan(string root, DateTimeOffset before) =>
        Query("SELECT at, path, bytes FROM folder WHERE root = $a AND at = (SELECT MAX(at) FROM folder WHERE root = $a AND at < $b)",
            r => new FolderRecord(DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), r.GetString(1), r.GetInt64(2)),
            root, before.ToUnixTimeSeconds());

    public string? GetSetting(string name) =>
        Query("SELECT value FROM setting WHERE name = $a", r => r.GetString(0), name).FirstOrDefault();

    public void SetSetting(string name, string value) =>
        Execute("INSERT OR REPLACE INTO setting(name, value) VALUES($a, $b)", name, value);

    public void RemoveSetting(string name) => Execute("DELETE FROM setting WHERE name = $a", name);

    /// <summary>Applies the retention limits. The action history is kept, because it may hold undo data.</summary>
    public void Prune(DateTimeOffset now)
    {
        Execute("DELETE FROM minute WHERE at < $a", (now - MinuteRetention).ToUnixTimeSeconds());
        Execute("DELETE FROM load WHERE at < $a", (now - LoadRetention).ToUnixTimeSeconds());
        Execute("DELETE FROM app_use WHERE day <= $a", Day(DateOnly.FromDateTime((now - MinuteRetention).LocalDateTime)));
        Execute("DELETE FROM volume WHERE day < $a", Day(DateOnly.FromDateTime((now - VolumeRetention).UtcDateTime)));
        Execute("DELETE FROM noticed WHERE at < $a", (now - NoticedRetention).ToUnixTimeSeconds());
        ReduceSessions(now);
    }

    /// <summary>How one part of the PC looked the last time. ChangeMemory decides what is in it.</summary>
    public (DateTimeOffset At, string State)? GetSeen(string part) =>
        Query("SELECT at, state FROM seen WHERE part = $a", r => (DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), r.GetString(1)), part) is [var row] ? row : null;

    public void SetSeen(string part, DateTimeOffset at, string state) =>
        Execute("INSERT OR REPLACE INTO seen(part, at, state) VALUES($a, $b, $c)", part, at.ToUnixTimeSeconds(), state);

    public void AddNoticed(DateTimeOffset at, string change) =>
        Execute("INSERT INTO noticed(at, change) VALUES($a, $b)", at.ToUnixTimeSeconds(), change);

    public IReadOnlyList<string> Noticed(DateTimeOffset since) =>
        Query("SELECT change FROM noticed WHERE at >= $a ORDER BY id", r => r.GetString(0), since.ToUnixTimeSeconds());

    public void ClearSeen() => Execute("DELETE FROM seen; DELETE FROM noticed;");

    /// <summary>
    /// The highest number that a session ever had. SQLite would give the numbers of erased sessions away again, and what remembers
    /// a session by its number, such as a benchmark, would then mean another one.
    /// </summary>
    private const string HighestSession = "MAX(COALESCE((SELECT MAX(id) FROM session), 0), COALESCE((SELECT CAST(value AS INTEGER) FROM setting WHERE name = 'session.highest'), 0))";

    /// <summary>Saves a recorded session together with its summary. Returns it with its new id.</summary>
    public GameSession AddSession(GameSession session)
    {
        byte[] data = SessionData.Write(session);
        byte[] summary = SessionData.Write(session.Reduced());
        lock (_gate)
        {
            Execute($"INSERT INTO session(id, at, app, name, data, summary) VALUES({HighestSession} + 1, $a, $b, $c, $d, $e)", session.StartedAt.ToUnixTimeMilliseconds(), session.App, session.Name, data, summary);
            return session with { Id = Query("SELECT last_insert_rowid()", r => r.GetInt64(0))[0], HasSeconds = session.Timeline.Count > 0 };
        }
    }

    /// <summary>
    /// The summaries of all sessions, newest first. One that cannot be read, for example from a later version, is left out.
    /// The first time, this works out the summaries of sessions from before version 1.1.
    /// </summary>
    public IReadOnlyList<GameSession> Sessions()
    {
        foreach (long id in Query("SELECT id FROM session WHERE summary IS NULL", r => r.GetInt64(0)))
        {
            Summarise(id);
        }

        return [.. Query("SELECT id, name, summary, keep, reduced, notes FROM session WHERE summary IS NOT NULL ORDER BY at DESC, id DESC",
            r => SessionData.Read(r.GetFieldValue<byte[]>(2)) is { } session ? session with { Id = r.GetInt64(0), Name = r.GetString(1), IsKept = r.GetInt64(3) != 0, HasSeconds = r.GetInt64(4) == 0 && !session.IsPlayTimeOnly, Notes = Notes(r, 5) } : null).OfType<GameSession>()];
    }

    /// <summary>One session with everything that is still kept of it. Null when it is gone or cannot be read.</summary>
    public GameSession? Session(long id) =>
        Query("SELECT name, data, keep, reduced, notes FROM session WHERE id = $a",
            r => SessionData.Read(r.GetFieldValue<byte[]>(1)) is { } session ? session with { Id = id, Name = r.GetString(0), IsKept = r.GetInt64(2) != 0, HasSeconds = r.GetInt64(3) == 0 && !session.IsPlayTimeOnly, Notes = Notes(r, 4) } : null, id) is [{ } found] ? found : null;

    /// <summary>The number of the last session that was saved, to notice a new one cheaply.</summary>
    public long NewestSession() => Query("SELECT COALESCE(MAX(id), 0) FROM session", r => r.GetInt64(0))[0];

    /// <summary>What the sessions take up in the history file.</summary>
    public long SessionBytes() => Query("SELECT COALESCE(SUM(length(data) + COALESCE(length(summary), 0)), 0) FROM session", r => r.GetInt64(0))[0];

    /// <summary>A kept session stays complete for as long as the user wants. Letting go of it takes effect at the next start.</summary>
    public void KeepSession(long id, bool keep) => Execute("UPDATE session SET keep = $b WHERE id = $a", id, keep ? 1 : 0);

    /// <summary>Lets go of the seconds of old sessions. Their summaries stay.</summary>
    public void ReduceSessions(DateTimeOffset now)
    {
        foreach (long id in Query("SELECT id FROM session WHERE at < $a AND keep = 0 AND reduced = 0", r => r.GetInt64(0), (now - SecondsRetention).ToUnixTimeMilliseconds()))
        {
            Summarise(id);

            // The summary goes where the seconds were, so that older versions can still show it. One that cannot be read stays as it is.
            Execute("UPDATE session SET data = summary, reduced = 1 WHERE id = $a AND summary IS NOT NULL", id);
        }
    }

    private void Summarise(long id)
    {
        if (Query("SELECT data FROM session WHERE id = $a AND summary IS NULL", r => SessionData.Read(r.GetFieldValue<byte[]>(0)), id) is [{ } session])
        {
            Execute("UPDATE session SET summary = $b WHERE id = $a", id, SessionData.Write(session.Reduced()));
        }
    }

    /// <summary>What the user decided about programs, and questions that wait for an answer.</summary>
    public IReadOnlyList<GameChoice> GameChoices() =>
        Query("SELECT place, name, mode FROM game ORDER BY name", r => new GameChoice(r.GetString(0), r.GetString(1), !r.IsDBNull(2) && Enum.TryParse(r.GetString(2), out RecordMode mode) ? mode : null));

    public void SetGameChoice(GameChoice choice) =>
        Execute("INSERT OR REPLACE INTO game(place, name, mode) VALUES($a, $b, $c)", choice.Place, choice.Name, choice.Mode?.ToString());

    public void RemoveGameChoice(string place) => Execute("DELETE FROM game WHERE place = $a", place);

    public void RenameSession(long id, string name) => Execute("UPDATE session SET name = $b WHERE id = $a", id, name);

    public void SetNotes(long id, SessionNotes notes) => Execute("UPDATE session SET notes = $b WHERE id = $a", id, notes.IsEmpty ? null : JsonSerializer.Serialize(notes));

    private static SessionNotes? Notes(SqliteDataReader row, int column)
    {
        try
        {
            return row.IsDBNull(column) ? null : JsonSerializer.Deserialize<SessionNotes>(row.GetString(column));
        }
        catch (JsonException)
        {
            return null; // The session itself is worth more than its notes.
        }
    }

    public void RemoveSession(long id) => EraseSessions("DELETE FROM session WHERE id = $a", id);

    public void ClearSessions() => EraseSessions("DELETE FROM session");

    private void EraseSessions(string sql, params object?[] values) => Batch(() =>
    {
        Execute($"INSERT OR REPLACE INTO setting(name, value) SELECT 'session.highest', {HighestSession}");
        Execute(sql, values);
    });

    public void ClearMeasurements() => Execute("DELETE FROM minute; DELETE FROM volume; DELETE FROM folder; DELETE FROM app_use; DELETE FROM load; DELETE FROM experiment; DELETE FROM snapshot; DELETE FROM automation;");

    public void Begin(ActionRun run)
    {
        lock (_gate)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            Run(transaction, "INSERT INTO run(id, plan, started, status) VALUES($a, $b, $c, $d)",
                run.Id.ToString(), JsonSerializer.Serialize(run.Plan), run.StartedAt.ToUnixTimeMilliseconds(), run.Status.ToString());
            foreach (StepRecord step in run.Steps)
            {
                Run(transaction, "INSERT INTO step(run, position, result) VALUES($a, $b, $c)", run.Id.ToString(), step.Index, JsonSerializer.Serialize(step.Result));
            }

            transaction.Commit();
        }
    }

    public void RecordStep(Guid runId, StepRecord step) =>
        Execute("UPDATE step SET result = $c WHERE run = $a AND position = $b", runId.ToString(), step.Index, JsonSerializer.Serialize(step.Result));

    public void Finish(Guid runId, RunStatus status, DateTimeOffset at) =>
        Execute("UPDATE run SET status = $b, finished = $c WHERE id = $a", runId.ToString(), status.ToString(), at.ToUnixTimeMilliseconds());

    /// <summary>Call once at start-up. A run still marked as running belongs to a process that is gone.</summary>
    public int MarkInterruptedRuns() =>
        Execute("UPDATE run SET status = 'Interrupted' WHERE status = 'Running'");

    /// <summary>Newest first. One that cannot be read, for example from a later version, is listed as unreadable and hides no other.</summary>
    public IReadOnlyList<ActionRun> Recent(int count) => [.. Rows("ORDER BY started DESC, id LIMIT $a", count).Select(row =>
    {
        try
        {
            return Read(row);
        }
        catch (InvalidDataException)
        {
            return Unreadable(row);
        }
    })];

    /// <summary>
    /// The newest run of one plan, however long ago, or null when it never started. Throws <see cref="InvalidDataException"/>
    /// when it cannot be read, or when a record too damaged to say whose it is could be the one. "Nothing to undo" would be a wrong answer.
    /// </summary>
    public ActionRun? RunOf(Guid planId) =>
        Rows("WHERE CASE WHEN json_valid(plan) THEN json_extract(plan, '$.Id') = $a ELSE 1 END ORDER BY json_valid(plan) DESC, started DESC LIMIT 1", planId.ToString()) is [var row] ? Read(row) : null;

    private sealed record RunRow(string Id, string Plan, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string Status);

    private List<RunRow> Rows(string which, object value) =>
        Query("SELECT id, plan, started, finished, status FROM run " + which,
            r => new RunRow(
                r.GetString(0),
                r.GetString(1),
                DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(2)),
                r.IsDBNull(3) ? null : DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(3)),
                r.GetString(4)),
            value);

    private ActionRun Read(RunRow row)
    {
        try
        {
            return Parse(row);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException or ArgumentException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("A record in the history is damaged or comes from a later version.", ex);
        }
    }

    private ActionRun Parse(RunRow row)
    {
        ActionPlan plan = JsonSerializer.Deserialize<ActionPlan>(row.Plan) ?? throw new JsonException("The plan is empty.");
        return new ActionRun
        {
            Id = Guid.Parse(row.Id),
            Plan = plan,
            StartedAt = row.StartedAt,
            FinishedAt = row.FinishedAt,
            Status = Enum.Parse<RunStatus>(row.Status),
            Steps = [.. Query("SELECT position, result FROM step WHERE run = $a ORDER BY position", r => (Position: r.GetInt32(0), Result: r.GetString(1)), row.Id)
                .Select(s => new StepRecord(s.Position, plan.Steps[s.Position], JsonSerializer.Deserialize<StepResult>(s.Result) ?? throw new JsonException("A result is empty.")))],
        };
    }

    /// <summary>The record itself stays as it is in the file, so the version that wrote it can still use it.</summary>
    private static ActionRun Unreadable(RunRow row)
    {
        string? title = null;
        try
        {
            using JsonDocument plan = JsonDocument.Parse(row.Plan);
            title = plan.RootElement.GetProperty(nameof(ActionPlan.Title)).GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Damaged beyond its title.
        }

        return new ActionRun
        {
            Id = Guid.TryParse(row.Id, out Guid id) ? id : Guid.Empty,
            Plan = new ActionPlan
            {
                Title = string.IsNullOrWhiteSpace(title) ? "A change that cannot be shown" : title,
                Why = "",
                Steps = [],
                ExpectedBenefit = "",
                SideEffects = [],
                Reversibility = Reversibility.None,
                HowToReverse = "",
            },
            StartedAt = row.StartedAt,
            FinishedAt = row.FinishedAt,
            Status = RunStatus.Interrupted,
            Steps = [],
            IsReadable = false,
        };
    }

    private void Migrate()
    {
        long version = Query("PRAGMA user_version", r => r.GetInt64(0))[0];
        if (version > SchemaVersion)
        {
            throw new InvalidOperationException("The history file was made by a newer version of SystemLens.");
        }

        if (version < 1)
        {
            Execute("""
                BEGIN;
                CREATE TABLE minute(at INTEGER PRIMARY KEY, cpu REAL, memory REAL NOT NULL, disk REAL, gpu REAL) WITHOUT ROWID;
                CREATE TABLE volume(day TEXT NOT NULL, root TEXT NOT NULL, total INTEGER NOT NULL, free INTEGER NOT NULL, PRIMARY KEY(root, day)) WITHOUT ROWID;
                CREATE TABLE folder(root TEXT NOT NULL, at INTEGER NOT NULL, path TEXT NOT NULL, bytes INTEGER NOT NULL, PRIMARY KEY(root, at, path)) WITHOUT ROWID;
                CREATE TABLE setting(name TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
                CREATE TABLE run(id TEXT PRIMARY KEY, plan TEXT NOT NULL, started INTEGER NOT NULL, finished INTEGER, status TEXT NOT NULL) WITHOUT ROWID;
                CREATE TABLE step(run TEXT NOT NULL REFERENCES run(id), position INTEGER NOT NULL, result TEXT NOT NULL, PRIMARY KEY(run, position)) WITHOUT ROWID;
                PRAGMA user_version = 1;
                COMMIT;
                """);
        }

        else if (Query("SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'session' AND sql LIKE '%notes%'", r => 1).Count == 0
            && Query("PRAGMA quick_check(1)", r => r.GetString(0)) is not ["ok"])
        {
            // Version 1.1 adds columns to the file once. A damaged one stays exactly as it is, so that it can be put aside whole.
            throw new SqliteException("The history file is damaged.", Damaged);
        }

        // Older versions ignore tables they do not know, but refuse a file with a higher version number. So these do not raise it.
        Execute("""
            CREATE TABLE IF NOT EXISTS seen(part TEXT PRIMARY KEY, at INTEGER NOT NULL, state TEXT NOT NULL) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS noticed(id INTEGER PRIMARY KEY, at INTEGER NOT NULL, change TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS session(id INTEGER PRIMARY KEY, at INTEGER NOT NULL, app TEXT NOT NULL, name TEXT NOT NULL, data BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS app_use(day TEXT NOT NULL, program TEXT NOT NULL COLLATE NOCASE, title TEXT, ticks INTEGER NOT NULL, bytes INTEGER NOT NULL, PRIMARY KEY(day, program)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS game(place TEXT PRIMARY KEY, name TEXT NOT NULL, mode TEXT) WITHOUT ROWID;
            """);

        Execute(LoadTable);
        Execute(ExperimentTable);
        Execute(SnapshotTable);
        Execute(AutomationTable);

        // The window and the automatic recorder can start at the same moment, so the look and the change belong together.
        Execute("BEGIN IMMEDIATE");
        var columns = new HashSet<string>(Query("SELECT name FROM pragma_table_info('session')", r => r.GetString(0)));
        foreach ((string name, string kind) in new[] { ("summary", "BLOB"), ("keep", "INTEGER NOT NULL DEFAULT 0"), ("reduced", "INTEGER NOT NULL DEFAULT 0"), ("notes", "TEXT") })
        {
            if (!columns.Contains(name))
            {
                Execute($"ALTER TABLE session ADD COLUMN {name} {kind}");
            }
        }

        Execute("COMMIT");
    }

    private int Execute(string sql, params object?[] values)
    {
        lock (_gate)
        {
            return Run(null, sql, values);
        }
    }

    private int Run(SqliteTransaction? transaction, string sql, params object?[] values)
    {
        using SqliteCommand command = Command(sql, values);
        command.Transaction = transaction;
        return command.ExecuteNonQuery();
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> read, params object?[] values)
    {
        lock (_gate)
        {
            using SqliteCommand command = Command(sql, values);
            using SqliteDataReader reader = command.ExecuteReader();
            var rows = new List<T>();
            while (reader.Read())
            {
                rows.Add(read(reader));
            }

            return rows;
        }
    }

    /// <summary>Values bind to $a, $b, $c and so on, in order.</summary>
    private SqliteCommand Command(string sql, object?[] values)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
        {
            command.Parameters.AddWithValue("$" + (char)('a' + i), values[i] ?? DBNull.Value);
        }

        return command;
    }

    private static double? Real(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetDouble(column);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
