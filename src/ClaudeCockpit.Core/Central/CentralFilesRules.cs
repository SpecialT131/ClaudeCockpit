// CentralFilesRules.cs – Regeln des Bereichs „Dateien“ der Zentrale: wann die Dienste eines Ordners leben, wann die Suche
//                        läuft, ruht („pausiert“) und neu startet, wann Git im Takt liest, welche Pfade der Seite gelten
// Stand: 2026-11-24
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Git;

namespace ClaudeCockpit.Core.Central;

/// <summary>Schritt des Hosts im Bereich „Dateien“ (Kopf von <see cref="CentralFilesRules"/>).</summary>
public enum CentralFilesStep
{
    /// <summary>Gruppe für <see cref="CentralFilesAction.Folder"/> anlegen (PreviewService, GitService, FolderSearch); danach
    /// meldet der Host <see cref="CentralFilesRules.Created"/> bzw. <see cref="CentralFilesRules.CreateFailed"/>.</summary>
    Create,

    /// <summary>Gruppe freigeben, ohne zu warten.</summary>
    Release,

    /// <summary><c>GitService.SetWindowActive(</c><see cref="CentralFilesAction.Active"/><c>)</c>.</summary>
    GitActive,

    /// <summary><c>FolderSearch.Start(</c><see cref="CentralFilesAction.SearchId"/>, <see cref="CentralFilesAction.Query"/><c>)</c>.</summary>
    StartSearch,

    /// <summary>Laufende Suche abbrechen (<c>FolderSearch.Start(0, "")</c>).</summary>
    CancelSearch,

    /// <summary><c>search-results</c> mit <c>paused: true</c> für <see cref="CentralFilesAction.SearchId"/> an die Seite.</summary>
    SearchPaused,

    /// <summary><c>search-results</c> mit <c>paused: false</c> für <see cref="CentralFilesAction.SearchId"/> an die Seite.</summary>
    SearchResumed,

    /// <summary><c>PreviewService.Open(</c><see cref="CentralFilesAction.Tab"/>, <see cref="CentralFilesAction.Path"/><c>)</c>.</summary>
    OpenPreview,

    /// <summary><c>PreviewService.Close(</c><see cref="CentralFilesAction.Tab"/><c>)</c>.</summary>
    ClosePreview,

    /// <summary><c>central-files { state: "lost" }</c> an die Seite: Suche bzw. Vorschau vergessen, weil der Ordner der Auswahl
    /// unbekannt wurde.</summary>
    Lost,
}

/// <summary>Ein Schritt mit seinen Werten; nicht gebrauchte Felder bleiben leer.</summary>
public readonly record struct CentralFilesAction(CentralFilesStep Step, string? Folder = null, int SearchId = 0, string? Query = null,
    string? Tab = null, string? Path = null, bool Active = false);

/// <summary>Stand der gemerkten Suche.</summary>
public enum CentralFilesSearchPhase
{
    /// <summary>Keine Suche gemerkt.</summary>
    None,

    /// <summary>Läuft in der Gruppe.</summary>
    Running,

    /// <summary>Soll laufen (ReadBack, Gruppe), wartet aber auf den ersten git-Abgleich der Gruppe; startet mit <see cref="CentralFilesRules.GitRead"/>.</summary>
    Waiting,

    /// <summary>Ruht („pausiert“): beim Zurückkehren in ReadBack mit Gruppe neu.</summary>
    Paused,

    /// <summary>Fertig (letzter Batch gesehen): startet nie neu.</summary>
    Done,
}

/// <summary>Ergebnis von <see cref="CentralFilesRules.CheckPath"/>.</summary>
public enum CentralFilesPathKind
{
    /// <summary>Kein Bereich „Dateien“, kein Ordner bzw. (für git-diff) keine Dienste: „nicht verfügbar“.</summary>
    Unavailable,

    /// <summary>Gesperrt nach der Pfadregel oder nicht strikt unter dem Ordner.</summary>
    Outside,

    /// <summary>Unter dem Ordner; <see cref="CentralFilesPathCheck.Path"/> ist der geprüfte Pfad.</summary>
    Inside,
}

