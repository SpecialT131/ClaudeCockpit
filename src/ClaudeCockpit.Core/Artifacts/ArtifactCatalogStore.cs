// ArtifactCatalogStore.cs – Artefakt-Verzeichnis des Cockpits: eine SQLite-Datei catalog.db für alle Projekte
// Zweck: Merkt sich je Artefakt jeden Bezug (erstellt, geändert, gelöscht, gelesen, geöffnet, verlinkt, genannt) mit Projekt, Arbeitsordner,
//        Sitzung, Agent, Zeit und Version, dazu die Fakten der Sitzungen, die Typnamen aus quickstart und den Lesestand je
//        gelesener Datei – für den Reiter „Artefakte“ („Ganzes Projekt“) und später die Zentrale. Gefüllt von
//        ArtifactCatalogScanner und den Live-Bezügen des Trackers; nur abseits des UI-Threads benutzen.
// Stand: 2026-12-15
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Artifacts;

/// <summary>Lesestand einer Datei: Länge und Änderungszeit beim Lesen, Versatz für den nächsten Lauf und die ersten bis zu
/// 64 Bytes (ändert sich der Anfang, liest der Scanner von vorn).</summary>
public sealed record CatalogFileState(long Length, long MTimeTicks, long Offset, byte[] Head);

/// <summary>Ein Stück für <see cref="ArtifactCatalogStore.Commit"/>: Bezüge, Typen und Sitzungsfakten eines Projekts (Claudes
/// Projektordner) samt Lesestand der Dateien, aus denen sie stammen.</summary>
public sealed record CatalogBatch(string ProjectDir, IReadOnlyList<ArtifactRef> Refs, IReadOnlyList<ArtifactTypeInfo> Types,
    IReadOnlyList<ArtifactSessionFacts> Sessions, IReadOnlyList<(string Source, CatalogFileState State)> Files);

/// <summary>Eine Sitzung aus der Tabelle <c>sessions</c>: Claudes Projektordner (null nur
/// bei einer Zeile ohne Projekt) und die Fakten; <c>Facts.FirstPrompt</c> ist die gespeicherte Kurzform (erste Zeile,
/// gekürzt wie <c>ArchiveCatalog.PromptTitle</c>).</summary>
public sealed record ArtifactCatalogSession(string? ProjectDir, ArtifactSessionFacts Facts)
{
    /// <summary>Titel des Gesprächs wie in <see cref="ArtifactCatalogStore.Project"/>: custom_title, sonst ai_title, sonst
    /// die erste Eingabe; sonst null.</summary>
    public string? Title => Facts.CustomTitle ?? Facts.AiTitle ?? Facts.FirstPrompt;
}

/// <summary>Ein Artefakt in der Ansicht eines Projekts (JSON camelCase): Titel, Art, Typname, Version und gelöscht über alle
/// Bezüge; letzter und erster Bezug und das Gespräch des letzten Bezugs nur aus diesem Projekt. <paramref name="Aliases"/>
/// = alle übrigen Kennungen und Links, unter denen das Verzeichnis den Eintrag kennt, ohne <paramref name="Key"/>, ordinal
/// sortiert.</summary>
public sealed record CatalogArtifact(string Key, string Url, string? Title, ArtifactKind? Kind, string? TypeTitle, int? Version,
    bool Deleted, ArtifactChange LastChange, DateTimeOffset LastAt, DateTimeOffset FirstAt, string? SessionId, string? SessionTitle,
    DateTimeOffset? SessionStarted, IReadOnlyList<string> Aliases);

/// <summary>Ein Bezug in der Übersicht: Zeit, Änderung, Arbeitsordner (der des Bezugs, sonst der der
/// Sitzung), Sitzung, ob ein Agent ihn machte, und die Version des Bezugs.</summary>
public sealed record OverviewRef(DateTimeOffset At, ArtifactChange Change, string? Cwd, string? SessionId, bool ByAgent, int? Version);

/// <summary>Ein Artefakt in der Übersicht aller Projekte: Titel, Art, Typname, Version und gelöscht aus dem Artefakt;
/// <paramref name="LastAt"/> = jüngster, <paramref name="FirstAt"/> = frühester Bezug über alle Projekte,
/// <paramref name="RefCount"/> = alle Bezüge, <paramref name="Refs"/> = die jüngsten (neueste zuerst), <paramref name="Aliases"/>
/// = die übrigen Kennungen ohne den Schlüssel, ordinal sortiert.</summary>
public sealed record OverviewArtifact(string Key, string Url, string? Title, ArtifactKind? Kind, string? TypeTitle, int? Version,
    bool Deleted, DateTimeOffset FirstAt, DateTimeOffset LastAt, int RefCount, IReadOnlyList<OverviewRef> Refs, IReadOnlyList<string> Aliases);

/// <summary>Eine Sitzung, die ein Bezug der Übersicht nennt: Titel wie <see cref="ArtifactCatalogSession.Title"/> und Ordner.</summary>
public sealed record OverviewSession(string Id, string? Title, string? Cwd);

/// <summary>Ergebnis von <see cref="ArtifactCatalogStore.Overview"/>; <paramref name="Truncated"/> = es gibt mehr Einträge
/// als gefordert.</summary>
public sealed record CatalogOverview(IReadOnlyList<OverviewArtifact> Entries, IReadOnlyList<OverviewSession> Sessions, bool Truncated);

public sealed class ArtifactCatalogStore : IDisposable
{
    /// <summary>Stand des Schemas in <c>PRAGMA user_version</c>: 1 seit Stufe C, 2 seit „Name gelesener Artefakte“, 3 seit
    /// „Artefakte von Claude genannt“, 4 seit „Fix Artefakt-Namen“ (gleiches Schema; beim Hochstufen von einer kleineren Fassung
    /// vergisst das Verzeichnis nur den Lesestand, Kopf).</summary>
    internal const int SchemaVersion = 4;

    /// <summary>So lange wartet ein Schreiber höchstens auf die Sperre eines anderen Cockpits.</summary>
    internal const int BusyTimeoutMs = 2000;

