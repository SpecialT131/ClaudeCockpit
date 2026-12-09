// ArchiveIndex.cs – FTS5-Index eines Ablageorts: Nachführen, Neuaufbau, Suche, Sitzungsliste, Strang mit Fundstellen
// Zweck: Je Ablageort eine Datenbank (ArchiveStore, Tabellen in EnsureSchema). Index-Einheit ist eine Protokollzeile
//        bzw. eine Datei aus tool-results\: eine Zeile in ev (Agent, Datei, Zeile, Versatz, Länge, Arten, Zeit,
//        Standard-Anhang) und ihr Text IndexText(Parts) in fts (rowid = ev.id). Der Text liegt nur in den Rohkopien
//        (content=''); Fundstellen sucht Find in denselben Teilen der zurückgelesenen Zeile.
// Stand: 2026-11-20
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Filter der Suche und der Sitzungsliste; null = alle.</summary>
/// <param name="Project">Projekt wie <see cref="AgentHit.Project"/> (Arbeitsordner der Sitzung).</param>
/// <param name="ProjectDir">Claudes Projektordner (erstes Glied des Stamms <c>‹projekt›\‹sitzung›</c>, Groß/klein egal
/// wie LIKE) – so filtert das Archivfenster.</param>
public sealed record ArchiveFilter(string? Project, DateOnly? From, DateOnly? To, string? ProjectDir = null);

/// <summary>Ein Projekt im Index (Liste „Projekt: …“ des Archivfensters): Claudes Projektordner, Arbeitsordner der
/// Sitzungen (<see cref="AgentHit.Project"/>) und die jüngste Sitzung dazu.</summary>
public sealed record ArchiveProjectEntry(string Dir, string Project, DateTimeOffset? Last);

/// <summary>Arten der Treffer einer Zeile; mehrere Ereignisse einer Zeile ergeben mehrere Arten.</summary>
[Flags]
public enum ArchiveHitKinds { None = 0, Changed = 1, Read = 2, Message = 4, Text = 8, Error = 16, Tool = 32, Attachment = 64 }

/// <summary>Eine Zeile der Trefferliste.</summary>
/// <param name="Events">Passende Zeilen im gelesenen Bereich.</param>
/// <param name="Newest">Zeit der jüngsten passenden Zeile.</param>
/// <param name="Snippet">Ausschnitt um ein Vorkommen (aus der kürzesten passenden Zeile), sonst null.</param>
/// <param name="WorkflowName">Name des Workflows eines Workflow-Agenten, sonst null.</param>
public sealed record AgentHit(string AgentKey, int Events, ArchiveHitKinds Kinds, DateTimeOffset? Newest, string Name,
    string? Description, string Project, string? Snippet, bool OlderVersion, string? WorkflowName = null);

/// <summary>Eine Seite der Trefferliste; <see cref="Next"/> null = keine weiteren Treffer.</summary>
public sealed record SearchPage(IReadOnlyList<AgentHit> Hits, int StandardOnlyAgents, IReadOnlyList<AgentHit> StandardOnly, string? Next);

/// <summary>Eine Sitzung der Liste ohne Suchbegriff; <see cref="Agents"/> ohne Hauptsitzung und Fassungen.</summary>
/// <param name="ProjectDir">Claudes Projektordner aus <c>stem</c>; null ohne stem.</param>
public sealed record SessionRow(string SessionId, string Project, DateTimeOffset? Started, DateTimeOffset? Last, string? Title, int Agents,
    string? ProjectDir = null);

public sealed record SessionPage(IReadOnlyList<SessionRow> Rows, string? Next);

/// <summary>Ein geöffneter Agent: Kopf, Familie, Strang, Dateien und die Fundstellen der Suche in Zeitfolge.</summary>
/// <param name="Project">Arbeitsordner der Sitzung (CatalogSession.Cwd), sonst null.</param>
/// <param name="Branch">Letzter gitBranch in den Zeilen des Protokolls dieses Agenten, sonst der der Hauptsitzung
/// (CatalogSession.GitBranch), sonst null.</param>
/// <param name="Runs">Workflow-Lauf je Eintrag „▶ Workflow“.</param>
public sealed record AgentView(CatalogAgent Agent, IReadOnlyList<CatalogAgent> Path, IReadOnlyList<CatalogAgent> Children,
    IReadOnlyList<StrandItem> Items, IReadOnlyList<StrandFile> Files, IReadOnlyList<Occurrence> Occurrences,
    string? Project = null, string? Branch = null, IReadOnlyDictionary<int, ArchiveWorkflowRun>? Runs = null);

/// <summary>Ergebnis eines Nachführens: gelesene Dateien, neue Einheiten im Index, Dauer.</summary>
public sealed record IndexReport(int Files, int Events, TimeSpan Duration);

/// <summary>Ein Teil eines Eintrags mit Herkunft.</summary>
/// <param name="FromResult">Aus einem Werkzeugergebnis bzw. einer ausgelagerten Ausgabe (Feld output zuerst).</param>
public sealed record ArchivePartText(string Text, bool FromResult);

public sealed partial class ArchiveIndex(ArchiveStore store, IArchiveSource source) : IDisposable
{
    /// <summary><see cref="ArchiveProgress.Phase"/> des Index (Done/Total = Sitzungen).</summary>
    public const string IndexPhase = "index";

    /// <summary>Längere Zeilen bekommen keinen Ausschnitt in der Trefferliste.</summary>
    internal const int MaxSnippetLineBytes = 1024 * 1024;

    /// <summary>Höchstens so viele Agenten je Aufruf von Snippets.</summary>
    public const int MaxSnippetAgents = 200;

    /// <summary>Neuaufbau: höchstens so viele Sitzungen bzw. gelesene Bytes je Transaktion.</summary>
    private const int RebuildBatchSessions = 32;

    private const long RebuildBatchBytes = 64L * 1024 * 1024;

    private const string ToolResultsFolder = "tool-results";
    private const string JournalName = "journal.jsonl";

    private readonly ArchiveStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly IArchiveSource _source = source ?? throw new ArgumentNullException(nameof(source));
    private readonly Lock _write = new();
    private readonly Lock _read = new();
    private SqliteConnection? _reader;
    private Strand? _strand;

    /// <summary>Erzeugungsnummer der Daten: jedes Schreiben zählt sie davor und danach hoch; ein zwischengespeicherter
    /// Strang gilt nur mit derselben Nummer.</summary>
    private long _generation;
    private bool _disposed;

    /// <summary>Freier Platz am Temp-Ordner (für VACUUM in <see cref="RemoveSessions"/>), null = unbekannt; in Tests ersetzt.</summary>
    internal Func<string, long?> TempFreeBytes { get; set; } = ArchiveSpace.FreeBytesOf;

    /// <summary>Zeilen je Block der Suche; in Tests kleiner.</summary>
    internal int BlockSize { get; set; } = 5000;

    /// <summary>Nur Tests: vor (false) und nach (true) jeder Anweisung, die einen Text in fts schreibt, mit seiner Länge.</summary>
    internal Action<int, bool>? TextInsertHook { get; set; }

