// StatsStore.cs – Speicher der Statistik: eine SQLite-Datei stats.db für alle Projekte
// Zweck: Hält die gezählten Antworten, Werkzeugaufrufe, Ergebnisse, Agentendateien und Agentenaufrufe je Projekt zum Entdoppeln
//        und die Summen je (Tag, Sitzung, Schlüssel) für den Bereich „Statistik“ der Zentrale, dazu den Lesestand je Quelle.
//        Gefüllt vom Leser je Projekt in Stücken (StatsBatch); gelesen über Overview. Nur auf dem
//        Thread „Statistik“ benutzen, nie auf dem UI-Thread. Nichts hier schreibt ins Protokoll des Cockpits.
// Stand: 2026-12-07
using System.Globalization;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Stats;

public sealed partial class StatsStore : IDisposable
{
    /// <summary>Stand des Schemas in <c>PRAGMA user_version</c>; eine andere Fassung zählt neu.</summary>
    public const int SchemaVersion = 2;

    /// <summary>So lange wartet ein Schreiber höchstens auf eine fremde Sperre.</summary>
    internal const int BusyTimeoutMs = 2000;

    /// <summary>Höchstlänge des gespeicherten Dateianfangs.</summary>
    internal const int MaxHeadBytes = 64;

    internal const string KindAll = "all";
    internal const string KindEffort = "effort";
    internal const string KindAgent = "agent";
    internal const string KeyMain = "main";
    internal const string KeyAgent = "agent";
    internal const string ToolFile = "file";
    internal const string ToolAgentCall = "agentcall";

    private const string OldInfix = ".alt-";
    private const string BrokenInfix = ".kaputt-";

