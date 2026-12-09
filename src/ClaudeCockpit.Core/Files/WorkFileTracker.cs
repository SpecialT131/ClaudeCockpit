// WorkFileTracker.cs – Workfiles der Sitzung: welche Dateien welcher Agent geändert oder gelesen hat, mit Zeile zum
//                      Öffnen, Zählern und den gespeicherten Patches je Datei
// Stand: 2026-10-25
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Files;

public sealed class WorkFileTracker(string? root)
{
    /// <summary>Höchstens so viele Dateien; älteste nur gelesene fallen zuerst weg.</summary>
    public const int MaxFiles = 2000;

    /// <summary>Gespeicherte Patches je Datei.</summary>
    public const int MaxChangesPerFile = 20;

    /// <summary>Diff-Zeilen aller gespeicherten Patches zusammen.</summary>
    internal const int MaxStoredDiffLines = 100_000;

    /// <summary>Zeichen (Länge der <see cref="DiffLine.Text"/>) aller gespeicherten Patches zusammen: Bei langen Zeilen begrenzt das den Speicher, nicht <see cref="MaxStoredDiffLines"/>.</summary>
    public const int MaxStoredDiffChars = 10_000_000;

    /// <summary>Gemerkte <c>tool_use_id</c>.</summary>
    internal const int MaxRememberedToolUseIds = 20_000;

    private const string Created = "created", Modified = "modified", Staged = "staged", ReadKind = "read";

    private readonly string? _root = UrlPolicy.CheckLocalPath(root);
    private readonly Dictionary<string, FileRecord> _files = new(SessionPaths.PathComparer);
    private readonly Dictionary<string, AgentCounts> _counts = new(StringComparer.Ordinal);
    private readonly LinkedList<StoredChange> _stored = new();   // alle gespeicherten Änderungen, älteste zuerst
    private int _storedLines;
    private long _storedChars;
    private readonly HashSet<FileRecord> _hasChangesFlips = [];   // HasChanges wechselte seit TakeHasChangesFlips
    private readonly HashSet<string> _seenIds = new(StringComparer.Ordinal);
    private readonly Queue<string> _seenOrder = new();
    private long _seq;

    /// <summary>Geprüfte Wurzel (Arbeitsordner der Sitzung) oder null.</summary>
    public string? Root => _root;

    /// <summary>Steigt bei jeder Übernahme und jedem Verdrängen.</summary>
    public int Version { get; private set; }

    /// <summary>Zeile der zuletzt übernommenen Änderung (Regel wie <see cref="WorkFileTouch.Line"/>, auch „ohne Patch
    /// die bisherige“); 0 vor der ersten. Für <c>AutoOpenRequest</c> direkt nach einem <see cref="RecordChange"/> mit
    /// true.</summary>
    internal int LastChangeLine { get; private set; }

    /// <summary>Übernimmt eine Änderung: Pfad nach <see cref="UrlPolicy.CheckLocalPath"/>, je <c>tool_use_id</c>
    /// einmal; false = nichts übernommen.</summary>
    public bool RecordChange(WorkFileChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (UrlPolicy.CheckLocalPath(change.RawPath) is not { } path || !Remember(change.ToolUseId)) return false;

        var kind = change.Staged ? Staged : change.WriteType == "create" ? Created : Modified;
        var patch = change.Patch is { Count: > 0 } p ? p : null;
        var content = kind == Created && patch is null ? change.CreatedContent : null;
        var (added, removed) = patch is not null ? CountPatch(patch) : (content is null ? 0 : DiffBuilder.CountLines(content), 0);

        var file = FileFor(path);
        var touch = TouchFor(file, change.AgentId, out var isNew);
        var counts = CountsOf(change.AgentId);
        if (isNew) counts.Changed++;
        else if (touch.Change is null) { counts.ReadOnly--; counts.Changed++; }

        var changes = touch.Change ??= new Accesses();
        var line = kind == Created ? 1 : patch is not null ? patch[0].FirstChangedLine : changes.Count > 0 ? changes.Line : 1;
        var seq = ++_seq;
        changes.Add(change.At, seq, change.SessionId, line);
        changes.Added += added;
        changes.Removed += removed;
        changes.Strength = Math.Max(changes.Strength, Strength(kind));
        file.LastChange = new Stamp(change.At, seq);
        file.LastAccess = new Stamp(change.At, seq);

        var diff = patch is not null ? DiffBuilder.FromPatch(patch) : content is not null ? DiffBuilder.FromContent(content) : [];
        if (diff.Count > 0) Store(new StoredChange(file, change.AgentId, kind, change.At, added, removed, line, diff));
        LastChangeLine = line;
        Version++;
        return true;
    }