    /// <summary>Anteil der übernommenen Protokolle und Ausgaben (Tabelle files), den der Index gelesen hat; 1 ohne
    /// Einträge in files. Ein gepacktes Archiv trägt seine Zip-Einträge beim ersten Öffnen in files ein (PackedArchive):
    /// unter 1 = Index fehlt oder ist unvollständig, Rebuild nötig.</summary>
    public double Completeness
    {
        get
        {
            lock (_read)
            {
                using var cmd = Reader().CreateCommand();
                cmd.CommandText = """
                    SELECT coalesce(sum(f.size), 0), coalesce(sum(min(coalesce(i.seen, 0), f.size)), 0)
                    FROM files f LEFT JOIN indexed i ON i.file = f.rel
                    WHERE f.rel LIKE '%.jsonl' OR f.rel LIKE '%\tool-results\%';
                    """;
                using var r = cmd.ExecuteReader();
                if (!r.Read()) return 1;
                var total = r.GetInt64(0);
                return total <= 0 ? 1 : Math.Min(1, (double)r.GetInt64(1) / total);
            }
        }
    }

    // ── Schreiben ───────────────────────────────────────────────────────────────────────────────────────────
    // Vorbedingung aller Schreibwege: Der Aufrufer hält archive.lock des Ablageorts (ArchiveLock) –
    // genau ein Schreiber je Datenbank; ArchiveIndex sperrt nur innerhalb dieses Objekts (_write).

    /// <summary>Führt den Index für die geänderten Dateien nach (<see cref="SyncReport.Changed"/> eines Orts; Pfade
    /// relativ zur Quelle; ein Pfad genügt, die ganze Sitzung wird geprüft). Lesefehler der Rohkopien lassen die Datei
    /// aus. Wirft <see cref="OperationCanceledException"/> und <see cref="SqliteException"/> bei Fehlern der Datenbank (voll, gesperrt,
    /// E/A); fertige Sitzungen bleiben. Vorbedingung: archive.lock.</summary>
    public IndexReport Update(IReadOnlyList<string> changedRel, CancellationToken ct, IProgress<ArchiveProgress>? p = null)
    {
        ArgumentNullException.ThrowIfNull(changedRel);
        var watch = Stopwatch.StartNew();
        lock (_write)
        {
            Interlocked.Increment(ref _generation);
            try
            {
                var bySession = BySession(changedRel);
                var counts = new Counts();
                var order = InTimeOrder(bySession.Keys);
                for (var i = 0; i < order.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var db = _store.Connection;
                    // Abbruch auch mitten in der Sitzung (je Zeile, laufende Anweisung über sqlite3_interrupt);
                    // die Transaktion rollt ganz zurück, die Sitzung bleibt offen (Unindexed).
                    Interruptible(db, ct, () =>
                    {
                        using var tx = db.BeginTransaction();
                        using var w = new Writer(db, tx, TextInsertHook);
                        IndexSession(order[i], bySession[order[i]], counts, () => p?.Report(new ArchiveProgress(IndexPhase, i, order.Count)), w, ct);
                        tx.Commit();
                        return 0;
                    });
                    p?.Report(new ArchiveProgress(IndexPhase, i + 1, order.Count));
                }
                return new IndexReport(counts.Files, counts.Events, watch.Elapsed);
            }
            finally
            {
                Interlocked.Increment(ref _generation);
            }
        }
    }

