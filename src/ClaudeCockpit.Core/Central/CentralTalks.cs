// CentralTalks.cs – Suche in Gesprächen für die Zentrale: Treffer der Volltextsuche des Agenten-Archivs, je Sitzung zusammengefasst
// Stand: 2026-11-24
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Central;

/// <summary>Eine Fundstelle einer Sitzung: <paramref name="Main"/> = Hauptsitzung (dann ohne <paramref name="Name"/>), sonst der
/// Name des Agenten; <paramref name="At"/> = jüngster Treffer dieses Agenten; <paramref name="Text"/> = Ausschnitt um das erste
/// Vorkommen; <paramref name="AgentKey"/> = Schlüssel des Agenten im Archiv (<c>‹sitzung›/main</c> bzw. <c>‹sitzung›/‹agent›</c>, gepackt
/// mit <c>#‹stempel›</c>), derselbe, den <c>archive-agent</c> annimmt; null, wenn keiner vorliegt.</summary>
public sealed record TalkSpot(bool Main, string? Name, DateTimeOffset? At, string Text, string? AgentKey);

/// <summary>Eine Sitzung mit Treffern: <paramref name="Events"/> = Zeilen mit Treffern in allen Agenten der Sitzung,
/// <paramref name="AgentEvents"/> davon in Agenten außer der Hauptsitzung, <paramref name="AgentNames"/> = Namen dieser Agenten,
/// jüngste zuerst, höchstens <see cref="CentralTalks.MaxAgentNames"/>; <paramref name="AgentCount"/> = Zahl aller Namen (ohne Doppelte).</summary>
public sealed record TalkHit(string SessionId, string? Title, string? Cwd, DateTimeOffset? Newest, int Events, int AgentEvents,
    IReadOnlyList<string> AgentNames, IReadOnlyList<TalkSpot> Spots, int AgentCount);

/// <summary>Eine Seite der Suche; <paramref name="Total"/> = Zahl der Sitzungen mit Treffern, <paramref name="Next"/> = Offset
/// der nächsten Seite, <paramref name="Error"/> = <c>tooShort</c>, <c>failed</c> oder <c>busy</c> (sonst null);
/// <paramref name="Skipped"/> = Zahl der Orte, bei denen irgendein Schritt (Suche, Ausschnitte, Titel) scheiterte;
/// <paramref name="SearchFailed"/> = davon die Orte, deren Suche selbst scheiterte (für die Zahl „lesbar“ des Protokolls).</summary>
public sealed record TalkPage(IReadOnlyList<TalkHit> Hits, int Total, int? Next, string? Error, int Skipped = 0, int SearchFailed = 0)
{
    /// <summary>Vermerk „teilweise“: mindestens ein Ort fehlt in dieser Seite (central-talks.partial).</summary>
    public bool Partial => Skipped > 0;
}

/// <summary>Ergebnis von <see cref="CentralTalks.SearchPlaces"/>: die Seite, die Zahl der Orte, die sich nur lesend öffnen ließen und
/// lieferten (<paramref name="Readable"/>; ohne die übersprungenen), und aller genannten Orte (<paramref name="Places"/>) – nur für die
/// feste Zeile des Protokolls.</summary>
public sealed record TalkSearch(TalkPage Page, int Readable, int Places);

public static class CentralTalks
{
    /// <summary>Sitzungen je Seite.</summary>
    public const int PageSize = 20;

    /// <summary>Fundstellen je Sitzung.</summary>
    public const int SpotsPerSession = 5;

    /// <summary>So viele Seiten zeigt „weitere zeigen“ höchstens: an der Grenze ist <see cref="TalkPage.Next"/>
    /// null, ein Cursor dahinter gilt als erste Seite. Die Seite begrenzt sich darauf.</summary>
    public const int MaxPages = 20;

    /// <summary>So viele Sitzungen der Trefferseiten merkt sich der Host: alle, die die Seite höchstens zeigen kann.</summary>
    public const int MaxRemembered = MaxPages * PageSize;

    /// <summary>So viele Agentennamen je Sitzung gehen an die Seite (<see cref="TalkHit.AgentCount"/> nennt die Gesamtzahl).</summary>
    public const int MaxAgentNames = 20;