    /// <summary>Übernimmt einen Lesezugriff wie <see cref="RecordChange"/>; ein Lesen nach einer Änderung ändert die Art
    /// der Datei nicht.</summary>
    public bool RecordRead(WorkFileRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (UrlPolicy.CheckLocalPath(read.RawPath) is not { } path || !Remember(read.ToolUseId)) return false;

        var file = FileFor(path);
        var touch = TouchFor(file, read.AgentId, out var isNew);
        if (isNew) CountsOf(read.AgentId).ReadOnly++;
        var seq = ++_seq;
        (touch.Read ??= new Accesses()).Add(read.At, seq, read.SessionId, Math.Max(1, read.Offset ?? 1));
        file.LastAccess = new Stamp(read.At, seq);
        Version++;
        return true;
    }

    /// <summary>Alle Dateien, nach <c>(LastChanged ?? Last)</c> absteigend; ohne Lesezugriffe bei
    /// <paramref name="includeReads"/> false (nur gelesene Dateien fehlen dann ganz).</summary>
    public WorkFileSnapshot Snapshot(Func<string, string> nameOf, Func<string?, bool> isCurrentSession, bool includeReads, DateTimeOffset now) =>
        new(_root, Entries(null, nameOf, isCurrentSession, includeReads), Version, now);

    /// <summary>Dateien eines Agenten; jeder Eintrag trägt nur dessen Touch, Zähler und Art aus diesem Touch.
    /// <c>HasChanges</c> gilt für die Datei (die Ansicht „Änderungen“ zeigt alle Patches der Datei).</summary>
    public IReadOnlyList<WorkFileEntry> ForAgent(string agentId, Func<string, string> nameOf, Func<string?, bool> isCurrentSession, bool includeReads)
    {
        ArgumentNullException.ThrowIfNull(agentId);
        return Entries(agentId, nameOf, isCurrentSession, includeReads);
    }

    /// <summary>(geänderte Dateien, nur gelesene Dateien) eines Agenten; unbekannt → (0, 0).</summary>
    public (int Changed, int Read) CountsFor(string agentId) =>
        _counts.TryGetValue(agentId, out var c) ? (c.Changed, c.ReadOnly) : (0, 0);

    /// <summary>Gespeicherte Patches einer Datei, neueste zuerst; unbekannt → null, bekannt ohne gespeicherte
    /// Patches → leere Liste. <paramref name="checkedPath"/> muss geprüft sein.</summary>
    public FileChanges? Changes(string checkedPath, Func<string, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(nameOf);
        if (!_files.TryGetValue(checkedPath, out var file)) return null;
        var list = new List<FileChange>(file.Stored.Count);
        for (var i = file.Stored.Count - 1; i >= 0; i--)
        {
            var s = file.Stored[i];
            list.Add(new FileChange(s.AgentId, nameOf(s.AgentId), s.Kind, s.At, s.Added, s.Removed, s.Line, s.Diff));
        }
        return new FileChanges(file.Path, list, file.Truncated);
    }

    /// <summary>Ist der geprüfte Pfad ein Workfile (geändert oder gelesen)? Vergleich mit
    /// <see cref="SessionPaths.PathComparer"/>.</summary>
    public bool IsWorkfile(string checkedPath) => _files.ContainsKey(checkedPath);