    private static readonly string[] Schema =
    [
        "CREATE TABLE IF NOT EXISTS files(source TEXT PRIMARY KEY COLLATE NOCASE, length INTEGER NOT NULL, mtime INTEGER NOT NULL, " +
            "offset INTEGER NOT NULL, head BLOB);",
        "CREATE TABLE IF NOT EXISTS projects(id INTEGER PRIMARY KEY, dir TEXT NOT NULL UNIQUE COLLATE NOCASE);",
        "CREATE TABLE IF NOT EXISTS sessions(id INTEGER PRIMARY KEY, sid TEXT NOT NULL UNIQUE, project INTEGER, cwd TEXT, " +
            "baseline INTEGER, baseline_day INTEGER, baseline_key TEXT, last_at INTEGER);",
        "CREATE TABLE IF NOT EXISTS answers(project INTEGER NOT NULL, key TEXT NOT NULL, session INTEGER NOT NULL, day INTEGER NOT NULL, " +
            "is_main INTEGER NOT NULL, in_agent INTEGER NOT NULL, agent_type TEXT NOT NULL, model TEXT NOT NULL, tier INTEGER NOT NULL, " +
            "effort TEXT NOT NULL, input INTEGER NOT NULL, w5 INTEGER NOT NULL, w1h INTEGER NOT NULL, read INTEGER NOT NULL, " +
            "out INTEGER NOT NULL, PRIMARY KEY(project, key)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS uses(project INTEGER NOT NULL, id TEXT NOT NULL, session INTEGER NOT NULL, day INTEGER NOT NULL, " +
            "kind TEXT NOT NULL, key TEXT NOT NULL, file TEXT, agent INTEGER NOT NULL, by_user INTEGER NOT NULL, " +
            "PRIMARY KEY(project, id)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS results(project INTEGER NOT NULL, use_id TEXT NOT NULL, chars INTEGER NOT NULL, " +
            "images INTEGER NOT NULL, PRIMARY KEY(project, use_id, chars, images)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS agent_files(project INTEGER NOT NULL, file_key TEXT NOT NULL COLLATE NOCASE, session INTEGER NOT NULL, " +
            "day INTEGER NOT NULL, agent_type TEXT NOT NULL, PRIMARY KEY(project, file_key)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS file_keys(fold TEXT NOT NULL PRIMARY KEY, shown TEXT NOT NULL) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS agent_calls(project INTEGER NOT NULL, id TEXT NOT NULL, agent_type TEXT NOT NULL, " +
            "PRIMARY KEY(project, id)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS usage(session INTEGER NOT NULL, day INTEGER NOT NULL, kind TEXT NOT NULL, key TEXT NOT NULL, " +
            "model TEXT NOT NULL, tier INTEGER NOT NULL, answers INTEGER NOT NULL, input INTEGER NOT NULL, w5 INTEGER NOT NULL, " +
            "w1h INTEGER NOT NULL, read INTEGER NOT NULL, out INTEGER NOT NULL, PRIMARY KEY(session, day, kind, key, model, tier)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS context(session INTEGER NOT NULL, day INTEGER NOT NULL, requests INTEGER NOT NULL, " +
            "ctx_sum INTEGER NOT NULL, ctx_max INTEGER NOT NULL, PRIMARY KEY(session, day)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS tools(session INTEGER NOT NULL, day INTEGER NOT NULL, kind TEXT NOT NULL, key TEXT NOT NULL, " +
            "agent INTEGER NOT NULL, by_user INTEGER NOT NULL, calls INTEGER NOT NULL, chars INTEGER NOT NULL, images INTEGER NOT NULL, " +
            "PRIMARY KEY(session, day, kind, key, agent, by_user)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS runs(session INTEGER NOT NULL, day INTEGER NOT NULL, agent_type TEXT NOT NULL, runs INTEGER NOT NULL, " +
            "PRIMARY KEY(session, day, agent_type)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS hint_lines(project INTEGER NOT NULL, key TEXT NOT NULL, PRIMARY KEY(project, key)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS hints(project INTEGER NOT NULL, rule TEXT NOT NULL, fold TEXT NOT NULL, day INTEGER NOT NULL, " +
            "subject TEXT NOT NULL, count INTEGER NOT NULL, last_at INTEGER NOT NULL, value INTEGER, lim INTEGER, unit TEXT, " +
            "PRIMARY KEY(project, rule, fold, day)) WITHOUT ROWID;",
        "CREATE TABLE IF NOT EXISTS stands(project INTEGER NOT NULL, kind TEXT NOT NULL, session TEXT NOT NULL, at INTEGER NOT NULL, " +
            "data TEXT NOT NULL, PRIMARY KEY(project, kind)) WITHOUT ROWID;",
    ];

    // Übersicht: Tage vor $from fallen zu d = NULL zusammen.
    private const string OverviewUsageSql = """
        SELECT session, CASE WHEN day >= $from THEN day END AS d, kind, key, model, tier,
               sum(answers), sum(input), sum(w5), sum(w1h), sum(read), sum(out)
        FROM usage GROUP BY session, d, kind, key, model, tier
        ORDER BY session, d, kind, key, model, tier;
        """;

    private const string OverviewContextSql = """
        SELECT session, CASE WHEN day >= $from THEN day END AS d, sum(requests), sum(ctx_sum), max(ctx_max)
        FROM context GROUP BY session, d
        ORDER BY session, d;
        """;

    private const string OverviewToolsSql = """
        SELECT session, CASE WHEN day >= $from THEN day END AS d, kind, key, agent, by_user, sum(calls), sum(chars), sum(images)
        FROM tools GROUP BY session, d, kind, key, agent, by_user
        ORDER BY session, d, kind, key, agent, by_user;
        """;

    private const string OverviewRunsSql = """
        SELECT session, CASE WHEN day >= $from THEN day END AS d, agent_type, sum(runs)
        FROM runs GROUP BY session, d, agent_type
        ORDER BY session, d, agent_type;
        """;

    private readonly Lock _gate = new();
    private readonly SqliteConnection _connection;
    private bool _disposed;

    private StatsStore(string databasePath, SqliteConnection connection)
    {
        DatabasePath = databasePath;
        _connection = connection;
    }