    public const string TooShortError = "tooShort";
    public const string FailedError = "failed";
    public const string BusyError = "busy";

    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int MaxAgents = 200;

    private sealed record Entry(AgentHit Hit, ArchiveIndex Source, string SessionId, bool Main);

    /// <summary>Sucht in allen <paramref name="indexes"/>; Begriff, Zeitraum (<c>From</c>/<c>To</c>), Projekt und Cursor aus der
    /// Anfrage. Wirft nur <see cref="OperationCanceledException"/>; alles andere wird zum Fehlercode der Seite.</summary>
    public static TalkPage Search(IReadOnlyList<ArchiveIndex> indexes, ArchiveSearchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var query = ArchiveQuery.Parse(request.Query);
        if (query.Error is not null) return Failure(TooShortError);
        if (query.IsEmpty) return Failure(null);
        try
        {
            return Run(indexes, request, query, ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ObjectDisposedException)
        {
            return Failure(BusyError);
        }
        catch (SqliteException e) when (e.SqliteErrorCode is SqliteBusy or SqliteLocked)
        {
            return Failure(BusyError);
        }
        catch (Exception)
        {
            return Failure(FailedError);
        }
    }

    /// <summary>Suche über die Ablageorte <paramref name="folders"/>: je Ort nur lesend geöffnet, danach
    /// immer freigegeben; <paramref name="claudeRoots"/> = Claudes Ordner (nie ein Ort). Wirft nur
    /// <see cref="OperationCanceledException"/> und bei null-Argumenten.</summary>
    public static TalkSearch SearchPlaces(IReadOnlyList<string> folders, IReadOnlyList<string> claudeRoots, ArchiveSearchRequest request,
                                          CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(claudeRoots);
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var query = ArchiveQuery.Parse(request.Query);
        if (query.Error is not null || query.IsEmpty) return new TalkSearch(Search([], request, ct), 0, folders.Count);

        var sites = new List<ArchiveSite>(folders.Count);
        try
        {
            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                if (OpenPlace(folder, claudeRoots) is { } site) sites.Add(site);
            }
            if (sites.Count == 0) return new TalkSearch(Failure(null), 0, folders.Count);
            var page = Search(sites.Select(s => s.Index!).ToList(), request, ct);
            // Lesbar = geöffnet und Suche gelungen (auch wenn nur Ausschnitte oder Titel scheiterten); scheiterten alle, keiner.
            return new TalkSearch(page, page.Error is null ? sites.Count - page.SearchFailed : 0, folders.Count);
        }
        finally
        {
            foreach (var site in sites) site.Dispose();
        }
    }

    /// <summary>Ein Ort nur lesend mit Index, sonst null (nicht erreichbar, ohne Datenbank, anderer Schemastand, ungültiger Pfad).</summary>
    private static ArchiveSite? OpenPlace(string folder, IReadOnlyList<string> claudeRoots)
    {
        ArchiveSite? site = null;
        try
        {
            site = ArchiveSite.OpenReadOnly(folder, claudeRoots);
            if (site.Access == ArchiveAccess.Read && site.Index is not null) return site;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException or InvalidOperationException
                                      or ArgumentException or NotSupportedException)
        {
            // Ort nicht lesbar: er fehlt in der Zählung „lesbar“ (wie die früheren Sitzungen der Zentrale)
        }
        site?.Dispose();
        return null;
    }

    private static TalkPage Failure(string? error) => new([], 0, null, error);

