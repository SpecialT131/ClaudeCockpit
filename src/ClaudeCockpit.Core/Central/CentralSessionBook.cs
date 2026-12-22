// CentralSessionBook.cs – Stand der Zentrale: Statusdateien, claude agents --json und frühere Sitzungen zu den Zeilen der Liste
// Stand: 2026-12-22
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Central;

/// <summary>Stand der Zentrale (Kopf); nur UI-Thread.</summary>
public sealed class CentralSessionBook
{
    /// <summary>Höchstens so viele Sitzungen aus Statusdateien merkt sich die Zentrale (Kopf).</summary>
    public const int MaxRemembered = 1000;

    private const int MaxFolderCache = 10_000;

    private readonly Dictionary<string, PastSession> _remembered = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _folderCache = new(StringComparer.Ordinal);
    private IReadOnlyList<string?> _rowFolders = [];   // normalisierter Ordner je Zeile von Rows (gleicher Index)
    private IReadOnlyList<PastSession> _catalogPast = [];
    private IReadOnlyList<PastSession> _archivePast = [];
    private StatusQuota? _savedQuota;

    /// <summary>Lebende Statusdateien (zuletzt gelesen).</summary>
    public IReadOnlyList<CockpitStatus> Cockpits { get; private set; } = [];

    /// <summary>Liste der letzten gelungenen Abfrage; null nach „failed“, „off“ und vor der ersten.</summary>
    public IReadOnlyList<ClaudeAgentEntry>? Agents { get; private set; }

    /// <summary>Zustand der Abfrage (<see cref="CentralAgentsStates"/>) für central-state.</summary>
    public string AgentsState { get; private set; } = CentralAgentsStates.Pending;

    /// <summary>Zeilen der Liste (CentralSessions.Merge).</summary>
    public IReadOnlyList<CentralSessionRow> Rows { get; private set; } = [];

    /// <summary>Zeilen mit dem Feld open für central-state.</summary>
    public IReadOnlyList<CentralRowView> Views { get; private set; } = [];

    /// <summary>Jüngstes Kontingent der Statusdateien; null, wenn keine eins trägt.</summary>
    public StatusQuota? LiveQuota { get; private set; }

    /// <summary>Kontingent für central-state: live, sonst der gemerkte Stand; keins → null.</summary>
    public CentralQuotaView? Quota =>
        LiveQuota is { } live ? new CentralQuotaView(live, true)
        : _savedQuota is { } saved ? new CentralQuotaView(saved, false)
        : null;

    /// <summary>Neue Statusdateien; merkt ihre Sitzungen (Kopf).</summary>
    public bool SetCockpits(IReadOnlyList<CockpitStatus> cockpits)
    {
        ArgumentNullException.ThrowIfNull(cockpits);
        Cockpits = cockpits;
        foreach (var status in cockpits)
            if (CentralPastSessions.FromCockpit(status) is { } past)
                _remembered[past.SessionId] = past;
        TrimRemembered();
        var quotaBefore = Quota;
        LiveQuota = CentralQuota.Latest(cockpits);
        if (LiveQuota is { } live && (_savedQuota is null || live.At >= _savedQuota.At)) _savedQuota = live;
        return Recompute(!Equals(quotaBefore, Quota));
    }

    /// <summary>Ergebnis einer Abfrage (Kopf).</summary>
    public bool SetAgents(CentralAgentsResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var stateChanged = result.State != AgentsState;
        AgentsState = result.State;
        Agents = result.State == CentralAgentsStates.Ok ? result.Agents : null;
        return Recompute(stateChanged);
    }

    /// <summary>Frühere Sitzungen aus catalog.db.</summary>
    public bool SetCatalogPast(IReadOnlyList<PastSession> past)
    {
        ArgumentNullException.ThrowIfNull(past);
        _catalogPast = past;
        return Recompute(false);
    }

    /// <summary>Frühere Sitzungen aus den Archiv-Orten.</summary>
    public bool SetArchivePast(IReadOnlyList<PastSession> past)
    {
        ArgumentNullException.ThrowIfNull(past);
        _archivePast = past;
        return Recompute(false);
    }