    /// <summary>Höchstlänge des gespeicherten Dateianfangs.</summary>
    internal const int MaxHeadBytes = 64;

    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private static readonly string[] Schema =
    [
        "CREATE TABLE IF NOT EXISTS artifacts(key TEXT PRIMARY KEY, url TEXT NOT NULL, url_at INTEGER, title TEXT, title_at INTEGER, " +
            "kind TEXT, kind_at INTEGER, type_url TEXT, type_at INTEGER, version INTEGER, version_at INTEGER, " +
            "deleted INTEGER NOT NULL DEFAULT 0, state_at INTEGER);",
        "CREATE TABLE IF NOT EXISTS aliases(alias TEXT PRIMARY KEY, key TEXT NOT NULL);",
        "CREATE INDEX IF NOT EXISTS aliases_key ON aliases(key);",
        "CREATE TABLE IF NOT EXISTS refs(id TEXT PRIMARY KEY, key TEXT NOT NULL, project TEXT NOT NULL COLLATE NOCASE, cwd TEXT, " +
            "session TEXT, agent TEXT, change TEXT NOT NULL, at INTEGER NOT NULL, version INTEGER);",
        "CREATE INDEX IF NOT EXISTS refs_project ON refs(project, key, at);",
        "CREATE INDEX IF NOT EXISTS refs_key ON refs(key);",
        "CREATE TABLE IF NOT EXISTS sessions(id TEXT PRIMARY KEY, project TEXT COLLATE NOCASE, cwd TEXT, custom_title TEXT, " +
            "ai_title TEXT, first_prompt TEXT, first INTEGER, last INTEGER);",
        "CREATE TABLE IF NOT EXISTS types(type_url TEXT PRIMARY KEY, title TEXT NOT NULL);",
        "CREATE TABLE IF NOT EXISTS files(source TEXT PRIMARY KEY COLLATE NOCASE, length INTEGER NOT NULL, mtime INTEGER NOT NULL, " +
            "offset INTEGER NOT NULL, head BLOB);",
    ];

    // ein Bezug m zählt in den Ansichten, außer er ist eine Nennung, die ein Bezug aus einem Werkzeugaufruf
    // desselben Artefakts im selben Projekt höchstens $window Ticks (ArtifactMentions.ToolChangeWindow) vor ihr deckt.
    private const string VisibleRef = """
        NOT (m.change = 'mentioned' AND EXISTS (
                SELECT 1 FROM refs AS w
                WHERE w.key = m.key AND w.project = m.project AND w.change IN ('created', 'updated', 'deleted')
                  AND w.at <= m.at AND w.at >= m.at - $window))
        """;

    // Je Artefakt mit einem Bezug im Projekt: der jüngste Bezug des Projekts (bei gleicher Zeit der zuletzt übernommene) und der
    // früheste, je ohne gedeckte Nennungen (VisibleRef); Titel, Art, Version, gelöscht und Typname aus dem Artefakt (alle Projekte).
    private const string ProjectSql = $"""
        SELECT a.key, a.url, a.title, a.kind, t.title, a.version, a.deleted,
               r.change, r.at, r.first_at, r.session, s.custom_title, s.ai_title, s.first_prompt, s.first
        FROM (SELECT key, change, at, session, rowid AS rid,
                     row_number() OVER (PARTITION BY key ORDER BY at DESC, rowid DESC) AS rn,
                     min(at) OVER (PARTITION BY key) AS first_at
              FROM refs AS m WHERE m.project = $project AND {VisibleRef}) AS r
        JOIN artifacts AS a ON a.key = r.key
        LEFT JOIN types AS t ON t.type_url = a.type_url
        LEFT JOIN sessions AS s ON s.id = r.session
        WHERE r.rn = 1
        ORDER BY r.at DESC, r.rid DESC
        LIMIT $max;
        """;

    // Aliase aller Einträge mit einem Bezug im Projekt; der Schlüssel selbst steht auch darin und fällt im Code weg.
    private const string ProjectAliasesSql = """
        SELECT key, alias FROM aliases
        WHERE key IN (SELECT DISTINCT key FROM refs WHERE project = $project);
        """;

    // alle Bezüge aller Projekte ohne gedeckte Nennungen; je Artefakt die jüngsten
    // $refs (rn) samt Gesamtzahl und frühestem Bezug. „top“ wählt die $lim Artefakte mit dem jüngsten Bezug (bei gleicher Zeit
    // der zuletzt übernommene zuerst).
    private const string OverviewSql = $"""
        WITH r AS (
            SELECT key, change, at, cwd, session, agent, version, rowid AS rid,
                   row_number() OVER (PARTITION BY key ORDER BY at DESC, rowid DESC) AS rn,
                   count(*) OVER (PARTITION BY key) AS cnt,
                   min(at) OVER (PARTITION BY key) AS first_at
            FROM refs AS m WHERE {VisibleRef}),
        top AS (
            SELECT r.key AS key, r.at AS top_at, r.rid AS top_rid FROM r JOIN artifacts AS ta ON ta.key = r.key WHERE r.rn = 1
            ORDER BY r.at DESC, r.rid DESC LIMIT $lim)
        SELECT a.key, a.url, a.title, a.kind, t.title, a.version, a.deleted, r.first_at, r.cnt,
               r.change, r.at, r.cwd, r.session, r.agent, r.version, s.cwd
        FROM top
        JOIN r ON r.key = top.key AND r.rn <= $refs
        JOIN artifacts AS a ON a.key = r.key
        LEFT JOIN types AS t ON t.type_url = a.type_url
        LEFT JOIN sessions AS s ON s.id = r.session
        ORDER BY top.top_at DESC, top.top_rid DESC, r.rn;
        """;

    private const string OverviewAliasesSql = "SELECT key, alias FROM aliases;";

    // Sitzungen der gelieferten Bezüge, in Stücken von höchstens SessionChunk Kennungen (Grenze der Parameter je Anweisung).
    private const int SessionChunk = 500;

    private readonly Lock _gate = new();
    private readonly SqliteConnection _connection;
    private bool _disposed;

    private ArtifactCatalogStore(string databasePath, SqliteConnection connection)
    {
        DatabasePath = databasePath;
        _connection = connection;
    }

    /// <summary>Voller Pfad der Datei.</summary>
    public string DatabasePath { get; }

    /// <summary>Legt den Ordner an und öffnet (oder erzeugt) die Datei. Eine kaputte Datei wird beiseitegelegt und neu angelegt;
    /// dann nennt <paramref name="recreatedReason"/> den Grund (ohne Pfad), sonst null (Regeln im Kopf).</summary>
    public static ArtifactCatalogStore Open(string dbPath, out string? recreatedReason) => Open(dbPath, out recreatedReason, out _);

