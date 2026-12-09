// ArchiveRequests.cs – Antworten auf die Anfragen der Archivseite
// Zweck: Die Logik hinter dem Archivfenster ohne Fenster (testbar): Suche, Sitzungsliste, Ansicht eines Agenten,
//        Fundstellen mit Ausschnitten, Rohdaten, gepackte Archive, Ablageorte. Jede Methode liefert eine fertige JSON-Zeile; das Fenster ruft sie auf dem Thread-Pool und schickt die Zeile an
//        die Senke der Seite.
// Stand: 2026-12-07
using System.Security.Cryptography;
using System.Text;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Eine Fundstelle für die Seite: wie <see cref="Occurrence"/>, dazu Feld des Eintrags und Stelle darin
/// (UTF-16-Zeichen; null = nicht zugeordnet).</summary>
public sealed record ArchiveOccurrence(int Item, int Part, int Start, int Length, string? Field, int? At);

/// <summary>Fundstellen eines Agenten und Ausschnitt für eine sichtbare Zeile der Trefferliste.</summary>
public sealed record ArchiveCount(string Key, int Count, string? Snippet);

/// <summary>Eine Zip-Datei im Ordner <c>gepackt</c> eines Ablageorts.</summary>
public sealed record ArchivePackedFile(string Path, string Name, string Folder, DateOnly? From, DateOnly? To, long Bytes);

/// <summary>Ergebnis eines Packens über alle Orte (je Ort ein <see cref="PackResult"/>) oder dessen Fehler.</summary>
public sealed record ArchivePackOutcome(IReadOnlyList<string> Zips, int Sessions, long ZipBytes, bool Cancelled, int Leftovers, string? Error)
{
    public static ArchivePackOutcome From(IReadOnlyList<PackResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        return new ArchivePackOutcome(
            results.Where(r => !r.Cancelled && r.ZipPath.Length > 0).Select(r => r.ZipPath).ToList(),
            results.Where(r => !r.Cancelled).Sum(r => r.Sessions),
            results.Where(r => !r.Cancelled).Sum(r => r.ZipBytes),
            results.Any(r => r.Cancelled),
            results.Sum(r => r.Leftovers),
            null);
    }
}

/// <summary>Ein Ablageort für den Dialog „Ablageorte …“: <c>Kind</c> = <c>default</c>, <c>project</c> oder
/// <c>former</c>; <c>Project</c> nur bei <c>project</c>. <c>State</c> einer der <see cref="ArchiveLocationStates"/>,
/// <c>Sessions</c> = Sitzungen im Archiv des Orts (null = kein Archiv oder nicht lesbar).</summary>
public sealed record ArchiveLocationRow(string Kind, string? Project, string Folder, bool HasArchive, long? Bytes, long? FreeBytes, string? Drive,
    string State = ArchiveLocationStates.Running, int? Sessions = null);

/// <summary>Größe und Sitzungen des Archivs an einem Ort (<see cref="ArchiveRequests.PlaceFacts"/>); null = nicht lesbar.</summary>
public sealed record ArchivePlaceFacts(long? Bytes, int? Sessions);

public sealed class ArchiveRequests
{
    public static string ChangedText => ArchiveTexts.Current.ChangedText;
    public static string FailedText => ArchiveTexts.Current.FailedText;
    public static string UnknownAgentText => ArchiveTexts.Current.UnknownAgentText;

    /// <summary>Agenten bzw. Sitzungen je Index und Seite.</summary>
    public const int DefaultPageSize = 200;

    /// <summary>Agenten bzw. Sitzungen je Index und Seite; in Tests kleiner.</summary>
    internal int PageSize { get; init; } = DefaultPageSize;

    /// <summary>Freigeben abseits des Aufrufers (Standard: Thread-Pool); in Tests ersetzt.</summary>
    internal Func<Action, Task> Release { get; init; } = action => Task.Run(action);

    /// <summary>Cursor eines Orts ohne gezeigte Zeile auf der ersten Seite: „von vorn“.</summary>
    private const string StartCursor = "*";

    private readonly HashSet<string> _disposedLogged = new(StringComparer.Ordinal);   // je Typ einmal

    /// <summary>Ticket für Suche und Sitzungsliste: auf dem UI-Thread beim Eingang der Nachricht holen. Bricht
    /// die laufende Suche, Sitzungsliste und Zählung ab; die Arbeit läuft danach mit dem Ticket auf dem Thread-Pool.</summary>
    public CancellationToken BeginList() => Begin(ref _list, alsoCounts: true);

    /// <summary>Ticket für eine Zählung (archive-counts), wie <see cref="BeginList"/>; bricht nur die laufende Zählung ab.</summary>
    public CancellationToken BeginCounts() => Begin(ref _counts, alsoCounts: false);