    private static TalkPage Run(IReadOnlyList<ArchiveIndex> indexes, ArchiveSearchRequest request, ArchiveQuery query, CancellationToken ct)
    {
        var filter = new ArchiveFilter(request.Project, request.From, request.To);
        var faults = new PlaceFaults(ct);
        // Je Agent der jüngste Treffer über alle Orte; ein Ort, der scheitert, wird übersprungen.
        var byKey = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var index in indexes)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<AgentHit> found;
            try
            {
                found = index.Search(query, filter, null, MaxAgents, ct).Hits;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                faults.Add(index, e, search: true);
                continue;
            }
            foreach (var hit in found)
            {
                var (session, agent) = Split(hit.AgentKey);
                if (!byKey.TryGetValue(hit.AgentKey, out var known) || Nullable.Compare(hit.Newest, known.Hit.Newest) > 0)
                    byKey[hit.AgentKey] = new Entry(hit, index, session, agent == ArchiveCatalog.MainId);
            }
        }
        if (indexes.Count > 0 && faults.Count == indexes.Count) return Failure(faults.Busy ? BusyError : FailedError);

        var sessions = byKey.Values.GroupBy(e => e.SessionId, StringComparer.Ordinal)
            .Select(g => (Id: g.Key, Entries: g.ToList(), Newest: g.Max(e => e.Hit.Newest)))
            .OrderByDescending(s => s.Newest).ThenBy(s => s.Id, StringComparer.Ordinal)
            .ToList();

        var offset = PageOffset(request.Cursor, sessions.Count);
        var page = sessions.Skip(offset).Take(PageSize).ToList();
        var next = NextOffset(offset, sessions.Count);

        // Ausschnitte: je Sitzung der Seite die jüngsten Agenten, je Index in einem Aufruf (scheitert er, fehlen nur seine Ausschnitte).
        var chosen = page.Select(s => s.Entries.OrderByDescending(e => e.Hit.Newest).ThenBy(e => e.Hit.AgentKey, StringComparer.Ordinal)
            .Take(SpotsPerSession).ToList()).ToList();
        var snippets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in chosen.SelectMany(c => c).GroupBy(e => e.Source))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var (key, text) in group.Key.Snippets(group.Select(e => e.Hit.AgentKey).ToList(), query, ct))
                    snippets[key] = text;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                faults.Add(group.Key, e);
            }
        }

        var hits = new List<TalkHit>(page.Count);
        for (var i = 0; i < page.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (id, entries, newest) = page[i];
            var agents = entries.Where(e => !e.Main).OrderByDescending(e => e.Hit.Newest).ThenBy(e => e.Hit.AgentKey, StringComparer.Ordinal).ToList();
            var owner = Owner(indexes, id, faults);
            var names = agents.Select(e => e.Hit.Name).Distinct(StringComparer.Ordinal).ToList();
            var spots = chosen[i].Where(e => snippets.ContainsKey(e.Hit.AgentKey))
                .Select(e => new TalkSpot(e.Main, e.Main ? null : e.Hit.Name, e.Hit.Newest, snippets[e.Hit.AgentKey],
                    string.IsNullOrEmpty(e.Hit.AgentKey) ? null : e.Hit.AgentKey))
                .ToList();
            hits.Add(new TalkHit(id, owner?.Title, owner?.Cwd, newest, entries.Sum(e => e.Hit.Events), agents.Sum(e => e.Hit.Events),
                names.Take(MaxAgentNames).ToList(), spots, names.Count));
        }
        return new TalkPage(hits, sessions.Count, next, null, faults.Count, faults.SearchFailedCount);
    }

    /// <summary>Katalog der Sitzung aus dem Ort mit der jüngsten Kopie (wie <c>ArchiveRequests.Owner</c>); gescheiterte Orte nicht.</summary>
    private static CatalogSession? Owner(IReadOnlyList<ArchiveIndex> indexes, string sessionId, PlaceFaults faults)
    {
        CatalogSession? best = null;
        foreach (var index in indexes)
        {
            if (faults.Has(index)) continue;
            CatalogSession? s;
            try
            {
                s = index.Session(sessionId);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                faults.Add(index, e);
                continue;
            }
            if (s is null) continue;
            if (best is null || Nullable.Compare(s.LastLine ?? s.Started, best.LastLine ?? best.Started) > 0) best = s;
        }
        return best;
    }

    private static (string Session, string Agent) Split(string key)
    {
        var slash = key.IndexOf('/', StringComparison.Ordinal);
        return slash < 0 ? (key, key) : (key[..slash], key[(slash + 1)..]);
    }

    /// <summary>Offset der Seite aus dem Cursor: unlesbar, über der Zahl der Sitzungen oder hinter der letzten zeigbaren Seite
    /// (<see cref="MaxPages"/>) → 0 (erste Seite).</summary>
    internal static int PageOffset(string? cursor, int sessions)
    {
        var offset = int.TryParse(cursor, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : 0;
        return offset > sessions || offset >= MaxPages * PageSize ? 0 : offset;
    }

    /// <summary>Offset der nächsten Seite oder null (keine weiteren Sitzungen oder die Grenze <see cref="MaxPages"/> erreicht).</summary>
    internal static int? NextOffset(int offset, int sessions)
    {
        var next = (long)offset + PageSize;
        return next < sessions && next < MaxPages * PageSize ? (int)next : null;
    }

    private static bool IsBusy(Exception e) =>
        e is ObjectDisposedException || e is SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked };

    /// <summary>Orte, die mitten in der Suche scheiterten: übersprungen; ein belegter oder geschlossener merkt „busy“.
    /// Kommt ein Abbruch als Fehler eines Orts an (das Token ist gesetzt), bleibt er ein Abbruch.</summary>
    private sealed class PlaceFaults(CancellationToken ct)
    {
        private readonly HashSet<ArchiveIndex> _failed = new(ReferenceEqualityComparer.Instance);

        public int Count => _failed.Count;

        private readonly HashSet<ArchiveIndex> _searchFailed = new(ReferenceEqualityComparer.Instance);

        /// <summary>Orte, deren Suche selbst scheiterte (nicht nur Ausschnitte oder Titel).</summary>
        public int SearchFailedCount => _searchFailed.Count;

        public bool Busy { get; private set; }

        public bool Has(ArchiveIndex index) => _failed.Contains(index);

        public void Add(ArchiveIndex index, Exception e, bool search = false)
        {
            ct.ThrowIfCancellationRequested();
            _failed.Add(index);
            if (search) _searchFailed.Add(index);
            if (IsBusy(e)) Busy = true;
        }
    }
}

