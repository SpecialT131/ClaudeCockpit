// ArchiveStore.cs – Datenbank eines Ablageorts (archive.db) und Sperre zwischen Cockpits (archive.lock)
// Stand: 2026-12-07
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

public sealed class ArchiveStore : IDisposable
{
    public const string DatabaseFileName = "archive.db";
    public const string SessionsFolderName = "sessions";

    private ArchiveStore(string folder, string databasePath, SqliteConnection connection, bool readOnly = false)
    {
        Folder = folder;
        DatabasePath = databasePath;
        SessionsRoot = Path.Combine(folder, SessionsFolderName);
        Connection = connection;
        ReadOnly = readOnly;
    }

    /// <summary>Nur lesend geöffnet (<see cref="OpenReadOnly"/>): kein Schema, keine Schreibzugriffe.</summary>
    public bool ReadOnly { get; }

    /// <summary>Ablageort (bei <see cref="OpenFile"/> der Ordner der Datei).</summary>
    public string Folder { get; }

    public string DatabasePath { get; }

    /// <summary>Wurzel der Rohkopien: <c>&lt;ort&gt;\sessions</c>, darunter Claudes relative Pfade.</summary>
    public string SessionsRoot { get; }

    public SqliteConnection Connection { get; }

    /// <summary>Größe der Datenbank samt <c>-wal</c> und <c>-shm</c>.</summary>
    public long DatabaseBytes => SizeOf(DatabasePath) + SizeOf(DatabasePath + "-wal") + SizeOf(DatabasePath + "-shm");

    /// <summary>Legt den Ordner an und öffnet (oder erzeugt) <c>&lt;ordner&gt;\archive.db</c>.</summary>
    public static ArchiveStore Open(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        Directory.CreateDirectory(full);
        return OpenAt(full, Path.Combine(full, DatabaseFileName));
    }

    /// <summary>Öffnet (oder erzeugt) eine Datenbank an beliebigem Pfad, etwa <c>&lt;zip&gt;.index.db</c>.</summary>
    public static ArchiveStore OpenFile(string dbPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        var full = Path.GetFullPath(dbPath);
        var folder = Path.GetDirectoryName(full) ?? throw new ArgumentException("Pfad ohne Ordner.", nameof(dbPath));
        Directory.CreateDirectory(folder);
        return OpenAt(folder, full);
    }

    public void Dispose() => Connection.Dispose();

