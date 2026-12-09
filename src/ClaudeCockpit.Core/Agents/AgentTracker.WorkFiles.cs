// AgentTracker.WorkFiles.cs – Workfiles im AgentTracker: welche Dateien Hauptsitzung und Agenten geändert oder gelesen
//                             haben, für Liste, Kachel, Detailansicht, „Änderungen“, git-Zuordnung und editor.openOnEdit
// Stand: 2026-10-25
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Agents;

/// <summary>Anfrage für <c>editor.openOnEdit</c>: eine übernommene Änderung (geprüfter Pfad, Zeile der Änderung,
/// <paramref name="MainSession"/> = von der Hauptsitzung selbst, nicht von einem Agenten).</summary>
public sealed record AutoOpenRequest(string Path, int Line, bool MainSession);

public sealed partial class AgentTracker
{
    /// <summary>Kennung der Hauptsitzung in den Workfiles (Schnittstellen 3.1).</summary>
    private const string MainFileAgent = "main";
    /// <summary>Besitzer der Pfadregel für alle Pfade der Workfiles: eine Protokollzeile insgesamt.</summary>
    private const string WorkfilesOwner = "Workfiles";
    /// <summary>Höchstens so viele offene Anfragen für <c>editor.openOnEdit</c>; die ältesten fallen weg.</summary>
    internal const int MaxAutoOpen = 20;

    private readonly WorkFileTracker _workFiles;
    private readonly Queue<AutoOpenRequest> _autoOpen = new();
    private int _filesVersion;
    private bool _trackReads;
    /// <summary>Agenten mit Workfiles (ohne „main“) und was die Workfiles zuletzt von ihnen zeigten: Name und Zähler
    /// (<see cref="SyncFileAgents"/>).</summary>
    private readonly Dictionary<string, FileAgentStamp> _fileAgents = new(StringComparer.Ordinal);

    private readonly record struct FileAgentStamp(string Name, (int Changed, int Read) Counts);

    // ------------------------------------------------------------------ Öffentlich

    /// <summary>Alle Workfiles der Sitzung; <c>Version</c> = <see cref="FilesVersion"/>.
    /// Ohne <paramref name="includeReads"/> fehlen nur gelesene Dateien und die Lesezugriffe.</summary>
    public WorkFileSnapshot Files(bool includeReads)
    {
        lock (_gate)
            return _workFiles.Snapshot(NameOfFileAgent, IsCurrentSession, includeReads, _clock()) with { Version = _filesVersion };
    }

    /// <summary>Stand der Workfiles: steigt bei jeder Änderung, die <see cref="Files"/> anders
    /// ausfallen ließe.</summary>
    public int FilesVersion { get { lock (_gate) return _filesVersion; } }

    /// <summary>Gelesene Dateien anzeigen. Gezählt wird immer; aus blendet sie in den
    /// Zählern der Kachel und in <see cref="AgentDetail.Files"/> aus. Ein echter Wechsel erhöht <see cref="FilesVersion"/>,
    /// <see cref="Version"/> und die Version jedes Agenten mit Workfiles.</summary>
    public bool TrackReads
    {
        get { lock (_gate) return _trackReads; }
        set
        {
            lock (_gate)
            {
                if (_trackReads == value) return;
                _trackReads = value;
                _filesVersion++;
                _version++;
                foreach (var a in _agents)
                    if (_workFiles.CountsFor(a.Id) != (0, 0)) a.Touch();
            }
        }
    }

    /// <summary>Gespeicherte Änderungen einer Datei für „Änderungen“; der Pfad (von der Seite) geht hier durch
    /// <see cref="UrlPolicy.CheckLocalPath"/>; gesperrt oder unbekannt → null.</summary>
    public FileChanges? GetFileChanges(string rawPath)
    {
        lock (_gate)
            return UrlPolicy.CheckLocalPath(rawPath) is { } path ? _workFiles.Changes(path, NameOfFileAgent) : null;
    }

    /// <summary>Ist der geprüfte Pfad ein Workfile der Sitzung (geändert oder gelesen; Regel 13.6)?</summary>
    public bool IsWorkfile(string checkedPath)
    {
        lock (_gate) return _workFiles.IsWorkfile(checkedPath);
    }