    /// <summary>Wie <see cref="Open(string, out string?)"/>; <paramref name="upgraded"/> ist wahr, wenn dieses Öffnen eine Datei der
    /// Fassung 1 bis 3 auf die jetzige hob (der Lesestand fiel weg, das Neulesen folgt einmal). Eine neu angelegte Datei, eine
    /// neu angelegte nach Beschädigung und jedes spätere Öffnen melden falsch.</summary>
    public static ArtifactCatalogStore Open(string dbPath, out string? recreatedReason, out bool upgraded)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbPath);
        var full = Path.GetFullPath(dbPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? throw new ArgumentException("Pfad ohne Ordner.", nameof(dbPath)));
        recreatedReason = null;
        upgraded = false;
        string reason;
        try
        {
            return OpenAt(full, out upgraded);
        }
        catch (SqliteException e) when (BrokenReason(e) is { } broken)
        {
            reason = broken;
        }
        catch (IntegrityException)
        {
            reason = Damaged;
        }
        SetAside(full, DateTime.Now);
        upgraded = false;
        var store = OpenAt(full, out _);
        recreatedReason = reason;
        return store;
    }

    /// <summary>Übernimmt ein Stück in einer Transaktion; liefert die Zahl neuer Bezüge (schon bekannte zählen nicht). Wirft
    /// <see cref="SqliteException"/> (etwa SQLITE_BUSY nach 2 s) – dann ist nichts davon geschrieben.</summary>
    public int Commit(CatalogBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentException.ThrowIfNullOrWhiteSpace(batch.ProjectDir);
        IReadOnlyList<ArtifactRef> refs = batch.Refs ?? [];
        IReadOnlyList<ArtifactTypeInfo> types = batch.Types ?? [];
        IReadOnlyList<ArtifactSessionFacts> sessions = batch.Sessions ?? [];
        IReadOnlyList<(string Source, CatalogFileState State)> files = batch.Files ?? [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (refs.Count == 0 && types.Count == 0 && sessions.Count == 0 && files.Count == 0) return 0;   // keine Schreibsperre
            using var tx = _connection.BeginTransaction(deferred: false);   // BEGIN IMMEDIATE
            using var w = new Writer(_connection, tx);
            foreach (var t in types) w.Type(t);
            foreach (var s in sessions) w.Session(s, batch.ProjectDir);
            var added = 0;
            foreach (var r in refs)
                if (w.Ref(r, batch.ProjectDir)) added++;
            foreach (var (source, state) in files) w.File(source, state);
            tx.Commit();
            return added;
        }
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

    /// <summary>Alle Artefakte mit einem Bezug in <paramref name="projectDir"/>, nach dem letzten Bezug dieses Projekts absteigend,
    /// höchstens <paramref name="max"/>; je Eintrag seine Aliase (ohne den Schlüssel, ordinal sortiert). Eine Transaktion zum
    /// Lesen, damit Einträge und Aliase zum selben Stand gehören.</summary>
    public IReadOnlyList<CatalogArtifact> Project(string projectDir, int max = 5000)
    {
        if (string.IsNullOrWhiteSpace(projectDir) || max <= 0) return [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _connection.BeginTransaction(deferred: true);   // BEGIN DEFERRED: ein Lese-Schnappschuss (WAL), keine Schreibsperre
            var aliases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            using (var aliasCmd = _connection.CreateCommand())
            {
                aliasCmd.Transaction = tx;
                aliasCmd.CommandText = ProjectAliasesSql;
                Param(aliasCmd, "$project", projectDir);
                using var aliasReader = aliasCmd.ExecuteReader();
                while (aliasReader.Read())
                {
                    var key = aliasReader.GetString(0);
                    var alias = aliasReader.GetString(1);
                    if (string.Equals(key, alias, StringComparison.Ordinal)) continue;
                    if (!aliases.TryGetValue(key, out var forKey)) aliases[key] = forKey = [];
                    forKey.Add(alias);
                }
            }
            using var cmd = _connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = ProjectSql;
            Param(cmd, "$project", projectDir);
            Param(cmd, "$max", max);
            Param(cmd, "$window", ArtifactMentions.ToolChangeWindow.Ticks);
            using var reader = cmd.ExecuteReader();
            var list = new List<CatalogArtifact>();
            while (reader.Read())
            {
                var sessionTitle = Text(reader, 11) ?? Text(reader, 12) ?? Text(reader, 13);
                var key = reader.GetString(0);
                list.Add(new CatalogArtifact(
                    Key: key,
                    Url: reader.GetString(1),
                    Title: Text(reader, 2),
                    Kind: ParseKind(Text(reader, 3)),
                    TypeTitle: Text(reader, 4),
                    Version: reader.IsDBNull(5) ? null : reader.GetInt32(5),
                    Deleted: !reader.IsDBNull(6) && reader.GetInt64(6) != 0,
                    LastChange: ParseChange(Text(reader, 7)),
                    LastAt: FromTicks(reader.GetInt64(8)),
                    FirstAt: FromTicks(reader.GetInt64(9)),
                    SessionId: Text(reader, 10),
                    SessionTitle: sessionTitle,
                    SessionStarted: reader.IsDBNull(14) ? null : FromTicks(reader.GetInt64(14)),
                    Aliases: aliases.TryGetValue(key, out var found) ? Sorted(found) : []));
            }
            return list;
        }
    }

    /// <summary>Übersicht aller Artefakte aller Projekte: höchstens <paramref name="maxEntries"/>
    /// Artefakte mit dem jüngsten Bezug (absteigend, bei gleicher Zeit der zuletzt übernommene zuerst), je Artefakt die
    /// <paramref name="maxRefs"/> jüngsten Bezüge, dazu die Sitzungen dieser Bezüge. Der Arbeitsordner eines Bezugs ist sein
    /// <c>cwd</c>, sonst der der Sitzung. Einträge, Aliase und Sitzungen in einer Lese-Transaktion (ein Stand). Ein Wert ≤ 0
    /// liefert eine leere Übersicht. Läuft unter der Sperre des Verzeichnisses – nie vom UI-Thread aufrufen.</summary>
    public CatalogOverview Overview(int maxEntries = 1000, int maxRefs = 20)
    {
        if (maxEntries <= 0 || maxRefs <= 0) return new CatalogOverview([], [], false);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var tx = _connection.BeginTransaction(deferred: true);   // ein Lese-Schnappschuss (WAL), keine Schreibsperre
            var entries = new List<OverviewArtifact>();
            var wantedSessions = new HashSet<string>(StringComparer.Ordinal);
            var sessionCwds = new Dictionary<string, string?>(StringComparer.Ordinal);
            var truncated = false;
            using (var cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = OverviewSql;
                Param(cmd, "$lim", (long)maxEntries + 1);   // einer mehr verrät „abgeschnitten“
                Param(cmd, "$refs", maxRefs);
                Param(cmd, "$window", ArtifactMentions.ToolChangeWindow.Ticks);
                using var reader = cmd.ExecuteReader();
                string? currentKey = null;
                OverviewArtifact? head = null;
                var rowsOfEntry = new List<OverviewRef>();
                void Flush()
                {
                    if (head is not null) entries.Add(head with { Refs = rowsOfEntry.ToArray() });
                    rowsOfEntry = [];
                    head = null;
                }
                while (reader.Read())
                {
                    var key = reader.GetString(0);
                    if (!string.Equals(key, currentKey, StringComparison.Ordinal))
                    {
                        Flush();
                        currentKey = key;
                        var at = FromTicks(reader.GetInt64(10));
                        head = new OverviewArtifact(
                            Key: key,
                            Url: reader.GetString(1),
                            Title: Text(reader, 2),
                            Kind: ParseKind(Text(reader, 3)),
                            TypeTitle: Text(reader, 4),
                            Version: reader.IsDBNull(5) ? null : reader.GetInt32(5),
                            Deleted: !reader.IsDBNull(6) && reader.GetInt64(6) != 0,
                            FirstAt: FromTicks(reader.GetInt64(7)),
                            LastAt: at,
                            RefCount: reader.GetInt32(8),
                            Refs: [],
                            Aliases: []);
                    }
                    var session = Text(reader, 12);
                    if (entries.Count < maxEntries)   // der zusätzliche Eintrag wird nicht geliefert
                    {
                        if (session is not null)
                        {
                            wantedSessions.Add(session);
                            sessionCwds[session] = Text(reader, 15);
                        }
                        rowsOfEntry.Add(new OverviewRef(
                            At: FromTicks(reader.GetInt64(10)),
                            Change: ParseChange(Text(reader, 9)),
                            Cwd: NullIfBlank(Text(reader, 11)) ?? NullIfBlank(Text(reader, 15)),
                            SessionId: session,
                            ByAgent: !string.IsNullOrEmpty(Text(reader, 13)),
                            Version: reader.IsDBNull(14) ? null : reader.GetInt32(14)));
                    }
                }
                Flush();
            }
            if (entries.Count > maxEntries)
            {
                truncated = true;
                entries.RemoveAt(entries.Count - 1);
            }
            if (entries.Count == 0) return new CatalogOverview([], [], false);

            var aliases = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            using (var cmd = _connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = OverviewAliasesSql;
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var key = reader.GetString(0);
                    var alias = reader.GetString(1);
                    if (string.Equals(key, alias, StringComparison.Ordinal)) continue;
                    if (!aliases.TryGetValue(key, out var forKey)) aliases[key] = forKey = [];
                    forKey.Add(alias);
                }
            }
            for (var i = 0; i < entries.Count; i++)
                if (aliases.TryGetValue(entries[i].Key, out var found))
                    entries[i] = entries[i] with { Aliases = Sorted(found) };

            var sessions = new List<OverviewSession>();
            var wanted = wantedSessions.ToList();
            for (var start = 0; start < wanted.Count; start += SessionChunk)
            {
                var count = Math.Min(SessionChunk, wanted.Count - start);
                using var cmd = _connection.CreateCommand();
                cmd.Transaction = tx;
                var names = new string[count];
                for (var i = 0; i < count; i++)
                {
                    names[i] = "$s" + i.ToString(CultureInfo.InvariantCulture);
                    Param(cmd, names[i], wanted[start + i]);
                }
                cmd.CommandText = "SELECT id, custom_title, ai_title, first_prompt, cwd FROM sessions WHERE id IN (" + string.Join(",", names) + ");";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                    sessions.Add(new OverviewSession(reader.GetString(0), Text(reader, 1) ?? Text(reader, 2) ?? Text(reader, 3), NullIfBlank(Text(reader, 4))));
            }
            return new CatalogOverview(entries, sessions, truncated);
        }
    }

    /// <summary>Der Zähler <c>PRAGMA data_version</c> dieser Verbindung: ändert sich, wenn eine andere Verbindung (ein anderes
    /// Cockpit oder ein anderer Thread mit eigener Verbindung) ein Commit geschrieben hat, nie durch die eigenen. Nie vom
    /// UI-Thread aufrufen (Sperre des Verzeichnisses).</summary>
    public long DataVersion()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return Scalar(_connection, "PRAGMA data_version;") is long v ? v : 0;
        }
    }

    /// <summary>Frühere Sitzungen aus <c>sessions</c>: die des Projekts
    /// <paramref name="projectDir"/> (Claudes Projektordner, ohne Rücksicht auf Groß-/Kleinschreibung) oder mit null die aller
    /// Projekte, je mit ihrem Projektordner; nach <c>last</c> absteigend (ohne <c>last</c> zuletzt, bei gleicher Zeit die
    /// zuletzt aufgenommene zuerst), höchstens <paramref name="max"/>. Leeres Projekt oder <paramref name="max"/> ≤ 0 →
    /// leer. Läuft unter der Sperre des Verzeichnisses (eine Verbindung; ein laufendes Commit eines anderen Threads hält sie)
    /// – nie vom UI-Thread aufrufen.</summary>
    public IReadOnlyList<ArtifactCatalogSession> Sessions(string? projectDir, int max)
    {
        if ((projectDir is not null && string.IsNullOrWhiteSpace(projectDir)) || max <= 0) return [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT id, project, cwd, custom_title, ai_title, first_prompt, first, last FROM sessions " +
                              (projectDir is null ? "" : "WHERE project = $project ") +
                              "ORDER BY last DESC, rowid DESC LIMIT $max;";   // NULL ist in SQLite am kleinsten: ohne last zuletzt
            if (projectDir is not null) Param(cmd, "$project", projectDir);
            Param(cmd, "$max", max);
            using var reader = cmd.ExecuteReader();
            var list = new List<ArtifactCatalogSession>();
            while (reader.Read())
            {
                list.Add(new ArtifactCatalogSession(Text(reader, 1), new ArtifactSessionFacts(
                    SessionId: reader.GetString(0),
                    Cwd: Text(reader, 2),
                    CustomTitle: Text(reader, 3),
                    AiTitle: Text(reader, 4),
                    FirstPrompt: Text(reader, 5),
                    First: reader.IsDBNull(6) ? null : FromTicks(reader.GetInt64(6)),
                    Last: reader.IsDBNull(7) ? null : FromTicks(reader.GetInt64(7)))));
            }
            return list;
        }
    }

    private static string[] Sorted(List<string> items)
    {
        items.Sort(StringComparer.Ordinal);
        return [.. items];
    }

    /// <summary>Eintrag über Schlüssel, <c>artifact_id</c> oder eine bekannte Linkform; null, wenn unbekannt.</summary>
    public ArtifactLookup? Lookup(string keyOrAlias)
    {
        if (string.IsNullOrEmpty(keyOrAlias)) return null;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var cmd = _connection.CreateCommand();
            cmd.CommandText = "SELECT a.key, a.url, a.title, a.deleted FROM aliases AS l JOIN artifacts AS a ON a.key = l.key " +
                              "WHERE l.alias = $alias;";
            Param(cmd, "$alias", keyOrAlias);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new ArtifactLookup(reader.GetString(0), reader.GetString(1), Text(reader, 2), reader.GetInt64(3) != 0);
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

    // ------------------------------------------------------------------ Öffnen

    private static ArtifactCatalogStore OpenAt(string path, out bool upgraded)
    {
        upgraded = false;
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
            // vor jedem Schreiben prüfen (eine neue, leere Datei meldet „ok“)
            if (Scalar(connection, "PRAGMA quick_check(1);") is not string check || !string.Equals(check, "ok", StringComparison.Ordinal))
                throw new IntegrityException();
            upgraded = EnsureSchema(connection);
            return new ArtifactCatalogStore(path, connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>quick_check meldete nicht „ok“ (die Meldung selbst bleibt ungenannt).</summary>
    private sealed class IntegrityException() : Exception("Das Artefakt-Verzeichnis ist beschädigt.");   // de: Protokoll

    /// <summary>Legt das Schema an und hebt die Fassung; wahr nur, wenn eine Datei der Fassung 1 bis 3 auf die jetzige gehoben
    /// wurde (eine neue Datei trägt 0 und zählt nicht: sie hat nichts neu zu lesen).</summary>
    private static bool EnsureSchema(SqliteConnection connection)
    {
        var mode = Scalar(connection, "PRAGMA journal_mode=WAL;") as string;
        if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Das Artefakt-Verzeichnis lässt sich nicht im WAL-Modus öffnen.");   // de: Protokoll
        Execute(connection, "PRAGMA synchronous=NORMAL;");
        foreach (var sql in Schema) Execute(connection, sql);
        // Nur bei Änderung schreiben und nie senken (wie ArchiveStore): eine neuere Fassung des Cockpits hat die Datei schon weiter.
        // Ohne Hochstufen keine Schreibsperre (das ist jedes Öffnen außer dem ersten mit dieser Fassung).
        if (UserVersion(connection, null) >= SchemaVersion) return false;
        // Hochstufen in einer Transaktion mit BEGIN IMMEDIATE: Leeren und Fassung zusammen; ein anderes Cockpit, das zugleich
        // öffnet, wartet auf die Sperre und sieht danach die neue Fassung (es leert nicht noch einmal).
        using var tx = connection.BeginTransaction(deferred: false);
        var version = UserVersion(connection, tx);
        var upgraded = version is >= 1 and < SchemaVersion;
        if (version < SchemaVersion)
        {
            // Fassung 2, 3 und 4 („Fix
            // Artefakt-Namen“): nur den Lesestand vergessen, damit das Neulesen die Titel gelesener Artefakte nachträgt (2), die
            // Nennungen Claudes einträgt (3) und die Werkzeuge des Servers claude-artifacts liest (4); Einträge, Bezüge, Aliase,
            // Sitzungen und Typen bleiben (auch Live-Bezüge und solche, deren Protokoll es nicht mehr gibt). Deckt 1 bis 3:
            // einmal leeren reicht.
            if (version < 4) Execute(connection, tx, "DELETE FROM files;");
            Execute(connection, tx, $"PRAGMA user_version={SchemaVersion};");
        }
        tx.Commit();
        return upgraded;
    }

    private static long UserVersion(SqliteConnection connection, SqliteTransaction? tx)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version;";
        return cmd.ExecuteScalar() is long version ? version : 0;
    }

    /// <summary>Grund für das Neuanlegen (ohne Pfad und ohne Daten); null, wenn der Fehler die Datei nicht als kaputt ausweist.
    /// Verglichen wird der Hauptcode (die unteren 8 Bit), damit auch erweiterte Codes wie SQLITE_CORRUPT_INDEX (779) zählen.</summary>
    internal static string? BrokenReason(SqliteException e) => (e.SqliteErrorCode & 0xFF) switch
    {
        SqliteNotADatabase => "keine SQLite-Datei",   // de: Protokoll
        SqliteCorrupt => Damaged,
        _ => null,
    };

    private const string Damaged = "beschädigt";   // de: Protokoll

    /// <summary>Legt die kaputte Datei samt <c>-wal</c> und <c>-shm</c> unter <c>‹datei›.kaputt-‹zeit›</c> beiseite (ein
    /// unbrauchbares WAL löscht SQLite meist schon beim gescheiterten Öffnen; bleibt eins stehen, geht es mit).</summary>
    internal static void SetAside(string path, DateTime now) => SqliteFileAside.Move(path, now, ".kaputt-");

    // ------------------------------------------------------------------ Schreiben

    /// <summary>Schreibt die Teile eines Stücks in der Transaktion; Befehle je Text einmal angelegt und wiederverwendet.</summary>
    private sealed class Writer(SqliteConnection connection, SqliteTransaction tx) : IDisposable
    {
        private readonly Dictionary<string, SqliteCommand> _commands = new(StringComparer.Ordinal);

        public void Dispose()
        {
            foreach (var cmd in _commands.Values) cmd.Dispose();
        }

        public void Type(ArtifactTypeInfo? t)
        {
            if (t is null || Blank(t.TypeUrl) || Blank(t.Title)) return;
            var cmd = Cmd("INSERT INTO types(type_url, title) VALUES($url, $title) ON CONFLICT(type_url) DO UPDATE SET title = excluded.title;");
            Param(cmd, "$url", t.TypeUrl);
            Param(cmd, "$title", t.Title);
            cmd.ExecuteNonQuery();
        }

        public void Session(ArtifactSessionFacts? s, string project)
        {
            if (s is null || Blank(s.SessionId)) return;
            var cmd = Cmd("""
                INSERT INTO sessions(id, project, cwd, custom_title, ai_title, first_prompt, first, last)
                VALUES($id, $project, $cwd, $custom, $ai, $prompt, $first, $last)
                ON CONFLICT(id) DO UPDATE SET
                  project = coalesce(sessions.project, excluded.project),
                  cwd = coalesce(sessions.cwd, excluded.cwd),
                  custom_title = coalesce(excluded.custom_title, sessions.custom_title),
                  ai_title = coalesce(excluded.ai_title, sessions.ai_title),
                  first_prompt = coalesce(sessions.first_prompt, excluded.first_prompt),
                  first = CASE WHEN sessions.first IS NULL OR excluded.first < sessions.first
                               THEN coalesce(excluded.first, sessions.first) ELSE sessions.first END,
                  last = CASE WHEN sessions.last IS NULL OR excluded.last > sessions.last
                              THEN coalesce(excluded.last, sessions.last) ELSE sessions.last END;
                """);
            Param(cmd, "$id", s.SessionId);
            Param(cmd, "$project", project);
            Param(cmd, "$cwd", NullIfBlank(s.Cwd));
            Param(cmd, "$custom", NullIfBlank(s.CustomTitle));
            Param(cmd, "$ai", NullIfBlank(s.AiTitle));
            Param(cmd, "$prompt", ArchiveCatalog.PromptTitle(s.FirstPrompt));   // ungekürzt geliefert
            Param(cmd, "$first", s.First?.UtcTicks);
            Param(cmd, "$last", s.Last?.UtcTicks);
            cmd.ExecuteNonQuery();
        }

        public void File(string? source, CatalogFileState? state)
        {
            if (Blank(source) || state is null) return;
            var head = state.Head ?? [];
            if (head.Length > MaxHeadBytes) head = head[..MaxHeadBytes];
            var cmd = Cmd("""
                INSERT INTO files(source, length, mtime, offset, head) VALUES($source, $length, $mtime, $offset, $head)
                ON CONFLICT(source) DO UPDATE SET length = excluded.length, mtime = excluded.mtime, offset = excluded.offset,
                  head = excluded.head;
                """);
            Param(cmd, "$source", source);
            Param(cmd, "$length", state.Length);
            Param(cmd, "$mtime", state.MTimeTicks);
            Param(cmd, "$offset", state.Offset);
            Param(cmd, "$head", head);
            cmd.ExecuteNonQuery();
        }

        /// <summary>Übernimmt einen Bezug; false, wenn er schon bekannt oder unbrauchbar ist. Ein bekannter Bezug trägt nur
        /// einen Titel nach (<see cref="KnownTitle"/>).</summary>
        public bool Ref(ArtifactRef? r, string project)
        {
            var call = r?.Call;
            if (r is null || call is null || Blank(call.Key) || Blank(call.Url)) return false;
            var id = string.IsNullOrEmpty(call.ToolUseId) ? FallbackId(r) : call.ToolUseId;

            var known = Cmd("SELECT key, at FROM refs WHERE id = $id;");
            Param(known, "$id", id);
            string? knownKey = null;
            long knownAt = 0;
            using (var reader = known.ExecuteReader())
            {
                if (reader.Read())
                {
                    knownKey = reader.GetString(0);
                    knownAt = reader.GetInt64(1);
                }
            }
            if (knownKey is not null)
            {
                KnownTitle(knownKey, knownAt, call.Title, call.Change);
                return false;
            }

            var key = Resolve(call);
            var at = r.At.UtcTicks;
            var insert = Cmd("INSERT INTO refs(id, key, project, cwd, session, agent, change, at, version) " +
                             "VALUES($id, $key, $project, $cwd, $session, $agent, $change, $at, $version);");
            Param(insert, "$id", id);
            Param(insert, "$key", key);
            Param(insert, "$project", project);
            Param(insert, "$cwd", NullIfBlank(r.Cwd));
            Param(insert, "$session", NullIfBlank(r.SessionId));
            Param(insert, "$agent", NullIfBlank(r.AgentId));
            Param(insert, "$change", Name(call.Change));
            Param(insert, "$at", at);
            Param(insert, "$version", call.Version);
            insert.ExecuteNonQuery();

            foreach (var alias in new[] { key, call.Key, call.AliasKey, call.Url })
            {
                if (Blank(alias)) continue;
                var add = Cmd("INSERT OR IGNORE INTO aliases(alias, key) VALUES($alias, $key);");
                Param(add, "$alias", alias);
                Param(add, "$key", key);
                add.ExecuteNonQuery();
            }

            var row = Load(key) ?? new ArtifactRow { Key = key, Url = call.Url };
            row.Apply(call, at);
            Save(row);
            return true;
        }

        /// <summary>Ein schon bekannter Bezug: Trägt er einen Titel, setzt er ihn am
        /// Eintrag seiner gespeicherten Zeile (<paramref name="key"/> aus refs, nicht neu aufgelöst – nach einem Zusammenlegen
        /// der Überlebende) mit deren Zeit <paramref name="at"/> nach title_at; sonst nichts: keine Zeile, keine Aliase, keine
        /// anderen Felder. Ohne Eintrag (sollte es nicht geben) bleibt alles, wie es ist. Der Titel einer Nennung
        /// (<paramref name="change"/> = genannt, Linktext) ist schwach (<see cref="ArtifactRow.ApplyWeakTitle"/>).</summary>
        private void KnownTitle(string key, long at, string? title, ArtifactChange change)
        {
            if (Blank(title) || Load(key) is not { } row) return;
            var changed = change == ArtifactChange.Mentioned ? row.ApplyWeakTitle(title, at) : row.ApplyTitle(title, at);
            if (changed) Save(row);
        }

        /// <summary>Schlüssel des Eintrags für einen neuen Bezug; legt Einträge zusammen, die er verbindet:
        /// Es überlebt der älteste Eintrag mit artifact_id bzw. UUID als Schlüssel, sonst der Key des Bezugs, wenn er kein Link
        /// ist, sonst der älteste Eintrag; ohne bekannten Alias der Key des Bezugs.</summary>
        private string Resolve(ArtifactCall call)
        {
            var cmd = Cmd("SELECT alias, key FROM aliases WHERE alias IN ($k, $a, $u);");
            Param(cmd, "$k", call.Key);
            Param(cmd, "$a", NullIfBlank(call.AliasKey));
            Param(cmd, "$u", call.Url);
            var found = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var reader = cmd.ExecuteReader())
                while (reader.Read()) found[reader.GetString(0)] = reader.GetString(1);
            var existing = new List<string>(3);
            foreach (var candidate in new[] { call.Key, call.AliasKey, call.Url })
                if (candidate is not null && found.TryGetValue(candidate, out var key) && !existing.Contains(key)) existing.Add(key);
            if (existing.Count == 0) return call.Key;
            // häufigster Fall: ein Eintrag, und er behält seinen Schlüssel
            if (existing.Count == 1 && (!IsLink(existing[0]) || IsLink(call.Key))) return existing[0];

            var byAge = existing.OrderBy(Age).ToList();
            var survivor = byAge.FirstOrDefault(k => !IsLink(k)) ?? (IsLink(call.Key) ? byAge[0] : call.Key);
            foreach (var loser in byAge)
                if (loser != survivor) Merge(loser, survivor);
            return survivor;
        }

        /// <summary>Alter eines Eintrags im Verzeichnis (rowid; Zusammenlegen behält die Zeile des Überlebenden).</summary>
        private long Age(string key)
        {
            var cmd = Cmd("SELECT rowid FROM artifacts WHERE key = $key;");
            Param(cmd, "$key", key);
            return cmd.ExecuteScalar() is long rowid ? rowid : long.MaxValue;
        }

        /// <summary>Legt <paramref name="loser"/> auf <paramref name="survivor"/>: Felder je *_at, Bezüge aller Projekte und
        /// Aliase gehen über, die Zeile des Verlierers fällt weg. Fehlt der Überlebende noch (neue artifact_id bzw. UUID), wird die
        /// Zeile des Verlierers umbenannt und behält ihr Alter.</summary>
        private void Merge(string loser, string survivor)
        {
            var into = Load(survivor);
            if (into is null)
            {
                Run("UPDATE artifacts SET key = $to WHERE key = $from;", loser, survivor);
            }
            else
            {
                if (Load(loser) is { } from)
                {
                    into.Absorb(from);
                    Save(into);
                }
                var delete = Cmd("DELETE FROM artifacts WHERE key = $from;");
                Param(delete, "$from", loser);
                delete.ExecuteNonQuery();
            }
            Run("UPDATE refs SET key = $to WHERE key = $from;", loser, survivor);
            Run("UPDATE aliases SET key = $to WHERE key = $from;", loser, survivor);
        }

        private void Run(string sql, string from, string to)
        {
            var cmd = Cmd(sql);
            Param(cmd, "$from", from);
            Param(cmd, "$to", to);
            cmd.ExecuteNonQuery();
        }

        private ArtifactRow? Load(string key)
        {
            var cmd = Cmd("SELECT url, url_at, title, title_at, kind, kind_at, type_url, type_at, version, version_at, deleted, state_at " +
                          "FROM artifacts WHERE key = $key;");
            Param(cmd, "$key", key);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new ArtifactRow
            {
                Key = key,
                Url = reader.GetString(0),
                UrlAt = Long(reader, 1),
                Title = Text(reader, 2),
                TitleAt = Long(reader, 3),
                Kind = ParseKind(Text(reader, 4)),
                KindAt = Long(reader, 5),
                TypeUrl = Text(reader, 6),
                TypeAt = Long(reader, 7),
                Version = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                VersionAt = Long(reader, 9),
                Deleted = !reader.IsDBNull(10) && reader.GetInt64(10) != 0,
                StateAt = Long(reader, 11),
            };
        }

        private void Save(ArtifactRow row)
        {
            var cmd = Cmd("""
                INSERT INTO artifacts(key, url, url_at, title, title_at, kind, kind_at, type_url, type_at, version, version_at, deleted, state_at)
                VALUES($key, $url, $url_at, $title, $title_at, $kind, $kind_at, $type_url, $type_at, $version, $version_at, $deleted, $state_at)
                ON CONFLICT(key) DO UPDATE SET url = excluded.url, url_at = excluded.url_at, title = excluded.title,
                  title_at = excluded.title_at, kind = excluded.kind, kind_at = excluded.kind_at, type_url = excluded.type_url,
                  type_at = excluded.type_at, version = excluded.version, version_at = excluded.version_at,
                  deleted = excluded.deleted, state_at = excluded.state_at;
                """);
            Param(cmd, "$key", row.Key);
            Param(cmd, "$url", row.Url);
            Param(cmd, "$url_at", row.UrlAt);
            Param(cmd, "$title", row.Title);
            Param(cmd, "$title_at", row.TitleAt);
            Param(cmd, "$kind", row.Kind is { } k ? Name(k) : null);
            Param(cmd, "$kind_at", row.KindAt);
            Param(cmd, "$type_url", row.TypeUrl);
            Param(cmd, "$type_at", row.TypeAt);
            Param(cmd, "$version", row.Version);
            Param(cmd, "$version_at", row.VersionAt);
            Param(cmd, "$deleted", row.Deleted ? 1 : 0);
            Param(cmd, "$state_at", row.StateAt);
            cmd.ExecuteNonQuery();
        }

        private SqliteCommand Cmd(string sql)
        {
            if (!_commands.TryGetValue(sql, out var cmd))
            {
                cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                _commands[sql] = cmd;
            }
            cmd.Parameters.Clear();
            return cmd;
        }
    }

    /// <summary>Stand eines Artefakts: jeder Wert mit der Zeit des Bezugs, der ihn lieferte (Regeln im Kopf).</summary>
    private sealed class ArtifactRow
    {
        public required string Key;
        public required string Url;
        public long? UrlAt;
        public string? Title;
        public long? TitleAt;
        public ArtifactKind? Kind;
        public long? KindAt;
        public string? TypeUrl;
        public long? TypeAt;
        public int? Version;
        public long? VersionAt;
        public bool Deleted;
        public long? StateAt;

        public void Apply(ArtifactCall call, long at)
        {
            if (Newer(at, UrlAt))
            {
                Url = call.Url;
                UrlAt = at;
            }
            // Titel aus dem Linktext einer Nennung nur schwach; alles Übrige wie bei verlinkt (nennt nichts davon)
            if (call.Change == ArtifactChange.Mentioned) ApplyWeakTitle(call.Title, at);
            else ApplyTitle(call.Title, at);
            if (call.Kind is { } kind && Newer(at, KindAt))
            {
                Kind = kind;
                KindAt = at;
            }
            if (!Blank(call.TypeUrl) && Newer(at, TypeAt))
            {
                TypeUrl = call.TypeUrl;
                TypeAt = at;
            }
            if (call.Version is { } version && Newer(at, VersionAt))
            {
                Version = version;
                VersionAt = at;
            }
            // gelöscht nach dem jüngsten Bezug aus erstellt, geändert, gelöscht
            if (call.Change is ArtifactChange.Created or ArtifactChange.Updated or ArtifactChange.Deleted && Newer(at, StateAt))
            {
                Deleted = call.Change == ArtifactChange.Deleted;
                StateAt = at;
            }
        }

        /// <summary>Titel nach title_at (ein leerer löscht keinen, bei gleicher Zeit gilt der zuletzt übernommene); true, wenn
        /// sich Titel oder title_at geändert haben.</summary>
        public bool ApplyTitle(string? title, long at)
        {
            // ein schwacher Titel (title_at < 0) ist immer älter: jeder Titel eines anderen Bezugs ersetzt ihn
            if (Blank(title) || !Newer(at, TitleAt)) return false;
            if (string.Equals(Title, title, StringComparison.Ordinal) && TitleAt == at) return false;
            Title = title;
            TitleAt = at;
            return true;
        }

        /// <summary>Schwacher Titel aus dem Linktext einer Nennung: setzt ihn nur, wenn der
        /// Eintrag keinen Titel hat oder einen schwachen, der nicht jünger ist als <paramref name="at"/>; gespeichert mit
        /// title_at = <see cref="WeakAt"/>(at) &lt; 0, so ersetzt jeder Titel eines anderen Bezugs (title_at ≥ 0) ihn über
        /// <see cref="ApplyTitle"/>, auch ein älterer. true, wenn sich Titel oder title_at geändert haben.</summary>
        public bool ApplyWeakTitle(string? title, long at)
        {
            if (Blank(title)) return false;
            if (!Blank(Title) && !(TitleAt is { } since && IsWeak(since) && at >= WeakTime(since))) return false;
            var weakAt = WeakAt(at);
            if (string.Equals(Title, title, StringComparison.Ordinal) && TitleAt == weakAt) return false;
            Title = title;
            TitleAt = weakAt;
            return true;
        }

        /// <summary>Übernimmt beim Zusammenlegen je Feld den Wert des anderen Eintrags, wenn er jünger ist; bei
        /// gleicher Zeit behält dieser (der Überlebende) seinen Wert.</summary>
        public void Absorb(ArtifactRow other)
        {
            if (Later(other.UrlAt, UrlAt))
            {
                Url = other.Url;
                UrlAt = other.UrlAt;
            }
            if (other.Title is not null && TitleLater(other.TitleAt, TitleAt))
            {
                Title = other.Title;
                TitleAt = other.TitleAt;
            }
            if (other.Kind is not null && Later(other.KindAt, KindAt))
            {
                Kind = other.Kind;
                KindAt = other.KindAt;
            }
            if (other.TypeUrl is not null && Later(other.TypeAt, TypeAt))
            {
                TypeUrl = other.TypeUrl;
                TypeAt = other.TypeAt;
            }
            if (other.Version is not null && Later(other.VersionAt, VersionAt))
            {
                Version = other.Version;
                VersionAt = other.VersionAt;
            }
            if (Later(other.StateAt, StateAt))
            {
                Deleted = other.Deleted;
                StateAt = other.StateAt;
            }
        }

        // bei gleicher Zeit gilt der später übernommene Bezug (wie im Tracker)
        private static bool Newer(long at, long? since) => since is null || at >= since.Value;

        // strikt jünger (Zusammenlegen); ein Wert ohne Zeit zählt nie
        private static bool Later(long? at, long? than) => at is not null && (than is null || at.Value > than.Value);

        // Titel beim Zusammenlegen: ein echter (title_at ≥ 0) schlägt jeden schwachen; unter gleichartigen der strikt jüngere
        private static bool TitleLater(long? at, long? than)
        {
            if (at is null) return false;
            if (than is null) return true;
            var weak = IsWeak(at.Value);
            if (weak != IsWeak(than.Value)) return !weak;
            return weak ? WeakTime(at.Value) > WeakTime(than.Value) : at.Value > than.Value;
        }

        // Schwacher Titel: title_at = −1 − Zeit der Nennung (immer < 0, da UTC-Ticks ≥ 0; ein jüngerer liegt tiefer)
        private static long WeakAt(long at) => -1 - at;

        private static long WeakTime(long titleAt) => -1 - titleAt;

        private static bool IsWeak(long titleAt) => titleAt < 0;
    }

    // ------------------------------------------------------------------ Hilfen

    /// <summary>Feste Kennung eines Bezugs ohne tool_use_id: „noid:“ + 16 Hex-Zeichen aus Schlüssel, Art, Zeit, Sitzung, Agent.</summary>
    private static string FallbackId(ArtifactRef r)
    {
        var text = string.Join('\0', r.Call.Key, Name(r.Call.Change), r.At.UtcTicks.ToString(CultureInfo.InvariantCulture),
            r.SessionId ?? "", r.AgentId ?? "");
        return "noid:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 8));
    }

    /// <summary>Ein Schlüssel ist ein Link (kein artifact_id, keine UUID): ArtifactCalls.Keys nimmt den Link nur ohne beides.</summary>
    private static bool IsLink(string key) => key.StartsWith("https://", StringComparison.Ordinal);

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static ArtifactKind? ParseKind(string? s) => Enum.TryParse<ArtifactKind>(s, ignoreCase: true, out var k) ? k : null;

    // Unbekannt (etwa aus einer neueren Fassung des Cockpits): „geändert“
    private static ArtifactChange ParseChange(string? s) =>
        Enum.TryParse<ArtifactChange>(s, ignoreCase: true, out var c) ? c : ArtifactChange.Updated;

    private static DateTimeOffset FromTicks(long ticks) => new(Math.Clamp(ticks, 0, DateTime.MaxValue.Ticks), TimeSpan.Zero);

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);

    private static string? NullIfBlank(string? s) => Blank(s) ? null : s;

    private static string? Text(SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i);

    private static long? Long(SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetInt64(i);

    private static void Param(SqliteCommand cmd, string name, object? value) => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void Execute(SqliteConnection connection, string sql) => Execute(connection, null, sql);

    private static void Execute(SqliteConnection connection, SqliteTransaction? tx, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
