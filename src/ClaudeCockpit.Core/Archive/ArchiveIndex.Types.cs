// ArchiveIndex.Types.cs – Hilfstypen des Archiv-Index: Schreiben in einer Transaktion, Texte der Quellen, geöffneter
//                         Strang mit der Zählung der Teile, Sammeln der Treffer je Agent
// Zweck: Teil von ArchiveIndex (Regeln im Kopf von ArchiveIndex.cs); getrennt, damit die Datei mit Schreiben, Suche
//        und Strang lesbar bleibt.
// Stand: 2026-11-07
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

public sealed partial class ArchiveIndex
{
    private sealed class Counts
    {
        public int Files;
        public int Events;
        public long Bytes;
    }

    private static bool SameFile(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Quelle (Datei, Versatz) ohne Unterschied der Groß-/Kleinschreibung im Pfad (Windows-Pfade).</summary>
    private sealed class SourceKey : IEqualityComparer<(string File, long Offset)>
    {
        public static readonly SourceKey Comparer = new();

        public bool Equals((string File, long Offset) x, (string File, long Offset) y) => x.Offset == y.Offset && SameFile(x.File, y.File);

        public int GetHashCode((string File, long Offset) obj) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.File), obj.Offset);
    }

    /// <summary>Verweis auf eine Einheit im Index: Datei, Versatz, Länge, Zeile (0 = ausgelagerte Ausgabe).</summary>
    private sealed record RowRef(string File, long Offset, int Length, int Line);

    private sealed record SourcePart(string File, long Offset, int K, TextPart Part);

    /// <summary>Gelesener Stand eines Cursors (WriteCursor/ReadCursor): Shown = Agenten mit echten Treffern,
    /// ShownStandard = nur mit Standard-Treffern gezählte.</summary>
    private sealed record Cursor(long Before, long Top, HashSet<long> Shown, HashSet<long> ShownStandard);

    /// <summary>Agenten des gelesenen Bereichs in der Reihenfolge ihres ersten Treffers und der Cursor der Folgeseite.</summary>
    private sealed record ScanResult(List<HitAcc> Accs, string? Next);

    private sealed class HitAcc(string key, long row)
    {
        public string Key { get; } = key;
        public long Row { get; } = row;
        public int Events { get; private set; }
        public int StdEvents { get; private set; }
        public ArchiveHitKinds Kinds { get; private set; }
        public ArchiveHitKinds StdKinds { get; private set; }
        public long? Newest { get; private set; }
        public long? StdNewest { get; private set; }

        public void Add(bool std, ArchiveHitKinds kinds, long? time)
        {
            if (std)
            {
                StdEvents++;
                StdKinds |= kinds;
                if (time > StdNewest || StdNewest is null) StdNewest = time;
                return;
            }
            Events++;
            Kinds |= kinds;
            if (time > Newest || Newest is null) Newest = time;
        }
    }

    /// <summary>Texte der Quellen (Zeile per Versatz, ausgelagerte Ausgabe ganz, Journal-result) – dieselben Teile wie
    /// beim Indizieren; je Aufruf zwischengespeichert.</summary>
    private sealed class SourceTexts(IArchiveSource src)
    {
        private readonly Dictionary<(string, long), IReadOnlyList<TextPart>> _parts = new();

        public IReadOnlyList<TextPart> Parts(RowRef row) => Parts(row.File, row.Offset, row.Length, row.Line == 0);

        public IReadOnlyList<TextPart> Parts(string file, long offset, int length, bool whole)
        {
            if (_parts.TryGetValue((file, offset), out var cached)) return cached;
            IReadOnlyList<TextPart> parts;
            try
            {
                if (whole) parts = ArchiveText.FileParts(ReadWhole(file));
                else if (IsJournal(file)) parts = ArchiveCatalog.ReadJournal(src, file).Results.Values
                    .FirstOrDefault(r => r.Line.Offset == offset) is { } result ? ArchiveText.FileParts(result.Text) : [];
                else parts = ArchiveText.Parts(ReadLine(file, offset, length));
            }
            catch (Exception e) when (ArchiveCatalog.IsReadError(e))
            {
                parts = [];
            }
            _parts[(file, offset)] = parts;
            return parts;
        }

        /// <summary>Blöcke der Ereignisse einer Quelle: Zeile über ArchiveEvents.FromLine, ausgelagerte Ausgabe und
        /// Journal-result Block 0 (wie im Strang).</summary>
        public HashSet<int> Blocks(RowRef row, bool isAgentTranscript)
        {
            if (row.Line == 0 || IsJournal(row.File)) return [0];
            try
            {
                var line = new RawLine(row.Line, row.Offset, row.Length, ReadLine(row.File, row.Offset, row.Length));
                return ArchiveEvents.FromLine(line, isAgentTranscript).Select(e => e.Block).ToHashSet();
            }
            catch (Exception e) when (ArchiveCatalog.IsReadError(e))
            {
                return [];
            }
        }

        public string Raw(SourcedEvent e)
        {
            try
            {
                return e.Event.Kind == ArchiveEventKind.ToolOutput ? ReadWhole(e.FileRel) : ReadLine(e.FileRel, e.Event.Offset, e.Event.Length);
            }
            catch (Exception ex) when (ArchiveCatalog.IsReadError(ex))
            {
                return string.Empty;
            }
        }

        private string ReadWhole(string file)
        {
            using var s = src.Open(file);
            return ReadAll(s);
        }

        private string ReadLine(string file, long offset, int length)
        {
            using var s = src.Open(file);
            return ArchiveLineReader.ReadAt(s, offset, length);
        }

        private static bool IsJournal(string file) => file.EndsWith(@"\" + JournalName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Geöffneter Strang: Ereignisse mit Quelle, Einträge, Zuordnung Ereignis → Eintrag und Quelle → Ereignisse.</summary>
    private sealed class Strand
    {
        public Strand(IArchiveSource src, CatalogSession session, CatalogAgent agent, IReadOnlyList<SourcedEvent> events,
            IReadOnlyList<StrandItem> items, long generation, StrandFacts? facts = null)
        {
            Generation = generation;
            GitBranch = facts?.GitBranch;
            RunByToolUse = facts?.RunByToolUse ?? new Dictionary<string, string>();
            Src = src;
            Session = session;
            Agent = agent;
            Events = events;
            Items = items;
            ItemOf = new int[events.Count];
            foreach (var item in items)
                foreach (var e in item.Events) ItemOf[e] = item.Id;
            for (var i = 0; i < events.Count; i++)
            {
                var key = (events[i].FileRel, events[i].Event.Offset);
                if (!BySource.TryGetValue(key, out var list)) BySource[key] = list = [];
                list.Add(i);
            }
        }

        /// <summary>Erzeugungsnummer der Daten beim Lesen.</summary>
        public long Generation { get; }

        /// <summary>Letzter gitBranch in den Zeilen des Protokolls, sonst null.</summary>
        public string? GitBranch { get; }

        /// <summary>Lauf je Workflow-Aufruf.</summary>
        public IReadOnlyDictionary<string, string> RunByToolUse { get; }
        public IArchiveSource Src { get; }
        public CatalogSession Session { get; }
        public CatalogAgent Agent { get; }
        public IReadOnlyList<SourcedEvent> Events { get; }
        public IReadOnlyList<StrandItem> Items { get; }
        public int[] ItemOf { get; }
        public Dictionary<(string File, long Offset), List<int>> BySource { get; } = new(SourceKey.Comparer);

        /// <summary>Ein Ereignis je Quelle des Eintrags, in Reihenfolge seiner Ereignisse.</summary>
        public IEnumerable<SourcedEvent> Sources(int item)
        {
            var seen = new HashSet<(string File, long Offset)>(SourceKey.Comparer);
            foreach (var e in Items[item].Events)
                if (seen.Add((Events[e].FileRel, Events[e].Event.Offset))) yield return Events[e];
        }

        /// <summary>Teile des Eintrags (Zählung von Occurrence.Part, Kopf).</summary>
        /// <summary>Stammt der Teil aus einem Werkzeugergebnis bzw. einer ausgelagerten Ausgabe?
        /// Entscheidet das Ereignis des Eintrags mit derselben Quelle und demselben Block.</summary>
        public bool IsResultPart(int item, SourcePart part) =>
            Items[item].Events.Any(e => SameFile(Events[e].FileRel, part.File) && Events[e].Event.Offset == part.Offset
                                        && Events[e].Event.Block == part.Part.Block
                                        && Events[e].Event.Kind is ArchiveEventKind.ToolResult or ArchiveEventKind.ToolOutput
                                            or ArchiveEventKind.Rejected or ArchiveEventKind.Interrupted);

        public List<SourcePart> PartsOf(int item, SourceTexts texts)
        {
            var list = new List<SourcePart>();
            foreach (var source in Sources(item))
            {
                var blocks = Items[item].Events.Where(e => SameFile(Events[e].FileRel, source.FileRel) && Events[e].Event.Offset == source.Event.Offset)
                    .Select(e => Events[e].Event.Block).ToHashSet();
                var whole = source.Event.Kind == ArchiveEventKind.ToolOutput;
                var parts = texts.Parts(source.FileRel, source.Event.Offset, source.Event.Length, whole);
                for (var k = 0; k < parts.Count; k++)
                    if (blocks.Contains(parts[k].Block)) list.Add(new SourcePart(source.FileRel, source.Event.Offset, k, parts[k]));
            }
            return list;
        }
    }

    /// <summary>Schreiben in einer Transaktion (Verbindung des ArchiveStore) mit wiederverwendeten Befehlen.</summary>
    private sealed class Writer(SqliteConnection db, SqliteTransaction tx, Action<int, bool>? textHook = null) : IDisposable
    {
        private SqliteCommand? _insertEv, _insertFts, _indexed;

        public void Dispose()
        {
            _insertEv?.Dispose();
            _insertFts?.Dispose();
            _indexed?.Dispose();
        }

        public void Exec(string sql, params object?[] args) => ArchiveIndex.Exec(db, tx, sql, args);

        public (long Bytes, long Seen, int Lines)? Indexed(string rel)
        {
            _indexed ??= Prepare("SELECT bytes, seen, lines FROM indexed WHERE file = $a;", "$a");
            _indexed.Parameters[0].Value = rel;
            using var r = _indexed.ExecuteReader();
            return r.Read() ? (r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)) : null;
        }

        public void MarkIndexed(string rel, long bytes, long seen, int lines) =>
            Exec("INSERT OR REPLACE INTO indexed(file, bytes, seen, lines) VALUES($a, $b, $c, $d);", rel, bytes, seen, lines);

        public void DeleteFrom(string rel, long offset)
        {
            var rows = Longs(db, tx, "SELECT id FROM ev WHERE file = $a AND offset >= $b;", rel, offset);
            if (rows.Count == 0) return;
            DeleteFts(db, tx, rows);
            Exec("DELETE FROM ev WHERE file = $a AND offset >= $b;", rel, offset);
        }

        public long? LastTime(string rel, long before) =>
            Scalar(db, tx, "SELECT time FROM ev WHERE file = $a AND offset < $b ORDER BY offset DESC LIMIT 1;", rel, before) as long?;

        public void Insert(string agent, string file, int line, long offset, int length, ArchiveHitKinds kind, long? time, bool std, string text)
        {
            _insertEv ??= Prepare("INSERT INTO ev(agent, file, line, offset, length, kind, time, std) VALUES($a, $b, $c, $d, $e, $f, $g, $h) RETURNING id;",
                "$a", "$b", "$c", "$d", "$e", "$f", "$g", "$h");
            object?[] values = [agent, file, line, offset, length, (long)kind, time, std ? 1 : 0];
            for (var i = 0; i < values.Length; i++) _insertEv.Parameters[i].Value = values[i] ?? DBNull.Value;
            var id = (long)_insertEv.ExecuteScalar()!;
            _insertFts ??= Prepare("INSERT INTO fts(rowid, text) VALUES($a, $b);", "$a", "$b");
            _insertFts.Parameters[0].Value = id;
            _insertFts.Parameters[1].Value = text;
            textHook?.Invoke(text.Length, false);
            _insertFts.ExecuteNonQuery();
            textHook?.Invoke(text.Length, true);
        }

        /// <summary>Merkt, dass <paramref name="agent"/> auf eine ausgelagerte Ausgabe verweist (Zeit der Zeile).</summary>
        public void AddReference(string rel, string agent, long? time) =>
            Exec("INSERT OR IGNORE INTO outputs(file, agent, time) VALUES($a, $b, $c);", rel, agent, time);

        /// <summary>Vergisst die Verweise eines Agenten (sein Protokoll wird ab dem Anfang neu gelesen).</summary>
        public void ClearReferences(string agent) => Exec("DELETE FROM outputs WHERE agent = $a;", agent);

        /// <summary>Agenten, die auf die Ausgabe verweisen, mit der Zeit ihres Verweises.</summary>
        public Dictionary<string, long?> References(string rel)
        {
            using var cmd = Command(db, tx, "SELECT agent, time FROM outputs WHERE file = $a;", [rel]);
            using var r = cmd.ExecuteReader();
            var refs = new Dictionary<string, long?>(StringComparer.Ordinal);
            while (r.Read()) refs[r.GetString(0)] = r.IsDBNull(1) ? null : r.GetInt64(1);
            return refs;
        }

        /// <summary>Keys der Agenten einer Sitzung im Index.</summary>
        public List<string> Keys(string sessionId)
        {
            using var cmd = Command(db, tx, "SELECT key FROM agents WHERE session = $a;", [sessionId]);
            using var r = cmd.ExecuteReader();
            var keys = new List<string>();
            while (r.Read()) keys.Add(r.GetString(0));
            return keys;
        }

        private SqliteCommand Prepare(string sql, params string[] names)
        {
            var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            foreach (var n in names) cmd.Parameters.AddWithValue(n, DBNull.Value);
            cmd.Prepare();
            return cmd;
        }
    }
}