    /// <summary>Anzeigenamen der Agenten, die die Datei geändert haben, nach
    /// der letzten Änderung absteigend, ordinal ohne Doppelte – für <c>GitChange.Agents</c>. Geprüfter Pfad; mit „\“ am
    /// Ende ein Ordner (nicht verfolgter Ordner der Git-Anzeige): die Agenten aller Workfiles darunter, je Agent nach
    /// seiner letzten Änderung dort. Thread-sicher (unter
    /// _gate; GitService ruft im Hintergrund).</summary>
    public IReadOnlyList<string> AgentNamesOfFile(string checkedPath)
    {
        lock (_gate) return _workFiles.AgentsOf(checkedPath).Select(NameOfFileAgent).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Offene Anfragen für <c>editor.openOnEdit</c> (älteste zuerst, höchstens <see cref="MaxAutoOpen"/>);
    /// leert die Warteschlange, jede Änderung kommt also einmal.</summary>
    public IReadOnlyList<AutoOpenRequest> TakeAutoOpen()
    {
        lock (_gate)
        {
            if (_autoOpen.Count == 0) return [];
            var requests = _autoOpen.ToArray();
            _autoOpen.Clear();
            return requests;
        }
    }

    // ------------------------------------------------------------------ Quellen

    /// <summary>
    /// <c>PostToolUse</c> Edit, Write oder NotebookEdit (aus <see cref="Apply"/>, auch für fremde Ereignisse; Regeln im
    /// Kopf der Datei). Der Hook-Patch geht in den Verlauf, bevor der Pfad geprüft ist: Der Verlauf zeigt den Pfad nur als
    /// Text.
    /// </summary>
    private void OnFileChange(HookEvent e, DateTimeOffset now)
    {
        if (!string.IsNullOrEmpty(e.AgentType) && _options.SkipAgentTypes.Contains(e.AgentType)) return;
        if (WorkFileEvents.FromHook(e, now) is not { } change) return;
        var agent = FindAgent(e.AgentId);
        if (agent is not null && change.ToolUseId is { } toolUseId && change.Patch is { Count: > 0 } patch)
            agent.ApplyHookPatch(toolUseId, patch);

        if (CheckedPath(change.RawPath, WorkfilesOwner) is not { } path) return;
        change = change with
        {
            AgentId = agent?.Id ?? change.AgentId,
            SessionId = agent?.SessionId ?? change.SessionId,   // Sitzung des Agenten
            RawPath = path,
        };
        if (!_workFiles.RecordChange(change)) return;
        BumpFiles();
        agent?.Touch();
        RememberFileAgent(change.AgentId);
        if (change.Staged || _foreignEvent) return;   // vorgemerkt: Datei unverändert; fremd: keine Nebenwirkung
        _autoOpen.Enqueue(new AutoOpenRequest(path, _workFiles.LastChangeLine, change.AgentId == MainFileAgent));
        while (_autoOpen.Count > MaxAutoOpen) _autoOpen.Dequeue();
    }

    /// <summary>Lesezugriffe eines Agenten aus der eben angewandten Protokollzeile (aus <see cref="ApplyLine"/>); die
    /// Version des Agenten stieg schon mit der Zeile.</summary>
    private void RecordAgentReads(AgentModel model, DateTimeOffset now)
    {
        foreach (var read in model.TakeReads())
            RecordRead(model.Id, model.SessionId, read.ToolUseId, read.Path, read.Line, now);
    }

    /// <summary>Ein Lesezugriff (Agent oder „main“): Pfad nach der Pfadregel, dann in den WorkFileTracker; true, wenn er
    /// übernommen wurde.</summary>
    private bool RecordRead(string agentId, string? sessionId, string toolUseId, string rawPath, int? offset, DateTimeOffset now)
    {
        if (CheckedPath(rawPath, WorkfilesOwner) is not { } path) return false;
        if (!_workFiles.RecordRead(new WorkFileRead(agentId, sessionId, toolUseId, path, offset, now))) return false;
        BumpFiles();
        RememberFileAgent(agentId);
        return true;
    }

    // ------------------------------------------------------------------ Stand und Namen

    /// <summary>Die Workfiles haben sich geändert (jede Übernahme; Verdrängungen geschehen nur dabei).</summary>
    private void BumpFiles() => _filesVersion++;

    /// <summary>Anzeigename in den Workfiles: „Hauptsitzung“ für main, sonst der Name des Agenten (auch eines ersetzten,
    /// dessen Kennung bekannt bleibt), sonst „Agent“. Billig – wird je Touch gerufen.</summary>
    private string NameOfFileAgent(string agentId) =>
        agentId == MainFileAgent ? MainSessionName : FindAgent(agentId)?.Name ?? UnknownAgentName;

    /// <summary>Merkt Name und Zähler eines Agenten mit Workfiles nach einer Übernahme (main nie: fester Name, kein
    /// Modell).</summary>
    private void RememberFileAgent(string agentId)
    {
        if (agentId == MainFileAgent) return;
        _fileAgents[agentId] = new FileAgentStamp(NameOfFileAgent(agentId), _workFiles.CountsFor(agentId));
    }

    /// <summary>
    /// Am Ende von <see cref="Apply"/> und <see cref="Poll"/>: Hat ein Agent mit Workfiles einen neuen Namen (etwa aus
    /// der <c>.meta.json</c>), steigt <see cref="FilesVersion"/> (Touches tragen den Namen); haben sich seine Zähler ohne
    /// eigene Übernahme geändert (Verdrängen über die Grenzen des WorkFileTracker) oder wechselte <c>HasChanges</c> einer
    /// seiner Dateien,
    /// bekommt er eine neue Version. Ein Agent ohne Workfiles fällt aus der Liste. true, wenn <see cref="FilesVersion"/>
    /// oder die Version eines Agenten stieg.
    /// </summary>
    private bool SyncFileAgents()
    {
        var touched = false;
        foreach (var id in _workFiles.TakeHasChangesFlips())   // immer abholen, auch ohne Agenten (sonst sammelt es sich)
        {
            if (FindAgent(id) is not { } flipped) continue;   // „main“ hat kein Modell
            flipped.Touch();
            touched = true;
        }
        if (_fileAgents.Count == 0) return touched;
        List<(string Id, FileAgentStamp? Stamp)>? updates = null;
        var renamed = false;
        foreach (var (id, stamp) in _fileAgents)
        {
            var name = NameOfFileAgent(id);
            var counts = _workFiles.CountsFor(id);
            if (name == stamp.Name && counts == stamp.Counts) continue;
            if (counts != stamp.Counts && FindAgent(id) is { } recounted)
            {
                recounted.Touch();
                touched = true;
            }
            if (name != stamp.Name && counts != (0, 0)) renamed = true;
            (updates ??= []).Add((id, counts == (0, 0) ? null : new FileAgentStamp(name, counts)));
        }
        if (updates is null) return touched;
        foreach (var (id, stamp) in updates)
        {
            if (stamp is { } s) _fileAgents[id] = s;
            else _fileAgents.Remove(id);
        }
        if (renamed) BumpFiles();
        return renamed || touched;
    }
}