/// <summary>Prüfung eines Pfads der Seite; <paramref name="Path"/> nur bei <see cref="CentralFilesPathKind.Inside"/>.</summary>
public readonly record struct CentralFilesPathCheck(CentralFilesPathKind Kind, string? Path);

/// <summary>Regeln des Bereichs „Dateien“ (Kopf); nur UI-Thread.</summary>
public sealed class CentralFilesRules
{
    private static readonly IReadOnlyList<CentralFilesAction> Nothing = [];

    private string _area = CentralAreas.Sessions;
    private string? _folder;
    private bool _missedOnce;          // dieselbe Auswahl hatte eine Lesung ohne Ordner
    private CentralReadStages _stages;
    private string? _group;            // erst nach Created
    private string? _failedFolder;     // Anlegen gescheitert: kein neuer Versuch bis zur nächsten Änderung
    private bool? _gitActive;
    private bool _gitRead;             // der erste git-Abgleich der Gruppe ist fertig
    private (int Id, string Query)? _search;
    private CentralFilesSearchPhase _phase;
    private (string Tab, string Path)? _preview;

    /// <summary>Gezeigter Bereich (<see cref="CentralAreas"/>); nach dem Anlegen und nach <see cref="Reset"/> „sessions“.</summary>
    public string Area => _area;

    /// <summary>Ordner des gezeigten Bereichs „Dateien“ (geprüft, normalisiert); null ohne Bereich oder ohne Ordner.</summary>
    public string? Folder => _area == CentralAreas.Files ? _folder : null;

    /// <summary>Ordner der Auswahl, wie der Host ihn für lost, ready und git hält – auch im Bereich „Sitzungen“, während der
    /// Nachsicht einer Lesung noch der alte.</summary>
    public string? SelectionFolder => _folder;

    /// <summary>Ordner der angelegten Gruppe (erst nach <see cref="Created"/>); null = keine.</summary>
    public string? GroupFolder => _group;

    /// <summary>Stand der gemerkten Suche.</summary>
    public CentralFilesSearchPhase SearchPhase => _phase;

    /// <summary>Text der gemerkten Suche; null = keine.</summary>
    public string? SearchQuery => _search?.Query;

    /// <summary>Kennung des gemerkten Vorschau-Reiters; null = keiner.</summary>
    public string? PreviewTab => _preview?.Tab;

    /// <summary>
    /// Ordner der Auswahl (Kopf, „Ordner“): <paramref name="scope"/> project → <paramref name="key"/> normalisiert, nur wenn
    /// <paramref name="isKnownFolder"/> ihn (normalisiert) kennt; session → der Ordner aus <paramref name="sessionCwd"/> (Daten
    /// des Hosts) normalisiert; sonst null.
    /// </summary>
    public static string? FolderOf(string? scope, string? key, Func<string, string?> sessionCwd, Func<string, bool> isKnownFolder)
    {
        ArgumentNullException.ThrowIfNull(sessionCwd);
        ArgumentNullException.ThrowIfNull(isKnownFolder);
        return scope switch
        {
            CentralScopes.Project => CentralSessionBook.NormalizeFolder(key) is { } folder && isKnownFolder(folder) ? folder : null,
            CentralScopes.Session when !string.IsNullOrEmpty(key) => CentralSessionBook.NormalizeFolder(sessionCwd(key)),
            _ => null,
        };
    }