    /// <summary>Kennungen der Agenten („main“ eingeschlossen, ändernde und lesende) mit einem Touch auf einer Datei, deren
    /// <see cref="WorkFileEntry.HasChanges"/> seit dem letzten Aufruf zwischen false und true wechselte (erster Patch
    /// gespeichert, letzter verdrängt); leert die Liste. Ihr <c>AgentDetail.Files</c> sieht dann anders aus, ohne dass
    /// sich ihre Zähler ändern. Verdrängte Dateien fehlen: Deren Agenten ändern ihre Zähler.</summary>
    internal IReadOnlyCollection<string> TakeHasChangesFlips()
    {
        if (_hasChangesFlips.Count == 0) return [];
        var agents = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in _hasChangesFlips) agents.UnionWith(file.Touches.Keys);
        _hasChangesFlips.Clear();
        return agents;
    }

    /// <summary>Kennungen der Agenten, die die Datei geändert haben („main“ eingeschlossen), nach der letzten Änderung
    /// absteigend; nur lesende Agenten nicht. Endet <paramref name="checkedPath"/> mit „\“, ist er ein Ordner: die
    /// Agenten aller Dateien darunter, auch in Unterordnern (Ordnergrenze wie <see cref="SessionPaths.IsUnder"/>, also
    /// <see cref="SessionPaths.PathComparer"/>), je Agent einmal nach seiner letzten Änderung dort. <paramref name="checkedPath"/> muss geprüft sein.</summary>
    public IReadOnlyList<string> AgentsOf(string checkedPath)
    {
        ArgumentNullException.ThrowIfNull(checkedPath);
        if (checkedPath.EndsWith('\\')) return AgentsUnder(checkedPath);
        if (!_files.TryGetValue(checkedPath, out var file)) return [];
        return file.Touches.Values.Where(t => t.Change is not null)
            .OrderByDescending(t => t.Change!.Last).ThenByDescending(t => t.Change!.LastSeq)
            .Select(t => t.AgentId).ToList();
    }

    /// <summary><see cref="AgentsOf"/> für einen Ordner (mit „\“ am Ende): letzte Änderung je Agent über alle Dateien
    /// darunter, absteigend (gleiche Zeit: zuletzt eingetroffen zuerst, wie bei einer Datei).</summary>
    private List<string> AgentsUnder(string checkedFolder)
    {
        var latest = new Dictionary<string, Stamp>(StringComparer.Ordinal);
        foreach (var file in _files.Values)
        {
            if (!SessionPaths.IsUnder(file.Path, checkedFolder)) continue;
            foreach (var touch in file.Touches.Values)
            {
                if (touch.Change is not { } change) continue;
                var stamp = new Stamp(change.Last, change.LastSeq);
                if (!latest.TryGetValue(touch.AgentId, out var known) || Later(stamp, known) > 0) latest[touch.AgentId] = stamp;
            }
        }
        return latest.OrderByDescending(p => p.Value.At).ThenByDescending(p => p.Value.Seq).Select(p => p.Key).ToList();
    }

    // ------------------------------------------------------------------ Aufbau der Einträge

    private List<WorkFileEntry> Entries(string? agentId, Func<string, string> nameOf, Func<string?, bool> isCurrentSession, bool includeReads)
    {
        ArgumentNullException.ThrowIfNull(nameOf);
        ArgumentNullException.ThrowIfNull(isCurrentSession);
        var entries = new List<(WorkFileEntry Entry, Stamp Order)>();
        var views = new List<TouchView>();
        foreach (var file in _files.Values)
        {
            views.Clear();
            if (agentId is null)
            {
                foreach (var t in file.Touches.Values)
                    if (View(t, includeReads, nameOf, isCurrentSession) is { } v) views.Add(v);
            }
            else if (file.Touches.TryGetValue(agentId, out var own) && View(own, includeReads, nameOf, isCurrentSession) is { } v)
            {
                views.Add(v);
            }
            if (views.Count > 0) entries.Add(EntryOf(file, views));
        }
        entries.Sort((x, y) => Later(y.Order, x.Order));
        return entries.ConvertAll(e => e.Entry);
    }

    /// <summary>Ein Touch, wie er angezeigt wird; null, wenn ohne Lesezugriffe nichts bleibt.</summary>
    private static TouchView? View(Touch t, bool includeReads, Func<string, string> nameOf, Func<string?, bool> isCurrentSession)
    {
        var changes = t.Change;
        var reads = includeReads ? t.Read : null;
        if (changes is null && reads is null) return null;

        var latest = changes is null ? reads! : reads is null || changes.LastSeq > reads.LastSeq ? changes : reads;
        var first = changes is null ? reads!.First : reads is null || changes.First <= reads.First ? changes.First : reads.First;
        var last = changes is null ? reads!.Last : reads is null || changes.Last >= reads.Last ? changes.Last : reads.Last;
        var touch = new WorkFileTouch(
            AgentId: t.AgentId,
            Name: nameOf(t.AgentId),
            Kind: changes is null ? ReadKind : KindOf(changes.Strength),
            First: first,
            Last: last,
            Count: (changes?.Count ?? 0) + (reads?.Count ?? 0),
            Added: changes?.Added ?? 0,
            Removed: changes?.Removed ?? 0,
            Line: changes?.Line ?? reads!.Line,
            SessionId: latest.Session,
            CurrentSession: isCurrentSession(latest.Session));
        return new TouchView(touch, new Stamp(last, latest.LastSeq), changes);
    }

    private (WorkFileEntry Entry, Stamp Order) EntryOf(FileRecord file, List<TouchView> views)
    {
        views.Sort((x, y) => Later(y.Order, x.Order));
        TouchView? lastChange = null;
        int count = 0, added = 0, removed = 0, strength = -1;
        var current = false;
        DateTimeOffset first = views[0].Touch.First, last = views[0].Touch.Last;
        foreach (var v in views)
        {
            count += v.Touch.Count;
            added += v.Touch.Added;
            removed += v.Touch.Removed;
            current |= v.Touch.CurrentSession;
            strength = Math.Max(strength, v.Changes is null ? 0 : v.Changes.Strength);
            if (v.Touch.First < first) first = v.Touch.First;
            if (v.Touch.Last > last) last = v.Touch.Last;
            if (v.Changes is not null && (lastChange is null || Later(ChangeStamp(v), ChangeStamp(lastChange.Value)) > 0)) lastChange = v;
        }
        // Zeile: letzte Änderung, sonst der zuletzt berührte Touch (views[0] nach dem Sortieren).
        var line = lastChange?.Changes!.Line ?? views[0].Touch.Line;
        var lastChanged = lastChange?.Changes!.Last;
        var entry = new WorkFileEntry(
            Path: file.Path,
            RelPath: SessionPaths.Relative(file.Path, _root),
            Kind: KindOf(strength),
            First: first,
            Last: last,
            LastChanged: lastChanged,
            Count: count,
            Added: added,
            Removed: removed,
            Line: line,
            HasChanges: file.Stored.Count > 0,
            CurrentSession: current,
            Touches: views.ConvertAll(v => v.Touch));
        return (entry, lastChange is { } c ? ChangeStamp(c) : views[0].Order);
    }

    private static Stamp ChangeStamp(TouchView v) => new(v.Changes!.Last, v.Changes.LastSeq);

    /// <summary>Positiv, wenn <paramref name="a"/> später ist (Zeit, dann Reihenfolge des Eintreffens).</summary>
    private static int Later(Stamp a, Stamp b)
    {
        var byTime = a.At.CompareTo(b.At);
        return byTime != 0 ? byTime : a.Seq.CompareTo(b.Seq);
    }

    // ------------------------------------------------------------------ Speicher und Grenzen

    private bool Remember(string? toolUseId)
    {
        if (string.IsNullOrEmpty(toolUseId)) return true;
        if (!_seenIds.Add(toolUseId)) return false;
        _seenOrder.Enqueue(toolUseId);
        if (_seenOrder.Count > MaxRememberedToolUseIds) _seenIds.Remove(_seenOrder.Dequeue());
        return true;
    }

    private FileRecord FileFor(string path)
    {
        if (_files.TryGetValue(path, out var file)) return file;
        if (_files.Count >= MaxFiles) EvictFile();
        file = new FileRecord(path);
        _files.Add(path, file);
        return file;
    }

    private static Touch TouchFor(FileRecord file, string agentId, out bool isNew)
    {
        isNew = !file.Touches.TryGetValue(agentId, out var touch);
        if (isNew) file.Touches.Add(agentId, touch = new Touch(agentId));
        return touch!;
    }

    private AgentCounts CountsOf(string agentId)
    {
        if (!_counts.TryGetValue(agentId, out var c)) _counts.Add(agentId, c = new AgentCounts());
        return c;
    }

    /// <summary>Verdrängt eine Datei: die nur gelesene mit dem ältesten Last, sonst die geänderte mit dem ältesten
    /// LastChanged.</summary>
    private void EvictFile()
    {
        FileRecord? onlyRead = null, changed = null;
        foreach (var f in _files.Values)
        {
            if (f.LastChange is not { } lastChange)
            {
                if (onlyRead is null || Later(onlyRead.LastAccess, f.LastAccess) > 0) onlyRead = f;
            }
            else if (changed is null || Later(changed.LastChange!.Value, lastChange) > 0)
            {
                changed = f;
            }
        }
        if ((onlyRead ?? changed) is not { } victim) return;

        foreach (var t in victim.Touches.Values)
        {
            var counts = CountsOf(t.AgentId);
            if (t.Change is not null) counts.Changed--;
            else counts.ReadOnly--;
            if (counts is { Changed: 0, ReadOnly: 0 }) _counts.Remove(t.AgentId);
        }
        foreach (var s in victim.Stored)
        {
            _stored.Remove(s.Node!);
            _storedLines -= s.Diff.Count;
            _storedChars -= s.Chars;
        }
        _files.Remove(victim.Path);
        _hasChangesFlips.Remove(victim);   // ihre Agenten ändern die Zähler (SyncFileAgents im AgentTracker)
        Version++;
    }

    private void Store(StoredChange change)
    {
        change.Node = _stored.AddLast(change);
        change.File.Stored.Add(change);
        if (change.File.Stored.Count == 1) _hasChangesFlips.Add(change.File);   // HasChanges: false → true
        _storedLines += change.Diff.Count;
        _storedChars += change.Chars;
        if (change.File.Stored.Count > MaxChangesPerFile) Drop(change.File.Stored[0]);
        while ((_storedLines > MaxStoredDiffLines || _storedChars > MaxStoredDiffChars) && _stored.First is { } oldest) Drop(oldest.Value);
    }

    /// <summary>Entfernt eine gespeicherte Änderung (älteste zuerst); die Datei gilt danach als gekürzt.</summary>
    private void Drop(StoredChange change)
    {
        change.File.Stored.Remove(change);
        if (change.File.Stored.Count == 0) _hasChangesFlips.Add(change.File);   // HasChanges: true → false
        _stored.Remove(change.Node!);
        _storedLines -= change.Diff.Count;
        _storedChars -= change.Chars;
        change.File.Truncated = true;
        Version++;
    }

    private static (int Added, int Removed) CountPatch(IReadOnlyList<PatchHunk> patch)
    {
        int added = 0, removed = 0;
        foreach (var h in patch)
        {
            foreach (var l in h.Lines)
            {
                if (l.StartsWith('+')) added++;
                else if (l.StartsWith('-')) removed++;
            }
        }
        return (added, removed);
    }

    private static int Strength(string kind) => kind switch { Created => 3, Modified => 2, Staged => 1, _ => 0 };

    private static string KindOf(int strength) => strength switch { 3 => Created, 2 => Modified, 1 => Staged, _ => ReadKind };

    // ------------------------------------------------------------------ Datensätze

    private readonly record struct Stamp(DateTimeOffset At, long Seq);

    private readonly record struct TouchView(WorkFileTouch Touch, Stamp Order, Accesses? Changes);

    private sealed class FileRecord(string path)
    {
        public string Path { get; } = path;
        public Dictionary<string, Touch> Touches { get; } = new(StringComparer.Ordinal);
        public List<StoredChange> Stored { get; } = [];
        public bool Truncated { get; set; }
        public Stamp? LastChange { get; set; }
        public Stamp LastAccess { get; set; }
    }

    /// <summary>Zugriffe eines Agenten auf eine Datei, Änderungen und Lesezugriffe getrennt.</summary>
    private sealed class Touch(string agentId)
    {
        public string AgentId { get; } = agentId;
        public Accesses? Change { get; set; }
        public Accesses? Read { get; set; }
    }

    /// <summary>Zugriffe einer Sorte: Zahl, erste und letzte Zeit, Sitzung und Zeile des zuletzt eingetroffenen.</summary>
    private sealed class Accesses
    {
        public int Count { get; private set; }
        public DateTimeOffset First { get; private set; }
        public DateTimeOffset Last { get; private set; }
        public long LastSeq { get; private set; }
        public string? Session { get; private set; }
        public int Line { get; private set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public int Strength { get; set; }

        public void Add(DateTimeOffset at, long seq, string? session, int line)
        {
            if (Count == 0 || at < First) First = at;
            if (Count == 0 || at > Last) Last = at;
            Count++;
            LastSeq = seq;
            Session = session;
            Line = line;
        }
    }

    private sealed class StoredChange(FileRecord file, string agentId, string kind, DateTimeOffset at, int added, int removed, int line, IReadOnlyList<DiffLine> diff)
    {
        public FileRecord File { get; } = file;
        public string AgentId { get; } = agentId;
        public string Kind { get; } = kind;
        public DateTimeOffset At { get; } = at;
        public int Added { get; } = added;
        public int Removed { get; } = removed;
        public int Line { get; } = line;
        public IReadOnlyList<DiffLine> Diff { get; } = diff;
        /// <summary>Zeichen der Diff-Zeilen (Länge der Texte) für <see cref="MaxStoredDiffChars"/>.</summary>
        public long Chars { get; } = diff.Sum(l => (long)l.Text.Length);
        public LinkedListNode<StoredChange>? Node { get; set; }
    }

    private sealed class AgentCounts
    {
        public int Changed { get; set; }
        public int ReadOnly { get; set; }
    }
}