    /// <summary>Übernommene Protokolle und Ausgaben (Tabelle files, wie <see cref="Completeness"/>), die der Index noch
    /// nicht ganz gelesen hat, sortiert – etwa nach einem Abbruch zwischen Übernahme und Nachführen oder wenn ein anderes
    /// Cockpit kopiert hat. Auf dem Thread des Schreibers aufrufen.</summary>
    /// <param name="fullScan">true: frühere Fassungen im ganzen <c>sessions\</c> suchen (einmal je Öffnen eines Orts);
    /// false: nur neben Dateien, für die files Fassungen zählt.</param>
    public IReadOnlyList<string> Unindexed(bool fullScan = true)
    {
        lock (_write)
        {
            // Länger als gelesen (Zuwachs) oder kürzer als gelesen (neu geschrieben; Update liest sie dann ganz neu).
            var list = new List<string>();
            using (var cmd = _store.Connection.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT f.rel FROM files f LEFT JOIN indexed i ON i.file = f.rel
                    WHERE (f.rel LIKE '%.jsonl' OR f.rel LIKE '%\tool-results\%')
                      AND (coalesce(i.seen, 0) < f.size OR coalesce(i.bytes, 0) > f.size)
                    ORDER BY f.rel;
                    """;
                using var r = cmd.ExecuteReader();
                while (r.Read()) list.Add(r.GetString(0));
            }
            // Frühere Fassungen stehen nicht in files: eine ohne indexed-Zeile heißt, die Datei daneben wurde ersetzt, und
            // ihr Name in den Pfaden lässt Update sie ganz neu lesen.
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = _store.Connection.CreateCommand())
            {
                cmd.CommandText = $"SELECT file FROM indexed WHERE file LIKE '%{ArchiveSync.VersionMarker}%';";
                using var r = cmd.ExecuteReader();
                while (r.Read()) seen.Add(r.GetString(0));
            }
            IEnumerable<string> candidates;
            if (fullScan) candidates = _source.Files(string.Empty);
            else
            {
                var withVersions = new List<string>();
                using (var cmd = _store.Connection.CreateCommand())
                {
                    cmd.CommandText = "SELECT rel FROM files WHERE versions > 0 AND rel LIKE '%.jsonl';";
                    using var r = cmd.ExecuteReader();
                    while (r.Read()) withVersions.Add(r.GetString(0));
                }
                // Fassungen heißen <name>.fassung-<zeit>.jsonl neben <name>.jsonl: nur dieser Ordner wird gelesen.
                candidates = withVersions.SelectMany(rel => _source.Files(rel[..^".jsonl".Length] + ArchiveSync.VersionMarker)).ToList();
            }
            foreach (var rel in candidates)
                if (IsVersionLog(rel) && !seen.Contains(rel)) list.Add(rel);
            return list.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Teilt geänderte Pfade wie <see cref="Update"/> je Sitzung (ohne <c>.cockpit-part</c> und Pfade ohne
    /// Projektordner), in der Reihenfolge, in der Update sie liest (Änderungszeit der Hauptdatei); innerhalb einer Sitzung
    /// sortiert. Für einen Aufrufer, der zwischen den Sitzungen anderes erledigen will: je Eintrag
    /// ein Aufruf von Update. Auf dem Thread des Schreibers aufrufen.</summary>
    public IReadOnlyList<IReadOnlyList<string>> SessionsInOrder(IReadOnlyList<string> changedRel)
    {
        ArgumentNullException.ThrowIfNull(changedRel);
        lock (_write)
        {
            var bySession = BySession(changedRel);
            return InTimeOrder(bySession.Keys)
                .Select(stem => (IReadOnlyList<string>)bySession[stem].Order(StringComparer.OrdinalIgnoreCase).ToList())
                .ToList();
        }
    }

    private static bool IsVersionLog(string rel) =>
        rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
        && rel.IndexOf(ArchiveSync.VersionMarker, rel.LastIndexOf('\\') + 1, StringComparison.OrdinalIgnoreCase) > 0;

    private static Dictionary<string, HashSet<string>> BySession(IReadOnlyList<string> changedRel)
    {
        var bySession = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in changedRel)
        {
            var rel = raw.Replace('/', '\\');
            if (rel.EndsWith(ArchiveSync.PartSuffix, StringComparison.OrdinalIgnoreCase) || StemOf(rel) is not { } stem) continue;
            if (!bySession.TryGetValue(stem, out var set)) bySession[stem] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            set.Add(rel);
        }
        return bySession;
    }

    /// <summary>Löscht den Index und baut ihn aus allen Rohkopien der Quelle neu auf,
    /// am Ende <c>optimize</c>. Ausnahmen wie <see cref="Update"/>; nach einem Abbruch bleibt ein Teil (Vollständigkeit
    /// &lt; 1). Cursor der Suche gelten danach nicht mehr. Vorbedingung: archive.lock.</summary>
    public void Rebuild(CancellationToken ct, IProgress<ArchiveProgress>? p = null)
    {
        lock (_write)
        {
            Interlocked.Increment(ref _generation);
            try
            {
                // auch hier bricht der Abbruch eine laufende Anweisung ab (laufender Stapel bzw. optimize rollt zurück).
                Interruptible(_store.Connection, ct, () => RebuildCore(ct, p));
            }
            finally
            {
                Interlocked.Increment(ref _generation);
            }
        }
    }

    // Rumpf von Rebuild unter _write und Interruptible.
    private int RebuildCore(CancellationToken ct, IProgress<ArchiveProgress>? p)
    {
        var db = _store.Connection;
        using (var tx = db.BeginTransaction())
        {
            foreach (var sql in new[] { "DELETE FROM ev;", "DROP TABLE IF EXISTS fts;", $"CREATE VIRTUAL TABLE fts USING {ArchiveStore.FtsDefinition};",
                         "DELETE FROM indexed;", "DELETE FROM outputs;", "DELETE FROM agents;", "DELETE FROM sessions;" })
                Exec(db, tx, sql);
            tx.Commit();
        }
        // Liegen gebliebene Rohkopien gepackter Sitzungen bleiben draußen.
        var packed = ArchivePacker.PackedStems(db);
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in _source.Files(string.Empty))
            if (StemOf(rel) is { } stem && !packed.Contains(stem)) stems.Add(stem);
        var order = InTimeOrder(stems);
        var counts = new Counts();
        // Mehrere Sitzungen je Transaktion; ein Abbruch verwirft nur den laufenden Stapel.
        SqliteTransaction? batchTx = null;
        Writer? batchWriter = null;
        try
        {
            var batch = 0;
            var batchBytes = 0L;
            for (var i = 0; i < order.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (batchTx is null)
                {
                    batchTx = db.BeginTransaction();
                    batchWriter = new Writer(db, batchTx, TextInsertHook);
                    batch = 0;
                    batchBytes = counts.Bytes;
                }
                IndexSession(order[i], null, counts, () => p?.Report(new ArchiveProgress(IndexPhase, i, order.Count)), batchWriter!, ct);
                if (++batch >= RebuildBatchSessions || counts.Bytes - batchBytes >= RebuildBatchBytes || i == order.Count - 1)
                {
                    batchWriter!.Dispose();
                    batchWriter = null;
                    batchTx.Commit();
                    batchTx.Dispose();
                    batchTx = null;
                }
                p?.Report(new ArchiveProgress(IndexPhase, i + 1, order.Count));
            }
        }
        finally
        {
            batchWriter?.Dispose();
            batchTx?.Dispose();
        }
        ct.ThrowIfCancellationRequested();   // alle Stapel bestätigt: ohne optimize vollständig, nur mit mehr Segmenten
        Exec(db, null, "INSERT INTO fts(fts) VALUES('optimize');");
        return 0;
    }

    /// <summary>Nimmt Sitzungen ganz aus dem Index: Zeilen löschen, dann <c>optimize</c>, <c>VACUUM</c>
    /// und ein Prüfpunkt, der die WAL-Datei leert (Recherche 3: erst danach schrumpft
    /// die Datei). Wirft
    /// <see cref="SqliteException"/> bei Fehlern der Datenbank.
    /// Vorbedingung: archive.lock.</summary>
    public void RemoveSessions(IReadOnlyList<string> sessionIds)
    {
        ArgumentNullException.ThrowIfNull(sessionIds);
        lock (_write)
        {
            Interlocked.Increment(ref _generation);
            try
            {
                var db = _store.Connection;
                using (var tx = db.BeginTransaction())
                {
                    foreach (var id in sessionIds)
                    {
                        var stem = Scalar(db, tx, "SELECT stem FROM sessions WHERE id = $a;", id) as string;
                        var lo = id + "/";
                        var hi = id + "0";   // „0“ folgt auf „/“: alle Keys „<id>/…“
                        var rows = Longs(db, tx, "SELECT id FROM ev WHERE agent >= $a AND agent < $b;", lo, hi);
                        DeleteFts(db, tx, rows);
                        Exec(db, tx, "DELETE FROM ev WHERE agent >= $a AND agent < $b;", lo, hi);
                        Exec(db, tx, "DELETE FROM agents WHERE session = $a;", id);
                        Exec(db, tx, "DELETE FROM sessions WHERE id = $a;", id);
                        if (stem is null) continue;
                        var like = Like(stem) + "%";
                        Exec(db, tx, "DELETE FROM indexed WHERE file LIKE $a ESCAPE '!';", like);
                        Exec(db, tx, "DELETE FROM outputs WHERE file LIKE $a ESCAPE '!';", like);
                    }
                    tx.Commit();
                }
                Exec(db, null, "INSERT INTO fts(fts) VALUES('optimize');");
                // VACUUM schreibt eine Kopie in den Temp-Ordner von SQLite: nur, wenn dort
                // Datenbank + Pause-Reserve frei sind; sonst bleibt die Datei groß, wird aber nicht größer.
                if (TempFreeBytes(Path.GetTempPath()) is not { } free || free - _store.DatabaseBytes >= ArchiveSpace.PauseBytes)
                    Exec(db, null, "VACUUM;");
                Exec(db, null, "PRAGMA wal_checkpoint(TRUNCATE);");
            }
            finally
            {
                Interlocked.Increment(ref _generation);
            }
        }
    }

    /// <summary>Eine Sitzung in der Transaktion des Aufrufers (Update: eine je Sitzung, Rebuild: Stapel). Prüft den Abbruch
    /// je Datei und je Zeile.</summary>
    private void IndexSession(string stem, HashSet<string>? changed, Counts counts, Action report, Writer w, CancellationToken ct)
    {
        var session = ArchiveCatalog.ReadSession(_source, stem + ".jsonl", ct);
        WriteCatalog(w, stem, session);

        // Neue frühere Fassung: Die Datei daneben wurde ersetzt und wird ganz neu gelesen.
        var full = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (changed is not null)
            foreach (var rel in changed)
            {
                var cut = rel.IndexOf(ArchiveSync.VersionMarker, rel.LastIndexOf('\\') + 1, StringComparison.OrdinalIgnoreCase);
                if (cut > 0) full.Add(rel[..cut] + ".jsonl");
            }

        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outputsDir = $@"{stem}\{ToolResultsFolder}\";
        // Jetzige Fassungen vor früheren, sonst in der Reihenfolge des Katalogs (Hauptsitzung zuerst).
        var byPriority = session.Agents.OrderBy(a => a.OlderVersion).ToList();
        foreach (var agent in byPriority)
        {
            ct.ThrowIfCancellationRequested();
            touched.Add(agent.FileRel);
            if (IndexLog(w, agent, outputsDir, full.Contains(agent.FileRel), counts, ct)) report();
        }

        // Besitzer jeder ausgelagerten Ausgabe aus den Verweisen, die jetzt gelten: der erste verweisende Agent in
        // byPriority; ohne Verweis die Hauptsitzung (dann zeigt kein Strang die Ausgabe, und es gibt keine Fundstelle).
        var mainKey = session.Agents.FirstOrDefault(a => a is { Role: AgentRole.Main, OlderVersion: false })?.Key
                      ?? $"{session.SessionId}/{ArchiveCatalog.MainId}";
        var fallbackTime = Ms(session.Started);
        foreach (var rel in _source.Files(outputsDir))
        {
            ct.ThrowIfCancellationRequested();
            touched.Add(rel);
            var refs = w.References(rel);
            var owner = byPriority.FirstOrDefault(a => refs.ContainsKey(a.Key));
            var (key, time) = owner is null ? (mainKey, fallbackTime) : (owner.Key, refs[owner.Key]);
            if (IndexOutput(w, rel, key, time, changed is null || changed.Contains(rel), counts)) report();
        }

        foreach (var run in session.Agents.Where(a => a is { Role: AgentRole.WorkflowAgent, RunId: not null, OlderVersion: false })
                     .GroupBy(a => a.FileRel[..Math.Max(0, a.FileRel.LastIndexOf('\\'))], StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var journalRel = $@"{run.Key}\{JournalName}";
            touched.Add(journalRel);
            if (IndexJournal(w, journalRel, run.ToList(), changed is null || changed.Contains(journalRel), counts)) report();
        }

        // Übrige Protokolle ohne Agent (etwa ein Journal ohne jetzigen Workflow-Agenten): gesehen, damit die
        // Vollständigkeit 1 erreicht – beim Nachführen die geänderten, beim Neuaufbau alle der Sitzung.
        foreach (var rel in changed ?? (IEnumerable<string>)_source.Files(stem))
            if (!touched.Contains(rel) && IsIndexable(rel) && Length(rel) is { } len) w.MarkIndexed(rel, len, len, 0);
    }

    /// <summary>Sitzung und Agenten; agents per Upsert, damit agents.id fest bleibt; Keys, die
    /// es nicht mehr gibt, fallen weg.</summary>
    private static void WriteCatalog(Writer w, string stem, CatalogSession session)
    {
        var project = session.Cwd ?? session.ProjectDir;
        var agents = session.Agents.Count(a => a is { Role: not AgentRole.Main, OlderVersion: false });
        w.Exec("INSERT OR REPLACE INTO sessions(id, stem, project, started, last, title, agents, catalog) VALUES($a, $b, $c, $d, $e, $f, $g, $h);",
            session.SessionId, stem, project, Ms(session.Started), Ms(session.LastLine ?? session.Started), session.Title, agents,
            JsonSerializer.Serialize(session));
        var keep = session.Agents.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in w.Keys(session.SessionId).Where(k => !keep.Contains(k)))
            w.Exec("DELETE FROM agents WHERE key = $a;", gone);
        foreach (var a in session.Agents)
            w.Exec("""
                INSERT INTO agents(key, session, name, description, project, older, workflow) VALUES($a, $b, $c, $d, $e, $f, $g)
                ON CONFLICT(key) DO UPDATE SET session = excluded.session, name = excluded.name, description = excluded.description,
                    project = excluded.project, older = excluded.older, workflow = excluded.workflow;
                """, a.Key, session.SessionId, a.Name, a.Description, project, a.OlderVersion ? 1 : 0, a.WorkflowName);
    }

    /// <summary>Liest ein Protokoll ab dem gemerkten Stand (Regeln im Kopf); true, wenn es gelesen wurde.</summary>
    private bool IndexLog(Writer w, CatalogAgent agent, string outputsDir, bool full, Counts counts, CancellationToken ct)
    {
        var rel = agent.FileRel;
        Stream s;
        try
        {
            s = _source.Open(rel);
        }
        catch (Exception e) when (ArchiveCatalog.IsReadError(e))
        {
            return false;
        }
        using (s)
        {
            var len = s.Length;
            var state = w.Indexed(rel);
            long start = 0;
            var baseLine = 0;
            if (!full && state is { } st && st.Bytes <= len && st.Seen <= len)
            {
                if (st.Seen == len) return false;
                start = st.Bytes;
                baseLine = st.Lines;
            }
            w.DeleteFrom(rel, start);
            if (start == 0) w.ClearReferences(agent.Key);   // Verweise gelten nur aus dem jetzigen Inhalt
            var carry = start > 0 ? w.LastTime(rel, start) : null;
            carry ??= Ms(agent.Started);
            var isAgent = agent.Role != AgentRole.Main;
            s.Seek(start, SeekOrigin.Begin);
            RawLine? last = null;
            foreach (var raw in ArchiveLineReader.Read(s))
            {
                ct.ThrowIfCancellationRequested();   // je Zeile (eine Zeile von 63 KB braucht wenige ms)
                var line = raw with { LineNo = raw.LineNo + baseLine, Offset = raw.Offset + start };
                last = line;
                var parts = ArchiveText.Parts(line.Json);
                if (parts.Count == 0) continue;
                var events = ArchiveEvents.FromLine(line, isAgent);
                var time = events.Count > 0 && events[0].Time is { } t ? t.ToUnixTimeMilliseconds() : carry;
                carry = time;
                w.Insert(agent.Key, rel, line.LineNo, line.Offset, line.Length, Kinds(events), time,
                    events.Count > 0 && events.All(e => e.Kind == ArchiveEventKind.StandardAttachment), ArchiveText.IndexText(parts));
                counts.Events++;
                foreach (var e in events)
                    if (e is { Kind: ArchiveEventKind.ToolResult, Path: { } path } && ArchiveStrand.FileName(path) is { } name)
                        w.AddReference(outputsDir + name, agent.Key, time);
            }
            var eof = s.Position;
            var (bytes, lines) = CompleteEnd(s, last, start, baseLine, eof);
            w.MarkIndexed(rel, bytes, eof, lines);
            counts.Bytes += eof - start;
            counts.Files++;
            return true;
        }
    }

    /// <summary>Ende der letzten Zeile mit „\n“ und die Zahl der Zeilen davor. Nach der letzten nicht leeren Zeile
    /// stehen nur „\r“ und „\n“ (leere Zeilen); fehlt dort ein „\n“, ist die letzte Zeile unvollständig und wird beim
    /// nächsten Mal ab ihrem Anfang neu gelesen.</summary>
    private static (long Bytes, int Lines) CompleteEnd(Stream s, RawLine? last, long start, int baseLine, long eof)
    {
        var from = last is null ? start : last.Offset + last.Length;
        var newlines = 0;
        long lastNewline = -1;
        s.Seek(from, SeekOrigin.Begin);
        var buffer = new byte[4096];
        for (var pos = from; pos < eof;)
        {
            var n = s.Read(buffer, 0, (int)Math.Min(buffer.Length, eof - pos));
            if (n <= 0) break;
            for (var i = 0; i < n; i++)
                if (buffer[i] == (byte)'\n')
                {
                    newlines++;
                    lastNewline = pos + i;
                }
            pos += n;
        }
        var before = last is null ? baseLine : last.LineNo - 1;
        return lastNewline < 0 ? (last?.Offset ?? start, before) : (lastNewline + 1, before + newlines);
    }

    /// <summary>Ausgelagerte Ausgabe mit ihrem Besitzer (aus den Verweisen, IndexSession); unverändert wird nur der
    /// Besitzer nachgezogen.</summary>
    private bool IndexOutput(Writer w, string rel, string owner, long? time, bool force, Counts counts)
    {
        try
        {
            using var s = _source.Open(rel);
            var len = s.Length;
            if (!force && w.Indexed(rel) is { } st && st.Seen == len && st.Bytes == len)
            {
                w.Exec("UPDATE ev SET agent = $a, time = coalesce($b, time) WHERE file = $c AND agent <> $a;", owner, time, rel);
                return false;
            }
            w.DeleteFrom(rel, 0);
            var text = ReadAll(s);
            var parts = ArchiveText.FileParts(text);
            if (parts.Count > 0)
            {
                var e = ArchiveEvents.FromToolOutputFile(rel, text);
                w.Insert(owner, rel, 0, 0, e.Length, ArchiveHitKinds.Tool, time, false, ArchiveText.IndexText(parts));
                counts.Events++;
            }
            w.MarkIndexed(rel, len, len, 0);
            counts.Bytes += len;
            counts.Files++;
            return true;
        }
        catch (Exception e) when (ArchiveCatalog.IsReadError(e))
        {
            return false;
        }
    }

    /// <summary>Das result jedes Workflow-Agenten im Journal seines Laufs als eigene Einheit (Teile: der ganze Text des
    /// result, wie das Ereignis Result im Strang).</summary>
    private bool IndexJournal(Writer w, string journalRel, IReadOnlyList<CatalogAgent> agents, bool force, Counts counts)
    {
        if (Length(journalRel) is not { } len) return false;
        if (!force && w.Indexed(journalRel) is { } st && st.Seen == len) return false;
        w.DeleteFrom(journalRel, 0);
        var journal = ArchiveCatalog.ReadJournal(_source, journalRel);
        foreach (var agent in agents)
        {
            if (!journal.Results.TryGetValue(ArchiveStrand.AgentIdOf(agent.Key), out var result)) continue;
            var parts = ArchiveText.FileParts(result.Text);
            if (parts.Count == 0) continue;
            w.Insert(agent.Key, journalRel, result.Line.LineNo, result.Line.Offset, result.Line.Length, ArchiveHitKinds.Message,
                Ms(agent.Ended ?? agent.Started), false, ArchiveText.IndexText(parts));
            counts.Events++;
        }
        w.MarkIndexed(journalRel, len, len, 0);
        counts.Bytes += len;
        counts.Files++;
        return true;
    }

    // ── Lesen ───────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Sitzungen nach ihrer letzten Zeile, die neueste oben; Zeitraum = Sitzung berührt ihn. Abbruch über
    /// <paramref name="ct"/> wie bei <see cref="Search"/>.</summary>
    public SessionPage Sessions(ArchiveFilter f, string? cursor, int max = 200, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(f);
        var (from, to) = Range(f);
        long? cLast = null;
        string? cId = null;
        if (cursor?.Split('|', 2) is [var a, var b] && long.TryParse(a, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
        {
            cLast = l;
            cId = b;
        }
        lock (_read)
        {
            var db = Reader();
            return Interruptible(db, ct, () => SessionsCore(db, f, from, to, cLast, cId, max, ct));
        }
    }

    /// <summary>Projekte im Index: je Projektordner und Arbeitsordner die jüngste Sitzung, die jüngsten zuerst.</summary>
    public IReadOnlyList<ArchiveProjectEntry> Projects()
    {
        lock (_read)
        {
            using var cmd = Reader().CreateCommand();
            cmd.CommandText = """
                SELECT CASE WHEN instr(stem, '\') > 0 THEN substr(stem, 1, instr(stem, '\') - 1) ELSE stem END AS dir,
                       coalesce(project, '') AS p, max(coalesce(last, started)) AS newest
                FROM sessions WHERE stem IS NOT NULL GROUP BY dir, p ORDER BY coalesce(newest, 0) DESC, dir;
                """;
            using var r = cmd.ExecuteReader();
            var list = new List<ArchiveProjectEntry>();
            while (r.Read())
                list.Add(new ArchiveProjectEntry(r.GetString(0), r.GetString(1), Time(r.IsDBNull(2) ? null : r.GetInt64(2))));
            return list;
        }
    }

    /// <summary>Kennung dieses Index für zusammengesetzte Cursor des Archivfensters (ArchiveRequests): Pfad der Datenbank.</summary>
    internal string Identity => _store.DatabasePath;

    private SessionPage SessionsCore(SqliteConnection db, ArchiveFilter f, long? from, long? to, long? cLast, string? cId, int max,
        CancellationToken ct)
    {
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"""
                SELECT id, project, started, last, title, agents, stem FROM sessions
                WHERE 1 {(f.Project is null ? "" : "AND project = $p")} {(f.ProjectDir is null ? "" : "AND stem LIKE $d ESCAPE '!'")}
                {(from is null ? "" : "AND coalesce(last, 0) >= $f")}
                {(to is null ? "" : "AND coalesce(started, last, 0) <= $t")}
                {(cLast is null ? "" : "AND (coalesce(last, 0) < $cl OR (coalesce(last, 0) = $cl AND id < $ci))")}
                ORDER BY coalesce(last, 0) DESC, id DESC LIMIT $n;
                """;
            if (f.Project is not null) cmd.Parameters.AddWithValue("$p", f.Project);
            if (f.ProjectDir is not null) cmd.Parameters.AddWithValue("$d", Like(f.ProjectDir) + "\\%");
            if (from is not null) cmd.Parameters.AddWithValue("$f", from.Value);
            if (to is not null) cmd.Parameters.AddWithValue("$t", to.Value);
            if (cLast is not null)
            {
                cmd.Parameters.AddWithValue("$cl", cLast.Value);
                cmd.Parameters.AddWithValue("$ci", cId);
            }
            cmd.Parameters.AddWithValue("$n", Math.Max(1, max) + 1);
            var rows = new List<(SessionRow Row, long Last)>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                ct.ThrowIfCancellationRequested();
                var last = r.IsDBNull(3) ? (long?)null : r.GetInt64(3);
                rows.Add((new SessionRow(r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1), Time(r.IsDBNull(2) ? null : r.GetInt64(2)),
                    Time(last), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? 0 : r.GetInt32(5),
                    r.IsDBNull(6) ? null : StemDir(r.GetString(6))), last ?? 0));
            }
            if (rows.Count <= Math.Max(1, max)) return new SessionPage(rows.Select(x => x.Row).ToList(), null);
            var page = rows.Take(Math.Max(1, max)).ToList();
            var tail = page[^1];
            return new SessionPage(page.Select(x => x.Row).ToList(),
                tail.Last.ToString(CultureInfo.InvariantCulture) + "|" + tail.Row.SessionId);
        }
    }

    /// <summary>Claudes Projektordner aus <c>stem</c> (<c>‹projektordner›\‹sitzung›</c>, wie in <see cref="Projects"/>); leer → null.</summary>
    private static string? StemDir(string stem)
    {
        var at = stem.IndexOf('\\', StringComparison.Ordinal);
        var dir = at > 0 ? stem[..at] : stem;
        return dir.Length > 0 ? dir : null;
    }

    /// <summary>Katalog einer Sitzung (Stand des letzten Nachführens); unbekannt → null.</summary>
    public CatalogSession? Session(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        lock (_read) return LoadSession(Reader(), id);
    }

    /// <summary>Strang eines Agenten mit Familie und Dateien; mit Suche dazu jede Fundstelle in Zeitfolge
    /// (Eintrag, Teil, Stelle). Unbekannter Agent → null.</summary>
    public AgentView? OpenAgent(string agentKey, ArchiveQuery? q)
    {
        ArgumentNullException.ThrowIfNull(agentKey);
        lock (_read)
        {
            var db = Reader();
            if (LoadStrand(db, agentKey, fresh: true) is not { } strand) return null;
            var occurrences = q is { IsEmpty: false, Error: null }
                ? Occurrences(strand, MatchedRows(db, agentKey, q), q)
                : [];
            return new AgentView(strand.Agent, ArchiveCatalog.PathTo(strand.Session, agentKey),
                ArchiveCatalog.Children(strand.Session, agentKey), strand.Items, ArchiveStrand.Files(strand.Items), occurrences,
                strand.Session.Cwd, strand.GitBranch ?? strand.Session.GitBranch, WorkflowRuns(strand));
        }
    }

    /// <summary>Rohdaten eines Eintrags: je Quelle seiner Ereignisse die JSON-Zeile bzw. bei einer ausgelagerten
    /// Ausgabe deren Text. Unbekannt → leer.</summary>
    public IReadOnlyList<string> RawLines(string agentKey, int itemId)
    {
        ArgumentNullException.ThrowIfNull(agentKey);
        lock (_read)
        {
            if (LoadStrand(Reader(), agentKey, fresh: false) is not { } strand || itemId < 0 || itemId >= strand.Items.Count) return [];
            var texts = new SourceTexts(_source);
            return strand.Sources(itemId).Select(texts.Raw).ToList();
        }
    }

    /// <summary>Texte der Teile eines Eintrags in der Zählung von <see cref="Occurrence.Part"/> (Kopf). Unbekannt → leer.</summary>
    public IReadOnlyList<string> ItemParts(string agentKey, int itemId) => ItemPartsWithOrigin(agentKey, itemId).Select(p => p.Text).ToList();

    /// <summary>Wie <see cref="ItemParts"/>, dazu je Teil seine Herkunft: true = aus einem
    /// Werkzeugergebnis bzw. einer ausgelagerten Ausgabe (Ereignis ToolResult, ToolOutput, Rejected, Interrupted mit
    /// demselben Block), sonst eine Eingabe bzw. ein Text. Unbekannt → leer.</summary>
    public IReadOnlyList<ArchivePartText> ItemPartsWithOrigin(string agentKey, int itemId)
    {
        ArgumentNullException.ThrowIfNull(agentKey);
        lock (_read)
        {
            if (LoadStrand(Reader(), agentKey, fresh: false) is not { } strand || itemId < 0 || itemId >= strand.Items.Count) return [];
            var texts = new SourceTexts(_source);
            return strand.PartsOf(itemId, texts).Select(p => new ArchivePartText(p.Part.Text, strand.IsResultPart(itemId, p))).ToList();
        }
    }

    public void Dispose()
    {
        lock (_read)
        {
            if (_disposed) return;
            _disposed = true;
            _reader?.Dispose();
            _reader = null;
        }
    }

    // ── Fundstellen ─────────────────────────────────────────────────────────────────────────────────────────
    // Eine Regel für OpenAgent und CountOccurrences: Eine Zeile des Index zählt, wenn der Strang des Agenten ihre
    // Quelle zeigt (eigene Zeile, Journal-result; ausgelagerte Ausgabe nur, wenn der Agent auf sie verweist); ein Teil
    // zählt, wenn ein Ereignis derselben Quelle seinen Block trägt; jedes Vorkommen von Find im Teil ist eine Fundstelle.

    private static List<Occurrence> Occurrences(Strand strand, IReadOnlyList<RowRef> rows, ArchiveQuery q)
    {
        var texts = new SourceTexts(strand.Src);
        var found = new List<Occurrence>();
        var numbering = new Dictionary<int, List<SourcePart>>();
        foreach (var row in rows)
        {
            if (!strand.BySource.TryGetValue((row.File, row.Offset), out var evs)) continue;
            var parts = texts.Parts(row);
            for (var k = 0; k < parts.Count; k++)
            {
                var candidates = evs.Where(i => strand.Events[i].Event.Block == parts[k].Block).ToList();
                if (candidates.Count == 0) continue;
                foreach (var (start, length) in ArchiveQuery.Find(parts[k].Text, q))
                {
                    var ev = Choose(strand, candidates, parts[k].Text, start);
                    var item = strand.ItemOf[ev];
                    if (!numbering.TryGetValue(item, out var list)) numbering[item] = list = strand.PartsOf(item, texts);
                    var no = list.FindIndex(p => SameFile(p.File, row.File) && p.Offset == row.Offset && p.K == k);
                    if (no >= 0) found.Add(new Occurrence(item, no, start, length));
                }
            }
        }
        found.Sort((a, b) => a.Item != b.Item ? a.Item.CompareTo(b.Item) : a.Part != b.Part ? a.Part.CompareTo(b.Part) : a.Start.CompareTo(b.Start));
        return found;
    }

    /// <summary>Genaue Zahl der Fundstellen eines Agenten, nach derselben
    /// Regel wie die Fundstellen von <see cref="OpenAgent"/>, ohne den ganzen Strang zu lesen.</summary>
    public int CountOccurrences(string agentKey, ArchiveQuery q)
    {
        ArgumentNullException.ThrowIfNull(agentKey);
        ArgumentNullException.ThrowIfNull(q);
        if (q.IsEmpty || q.Error is not null) return 0;
        lock (_read)
        {
            var db = Reader();
            var rows = MatchedRows(db, agentKey, q);
            if (rows.Count == 0) return 0;
            var sessionId = Scalar(db, null, "SELECT session FROM agents WHERE key = $a;", agentKey) as string;
            var agent = sessionId is null ? null : LoadSession(db, sessionId)?.Agents.FirstOrDefault(a => a.Key == agentKey);
            if (agent is null) return 0;
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT file FROM outputs WHERE agent = $a;";
                cmd.Parameters.AddWithValue("$a", agentKey);
                using var r = cmd.ExecuteReader();
                while (r.Read()) referenced.Add(r.GetString(0));
            }
            var texts = new SourceTexts(_source);
            var total = 0;
            foreach (var row in rows)
            {
                if (row.Line == 0 && !referenced.Contains(row.File)) continue;
                var blocks = texts.Blocks(row, agent.Role != AgentRole.Main);
                foreach (var part in texts.Parts(row))
                    if (blocks.Contains(part.Block)) total += ArchiveQuery.Find(part.Text, q).Count;
            }
            return total;
        }
    }

    /// <summary>Ereignis einer Fundstelle in einem geteilten Block: das erste, dessen Text im Teil hinter ihr endet.</summary>
    private static int Choose(Strand strand, List<int> candidates, string partText, int start)
    {
        if (candidates.Count == 1) return candidates[0];
        var pos = 0;
        foreach (var c in candidates)
        {
            var t = ArchiveText.Normalize(strand.Events[c].Event.Text);
            if (t.Length == 0) continue;
            var at = partText.IndexOf(t, pos, StringComparison.Ordinal);
            if (at < 0) continue;
            pos = at + t.Length;
            if (pos > start) return c;
        }
        return candidates[^1];
    }

    /// <summary>Kleinste und größte rowid eines Agenten (Index ev_agent); ohne Zeilen null.</summary>
    private static (long Lo, long Hi)? AgentRange(SqliteConnection db, string agentKey)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT min(id), max(id) FROM ev WHERE agent = $a;";
        cmd.Parameters.AddWithValue("$a", agentKey);
        using var r = cmd.ExecuteReader();
        return r.Read() && !r.IsDBNull(0) ? (r.GetInt64(0), r.GetInt64(1)) : null;
    }

    private static List<RowRef> MatchedRows(SqliteConnection db, string agentKey, ArchiveQuery q)
    {
        if (AgentRange(db, agentKey) is not { } range) return [];
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT ev.file, ev.offset, ev.length, ev.line FROM fts CROSS JOIN ev ON ev.id = fts.rowid
            WHERE fts MATCH $q AND fts.rowid >= $lo AND fts.rowid <= $hi AND ev.agent = $a ORDER BY fts.rowid;
            """;
        cmd.Parameters.AddWithValue("$q", q.ToMatch());
        cmd.Parameters.AddWithValue("$lo", range.Lo);
        cmd.Parameters.AddWithValue("$hi", range.Hi);
        cmd.Parameters.AddWithValue("$a", agentKey);
        var rows = new List<RowRef>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) rows.Add(new RowRef(reader.GetString(0), reader.GetInt64(1), reader.GetInt32(2), reader.GetInt32(3)));
        return rows;
    }

    private static string? Snippet(SourceTexts texts, RowRef row, ArchiveQuery q)
    {
        foreach (var part in texts.Parts(row))
            if (ArchiveQuery.Find(part.Text, q) is [var (start, length), ..])
            {
                var from = Math.Max(0, start - 40);
                var to = Math.Min(part.Text.Length, start + length + 80);
                var text = new StringBuilder();
                if (from > 0) text.Append('…');
                foreach (var c in part.Text.AsSpan(from, to - from)) text.Append(char.IsWhiteSpace(c) ? ' ' : c);
                if (to < part.Text.Length) text.Append('…');
                return text.ToString();
            }
        return null;
    }

    // ── Strang ──────────────────────────────────────────────────────────────────────────────────────────────

    private Strand? LoadStrand(SqliteConnection db, string agentKey, bool fresh)
    {
        var generation = Interlocked.Read(ref _generation);
        if (!fresh && _strand is { } cached && cached.Agent.Key == agentKey && cached.Generation == generation) return cached;
        var sessionId = Scalar(db, null, "SELECT session FROM agents WHERE key = $a;", agentKey) as string;
        if (sessionId is null || LoadSession(db, sessionId) is not { } session) return null;
        if (session.Agents.FirstOrDefault(a => a.Key == agentKey) is not { } agent) return null;
        var events = ArchiveStrand.ReadEvents(_source, session, agent, out var facts);
        var items = ArchiveStrand.Build(events.Select(e => e.Event).ToList(), ArchiveCatalog.ToolUseToChild(session), agent.Role != AgentRole.Main);
        var strand = new Strand(_source, session, agent, events, items, generation, facts);
        _strand = strand;
        return strand;
    }

    /// <summary>Workflow-Lauf je Eintrag „▶ Workflow“: runId aus dem Durchgang des Strangs
    /// (tool_use_id → runId, <see cref="StrandFacts"/>), Name und Agenten aus dem Katalog (Workflow-Agenten mit dieser
    /// runId, ohne frühere Fassungen, nach Beginn), Phasen aus <c>‹sitzung›\workflows\‹runId›.json</c> – nur bei einem
    /// Workflow-Eintrag und je Lauf einmal. Agenten je Phase nach ihrem Phase-Titel; Agenten ohne passende Phase in eigenen
    /// Gruppen dahinter. Ohne Phasen eine Gruppe mit Titel null. Ein Eintrag ohne bekannten Lauf bekommt keinen.</summary>
    private Dictionary<int, ArchiveWorkflowRun>? WorkflowRuns(Strand strand)
    {
        Dictionary<int, ArchiveWorkflowRun>? runs = null;
        var phasesOf = new Dictionary<string, IReadOnlyList<string?>?>(StringComparer.Ordinal);
        foreach (var item in strand.Items)
        {
            if (item.Kind != ArchiveEventKind.Workflow) continue;
            var toolUseId = item.Events.Select(i => strand.Events[i].Event.ToolUseId).FirstOrDefault(id => id is not null);
            if (toolUseId is null || !strand.RunByToolUse.TryGetValue(toolUseId, out var runId)) continue;
            if (!phasesOf.TryGetValue(runId, out var titles))
            {
                var stem = strand.Session.ProjectDir.Length == 0 ? strand.Session.SessionId : $@"{strand.Session.ProjectDir}\{strand.Session.SessionId}";
                phasesOf[runId] = titles = ArchiveCatalog.ReadPhases(_source, $@"{stem}\workflows\{runId}.json");
            }
            var agents = strand.Session.Agents
                .Where(a => a is { Role: AgentRole.WorkflowAgent, OlderVersion: false } && a.RunId == runId)
                .OrderBy(a => a.Started ?? DateTimeOffset.MaxValue).ThenBy(a => a.Key, StringComparer.Ordinal)
                .ToList();
            var phases = new List<ArchiveRunPhase>();
            if (titles is { Count: > 0 })
            {
                foreach (var title in titles)
                    phases.Add(new ArchiveRunPhase(title, agents.Where(a => title is not null && a.Phase == title).Select(Agent).ToList()));
                var known = titles.OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var rest in agents.Where(a => a.Phase is null || !known.Contains(a.Phase)).GroupBy(a => a.Phase))
                    phases.Add(new ArchiveRunPhase(rest.Key, rest.Select(Agent).ToList()));
            }
            else
            {
                phases.Add(new ArchiveRunPhase(null, agents.Select(Agent).ToList()));
            }
            (runs ??= [])[item.Id] = new ArchiveWorkflowRun(agents.Select(a => a.WorkflowName).FirstOrDefault(n => n is not null) ?? item.Title,
                runId, phases);
        }
        return runs;

        static ArchiveRunAgent Agent(CatalogAgent a) => new(a.Key, a.Name);
    }

    private static CatalogSession? LoadSession(SqliteConnection db, string id)
    {
        if (Scalar(db, null, "SELECT catalog FROM sessions WHERE id = $a;", id) is not string json) return null;
        try
        {
            return JsonSerializer.Deserialize<CatalogSession>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>SQLITE_INTERRUPT (sqlite3.h): Ergebnis einer Anweisung, die sqlite3_interrupt abgebrochen hat.</summary>
    private const int SqliteInterrupt = 9;

    private static T Interruptible<T>(SqliteConnection db, CancellationToken ct, Func<T> work)
    {
        ct.ThrowIfCancellationRequested();
        if (!ct.CanBeCanceled) return work();
        using (ct.Register(static state => Interrupt((SqliteConnection)state!), db))
        {
            try
            {
                return work();
            }
            catch (SqliteException e) when (e.SqliteErrorCode == SqliteInterrupt && ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
        }
    }

    private static void Interrupt(SqliteConnection db)
    {
        try
        {
            if (db.Handle is { } handle)
                SQLitePCL.raw.sqlite3_interrupt(handle);
        }
        catch (ObjectDisposedException)
        {
            // Verbindung schon zu: nichts mehr abzubrechen.
        }
    }

    private SqliteConnection Reader()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_reader is not null) return _reader;
        var reader = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _store.DatabasePath,
            Mode = _store.ReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = false,
        }.ToString());
        reader.Open();
        Exec(reader, null, "PRAGMA query_only=1;");
        Exec(reader, null, $"PRAGMA cache_size=-{ArchiveStore.CacheKiB};");
        _reader = reader;
        return reader;
    }