    /// <summary>
    /// git an die Zentrale: nur die Zeilen unter <paramref name="folder"/> (geprüft, normalisiert; ein nicht
    /// verfolgter Ordner gleich dem Ordner zählt mit). Ist die Liste gekürzt (mehr als GitStatusReader.MaxChanges), ist unbekannt,
    /// wo die übrigen liegen: Sie zählen weiter in ChangedTotal mit (höchstens so viele). Bleibt alles, derselbe Stand.
    /// </summary>
    public static GitSnapshot GitInFolder(GitSnapshot snapshot, string folder)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(folder);
        if (snapshot.Changed.Count == 0) return snapshot;
        var kept = snapshot.Changed.Where(change => InFolder(change.Path, folder)).ToList();
        if (kept.Count == snapshot.Changed.Count) return snapshot;
        var rest = Math.Max(0, snapshot.ChangedTotal - snapshot.Changed.Count);
        return snapshot with { Changed = kept, ChangedTotal = kept.Count + rest };
    }

    private static bool InFolder(string path, string folder) =>
        UrlPolicy.CheckLocalPath(path) is { } checkedPath
        && (SessionPaths.IsUnder(checkedPath, folder)
            || SessionPaths.PathComparer.Equals(System.IO.Path.TrimEndingDirectorySeparator(checkedPath), folder));

    /// <summary>Bereich der Seite (central-area). Nur „files“ hält die Dienste des Ordners; jeder andere Wert – „sessions“, „artifacts“, „tasks“, „stats“ – gilt als „Sitzungen“ und gibt sie frei.</summary>
    public IReadOnlyList<CentralFilesAction> SetArea(string area)
    {
        ArgumentNullException.ThrowIfNull(area);
        var next = area == CentralAreas.Files ? CentralAreas.Files : CentralAreas.Sessions;
        if (next != _area) _failedFolder = null;
        _area = next;
        return Reconcile([]);
    }

    /// <summary>
    /// Ordner der Auswahl (aus <see cref="FolderOf"/>; null = keiner). <paramref name="sameSelection"/>: der Host liest die Auswahl
    /// nur neu (neue Zeilen, neue Ordnerliste) – dann hält eine einzelne Lesung ohne Ordner alles stehen, und vergessene Suche
    /// bzw. Vorschau meldet <see cref="CentralFilesStep.Lost"/> (Kopf, „Ordner“). Ein anderer Ordner vergisst Suche und Vorschau.
    /// </summary>
    public IReadOnlyList<CentralFilesAction> SetFolder(string? folder, bool sameSelection = false)
    {
        var next = string.IsNullOrEmpty(folder) ? null : folder;
        if (SameFolder(_folder, next))
        {
            _missedOnce = false;
            return Reconcile([]);
        }
        if (sameSelection && next is null && _folder is not null && !_missedOnce)
        {
            _missedOnce = true;   // eine Lesung Nachsicht: Gruppe, Suche und Vorschau bleiben
            return Nothing;
        }
        var lost = sameSelection && _folder is not null && (_search is not null || _preview is not null);
        _missedOnce = false;
        _failedFolder = null;
        _folder = next;
        _search = null;
        _phase = CentralFilesSearchPhase.None;
        _preview = null;
        // Lost zuerst: Die Seite verwirft Suche und Vorschau, bevor ein Create der neuen Gruppe „ready“ meldet.
        var actions = new List<CentralFilesAction>();
        if (lost) actions.Add(new(CentralFilesStep.Lost));
        return Reconcile(actions);
    }

    /// <summary>Stufen des Fensters.</summary>
    public IReadOnlyList<CentralFilesAction> SetStages(CentralReadStages stages)
    {
        if (stages != _stages) _failedFolder = null;
        _stages = stages;
        return Reconcile([]);
    }

    /// <summary>Das Anlegen nach <see cref="CentralFilesStep.Create"/> ist gelungen: jetzt gilt die Gruppe; es folgen der
    /// gemerkte Reiter, GitActive und die Suche.</summary>
    public IReadOnlyList<CentralFilesAction> Created(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _group = folder;
        _gitActive = null;
        _gitRead = false;   // neuer GitService: noch kein Abgleich
        _failedFolder = null;
        var actions = new List<CentralFilesAction>();
        if (_preview is { } preview) actions.Add(new(CentralFilesStep.OpenPreview, Tab: preview.Tab, Path: preview.Path));
        return Reconcile(actions);
    }

    /// <summary>
    /// Der erste git-Abgleich der Gruppe ist fertig: Erst jetzt kennt GitService die Dateiliste
    /// nach .gitignore (git ls-files), vorher fiele FolderSearch auf den eigenen Durchlauf ohne .gitignore zurück. Eine
    /// wartende Suche startet; ohne git bzw. ohne Repository liest FolderSearch dann wie bisher selbst. Mehrfach: nur das
    /// erste Mal für eine Gruppe; ohne Gruppe nichts.
    /// </summary>
    public IReadOnlyList<CentralFilesAction> GitRead()
    {
        if (_group is null || _gitRead) return Nothing;
        _gitRead = true;
        if (_phase != CentralFilesSearchPhase.Waiting || _search is not { } search || !_stages.ReadBack) return Nothing;
        _phase = CentralFilesSearchPhase.Running;
        return [new(CentralFilesStep.StartSearch, SearchId: search.Id, Query: search.Query)];
    }

    /// <summary>Das Anlegen ist gescheitert: keine Gruppe; derselbe Ordner erst nach der nächsten Änderung neu.</summary>
    public void CreateFailed(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _failedFolder = folder;
    }

    /// <summary>Anfrage search der Seite (Kopf, „Suche“).</summary>
    public IReadOnlyList<CentralFilesAction> Search(int id, string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Length == 0)
        {
            var running = _phase == CentralFilesSearchPhase.Running && _group is not null;
            _search = null;
            _phase = CentralFilesSearchPhase.None;
            return running ? [new(CentralFilesStep.CancelSearch)] : Nothing;
        }
        if (Folder is null) return Nothing;
        var wasRunning = _phase == CentralFilesSearchPhase.Running && _group is not null;
        _search = (id, query);
        if (_group is not null && _stages.ReadBack)
        {
            if (_gitRead)
            {
                _phase = CentralFilesSearchPhase.Running;
                return [new(CentralFilesStep.StartSearch, SearchId: id, Query: query)];
            }
            // erst nach dem ersten git-Abgleich (GitRead); eine laufende alte Suche bricht ab, „pausiert“ gibt es nicht.
            _phase = CentralFilesSearchPhase.Waiting;
            return wasRunning ? [new(CentralFilesStep.CancelSearch)] : Nothing;
        }
        _phase = CentralFilesSearchPhase.Paused;
        return [new(CentralFilesStep.SearchPaused, SearchId: id)];
    }

    /// <summary>Der letzte Batch der laufenden Suche <paramref name="id"/> ist an die Seite gegangen: fertig, nie neu.</summary>
    public void SearchDone(int id)
    {
        if (_phase == CentralFilesSearchPhase.Running && _search?.Id == id) _phase = CentralFilesSearchPhase.Done;
    }

    /// <summary>preview-open der Seite (Kopf, „Vorschau“).</summary>
    public IReadOnlyList<CentralFilesAction> OpenPreview(string tab, string path)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(path);
        if (Folder is null) return Nothing;
        var actions = new List<CentralFilesAction>();
        if (_preview is { } old && !string.Equals(old.Tab, tab, StringComparison.Ordinal) && _group is not null)
            actions.Add(new(CentralFilesStep.ClosePreview, Tab: old.Tab));
        _preview = (tab, path);
        if (_group is not null) actions.Add(new(CentralFilesStep.OpenPreview, Tab: tab, Path: path));
        return actions;
    }

    /// <summary>preview-close der Seite.</summary>
    public IReadOnlyList<CentralFilesAction> ClosePreview(string tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (_preview is { } open && string.Equals(open.Tab, tab, StringComparison.Ordinal)) _preview = null;
        return _group is not null ? [new(CentralFilesStep.ClosePreview, Tab: tab)] : Nothing;
    }

    /// <summary>Neue Seite oder Abbau der Anzeige (Kopf, „Reset“).</summary>
    public IReadOnlyList<CentralFilesAction> Reset()
    {
        _area = CentralAreas.Sessions;
        _folder = null;
        _missedOnce = false;
        _failedFolder = null;
        _search = null;
        _phase = CentralFilesSearchPhase.None;
        _preview = null;
        return Reconcile([]);
    }

    /// <summary>Pfad der Seite für open-file, reveal-file und git-diff (Kopf, „Pfade“); <paramref name="needsGroup"/> (git-diff):
    /// ohne angelegte Gruppe ebenfalls „nicht verfügbar“.</summary>
    public CentralFilesPathCheck CheckPath(string? raw, bool needsGroup = false)
    {
        if (Folder is not { } folder || (needsGroup && _group is null))
            return new(CentralFilesPathKind.Unavailable, null);
        return SessionPaths.CheckFilePath(raw) is { } path && SessionPaths.IsUnder(path, folder)
            ? new(CentralFilesPathKind.Inside, path)
            : new(CentralFilesPathKind.Outside, null);
    }

    /// <summary>Ob <paramref name="json"/> (eine Nachricht an die Seite) der letzte Batch einer Suche ist: oberste Ebene mit
    /// type „search-results“ und done true. Kein gültiges JSON → false.</summary>
    public static bool IsSearchDone(string json)
    {
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
            var isResults = false;
            var done = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var isType = reader.ValueTextEquals("type"u8);
                var isDone = reader.ValueTextEquals("done"u8);
                if (!reader.Read()) return false;
                if (isType) isResults = reader.TokenType == JsonTokenType.String && reader.ValueTextEquals("search-results"u8);
                else if (isDone) done = reader.TokenType == JsonTokenType.True;
                else reader.Skip();   // Listen und Objekte (Treffer) ganz überspringen
            }
            return reader.TokenType == JsonTokenType.EndObject && isResults && done;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ------------------------------------------------------------------ Abgleich

    /// <summary>Vom Stand von jetzt zum gewünschten (Kopf, „Gruppe“, „Suche“, „Git“). Nach Create endet der Abgleich; den Rest
    /// bringt Created.</summary>
    private List<CentralFilesAction> Reconcile(List<CentralFilesAction> actions)
    {
        var want = _area == CentralAreas.Files && _stages.Poll ? _folder : null;
        if (_group is { } group && !SameFolder(group, want))
        {
            actions.Add(new(CentralFilesStep.Release, Folder: group));
            _group = null;
            _gitActive = null;
            _gitRead = false;
            // Die Freigabe hat die Suche schon abgebrochen; erst danach „pausiert“ (kein Batch kommt mehr hinterher). Eine
            // wartende Suche ruht ebenso.
            if (_phase is CentralFilesSearchPhase.Running or CentralFilesSearchPhase.Waiting && _search is { } running)
            {
                _phase = CentralFilesSearchPhase.Paused;
                actions.Add(new(CentralFilesStep.SearchPaused, SearchId: running.Id));
            }
        }
        if (want is not null && _group is null)
        {
            if (!SameFolder(want, _failedFolder)) actions.Add(new(CentralFilesStep.Create, Folder: want));
            return actions;
        }
        if (_group is null) return actions;

        var active = _stages.ReadBack;
        if (_gitActive != active)
        {
            _gitActive = active;
            actions.Add(new(CentralFilesStep.GitActive, Active: active));
        }
        if (_search is { } search)
        {
            if (active && _phase == CentralFilesSearchPhase.Paused)
            {
                // „läuft wieder“ sofort; gestartet wird erst nach dem ersten git-Abgleich der Gruppe.
                actions.Add(new(CentralFilesStep.SearchResumed, SearchId: search.Id));
                if (_gitRead)
                {
                    _phase = CentralFilesSearchPhase.Running;
                    actions.Add(new(CentralFilesStep.StartSearch, SearchId: search.Id, Query: search.Query));
                }
                else
                {
                    _phase = CentralFilesSearchPhase.Waiting;
                }
            }
            else if (!active && _phase == CentralFilesSearchPhase.Running)
            {
                _phase = CentralFilesSearchPhase.Paused;
                actions.Add(new(CentralFilesStep.CancelSearch));
                actions.Add(new(CentralFilesStep.SearchPaused, SearchId: search.Id));
            }
            else if (!active && _phase == CentralFilesSearchPhase.Waiting)
            {
                _phase = CentralFilesSearchPhase.Paused;   // nichts läuft: nur „pausiert“
                actions.Add(new(CentralFilesStep.SearchPaused, SearchId: search.Id));
            }
        }
        return actions;
    }

    private static bool SameFolder(string? a, string? b) =>
        a is null ? b is null : b is not null && SessionPaths.PathComparer.Equals(a, b);
}