    /// <summary>Voller Pfad der Datei.</summary>
    public string DatabasePath { get; }

    /// <summary>Legt den Ordner an und öffnet (oder erzeugt) die Datei; eine Datei mit anderer Fassung des Schemas oder eine
    /// beschädigte wird beiseitegelegt und neu angelegt.</summary>
    public static StatsStore Open(string dbPath, out StatsOpened opened, out string? reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        var full = Path.GetFullPath(dbPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? throw new ArgumentException("Pfad ohne Ordner.", nameof(dbPath)));
        string broken;
        try
        {
            var store = OpenAt(full, out var created, out var otherVersion);
            if (store is not null)
            {
                opened = created ? StatsOpened.Created : StatsOpened.Existing;
                reason = null;
                return store;
            }
            // Andere Fassung des Schemas: beiseite, löschen, neu zählen
            var aside = SqliteFileAside.Move(full, DateTime.Now, OldInfix);
            foreach (var suffix in (string[])["", "-wal", "-shm"]) DeleteQuietly(aside + suffix);
            var fresh = OpenAt(full, out _, out _) ?? throw new IOException("Die Statistik ließ sich nicht neu anlegen.");   // de: Protokoll
            opened = StatsOpened.Rebuilt;
            reason = otherVersion.ToString(CultureInfo.InvariantCulture);
            return fresh;
        }
        catch (SqliteException e) when (ArtifactCatalogStore.BrokenReason(e) is not null)
        {
            broken = e.GetType().Name;
        }
        catch (IntegrityException e)
        {
            broken = e.GetType().Name;
        }
        SqliteFileAside.Move(full, DateTime.Now, BrokenInfix);
        var renewed = OpenAt(full, out _, out _) ?? throw new IOException("Die Statistik ließ sich nicht neu anlegen.");   // de: Protokoll
        opened = StatsOpened.SetAside;
        reason = broken;
        return renewed;
    }