    /// <summary>Sitzung eines relativen Pfads: <c>&lt;projekt&gt;\&lt;sitzung&gt;</c> (Hauptdatei, Fassung oder Datei
    /// im Sitzungsordner); ohne Projektordner null.</summary>
    internal static string? StemOf(string rel)
    {
        var parts = rel.Split('\\');
        if (parts.Length < 2 || parts[0].Length == 0) return null;
        var name = parts[1];
        if (parts.Length == 2)
        {
            if (!name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) return null;
            var dot = name.IndexOf('.');
            name = name[..dot];
        }
        return name.Length == 0 ? null : parts[0] + "\\" + name;
    }

    /// <summary>Sitzungen nach der Änderungszeit ihrer Hauptdatei (files.mtime, sonst 0), damit die rowid etwa der Zeit
    /// folgt.</summary>
    private List<string> InTimeOrder(IEnumerable<string> stems)
    {
        var mtime = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        using (var cmd = _store.Connection.CreateCommand())
        {
            cmd.CommandText = "SELECT mtime FROM files WHERE rel = $a;";
            var p = cmd.Parameters.Add("$a", SqliteType.Text);
            foreach (var stem in stems)
            {
                p.Value = stem + ".jsonl";
                mtime[stem] = cmd.ExecuteScalar() is long m ? m : 0;
            }
        }
        return mtime.Keys.OrderBy(s => mtime[s]).ThenBy(s => s, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsIndexable(string rel) =>
        rel.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) || rel.Contains($@"\{ToolResultsFolder}\", StringComparison.OrdinalIgnoreCase);

    private long? Length(string rel) => _source.Length(rel) is var n and >= 0 ? n : null;

    private static ArchiveHitKinds Kinds(IReadOnlyList<ArchiveEvent> events)
    {
        var kinds = ArchiveHitKinds.None;
        foreach (var e in events)
        {
            kinds |= e.Kind switch
            {
                ArchiveEventKind.FileChange => ArchiveHitKinds.Changed,
                ArchiveEventKind.FileRead => ArchiveHitKinds.Read,
                ArchiveEventKind.Prompt or ArchiveEventKind.AgentCall or ArchiveEventKind.AgentReturn or ArchiveEventKind.MessageOut
                    or ArchiveEventKind.MessageIn or ArchiveEventKind.Result => ArchiveHitKinds.Message,
                ArchiveEventKind.Text or ArchiveEventKind.Thinking => ArchiveHitKinds.Text,
                ArchiveEventKind.ApiError => ArchiveHitKinds.Error,
                ArchiveEventKind.Attachment or ArchiveEventKind.StandardAttachment or ArchiveEventKind.Other => ArchiveHitKinds.Attachment,
                _ => ArchiveHitKinds.Tool,
            };
            if (e.IsError) kinds |= ArchiveHitKinds.Error;
        }
        return kinds;
    }


    private static long? Ms(DateTimeOffset? t) => t?.ToUnixTimeMilliseconds();

    private static DateTimeOffset? Time(long? ms) => ms is { } v ? DateTimeOffset.FromUnixTimeMilliseconds(v).ToLocalTime() : null;

    private static int ByNewest(AgentHit a, AgentHit b)
    {
        var c = Nullable.Compare(b.Newest, a.Newest);
        return c != 0 ? c : string.CompareOrdinal(a.AgentKey, b.AgentKey);
    }

    /// <summary>Ganze Tage in Ortszeit als Unix-ms (einschließlich).</summary>
    private static (long? From, long? To) Range(ArchiveFilter f) =>
        (f.From is { } from ? DayStartMs(from) : null, f.To is { } to ? DayStartMs(to.AddDays(1)) - 1 : null);

    /// <summary>Beginn eines Tages in Ortszeit als Unix-ms: Zeitraum der Suche und Tag beim Packen.</summary>
    internal static long DayStartMs(DateOnly d)
    {
        var local = d.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local)).ToUnixTimeMilliseconds();
    }