/// <summary>Sitzungen der zuletzt gezeigten Trefferseiten mit ihrem Ordner: „Fortsetzen“ einer Sitzung, die nur
/// im Archiv steht (die Liste der Zentrale kennt sie nicht), braucht den Ordner aus dem Treffer. Höchstens
/// <see cref="CentralTalks.MaxRemembered"/> Sitzungen, die zuletzt gesehenen bleiben (ein wieder gesehener Treffer gilt als neu und
/// bringt seinen Ordner mit). Nur Kennungen in GUID-Form (<see cref="HandoffArguments.IsSessionId"/>) und Ordner nach
/// <see cref="UrlPolicy.CheckLocalPath"/> (gemerkt wird der normalisierte Pfad); ein Treffer ohne gültigen Ordner ändert nichts.
/// Kennungen ohne Groß/Klein wie <c>CentralSessionBook.Find</c>. Nicht threadsicher: nur der UI-Thread der Zentrale.</summary>
public sealed class CentralTalkSessions
{
    private readonly Dictionary<string, LinkedListNode<(string Id, string Cwd)>> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<(string Id, string Cwd)> _order = new();   // jüngste zuerst

    /// <summary>Zahl der gemerkten Sitzungen.</summary>
    public int Count => _byId.Count;

    /// <summary>Die Sitzungen einer gezeigten Seite merken (in der Reihenfolge der Seite; eine Seite ohne Treffer ändert nichts).</summary>
    public void Remember(TalkPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        foreach (var hit in page.Hits)
        {
            if (!HandoffArguments.IsSessionId(hit.SessionId) || UrlPolicy.CheckLocalPath(hit.Cwd) is not { } cwd) continue;
            if (_byId.Remove(hit.SessionId, out var known)) _order.Remove(known);
            _byId[hit.SessionId] = _order.AddFirst((hit.SessionId, cwd));
            while (_byId.Count > CentralTalks.MaxRemembered && _order.Last is { } oldest)
            {
                _order.RemoveLast();
                _byId.Remove(oldest.Value.Id);
            }
        }
    }

    /// <summary>Ordner einer gemerkten Sitzung oder null (unbekannt, keine GUID).</summary>
    public string? CwdOf(string sessionId) =>
        HandoffArguments.IsSessionId(sessionId) && _byId.TryGetValue(sessionId, out var node) ? node.Value.Cwd : null;
}