    /// <summary>Gemerkter Lesestand einer Quelle; null, wenn unbekannt.</summary>
    public CatalogFileState? FileState(string source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT length, mtime, offset, head FROM files WHERE source = $source;";
            Param(cmd, "$source", source);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            var head = reader.IsDBNull(3) ? [] : (byte[])reader.GetValue(3);
            return new CatalogFileState(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), head);
        }
    }

    /// <summary>Übernimmt ein Stück in einer Transaktion (Lesestand und Summen zusammen); liefert neue und berichtigte Antworten.
    /// Wirft <see cref="SqliteException"/> (etwa SQLITE_BUSY nach 2 s) – dann ist nichts davon geschrieben.</summary>
    public StatsCommitResult Commit(StatsBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentException.ThrowIfNullOrWhiteSpace(batch.Project);
        IReadOnlyList<(string Source, CatalogFileState State)> files = batch.Files ?? [];
        IReadOnlyList<(string SessionId, string? Cwd)> sessions = batch.Sessions ?? [];
        IReadOnlyList<StatsAnswerRow> answers = batch.Answers ?? [];
        IReadOnlyList<StatsToolUseRow> uses = batch.Uses ?? [];
        IReadOnlyList<StatsToolResult> results = batch.Results ?? [];
        IReadOnlyList<StatsAgentFile> agentFiles = batch.AgentFiles ?? [];
        IReadOnlyList<(string ToolUseId, string AgentType)> agentCalls = batch.AgentCalls ?? [];
        IReadOnlyList<HintRow> hints = batch.Hints ?? [];
        IReadOnlyList<HintStandRow> stands = batch.Stands ?? [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (files.Count == 0 && sessions.Count == 0 && answers.Count == 0 && uses.Count == 0 && results.Count == 0 &&
                agentFiles.Count == 0 && agentCalls.Count == 0 && hints.Count == 0 && stands.Count == 0)
                return new StatsCommitResult(0, 0);   // keine Schreibsperre
            using var tx = _connection.BeginTransaction(deferred: false);   // BEGIN IMMEDIATE
            using var w = new Writer(_connection, tx, batch.Project);
            foreach (var (id, cwd) in sessions) w.Session(id, cwd);
            int added = 0, corrected = 0;
            foreach (var a in answers)
            {
                switch (w.Answer(a))
                {
                    case Outcome.New: added++; break;
                    case Outcome.Corrected: corrected++; break;
                }
            }
            foreach (var (id, type) in agentCalls) w.AgentCall(id, type);
            foreach (var f in agentFiles) w.AgentFile(f);
            foreach (var u in uses) w.Use(u);              // Aufrufe vor den Ergebnissen desselben Stücks
            foreach (var r in results) w.Result(r);
            foreach (var h in hints) w.Hint(h);
            foreach (var s in stands) w.Stand(s);
            w.FlushSums();
            foreach (var (source, state) in files) w.File(source, state);   // zuletzt: scheitert es, bleibt nichts
            tx.Commit();
            return new StatsCommitResult(added, corrected);
        }
    }

    /// <summary>Art einer schon gezählten Agentendatei des Projekts ('' = ohne Art); null, wenn unbekannt.</summary>
    public string? AgentTypeOf(string project, string fileKey) =>
        Lookup("SELECT f.agent_type FROM agent_files AS f JOIN projects AS p ON p.id = f.project WHERE p.dir = $dir AND f.file_key = $key;",
            project, fileKey);

    /// <summary>Art eines gemerkten Agentenaufrufs der Hauptprotokolle des Projekts ('' = ohne subagent_type); null, wenn unbekannt.</summary>
    public string? AgentCallType(string project, string toolUseId) =>
        Lookup("SELECT c.agent_type FROM agent_calls AS c JOIN projects AS p ON p.id = c.project WHERE p.dir = $dir AND c.id = $key;",
            project, toolUseId);

    /// <summary>Alle Sitzungen und Summen aller Projekte in einer Lese-Transaktion; Tage vor <paramref name="recentFrom"/> je
    /// Sitzung und Schlüssel mit Day null zusammengefasst.</summary>
    public StatsOverview Overview(DateOnly recentFrom)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _connection.BeginTransaction(deferred: true);   // BEGIN DEFERRED: ein Schnappschuss, keine Schreibsperre
            var from = recentFrom.DayNumber;
            var index = new Dictionary<long, int>();
            var sessions = new List<StatsOverviewSession>();
            using (var cmd = Command(tx, "SELECT id, sid, cwd, baseline, baseline_day, last_at FROM sessions ORDER BY id;"))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    index[r.GetInt64(0)] = sessions.Count;
                    sessions.Add(new StatsOverviewSession(r.GetString(1), Text(r, 2), Long(r, 3),
                        r.IsDBNull(4) ? null : Day(r.GetInt64(4)), r.IsDBNull(5) ? null : FromTicks(r.GetInt64(5))));
                }
            }

            var usage = new List<StatsOverviewUsage>();
            using (var cmd = Command(tx, OverviewUsageSql, from))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (!index.TryGetValue(r.GetInt64(0), out var s)) continue;
                    usage.Add(new StatsOverviewUsage(s, DayOrNull(r, 1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                        r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), r.GetInt64(9), r.GetInt64(10), r.GetInt64(11)));
                }
            }

            var context = new List<StatsOverviewContext>();
            using (var cmd = Command(tx, OverviewContextSql, from))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (!index.TryGetValue(r.GetInt64(0), out var s)) continue;
                    context.Add(new StatsOverviewContext(s, DayOrNull(r, 1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));
                }
            }

            var tools = new List<StatsOverviewTool>();
            using (var cmd = Command(tx, OverviewToolsSql, from))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (!index.TryGetValue(r.GetInt64(0), out var s)) continue;
                    tools.Add(new StatsOverviewTool(s, DayOrNull(r, 1), r.GetString(2), r.GetString(3), r.GetInt64(4) != 0,
                        r.GetInt64(6), Estimate(r.GetInt64(7)), r.GetInt64(8), r.GetInt64(5) != 0));
                }
            }

            var runs = new List<StatsOverviewRun>();
            using (var cmd = Command(tx, OverviewRunsSql, from))
            using (var r = cmd.ExecuteReader())
            {
                while (r.Read())
                {
                    if (!index.TryGetValue(r.GetInt64(0), out var s)) continue;
                    runs.Add(new StatsOverviewRun(s, DayOrNull(r, 1), r.GetString(2), r.GetInt64(3)));
                }
            }
            tx.Commit();
            return new StatsOverview(recentFrom, sessions, usage, context, tools, runs);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _connection.Dispose();
        }
    }

    /// <summary>≈ Token aus Zeichen: Zeichen ÷ 4, ganzzahlig, vom Nullpunkt weg gerundet.</summary>
    internal static long Estimate(long chars) => (long)Math.Round(chars / 4m, MidpointRounding.AwayFromZero);

    private string? Lookup(string sql, string project, string key)
    {
        if (string.IsNullOrWhiteSpace(project) || string.IsNullOrEmpty(key)) return null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            Param(cmd, "$dir", project);
            Param(cmd, "$key", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    private SqliteCommand Command(SqliteTransaction tx, string sql, int? from = null)
    {
        var cmd = _connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        if (from is { } f) Param(cmd, "$from", f);
        return cmd;
    }

    // ------------------------------------------------------------------ Öffnen

    /// <summary>Öffnet die Datei; null (Verbindung geschlossen), wenn sie Tabellen und eine andere Fassung des Schemas hat
    /// (<paramref name="otherVersion"/>). <paramref name="created"/> = die Datei hatte keine Tabelle.</summary>
    private static StatsStore? OpenAt(string path, out bool created, out long otherVersion)
    {
        created = false;
        otherVersion = 0;
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = BusyTimeoutMs / 1000,
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, $"PRAGMA busy_timeout={BusyTimeoutMs};");
            // wie im Verzeichnis: vor jedem Schreiben prüfen; eine neue, leere Datei meldet „ok“
            if (Scalar(connection, "PRAGMA quick_check(1);") is not string check || !string.Equals(check, "ok", StringComparison.Ordinal))
                throw new IntegrityException();
            var tables = Scalar(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table';") is long n ? n : 0;
            var version = Scalar(connection, "PRAGMA user_version;") is long v ? v : 0;
            if (tables > 0 && version != SchemaVersion)
            {
                otherVersion = version;
                connection.Dispose();   // vor dem Beiseitelegen: ohne Pool schließt das die Datei
                return null;
            }
            created = tables == 0;
            EnsureSchema(connection, version);
            return new StatsStore(path, connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private sealed class IntegrityException() : Exception("Die Statistik ist beschädigt.");   // de: Protokoll

    private static void EnsureSchema(SqliteConnection connection, long version)
    {
        var mode = Scalar(connection, "PRAGMA journal_mode=WAL;") as string;
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Die Statistik lässt sich nicht im WAL-Modus öffnen.");   // de: Protokoll
        Execute(connection, "PRAGMA synchronous=NORMAL;");
        foreach (var sql in Schema) Execute(connection, sql);
        if (version != SchemaVersion) Execute(connection, $"PRAGMA user_version={SchemaVersion};");   // nur bei leerer Datei
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // bleibt beiseite liegen; die neue Datei ist davon unberührt
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    // ------------------------------------------------------------------ Hilfen

    private static DateOnly Day(long dayNumber) =>
        DateOnly.FromDayNumber((int)Math.Clamp(dayNumber, DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber));

    private static DateOnly? DayOrNull(SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : Day(reader.GetInt64(i));

    private static DateTimeOffset FromTicks(long ticks) => new(Math.Clamp(ticks, 0, DateTime.MaxValue.Ticks), TimeSpan.Zero);

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);

    private static string? Text(SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i);

    private static long? Long(SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetInt64(i);

    private static void Param(SqliteCommand cmd, string name, object? value) => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