    private static string Like(string s) => s.Replace("!", "!!", StringComparison.Ordinal).Replace("%", "!%", StringComparison.Ordinal)
        .Replace("_", "!_", StringComparison.Ordinal);

    /// <summary>Cursor der Suche: „‹Rand›;‹Top›;‹agents.id mit echten Treffern›;‹agents.id nur mit Standard-Treffern›“
    /// (Rand = obere Grenze der rowid für den alten Bereich, Top = größte rowid beim Aufruf von Seite 1; ids aufsteigend
    /// als Abstand zum vorigen, durch Komma getrennt). agents.id bleibt beim Nachführen fest; ein Neuaufbau macht
    /// Cursor ungültig.</summary>
    private static string WriteCursor(Cursor c)
    {
        var text = new StringBuilder().Append(c.Before.ToString(CultureInfo.InvariantCulture)).Append(';')
            .Append(c.Top.ToString(CultureInfo.InvariantCulture));
        foreach (var set in new[] { c.Shown, c.ShownStandard })
        {
            text.Append(';');
            long prev = 0;
            var first = true;
            foreach (var id in set.Order())
            {
                if (!first) text.Append(',');
                text.Append((id - prev).ToString(CultureInfo.InvariantCulture));
                prev = id;
                first = false;
            }
        }
        return text.ToString();
    }