    /// <summary>Öffnet eine vorhandene Datenbank nur lesend: für ein Cockpit ohne Sperre
    /// und frühere Ablageorte. Legt nichts an und ändert kein Schema. Fehlt die Datei → <see cref="FileNotFoundException"/>;
    /// passt <c>user_version</c> nicht zu diesem Schema → <see cref="ArchiveVersionException"/>.</summary>
    public static ArchiveStore OpenReadOnly(string dbPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        var full = Path.GetFullPath(dbPath);
        if (!File.Exists(full)) throw new FileNotFoundException("Die Archivdatenbank fehlt.", full); // de: Protokoll
        var folder = Path.GetDirectoryName(full) ?? throw new ArgumentException("Pfad ohne Ordner.", nameof(dbPath));
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = full,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            Execute(connection, $"PRAGMA cache_size=-{CacheKiB};");
            var version = Scalar(connection, "PRAGMA user_version;") is long v ? v : 0;
            if (version != SchemaVersion) throw new ArchiveVersionException(version);
            return new ArchiveStore(folder, full, connection, readOnly: true);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static ArchiveStore OpenAt(string folder, string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());
        try
        {
            connection.Open();
            EnsureSchema(connection);
            return new ArchiveStore(folder, databasePath, connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>WAL-Modus (dauerhaft in der Datei; meldet SQLite ihn nicht, wirft es <see cref="IOException"/>, und
    /// der Ort gilt als nicht erreichbar) und Tabellen. <c>synchronous=NORMAL</c> ist im WAL-Modus gegen
    /// Beschädigung sicher und spart das Synchronisieren je Commit; nach einem Stromausfall fehlen höchstens die
    /// letzten Einträge, und die Übernahme stellt den Stand aus den Kopien wieder fest (ArchiveSync).</summary>
    internal static void EnsureSchema(SqliteConnection connection)
    {
        var mode = Scalar(connection, "PRAGMA journal_mode=WAL;") as string;
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Die Archivdatenbank lässt sich nicht im WAL-Modus öffnen."); // de: Protokoll
        Execute(connection, "PRAGMA synchronous=NORMAL;");
        Execute(connection, $"PRAGMA cache_size=-{CacheKiB};");
        foreach (var (table, columns, _) in Tables)
            Execute(connection, $"CREATE TABLE IF NOT EXISTS {table}({string.Join(", ", columns)});");
        // Spalten, die eine ältere Fassung der Datei noch nicht hat.
        foreach (var (table, columns, _) in Tables)
        {
            var have = Names(connection, table);
            foreach (var column in columns.Skip(1))
                if (!have.Contains(column.Split(' ')[0])) Execute(connection, $"ALTER TABLE {table} ADD COLUMN {column};");
        }
        foreach (var (_, _, indexes) in Tables)
            foreach (var index in indexes) Execute(connection, $"CREATE {index};");
        Execute(connection, $"CREATE VIRTUAL TABLE IF NOT EXISTS fts USING {FtsDefinition};");
        // Nur bei Änderung schreiben: Öffnen soll keine Schreibsperre brauchen (zweites Cockpit, Leser im WAL). Nie senken: Eine neuere Fassung des Cockpits hat die Datei schon weiter gebracht.
        if (Scalar(connection, "PRAGMA user_version;") is not long version || version < SchemaVersion)
            Execute(connection, $"PRAGMA user_version={SchemaVersion};");
    }

    internal const int SchemaVersion = 4;

    /// <summary>Seitencache je Verbindung in KiB (SQLite-Standard 2 MiB): Der Index mischt beim Einfügen Segmente
    /// (FTS5-Automerge); mit 64 MiB bleiben sie im Speicher.</summary>
    internal const int CacheKiB = 64 * 1024;

    /// <summary>FTS5-Tabelle des Index: Trigramme, ohne gespeicherten Text, Löschen erlaubt; <c>rowid</c> =
    /// <c>ev.id</c>.</summary>
    internal const string FtsDefinition = "fts5(text, tokenize='trigram', content='', contentless_delete=1)";

    /// <summary>Tabellen (erste Spalte = Schlüssel) und ihre Indizes. files: Übernahme. sessions, agents:
    /// Katalog je Sitzung (catalog = CatalogSession als JSON). ev: eine Zeile je indizierter Protokollzeile bzw.
    /// ausgelagerter Ausgabe. indexed: Stand je
    /// Datei. outputs:
    /// Verweise auf ausgelagerte Ausgaben (je Datei die Agenten, deren Werkzeugergebnis auf sie verweist; daraus der
    /// Besitzer). agents.id ist fest (AUTOINCREMENT, Pflege per Upsert): Der Cursor der Suche nennt sie; agents.workflow
    /// = Name des Workflows eines Workflow-Agenten. packed:
    /// Einträge von files, deren Rohkopie in ein Zip gepackt ist (Änderungszeit und Länge der Quelle beim Packen, Name
    /// des Zips, removed = 1, sobald die Rohkopie gelöscht ist); die Übernahme holt die Datei erst zurück, wenn sich die
    /// Quelle ändert.</summary>
    private static readonly (string Table, string[] Columns, string[] Indexes)[] Tables =
    [
        ("files", ["rel TEXT PRIMARY KEY", "size INTEGER", "mtime INTEGER", "head BLOB", "tail BLOB", "versions INTEGER", "srclen INTEGER"], []),
        ("sessions", ["id TEXT PRIMARY KEY", "stem TEXT", "project TEXT", "started INTEGER", "last INTEGER", "title TEXT", "agents INTEGER", "catalog TEXT"],
            ["INDEX IF NOT EXISTS sessions_last ON sessions(last, id)"]),
        ("agents", ["id INTEGER PRIMARY KEY AUTOINCREMENT", "key TEXT NOT NULL", "session TEXT", "name TEXT", "description TEXT", "project TEXT", "older INTEGER", "workflow TEXT"],
            ["UNIQUE INDEX IF NOT EXISTS agents_key ON agents(key)", "INDEX IF NOT EXISTS agents_session ON agents(session)"]),
        ("ev", ["id INTEGER PRIMARY KEY", "agent TEXT", "file TEXT", "line INTEGER", "offset INTEGER", "length INTEGER", "kind INTEGER", "time INTEGER", "std INTEGER"],
            ["INDEX IF NOT EXISTS ev_agent ON ev(agent, id)", "INDEX IF NOT EXISTS ev_file ON ev(file, offset)"]),
        ("indexed", ["file TEXT PRIMARY KEY", "bytes INTEGER", "seen INTEGER", "lines INTEGER"], []),
        ("outputs", ["file TEXT NOT NULL COLLATE NOCASE", "agent TEXT NOT NULL", "time INTEGER"],
            ["UNIQUE INDEX IF NOT EXISTS outputs_ref ON outputs(file, agent)", "INDEX IF NOT EXISTS outputs_agent ON outputs(agent)"]),
        ("packed", ["rel TEXT PRIMARY KEY", "mtime INTEGER", "srclen INTEGER", "zip TEXT", "removed INTEGER"], []),
    ];

    private static HashSet<string> Names(SqliteConnection connection, string table)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var reader = cmd.ExecuteReader();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read()) names.Add(reader.GetString(1));
        return names;
    }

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

    private static long SizeOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }
}

/// <summary>Die Datenbank hat einen anderen Schemastand als dieses Cockpit.</summary>
public sealed class ArchiveVersionException(long found)
    : IOException($"Die Archivdatenbank hat Stand {found}, erwartet {ArchiveStore.SchemaVersion}.") // de: Protokoll
{
    public long Found { get; } = found;
}

/// <summary>Sperre eines Ablageorts: Nur ein Cockpit (und nur ein Lauf) übernimmt zugleich.</summary>
public sealed class ArchiveLock : IDisposable
{
    public const string FileName = "archive.lock";

