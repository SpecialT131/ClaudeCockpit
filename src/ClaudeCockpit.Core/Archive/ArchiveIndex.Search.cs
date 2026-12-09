// ArchiveIndex.Search.cs – Suche des Archiv-Index: Trefferliste in Blöcken, Standard-Agenten auf Anfrage, Ausschnitte für die sichtbaren Zeilen, Cursor über ein Nachführen hinweg
// Zweck: Teil von ArchiveIndex (Regeln im Kopf von ArchiveIndex.cs, Abschnitt „Suche“); getrennt, damit jede Datei
//        unter ≈ 1000 Zeilen bleibt.
// Stand: 2026-11-23
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

public sealed partial class ArchiveIndex
{
    /// <summary>Agenten mit Treffern außerhalb der Standard-Anhänge, dazu die Zahl der
    /// Agenten mit Treffern nur in Standard-Anhängen im gelesenen Bereich (<see cref="SearchPage.StandardOnlyAgents"/>,
    /// „≥ n“; die Liste holt <see cref="StandardOnly"/> mit demselben Cursor, <see cref="SearchPage.StandardOnly"/> bleibt
    /// leer). Liest nur den Index, keine Rohkopie: <see cref="AgentHit.Snippet"/> ist null, Ausschnitte liefert
    /// <see cref="Snippets"/> nach. Ohne Begriff oder mit Hinweis (<see cref="ArchiveQuery.Error"/>) leer.
    /// Abbruch über <paramref name="ct"/>:
    /// <see cref="OperationCanceledException"/>, auch mitten in einer Anweisung (sqlite3_interrupt, siehe Interruptible).</summary>
    public SearchPage Search(ArchiveQuery q, ArchiveFilter f, string? cursor, int maxAgents = 200, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(f);
        ct.ThrowIfCancellationRequested();
        if (q.IsEmpty || q.Error is not null) return new SearchPage([], 0, [], null);
        lock (_read)
        {
            var db = Reader();
            return Interruptible(db, ct, () =>
            {
                var scan = Scan(db, q, f, cursor, maxAgents, ct);
                var real = scan.Accs.Where(a => a.Events > 0).ToList();
                return new SearchPage(Hits(db, real, isReal: true), scan.Accs.Count - real.Count, [], scan.Next);
            });
        }
    }

    /// <summary>Agenten mit Treffern nur in Standard-Anhängen auf der Seite mit diesem Cursor: derselbe gelesene Bereich wie <see cref="Search"/>, Kopfdaten in einer Abfrage je
    /// Seite, ohne Ausschnitte. <see cref="AgentHit.Events"/> zählt hier die Zeilen in Standard-Anhängen.</summary>
    public IReadOnlyList<AgentHit> StandardOnly(ArchiveQuery q, ArchiveFilter f, string? cursor, int maxAgents = 200,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(q);
        ArgumentNullException.ThrowIfNull(f);
        ct.ThrowIfCancellationRequested();
        if (q.IsEmpty || q.Error is not null) return [];
        lock (_read)
        {
            var db = Reader();
            return Interruptible(db, ct, () =>
            {
                var scan = Scan(db, q, f, cursor, maxAgents, ct);
                return (IReadOnlyList<AgentHit>)Hits(db, scan.Accs.Where(a => a.Events == 0).ToList(), isReal: false);
            });
        }
    }