    /// <summary>Quelle umschalten wie <see cref="UsePacked"/> und das vorige gepackte Archiv abseits des Aufrufers freigeben.</summary>
    public Task SwitchPacked(PackedArchive? next)
    {
        PackedArchive? previous;
        lock (_gate)
        {
            previous = _packed;
            _packed = next;
            _list?.Cancel();
            _counts?.Cancel();
        }
        return previous is null || ReferenceEquals(previous, next) ? Task.CompletedTask : ReleaseAsync(previous);
    }

    /// <summary>Gibt <paramref name="item"/> abseits des Aufrufers frei (Thread-Pool); ein Fehler kommt nur ins Protokoll.</summary>
    public Task ReleaseAsync(IDisposable? item)
    {
        if (item is null) return Task.CompletedTask;
        return Release(() =>
        {
            try
            {
                item.Dispose();
            }
            catch (Exception ex)
            {
                _log?.Invoke($"Archiv: Freigeben gescheitert ({ex.GetType().Name})."); // de: Protokoll
            }
        });
    }

    /// <summary>Text für die Seite: der Text einer eigenen Verweigerung
    /// (<see cref="ArchiveRefusalException"/>, erkannt am Typ, nie am Wortlaut), sonst null – dann gelten der Ersatztext und
    /// das Protokoll des Aufrufers (Systemmeldungen, Programmfehler).</summary>
    public static string? RefusalText(Exception ex) => ex is ArchiveRefusalException refusal ? refusal.Refusal.Text : null;

    /// <summary>Antworten, wenn eine Anfrage scheitert.</summary>
    public static string PackPreviewFailed(DateOnly from, DateOnly to) => HostMessages.ArchivePackPreview(new PackPreview(from, to, [], 0, 0, null), FailedText);

    public static string PackedListFailed(PackedArchive? current) => HostMessages.ArchivePacked(null, current, null, FailedText);

    public static string LocationsFailed() => HostMessages.ArchiveLocationsList(false, null, false, null, [], [], FailedText);

    private readonly Func<IReadOnlyList<ArchiveIndex>> _live;
    private readonly Action<string>? _log;
    private readonly Lock _gate = new();
    private PackedArchive? _packed;
    private CancellationTokenSource? _list;     // Suche und Sitzungsliste: die neueste gewinnt
    private CancellationTokenSource? _counts;   // Fundstellen und Ausschnitte der sichtbaren Zeilen