    private readonly FileStream _stream;

    private ArchiveLock(FileStream stream) => _stream = stream;

    /// <summary>Legt den Ordner an und öffnet <c>archive.lock</c> exklusiv. <c>null</c>, wenn ein anderes Cockpit
    /// oder ein anderer Lauf den Ort hält. Andere Fehler (Ort fehlt und lässt sich nicht anlegen, ist eine Datei,
    /// ist schreibgeschützt) werfen <see cref="IOException"/> oder <see cref="UnauthorizedAccessException"/>.</summary>
    public static ArchiveLock? TryAcquire(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        return TryAcquireFile(Path.Combine(folder, FileName));
    }

    /// <summary>Wie <see cref="TryAcquire"/>, aber an einer beliebigen Sperrdatei (ihr Ordner wird angelegt), etwa
    /// <c>&lt;zip&gt;.index.lock</c> neben einem gepackten Archiv.</summary>
    public static ArchiveLock? TryAcquireFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? throw new ArgumentException("Pfad ohne Ordner.", nameof(path)));
        try
        {
            return new ArchiveLock(new FileStream(full, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1));
        }
        catch (IOException e) when (IsSharingViolation(e))
        {
            return null;
        }
    }

    public void Dispose() => _stream.Dispose();

    // ERROR_SHARING_VIOLATION (32) und ERROR_LOCK_VIOLATION (33) als HRESULT 0x8007xxxx.
    private static bool IsSharingViolation(IOException e) => ArchiveCopy.Win32Code(e) is 32 or 33;
}