    /// <summary>Ausschnitte für die sichtbaren Zeilen: je
    /// Agent aus seiner kürzesten passenden Zeile (außerhalb der Standard-Anhänge bevorzugt, ≤ 1 MiB) um das erste
    /// Vorkommen, 40 Zeichen davor, 80 danach, Leerraum als Leerzeichen, „…“ an Schnitten. Ohne Treffer kein Eintrag.</summary>
    public IReadOnlyDictionary<string, string> Snippets(IReadOnlyList<string> agentKeys, ArchiveQuery q, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agentKeys);
        ArgumentNullException.ThrowIfNull(q);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (q.IsEmpty || q.Error is not null) return result;
        lock (_read)
        {
            var db = Reader();
            return Interruptible(db, ct, () =>
            {
                var texts = new SourceTexts(_source);
                foreach (var key in agentKeys.Distinct(StringComparer.Ordinal).Take(MaxSnippetAgents))
                {
                    ct.ThrowIfCancellationRequested();   // je Agent
                    if (AgentRange(db, key) is not { } range) continue;
                    using var cmd = db.CreateCommand();
                    cmd.CommandText = """
                        SELECT ev.file, ev.offset, ev.length, ev.line FROM fts CROSS JOIN ev ON ev.id = fts.rowid
                        WHERE fts MATCH $q AND fts.rowid >= $lo AND fts.rowid <= $hi AND ev.agent = $a AND ev.length <= $m
                        ORDER BY ev.std, ev.length LIMIT 1;
                        """;
                    cmd.Parameters.AddWithValue("$q", q.ToMatch());
                    cmd.Parameters.AddWithValue("$lo", range.Lo);
                    cmd.Parameters.AddWithValue("$hi", range.Hi);
                    cmd.Parameters.AddWithValue("$a", key);
                    cmd.Parameters.AddWithValue("$m", MaxSnippetLineBytes);
                    using var r = cmd.ExecuteReader();
                    if (r.Read() && Snippet(texts, new RowRef(r.GetString(0), r.GetInt64(1), r.GetInt32(2), r.GetInt32(3)), q) is { } s)
                        result[key] = s;
                }
                return (IReadOnlyDictionary<string, string>)result;
            });
        }
    }

    /// <summary>Liest Treffer von der neuesten rowid abwärts. Seite 1: alles unter dem Stand beim Aufruf (Top).
    /// Ab Seite 2 zuerst die Zeilen, die seit Seite 1 dazukamen oder neu geschrieben wurden (rowid über Top; beim
    /// Nachführen neu gelesene Zeilen bekommen neue rowids), dann weiter unter dem Rand der vorigen Seite. Agenten aus
    /// dem Cursor mit echten Treffern zählen nicht mehr; solche, die nur mit Standard-Treffern gezählt sind, kommen mit
    /// einem echten Treffer in die Hauptliste. Halt vor dem ersten neuen Agenten, der die Grenze sprengt: maxAgents mit Treffern
    /// außerhalb der Standard-Anhänge bzw. maxAgents nur mit Standard-Anhängen. Ein Agent, der erst Standard-, dann
    /// echte Treffer hat, wird echt, auch über maxAgents.</summary>
    private ScanResult Scan(SqliteConnection db, ArchiveQuery q, ArchiveFilter f, string? cursorText, int maxAgents,
        CancellationToken ct)
    {
        var cursor = ReadCursor(cursorText);
        var top = cursor?.Top ?? (Scalar(db, null, "SELECT coalesce(max(id), 0) FROM ev;") as long? ?? 0);
        var shown = cursor?.Shown ?? [];
        var shownStandard = cursor?.ShownStandard ?? [];
        var (from, to) = Range(f);
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            SELECT ev.id, ev.agent, a.id, ev.kind, ev.std, ev.time
            FROM fts CROSS JOIN ev ON ev.id = fts.rowid CROSS JOIN agents a ON a.key = ev.agent
            WHERE fts MATCH $q AND fts.rowid > $lo AND fts.rowid < $b
            {(f.Project is null ? "" : "AND a.project = $p")} {(from is null ? "" : "AND ev.time >= $f")} {(to is null ? "" : "AND ev.time <= $t")}
            {(f.ProjectDir is null ? "" : "AND a.session IN (SELECT id FROM sessions WHERE stem LIKE $d ESCAPE '!')")}
            ORDER BY fts.rowid DESC LIMIT $n;
            """;
        if (f.ProjectDir is not null) cmd.Parameters.AddWithValue("$d", Like(f.ProjectDir) + "\\%");
        cmd.Parameters.AddWithValue("$q", q.ToMatch());
        var plo = cmd.Parameters.Add("$lo", SqliteType.Integer);
        var pb = cmd.Parameters.Add("$b", SqliteType.Integer);
        var block = Math.Max(1, BlockSize);
        cmd.Parameters.AddWithValue("$n", block);
        if (f.Project is not null) cmd.Parameters.AddWithValue("$p", f.Project);
        if (from is not null) cmd.Parameters.AddWithValue("$f", from.Value);
        if (to is not null) cmd.Parameters.AddWithValue("$t", to.Value);

        // (untere Grenze, obere Grenze, Bereich der seit Seite 1 neuen Zeilen?)
        (long Lo, long Hi, bool Fresh)[] ranges = cursor is null
            ? [(0, top + 1, false)]
            : [(top, long.MaxValue, true), (0, cursor.Before, false)];
        var accs = new Dictionary<string, HitAcc>(StringComparer.Ordinal);
        var order = new List<HitAcc>();
        int real = 0, standard = 0;
        long? nextBefore = null;
        var stopped = false;
        foreach (var (lo, hi, fresh) in ranges)
        {
            plo.Value = lo;
            var b = hi;
            while (!stopped)
            {
                pb.Value = b;
                var rows = 0;
                long lastId = 0;
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        ct.ThrowIfCancellationRequested();
                        rows++;
                        lastId = r.GetInt64(0);
                        var agentId = r.GetInt64(2);
                        if (shown.Contains(agentId)) continue;
                        var key = r.GetString(1);
                        var std = r.GetInt64(4) != 0;
                        // Nur mit Standard-Treffern schon gezählt: dessen Standard-Zeilen nicht noch einmal, echte Treffer
                        // bringen ihn in die Hauptliste.
                        if (std && shownStandard.Contains(agentId)) continue;
                        if (!accs.TryGetValue(key, out var acc))
                        {
                            if (std ? standard >= maxAgents : real >= maxAgents)
                            {
                                stopped = true;
                                // Im neuen Bereich bleibt der alte Rand; der neue Bereich wird ohnehin jede Seite gelesen.
                                nextBefore = fresh ? cursor!.Before : lastId + 1;
                                break;
                            }
                            accs[key] = acc = new HitAcc(key, agentId);
                            order.Add(acc);
                            if (std) standard++;
                        }
                        if (!std && acc.Events == 0)
                        {
                            real++;
                            if (acc.StdEvents > 0) standard--;
                        }
                        acc.Add(std, (ArchiveHitKinds)r.GetInt64(3), r.IsDBNull(5) ? null : r.GetInt64(5));
                    }
                }
                if (stopped || rows < block) break;
                b = lastId;
            }
            if (stopped) break;
        }
        HashSet<long> realShown = [.. shown, .. order.Where(a => a.Events > 0).Select(a => a.Row)];
        HashSet<long> standardShown = [.. shownStandard, .. order.Where(a => a.Events == 0).Select(a => a.Row)];
        standardShown.ExceptWith(realShown);
        var next = nextBefore is { } before ? WriteCursor(new Cursor(before, top, realShown, standardShown)) : null;
        return new ScanResult(order, next);
    }

    private bool? _agentsWorkflow;   // Spalte agents.workflow vorhanden? (einmal je Index gefragt, unter _read)

    private bool HasAgentsWorkflow(SqliteConnection db)
    {
        if (_agentsWorkflow is { } known) return known;
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM pragma_table_info('agents') WHERE name = 'workflow';";
        var has = Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0;
        _agentsWorkflow = has;
        return has;
    }

    /// <summary>Trefferzeilen mit den Kopfdaten aus einer Abfrage je Seite, nach Zeit der jüngsten Zeile.</summary>
    private List<AgentHit> Hits(SqliteConnection db, IReadOnlyList<HitAcc> accs, bool isReal)
    {
        var meta = new Dictionary<long, (string Name, string? Description, string Project, bool Older, string? Workflow)>();
        // agents.workflow fehlt in Dateien, die nur lesend geöffnet und nie nachgeführt wurden: dann null.
        var workflow = HasAgentsWorkflow(db) ? "workflow" : "NULL";
        foreach (var chunk in accs.Select(a => a.Row).Chunk(500))
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"SELECT id, name, description, project, older, {workflow} FROM agents WHERE id IN ({string.Join(",", chunk)});";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                meta[r.GetInt64(0)] = (r.IsDBNull(1) ? "" : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                    r.IsDBNull(3) ? "" : r.GetString(3), !r.IsDBNull(4) && r.GetInt64(4) != 0, r.IsDBNull(5) ? null : r.GetString(5));
        }
        var hits = new List<AgentHit>(accs.Count);
        foreach (var a in accs)
        {
            var m = meta.TryGetValue(a.Row, out var found) ? found : (a.Key, null, "", false, null);
            hits.Add(new AgentHit(a.Key, isReal ? a.Events : a.StdEvents, isReal ? a.Kinds : a.StdKinds,
                Time(isReal ? a.Newest : a.StdNewest), m.Name.Length == 0 ? a.Key : m.Name, m.Description, m.Project, null, m.Older, m.Workflow));
        }
        hits.Sort(ByNewest);
        return hits;
    }
}