    /// <summary>Liest einen Cursor von <see cref="WriteCursor"/>; ungültig oder null → null (von vorn).</summary>
    private static Cursor? ReadCursor(string? cursor)
    {
        if (cursor?.Split(';') is not [var head, var topText, var realText, var standardText] ||
            !long.TryParse(head, NumberStyles.None, CultureInfo.InvariantCulture, out var before) || before <= 0 ||
            !long.TryParse(topText, NumberStyles.None, CultureInfo.InvariantCulture, out var top) ||
            Ids(realText) is not { } real || Ids(standardText) is not { } standard)
            return null;
        return new Cursor(before, top, real, standard);

        static HashSet<long>? Ids(string text)
        {
            var ids = new HashSet<long>();
            long prev = 0;
            foreach (var piece in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!long.TryParse(piece, NumberStyles.None, CultureInfo.InvariantCulture, out var delta)) return null;
                prev += delta;
                ids.Add(prev);
            }
            return ids;
        }
    }

    private static string ReadAll(Stream s)
    {
        using var reader = new StreamReader(s, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static void DeleteFts(SqliteConnection db, SqliteTransaction? tx, IEnumerable<long> rowids)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM fts WHERE rowid = $a;";
        var p = cmd.Parameters.Add("$a", SqliteType.Integer);
        foreach (var id in rowids)
        {
            p.Value = id;
            cmd.ExecuteNonQuery();
        }
    }

    private static void Exec(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        return cmd.ExecuteScalar();
    }

    private static List<long> Longs(SqliteConnection db, SqliteTransaction? tx, string sql, params object?[] args)
    {
        using var cmd = Command(db, tx, sql, args);
        using var r = cmd.ExecuteReader();
        var list = new List<long>();
        while (r.Read()) list.Add(r.GetInt64(0));
        return list;
    }

    /// <summary>Befehl mit Parametern $a, $b, $c … in der Reihenfolge von <paramref name="args"/>.</summary>
    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, object?[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (char)('a' + i), args[i] ?? DBNull.Value);
        return cmd;
    }
}