    /// <summary>Gemerktes Kontingent aus central-quota.json (beim Start); ein neuerer live gesehener Stand bleibt.</summary>
    public bool SetSavedQuota(StatusQuota? quota)
    {
        var before = Quota;
        if (quota is not null && (_savedQuota is null || quota.At > _savedQuota.At)) _savedQuota = quota;
        return !Equals(before, Quota);
    }

    /// <summary>Zeile mit dieser Kennung (sessionId oder pid:‹n>, Groß/Klein egal); keine → null.</summary>
    public CentralSessionRow? Find(string? key) =>
        string.IsNullOrEmpty(key) ? null : Rows.FirstOrDefault(r => string.Equals(r.SessionId, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Sitzung (GUID) im Ordner <paramref name="cwd"/> für „Letzte fortsetzen“: zuerst eine
    /// offene – lebendes Cockpit vor „woanders“ –, je die jüngste; ohne offene die jüngste frühere; keine → null. Kennungen, für
    /// die <paramref name="skip"/> true liefert, zählen nicht – außer die Zeile ist
    /// in einem lebenden Cockpit offen.</summary>
    public string? LatestSessionIn(string? cwd, Func<string, bool>? skip = null)
    {
        if (NormalizeFolder(cwd) is not { } folder) return null;
        return Views.Where((v, i) => v.Open != OpenKind.Gone && InFolder(i, folder) && HandoffArguments.IsSessionId(v.Row.SessionId)
                                     && (v.Open == OpenKind.InCockpit || skip?.Invoke(v.Row.SessionId) != true))
            .OrderBy(v => OpenRank(v.Open))
            .ThenByDescending(v => v.Row.LastActivity ?? DateTimeOffset.MinValue)
            .FirstOrDefault()?.Row.SessionId;
    }

    /// <summary>Rang für „Letzte fortsetzen“: im Cockpit offen, woanders offen (Terminal, Hintergrund), nicht offen.</summary>
    private static int OpenRank(OpenKind open) => open switch
    {
        OpenKind.InCockpit => 0,
        OpenKind.NotOpen => 2,
        _ => 1,
    };

    /// <summary>Claudes Projektordner zur Auswahl (Kopf); keiner → null.</summary>
    public string? ProjectDirOf(string scope, string? key) => scope switch
    {
        CentralScopes.Project when NormalizeFolder(key) is { } folder => InFolder(folder).FirstOrDefault(r => r.ProjectDir is not null)?.ProjectDir,
        CentralScopes.Session => Find(key)?.ProjectDir,
        _ => null,
    };

    /// <summary>Ob eine Zeile der Liste in diesem Ordner liegt (NormalizeFolder, Groß/Klein egal; Kopf). Für den Bereich „Dateien“: ein Projekt der Seite gilt nur, wenn der Host seinen Ordner kennt.</summary>
    public bool HasFolder(string? folder) =>
        NormalizeFolder(folder) is { } normalized
        && _rowFolders.Any(f => string.Equals(f, normalized, StringComparison.OrdinalIgnoreCase));

    /// <summary>Vergleichsform eines Ordners (Kopf); relativ, leer oder ungültig → null.</summary>
    public static string? NormalizeFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        return UrlPolicy.CheckLocalPath(path) is { } full ? Path.TrimEndingDirectorySeparator(full) : null;
    }

    /// <summary>Zeilen im Ordner (normalisiert), die jüngste Aktivität zuerst (ohne Zeit zuletzt).</summary>
    private IEnumerable<CentralSessionRow> InFolder(string folder) =>
        Rows.Where((_, i) => InFolder(i, folder)).OrderByDescending(r => r.LastActivity ?? DateTimeOffset.MinValue);

    /// <summary>Ob die Zeile mit dem Index <paramref name="index"/> (Rows, Views) im Ordner liegt (normalisiert).</summary>
    private bool InFolder(int index, string folder) =>
        index < _rowFolders.Count && string.Equals(_rowFolders[index], folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalisierter Ordner aus dem Zwischenspeicher (je cwd einmal berechnet).</summary>
    private string? CachedFolder(string? cwd)
    {
        if (cwd is null) return null;
        if (_folderCache.TryGetValue(cwd, out var known)) return known;
        if (_folderCache.Count >= MaxFolderCache) _folderCache.Clear();
        var folder = NormalizeFolder(cwd);
        _folderCache[cwd] = folder;
        return folder;
    }

    private void TrimRemembered()
    {
        var excess = _remembered.Count - MaxRemembered;
        if (excess <= 0) return;
        foreach (var old in _remembered.Values.OrderBy(p => p.Last ?? DateTimeOffset.MinValue).Take(excess).ToList())
            _remembered.Remove(old.SessionId);
    }

    /// <summary>Zeilen neu bauen; true, wenn sie sich geändert haben oder <paramref name="otherChange"/>.</summary>
    private bool Recompute(bool otherChange)
    {
        var past = new List<PastSession>(_remembered.Count + _catalogPast.Count + _archivePast.Count);
        past.AddRange(_remembered.Values.OrderByDescending(p => p.Last ?? DateTimeOffset.MinValue));
        past.AddRange(_catalogPast);
        past.AddRange(_archivePast);
        var rows = CentralSessions.Merge(Cockpits, Agents, past);
        var views = rows.Select(r => new CentralRowView(r, CentralSessions.OpenKindOf(r, Cockpits, Agents))).ToList();
        var changed = otherChange || !views.SequenceEqual(Views);
        Rows = rows;
        Views = views;
        _rowFolders = rows.Select(r => CachedFolder(r.Cwd)).ToList();
        return changed;
    }
}

/// <summary>Frühere Sitzungen aus Archiv, catalog.db und Statusdateien für <see cref="CentralSessions.Merge"/> (Kopf von
/// <see cref="CentralSessionBook"/>).</summary>
public static class CentralPastSessions
{
    /// <summary>Zeilen der Sitzungsliste eines Archiv-Orts (ArchiveIndex.Sessions).</summary>
    public static IReadOnlyList<PastSession> FromArchive(IEnumerable<SessionRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return rows.Where(r => r is not null && !string.IsNullOrEmpty(r.SessionId))
            .Select(r => new PastSession(r.SessionId, Path.IsPathFullyQualified(r.Project) ? r.Project : null,
                                         string.IsNullOrEmpty(r.ProjectDir) ? null : r.ProjectDir,
                                         string.IsNullOrEmpty(r.Title) ? null : r.Title, r.Started, r.Last))
            .ToList();
    }

    /// <summary>Zeilen der Tabelle sessions von catalog.db (ArtifactCatalogStore.Sessions).</summary>
    public static IReadOnlyList<PastSession> FromCatalog(IEnumerable<ArtifactCatalogSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        return sessions.Where(s => s is not null && !string.IsNullOrEmpty(s.Facts.SessionId))
            .Select(s => new PastSession(s.Facts.SessionId, string.IsNullOrEmpty(s.Facts.Cwd) ? null : s.Facts.Cwd,
                                         string.IsNullOrEmpty(s.ProjectDir) ? null : s.ProjectDir, s.Title, s.Facts.First, s.Facts.Last))
            .ToList();
    }

    /// <summary>Sitzung einer Statusdatei der Art session mit Kennung; sonst null. Letzte Aktivität: updated, nach dem Ende von
    /// Claude dessen Zeit (since) – die Datei wird danach noch geschrieben, etwa wenn das Fenster aktiviert wird.</summary>
    public static PastSession? FromCockpit(CockpitStatus? status) =>
        status is { Kind: CockpitStatusKinds.Session, SessionId: { Length: > 0 } id }
            ? new PastSession(id, status.Cwd, status.ProjectDir, status.Title, null,
                              status.State == CockpitStates.Ended ? status.Since ?? status.Updated : status.Updated)
            : null;
}