    /// <param name="live">Indizes der Orte (ArchiveService.LiveIndexes), vor jeder Anfrage neu gelesen.</param>
    /// <param name="log">Protokoll (nur feste Texte, Typen); null = keins.</param>
    public ArchiveRequests(Func<IReadOnlyList<ArchiveIndex>> live, Action<string>? log = null)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _log = log;
    }

    /// <summary>Das geöffnete gepackte Archiv (Quelle aller Anfragen) oder null (laufendes Archiv).</summary>
    public PackedArchive? Packed
    {
        get
        {
            lock (_gate) return _packed;
        }
    }

    /// <summary>Quelle umschalten: ein gepacktes Archiv bis <c>UsePacked(null)</c>; laufende Anfragen brechen ab.
    /// Freigeben bleibt beim Aufrufer.</summary>
    public void UsePacked(PackedArchive? packed)
    {
        lock (_gate)
        {
            _packed = packed;
            _list?.Cancel();
            _counts?.Cancel();
        }
    }

    // ── Suche ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary><c>archive-results</c>; bei einem Begriff unter 3 Zeichen mit <see cref="ArchiveQuery.TooShort"/> statt
    /// Treffern. null = von einer neueren Suche abgelöst.</summary>
    public string? Search(ArchiveSearchRequest r) => Search(r, BeginList());

    /// <summary>Wie <see cref="Search(ArchiveSearchRequest)"/> mit dem Ticket, das das Fenster beim Eingang der Nachricht
    /// auf dem UI-Thread geholt hat: ein abgelöstes Ticket liefert null, auch wenn
    /// die Arbeit erst nach der neueren auf dem Thread-Pool beginnt.</summary>
    public string? Search(ArchiveSearchRequest r, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (ct.IsCancellationRequested) return null;
        var q = ArchiveQuery.Parse(r.Query);
        if (q.Error is not null || q.IsEmpty)
            return HostMessages.ArchiveResults(r, [], 0, null, q.Error);
        return Run("archive-search", ct, () =>
        {
            var cursors = ReadCursor(r.Cursor);
            var filter = new ArchiveFilter(null, r.From, r.To, r.Project);
            var found = new List<AgentHit>();
            var standardOnly = 0;
            var next = new List<(string Tag, string Cursor)>();
            foreach (var index in Sources())
            {
                var tag = Tag(index);
                string? cursor = null;
                if (cursors is not null && !cursors.TryGetValue(tag, out cursor)) continue;
                cursor = OwnCursor(cursor);
                if (r.Standard)
                {
                    found.AddRange(index.StandardOnly(q, filter, cursor, PageSize, ct));
                    continue;
                }
                var page = index.Search(q, filter, cursor, PageSize, ct);
                found.AddRange(page.Hits);
                standardOnly += page.StandardOnlyAgents;
                if (page.Next is { } n) next.Add((tag, n));
            }
            var hits = UniqueHits(found);
            return HostMessages.ArchiveResults(r, hits, r.Standard ? hits.Count : standardOnly, WriteCursor(next), null);
        }, error => HostMessages.ArchiveResults(r, [], 0, null, error));
    }

    /// <summary><c>archive-sessions-list</c>; auf der ersten Seite (ohne Cursor) dazu die Projekte aller Orte für den Filter.
    /// null = abgelöst.</summary>
    public string? Sessions(ArchiveSessionsRequest r) => Sessions(r, BeginList());

    /// <summary>Wie <see cref="Sessions(ArchiveSessionsRequest)"/> mit dem Ticket vom UI-Thread. Mehrere Orte: gemeinsame Grenze = jüngste letzte Zeile unter den Orten mit Folgeseite; gezeigt wird nur, was nicht älter ist,
    /// und der Cursor je Ort setzt hinter seiner letzten gezeigten Zeile fort (<c>last|id</c>; ein Ort ohne gezeigte Zeile
    /// mit seinem bisherigen Cursor bzw. <c>*</c> = von vorn). So bleibt die Liste über Seiten hinweg nach Zeit geordnet.</summary>
    public string? Sessions(ArchiveSessionsRequest r, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (ct.IsCancellationRequested) return null;
        return Run("archive-sessions", ct, () =>
        {
            var cursors = ReadCursor(r.Cursor);
            var filter = new ArchiveFilter(null, r.From, r.To, r.Project);
            var parts = new List<(string Tag, IReadOnlyList<SessionRow> Rows, bool More, string? Incoming)>();
            var sources = Sources();
            foreach (var index in sources)
            {
                var tag = Tag(index);
                string? cursor = null;
                if (cursors is not null && !cursors.TryGetValue(tag, out cursor)) continue;
                cursor = OwnCursor(cursor);
                var page = index.Sessions(filter, cursor, PageSize, ct);
                parts.Add((tag, page.Rows, page.Next is not null, cursor));
            }
            var boundary = parts.Where(p => p.More && p.Rows.Count > 0).Select(p => RowKey(p.Rows[^1]))
                .Aggregate(((long Last, string Id)?)null, (best, k) => best is null || CompareKeys(k, best.Value) > 0 ? k : best);
            var rows = new List<SessionRow>();
            var next = new List<(string Tag, string Cursor)>();
            foreach (var (tag, page, more, incoming) in parts)
            {
                var kept = boundary is { } b ? page.Where(s => CompareKeys(RowKey(s), b) >= 0).ToList() : page.ToList();
                rows.AddRange(kept);
                if (!more && kept.Count == page.Count) continue;   // dieser Ort ist fertig
                next.Add((tag, kept.Count > 0 ? SessionCursor(kept[^1]) : incoming ?? StartCursor));
            }
            var unique = rows.GroupBy(s => s.SessionId, StringComparer.Ordinal)
                .Select(g => g.Aggregate((a, b) => Nullable.Compare(b.Last, a.Last) > 0 ? b : a))
                .OrderByDescending(RowKey, Comparer<(long Last, string Id)>.Create(CompareKeys))
                .ToList();
            IReadOnlyList<ArchiveProjectEntry>? projects = null;
            if (r.Cursor is null)
            {
                ct.ThrowIfCancellationRequested();
                projects = sources.SelectMany(i => i.Projects())
                    .GroupBy(p => (p.Dir, p.Project))
                    .Select(g => g.Aggregate((a, b) => Nullable.Compare(b.Last, a.Last) > 0 ? b : a))
                    .OrderByDescending(p => p.Last).ThenBy(p => p.Dir, StringComparer.Ordinal)
                    .ToList();
            }
            return HostMessages.ArchiveSessionsList(r, unique, WriteCursor(next), projects, null);
        }, error => HostMessages.ArchiveSessionsList(r, [], null, null, error));
    }

    // ── Agent, Fundstellen, Rohdaten ─────────────────────────────────────────────────────────────────────────

    /// <summary><c>archive-agent-view</c>: Kopf, Familie, Strang, Dateien und – mit Suchbegriff – die Fundstellen samt Feld
    /// und Stelle. Unbekannt → <see cref="UnknownAgentText"/>.</summary>
    public string Agent(ArchiveAgentRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Run("archive-agent", CancellationToken.None, () =>
        {
            var q = r.Query is null ? null : ArchiveQuery.Parse(r.Query);
            var index = Owner(Sources(), SessionOf(r.Key));
            var view = index?.OpenAgent(r.Key, q is { Error: null, IsEmpty: false } ? q : null);
            if (index is null || view is null)
                return HostMessages.ArchiveAgentView(r.Key, r.Query, null, [], UnknownAgentText);
            // Je Eintrag einmal: Teile mit Herkunft, gefaltete Felder, gefaltete Teile und ihre Stellen.
            var contexts = new Dictionary<int, Locator>();
            var located = new List<ArchiveOccurrence>(view.Occurrences.Count);
            foreach (var o in view.Occurrences)
            {
                if (o.Item < 0 || o.Item >= view.Items.Count) continue;
                if (!contexts.TryGetValue(o.Item, out var locator))
                    contexts[o.Item] = locator = new Locator(view.Items[o.Item], index.ItemPartsWithOrigin(r.Key, o.Item));
                var (field, at) = locator.Locate(o.Part, o.Start, o.Length);
                located.Add(new ArchiveOccurrence(o.Item, o.Part, o.Start, o.Length, field, at));
            }
            return HostMessages.ArchiveAgentView(r.Key, r.Query, view, located, q?.Error);
        }, error => HostMessages.ArchiveAgentView(r.Key, r.Query, null, [], error))!;
    }

    /// <summary><c>archive-counts-result</c>: je Schlüssel die genaue Zahl der Fundstellen und der Ausschnitt, nur
    /// für die angefragten (sichtbaren) Zeilen. null = abgelöst (neue Zählung oder neue Suche).</summary>
    public string? Counts(ArchiveCountsRequest r) => Counts(r, BeginCounts());

    /// <summary>Wie <see cref="Counts(ArchiveCountsRequest)"/> mit dem Ticket vom UI-Thread.</summary>
    public string? Counts(ArchiveCountsRequest r, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (ct.IsCancellationRequested) return null;
        var q = ArchiveQuery.Parse(r.Query);
        if (q.Error is not null || q.IsEmpty)
            return HostMessages.ArchiveCounts(r.Query, r.Keys.Select(k => new ArchiveCount(k, 0, null)).ToList(), q.Error);
        return Run("archive-counts", ct, () =>
        {
            var sources = Sources();
            var owners = new Dictionary<string, ArchiveIndex?>(StringComparer.Ordinal);
            var counts = new Dictionary<string, ArchiveCount>(StringComparer.Ordinal);
            foreach (var group in r.Keys.Distinct(StringComparer.Ordinal).GroupBy(k =>
                     {
                         var id = SessionOf(k);
                         if (!owners.TryGetValue(id, out var owner)) owners[id] = owner = Owner(sources, id);
                         return owner;
                     }))
            {
                if (group.Key is not { } index) continue;
                var keys = group.ToList();
                var snippets = index.Snippets(keys, q, ct);
                foreach (var key in keys)
                {
                    ct.ThrowIfCancellationRequested();
                    counts[key] = new ArchiveCount(key, index.CountOccurrences(key, q), snippets.GetValueOrDefault(key));
                }
            }
            var items = r.Keys.Select(k => counts.GetValueOrDefault(k) ?? new ArchiveCount(k, 0, null)).ToList();
            return HostMessages.ArchiveCounts(r.Query, items, null);
        }, error => HostMessages.ArchiveCounts(r.Query, [], error));
    }

    /// <summary><c>archive-raw-result</c>: JSON-Zeilen bzw. Text der Quellen eines Eintrags.</summary>
    public string Raw(ArchiveRawRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Run("archive-raw", CancellationToken.None, () =>
        {
            // Gleiche Regel wie Agent: unbekannter Agent → UnknownAgentText, auch mit nur einem Ort.
            var index = Owner(Sources(), SessionOf(r.Key));
            var lines = index?.RawLines(r.Key, r.Item) ?? [];
            var known = index is not null
                        && (lines.Count > 0 || index.Session(SessionOf(r.Key))?.Agents.Any(a => a.Key == r.Key) == true);
            return HostMessages.ArchiveRaw(r.Key, r.Item, lines, known ? null : UnknownAgentText);
        }, error => HostMessages.ArchiveRaw(r.Key, r.Item, [], error))!;
    }

    // ── Packen, gepackte Archive, Ablageorte ───────────────────────────────────────────────────────────────────

    /// <summary><c>archive-pack-preview-result</c> aus der Vorschau des Dienstes (ArchiveService.Preview).</summary>
    public static string PackPreview(PackPreview preview) => HostMessages.ArchivePackPreview(preview);

    /// <summary><c>archive-packed</c>: Zip-Dateien der Orte, das geöffnete gepackte Archiv und ggf. das Ergebnis eines
    /// Packens.</summary>
    public string PackedList(IReadOnlyList<ArchivePackedFile>? files, ArchivePackOutcome? result = null) =>
        HostMessages.ArchivePacked(files, Packed, result);   // files null = Liste noch nicht geholt

    /// <summary>Zip-Dateien in <c>‹Ort›\gepackt</c> (nur diese Ebene, ohne <c>.part</c>), nach Name; nicht lesbare Ordner
    /// fehlen still.</summary>
    public static IReadOnlyList<ArchivePackedFile> PackedFiles(IEnumerable<string> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var list = new List<ArchivePackedFile>();
        foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var packed = new DirectoryInfo(Path.Combine(folder, ArchivePacker.PackedFolderName));
                if (!packed.Exists) continue;
                foreach (var zip in packed.EnumerateFiles("*.zip", new EnumerationOptions { IgnoreInaccessible = true }))
                {
                    var (from, to) = PackedArchive.DatesOf(zip.Name);
                    list.Add(new ArchivePackedFile(zip.FullName, zip.Name, folder, from, to, zip.Length));
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return list.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Folder, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary><c>archive-locations-list</c>: immer die Zeile des Standardorts mit dem Ordner, der gilt
    /// (<c>archive.folder</c>, sonst <paramref name="defaultFolder"/>; <c>auto</c> = <c>archive.folder</c> leer), dazu Orte je
    /// Projekt und frühere Orte, je mit „Archiv vorhanden“, Größe, Sitzungen, freiem Platz, Laufwerk und Zustand
    /// (<see cref="ArchiveLocationStates"/>).</summary>
    /// <param name="defaultFolder">Standardort (<c>StartupState.ArchiveDefaultFolder</c>, <see cref="ArchiveDefaultPlace.Folder"/>).</param>
    /// <param name="room">Zu wenig Platz am Standardort; geht nur mit dem Zustand
    /// <see cref="ArchiveLocationStates.NoRoom"/> an die Seite, sonst <c>room</c> = null.</param>
    /// <param name="freeBytes">Freier Platz am Laufwerk eines Orts (null = unbekannt).</param>
    /// <param name="hasArchive">Liegt am Ort ein <c>archive.db</c>? (Standard: Datei vorhanden.)</param>
    /// <param name="facts">Größe und Sitzungen des Archivs am Ort (Standard: <see cref="PlaceFacts"/>); nur an Orten mit Archiv
    /// gefragt, sonst Größe 0 und Sitzungen null.</param>
    /// <param name="setsUp">Richtet dieser Archivdienst den Standardort ein (<see cref="ArchiveWorker.SetsUpDefault"/>)? false:
    /// Prüf-Option ohne <c>--cockpit-archive-default</c>, keine Quelle oder freier Platz unbekannt.</param>
    /// <remarks>Zustand der Standardort-Zeile: <c>archive.enabled</c> = false → <c>off</c>; ausdrücklicher Ordner oder
    /// <c>archive.db</c> vorhanden → <c>paused</c>, wenn der freie Platz bekannt ist und <see cref="ArchiveSpace.Judge"/>
    /// „angehalten“ sagt, sonst <c>running</c>; Standardort ohne <c>archive.db</c> → <c>noRoom</c> mit
    /// <paramref name="room"/>, sonst <c>pending</c> (Frage 5), wenn <paramref name="setsUp"/>, sonst <c>notSetUp</c>. Orte je Projekt: <c>off</c> bzw. <c>paused</c>/<c>running</c>
    /// wie oben; frühere Orte <c>former</c> – ohne die jetzigen Orte und ohne den Ordner der Standardort-Zeile. Dateizugriffe (freier Platz, Datenbank): nur auf dem Thread-Pool aufrufen.</remarks>
    public static string Locations(CockpitConfig c, string defaultFolder, ArchiveRoom? room, Func<string, long?> freeBytes,
        Func<string, bool>? hasArchive = null, Func<string, ArchivePlaceFacts>? facts = null, bool setsUp = true)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(defaultFolder);
        ArgumentNullException.ThrowIfNull(freeBytes);
        hasArchive ??= HasArchive;
        facts ??= PlaceFacts;
        ArchiveLocationRow Row(string kind, string? project, string folder, Func<bool, long?, string> state)
        {
            var has = hasArchive(folder);
            var known = has ? facts(folder) : new ArchivePlaceFacts(0, null);
            var free = freeBytes(folder);
            var root = Path.GetPathRoot(folder);
            return new ArchiveLocationRow(kind, project, folder, has, known.Bytes, free,
                string.IsNullOrEmpty(root) ? null : root.TrimEnd('\\'), state(has, free), known.Sessions);
        }
        string Active(bool has, long? free) =>
            !c.ArchiveEnabled ? ArchiveLocationStates.Off
            : free is { } f && ArchiveSpace.Judge(f) == ArchiveSpaceState.Paused ? ArchiveLocationStates.Paused
            : ArchiveLocationStates.Running;

        var auto = string.IsNullOrWhiteSpace(c.ArchiveFolder);
        // Gesetzter, aber ungültiger archive.folder (von Hand in config.json): Rohwert als Zeile, ohne jeden Plattenzugriff (Netzpfade
        // nie anfassen); der Archivdienst nimmt in diesem Fall den Standardort nicht (ArchiveSchedule.Locations).
        var invalid = !auto && ArchiveLocations.CleanFolder(c.ArchiveFolder) is null;
        var defaultRow = invalid ? c.ArchiveFolder!.Trim() : ArchiveLocations.CleanFolder(c.ArchiveFolder) ?? ArchiveLocations.CleanFolder(defaultFolder);
        var folder = defaultRow is null ? null
            : invalid ? new ArchiveLocationRow("default", null, defaultRow, false, null, null, null,
                c.ArchiveEnabled ? ArchiveLocationStates.Invalid : ArchiveLocationStates.Off, null)
            : Row("default", null, defaultRow, (has, free) =>
            !c.ArchiveEnabled ? ArchiveLocationStates.Off
            : !auto || has ? Active(has, free)
            : room is not null ? ArchiveLocationStates.NoRoom
            : setsUp ? ArchiveLocationStates.Pending
            : ArchiveLocationStates.NotSetUp);
        var projects = c.ArchiveProjects
            .Select(p => (Path: UrlPolicy.CheckLocalPath(p.Path), Folder: ArchiveLocations.CleanFolder(p.Folder)))
            .Where(p => p.Path is not null && p.Folder is not null)
            .Select(p => Row("project", p.Path, p.Folder!, Active))
            .ToList();
        var current = ArchiveSchedule.Locations(c, defaultFolder, hasArchive(defaultFolder));
        var former = ArchiveSchedule.FormerFolders(c, current)
            .Where(f => !string.Equals(f, defaultRow, StringComparison.OrdinalIgnoreCase))
            .Select(f => Row("former", null, f, static (_, _) => ArchiveLocationStates.Former))
            .ToList();
        return HostMessages.ArchiveLocationsList(c.ArchiveEnabled, folder, auto,
            folder?.State == ArchiveLocationStates.NoRoom ? room : null, projects, former);
    }

    /// <summary>Liegt in <paramref name="folder"/> ein Archiv (<c>archive.db</c>)?</summary>
    public static bool HasArchive(string folder) => File.Exists(Path.Combine(folder, ArchiveStore.DatabaseFileName));

    /// <summary>Größe des Archivs am Ort (<see cref="PlaceFacts"/>): ohne <c>archive.db</c> 0; nicht lesbar → null.</summary>
    public static long? ArchiveBytes(string folder) => PlaceFacts(folder).Bytes;

    /// <summary>Größe und Sitzungen des Archivs am Ort aus der Datenbank, über eine Verbindung: Größe = Summe von <c>files.size</c> (übernommene Rohkopien) plus Datenbank samt
    /// <c>-wal</c>/<c>-shm</c> (wie <see cref="ArchiveStore.DatabaseBytes"/>), Sitzungen = Zeilen der Tabelle <c>sessions</c>;
    /// kein Gang durch den Ordner, nie Inhalte. Ohne <c>archive.db</c> (0, 0); nicht lesbar → (null, null). Liest nur
    /// (<c>Mode=ReadOnly</c>, ohne Pool); nur auf dem Thread-Pool aufrufen.</summary>
    public static ArchivePlaceFacts PlaceFacts(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var db = Path.Combine(folder, ArchiveStore.DatabaseFileName);
        if (!File.Exists(db)) return new ArchivePlaceFacts(0, 0);
        try
        {
            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = db,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT coalesce((SELECT sum(size) FROM files), 0), (SELECT count(*) FROM sessions);";
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return new ArchivePlaceFacts(null, null);
            var files = reader.GetInt64(0);
            var sessions = reader.GetInt64(1);
            return new ArchivePlaceFacts(files + SizeOf(db) + SizeOf(db + "-wal") + SizeOf(db + "-shm"), (int)Math.Min(sessions, int.MaxValue));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            return new ArchivePlaceFacts(null, null);
        }

        static long SizeOf(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
    }

    // ── Fundstelle im Eintrag ─────────────────────────────────────────────────────────────────────────

    /// <summary>Eine Fundstelle in einem einzelnen Eintrag (Tests): wie <see cref="Locator.Locate"/> mit genau diesem Teil.</summary>
    internal static (string? Field, int? At) Locate(StrandItem item, string? part, int start, int length, bool fromResult = false) =>
        part is null ? (null, null) : new Locator(item, [new ArchivePartText(part, fromResult)]).Locate(0, start, length);

    /// <summary>Feld und Stelle der Fundstellen eines Eintrags (Kopf, „Fundstellen“). Die Teile aus <c>ItemParts</c> sind
    /// normalisiert („\“ → „/“, ArchiveText.Normalize); deshalb vergleicht der Locator die Felder ebenso normalisiert und
    /// gefaltet (<see cref="ArchiveQuery.Fold"/>, wie FTS5). Beides ersetzt ein UTF-16-Zeichen durch genau eins, also gilt
    /// jede Stelle im normalisierten Feld auch im rohen. Je Eintrag einmal gebildet:
    /// gefaltete Felder, je Teil der gefaltete Text und die Stellen, an denen er ganz in einem Feld steht, je gesuchtem Text
    /// seine Stellen in Teil und Feldern – in der Schleife über die Fundstellen entsteht keine Kopie eines Felds. Ein Teil
    /// sucht zuerst im Feld seiner Herkunft: ein Ergebnis bzw. eine Ausgabe in output, dann diff, dann den Eingaben;
    /// eine Eingabe in title, text, detail, path, dann output, diff. Jede Stelle (Feld, Stelle) wird höchstens einmal
    /// vergeben.</summary>
    internal sealed class Locator
    {
        private static readonly string[] InputFirst = ["title", "text", "detail", "path", "output", "diff"];
        private static readonly string[] ResultFirst = ["output", "diff", "title", "text", "detail", "path"];

        private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);
        private readonly IReadOnlyList<ArchivePartText> _parts;
        private readonly Dictionary<int, (string Folded, string[] Order, List<(string Field, int At)> Whole)> _infos = new();
        private readonly Dictionary<(int Part, string Match), List<int>> _inPart = new();
        private readonly Dictionary<(string Field, string Match), List<int>> _inField = new();
        private readonly HashSet<(string Field, int At)> _used = [];

        public Locator(StrandItem item, IReadOnlyList<ArchivePartText> parts)
        {
            ArgumentNullException.ThrowIfNull(item);
            _parts = parts ?? throw new ArgumentNullException(nameof(parts));
            Add("title", item.Title);
            Add("text", item.Text);
            Add("detail", item.Detail);
            Add("path", item.Path);
            Add("output", item.Output);
            if (item.Diff is { Count: > 0 } diff) Add("diff", string.Join("\n", diff.Select(d => d.Text)));

            void Add(string name, string? text)
            {
                if (!string.IsNullOrEmpty(text)) _fields[name] = ArchiveQuery.Fold(ArchiveText.Normalize(text));
            }
        }

        /// <summary>Feld und Stelle der Fundstelle (Teil <paramref name="partNo"/>, Stelle, Länge im Teil); null, wenn sie
        /// sich keinem Feld zuordnen lässt.</summary>
        public (string? Field, int? At) Locate(int partNo, int start, int length)
        {
            if (partNo < 0 || partNo >= _parts.Count) return (null, null);
            var (folded, order, whole) = Info(partNo);
            if (folded.Length == 0 || start < 0 || length <= 0 || start + length > folded.Length) return (null, null);
            // 1. Ein Feld enthält den ganzen Teil: die Stelle darin.
            foreach (var (name, at) in whole)
                if (_used.Add((name, at + start))) return (name, at + start);
            // 2. Rückfall: das k-te Vorkommen des gefundenen Texts (k = Vorkommen davor im Teil), sonst das nächste freie.
            var match = folded.Substring(start, length);
            var inPart = Cached(_inPart, (partNo, match), () => Positions(folded, match, overlapping: false));
            var before = LowerBound(inPart, start);
            foreach (var skip in new[] { before, 0 })
                foreach (var name in order)
                {
                    if (!_fields.TryGetValue(name, out var text)) continue;
                    var positions = Cached(_inField, (name, match), () => Positions(text, match, overlapping: false));
                    for (var i = skip; i < positions.Count; i++)
                        if (_used.Add((name, positions[i]))) return (name, positions[i]);
                }
            return (null, null);
        }

        private (string Folded, string[] Order, List<(string Field, int At)> Whole) Info(int partNo)
        {
            if (_infos.TryGetValue(partNo, out var info)) return info;
            var part = _parts[partNo];
            var folded = ArchiveQuery.Fold(ArchiveText.Normalize(part.Text));
            var order = part.FromResult ? ResultFirst : InputFirst;
            var whole = new List<(string, int)>();
            if (folded.Length > 0)
                foreach (var name in order)
                    if (_fields.TryGetValue(name, out var text))
                        foreach (var at in Positions(text, folded, overlapping: true))
                            whole.Add((name, at));
            _infos[partNo] = info = (folded, order, whole);
            return info;
        }

        private static List<int> Cached<TKey>(Dictionary<TKey, List<int>> cache, TKey key, Func<List<int>> make) where TKey : notnull
        {
            if (!cache.TryGetValue(key, out var list)) cache[key] = list = make();
            return list;
        }

        /// <summary>Zahl der Stellen vor <paramref name="start"/> (aufsteigende Liste).</summary>
        private static int LowerBound(List<int> sorted, int start)
        {
            var i = sorted.BinarySearch(start);
            return i >= 0 ? i : ~i;
        }

        /// <summary>Stellen von <paramref name="match"/> in <paramref name="text"/> (ordinal; beide schon gefaltet), ohne
        /// Überlappung wie ArchiveQuery.Find bzw. mit (<paramref name="overlapping"/>, für ganze Teile).</summary>
        private static List<int> Positions(string text, string match, bool overlapping)
        {
            var list = new List<int>();
            if (match.Length == 0) return list;
            var step = overlapping ? 1 : match.Length;
            for (var i = text.IndexOf(match, StringComparison.Ordinal); i >= 0;
                 i = i + step <= text.Length - match.Length ? text.IndexOf(match, i + step, StringComparison.Ordinal) : -1)
                list.Add(i);
            return list;
        }
    }

    // ── Hilfen ──────────────────────────────────────────────────────────────────────────────────────────────

    private IReadOnlyList<ArchiveIndex> Sources()
    {
        PackedArchive? packed;
        lock (_gate) packed = _packed;
        return packed is not null ? [packed.Index] : _live() ?? [];
    }

    private CancellationToken Begin(ref CancellationTokenSource? slot, bool alsoCounts)
    {
        var fresh = new CancellationTokenSource();
        lock (_gate)
        {
            // Nicht freigeben: Eine laufende Anfrage kann ihr Token noch registrieren (CTS ohne Zeitgeber braucht kein Dispose).
            slot?.Cancel();
            if (alsoCounts) _counts?.Cancel();
            slot = fresh;
        }
        return fresh.Token;
    }

    private string? Run(string type, CancellationToken ct, Func<string> work, Func<string, string> fail)
    {
        try
        {
            return work();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;   // abgelöst
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Abgelöst, und danach scheiterte etwas (etwa ObjectDisposedException, weil „Zurück“ das gepackte Archiv
            // freigab): eine veraltete Anfrage sendet nie etwas, auch keinen Hinweis.
            return null;
        }
        catch (ObjectDisposedException)
        {
            // Ort fiel gerade aus LiveIndexes bzw. gepacktes Archiv geschlossen; einmal je Typ ins Protokoll, damit ein
            // Programmfehler mit einem freigegebenen Objekt nicht unsichtbar bleibt.
            bool first;
            lock (_gate) first = _disposedLogged.Add(type);
            if (first) _log?.Invoke($"Archiv: Anfrage „{type}“ traf einen geschlossenen Index (ObjectDisposedException)."); // de: Protokoll
            return fail(ChangedText);
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Archiv: Anfrage „{type}“ gescheitert ({ex.GetType().Name})."); // de: Protokoll
            return fail(FailedText);
        }
    }

    /// <summary>Sitzung eines Schlüssels <c>‹sitzung›/‹agent›…</c>.</summary>
    private static string SessionOf(string key)
    {
        var slash = key.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? key : key[..slash];
    }

    /// <summary>Ort mit der jüngsten Kopie der Sitzung; mit einem Ort dieser.</summary>
    private static ArchiveIndex? Owner(IReadOnlyList<ArchiveIndex> sources, string sessionId)
    {
        if (sources.Count <= 1) return sources.Count == 1 ? sources[0] : null;
        ArchiveIndex? best = null;
        DateTimeOffset? bestLast = null;
        foreach (var index in sources)
        {
            if (index.Session(sessionId) is not { } s) continue;
            var last = s.LastLine ?? s.Started;
            if (best is null || Nullable.Compare(last, bestLast) > 0)
            {
                best = index;
                bestLast = last;
            }
        }
        return best;
    }

    private static List<AgentHit> UniqueHits(IEnumerable<AgentHit> hits) =>
        hits.GroupBy(h => h.AgentKey, StringComparer.Ordinal)
            .Select(g => g.Aggregate((a, b) => Nullable.Compare(b.Newest, a.Newest) > 0 ? b : a))
            .OrderByDescending(h => h.Newest).ThenBy(h => h.AgentKey, StringComparer.Ordinal)
            .ToList();

    private static string Tag(ArchiveIndex index) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(index.Identity.ToUpperInvariant())))[..8];

    private static string? WriteCursor(IReadOnlyList<(string Tag, string Cursor)> next) =>
        next.Count == 0 ? null : string.Join('~', next.Select(n => n.Tag + "=" + n.Cursor));

    /// <summary>Zusammengesetzter Cursor → Cursor je Kennung; null = erste Seite (fehlt oder unlesbar).</summary>
    private static Dictionary<string, string>? ReadCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return null;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var piece in cursor.Split('~'))
        {
            var eq = piece.IndexOf('=', StringComparison.Ordinal);
            if (eq != 8 || piece.Length == 9) return null;
            map[piece[..8]] = piece[9..];
        }
        return map;
    }

    /// <summary>Cursor eines Orts aus dem zusammengesetzten Cursor: <c>*</c> = von vorn.</summary>
    private static string? OwnCursor(string? cursor) => cursor == StartCursor ? null : cursor;

    /// <summary>Ordnung der Sitzungsliste wie im Index: <c>coalesce(last, 0)</c>, dann Kennung (ordinal).</summary>
    private static (long Last, string Id) RowKey(SessionRow s) => (s.Last?.ToUnixTimeMilliseconds() ?? 0, s.SessionId);

    private static int CompareKeys((long Last, string Id) a, (long Last, string Id) b)
    {
        var c = a.Last.CompareTo(b.Last);
        return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
    }

    /// <summary>Cursor des Index (<c>ArchiveIndex.Sessions</c>) hinter dieser Zeile: <c>‹last›|‹id›</c>.</summary>
    private static string SessionCursor(SessionRow s) =>
        RowKey(s).Last.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + s.SessionId;
}
