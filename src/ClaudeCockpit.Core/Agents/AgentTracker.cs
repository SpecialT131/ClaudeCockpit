// AgentTracker.cs – zentraler Zustand aller Agenten und Workflows einer Cockpit-Sitzung
// Stand: 2026-12-10
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Teams;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Agents;

public sealed record TrackerOptions
{
    public TimeSpan WorkflowIdle { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan WorkflowScanInterval { get; init; } = TimeSpan.FromMilliseconds(900);
    /// <summary>So lange wird nach einem fehlenden Subagenten-Protokoll gesucht (ab dem Start des Agenten) und die
    /// <c>.meta.json</c> versucht.</summary>
    public TimeSpan TranscriptSearch { get; init; } = TimeSpan.FromSeconds(30);
    public IReadOnlySet<string> SkipAgentTypes { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "statusline-setup" };
    /// <summary>Arbeitsordner der Sitzung: Wurzel der Workfiles für <c>RelPath</c>; der Tracker
    /// prüft ihn selbst nach der Pfadregel (gesperrt oder null → keine Wurzel). Setzt die App (<c>HookSession.Start</c>).</summary>
    public string? WorkingDirectory { get; init; }
    /// <summary>Anfangswert von <see cref="AgentTracker.TrackReads"/> (<c>workfiles.trackReads</c>); gezählt wird immer,
    /// die Einstellung blendet gelesene Dateien nur aus.</summary>
    public bool TrackReads { get; init; } = true;

    /// <summary>Optionen aus der Konfiguration: <c>WorkflowIdle</c> =
    /// <c>workflowIdleSeconds</c>, <c>SkipAgentTypes</c> = <c>skipAgentTypes</c> (ohne Groß-/Kleinschreibung),
    /// <c>TrackReads</c> = <c>workfiles.trackReads</c>, alles andere Standard (<c>WorkingDirectory</c> setzt die App). Die App
    /// liest sie einmal beim Start; eine Änderung von <c>config.json</c> wirkt erst beim nächsten Start des Cockpits –
    /// außer <c>workfiles.trackReads</c>, das die App zur Laufzeit über <see cref="AgentTracker.TrackReads"/> setzt.</summary>
    public static TrackerOptions FromConfig(CockpitConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new TrackerOptions
        {
            WorkflowIdle = TimeSpan.FromSeconds(config.WorkflowIdleSeconds),
            SkipAgentTypes = new HashSet<string>(config.SkipAgentTypes, StringComparer.OrdinalIgnoreCase),
            TrackReads = config.WorkfilesTrackReads,
        };
    }
}

public sealed partial class AgentTracker : IDisposable
{
    private readonly object _gate = new();
    private readonly TrackerOptions _options;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string> _log;
    private readonly List<AgentModel> _agents = [];
    private readonly Dictionary<string, AgentModel> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AgentModel> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, JsonlTailer> _tailers = new(StringComparer.Ordinal);
    private readonly List<WorkflowRun> _workflows = [];
    private readonly List<PendingSpawn> _spawns = [];
    private int _version;
    /// <summary><c>cwd</c> der Hauptsitzung (<see cref="UpdateSession"/>); gelesen nur unter <see cref="_gate"/>.</summary>
    private string? _cwd;
    /// <summary>In <see cref="Dispose"/> unter <see cref="_gate"/> gesetzt; Ergebnisse aus dem Hintergrund (Worktree-Rückfall)
    /// werden danach verworfen.</summary>
    private bool _disposed;

    /// <param name="options">Optionen; Standard <see cref="TrackerOptions"/>.</param>
    /// <param name="clock">Uhr des Trackers; Standard <see cref="DateTimeOffset.Now"/>.</param>
    /// <param name="log">Protokollzeilen; Standard: keine.</param>
    /// <param name="teamFiles">Lesender Zugriff auf Claudes Team- und Aufgabendateien; Standard <see cref="TeamFiles"/>, die Tests geben einen Schein.</param>
    public AgentTracker(TrackerOptions? options = null, Func<DateTimeOffset>? clock = null, Action<string>? log = null,
                        ITeamFiles? teamFiles = null)
    {
        _options = options ?? new TrackerOptions();
        _clock = clock ?? (() => DateTimeOffset.Now);
        _log = log ?? (_ => { });
        _teamFiles = teamFiles ?? new TeamFiles();
        _workFiles = new WorkFileTracker(_options.WorkingDirectory);   // prüft die Wurzel selbst
        _trackReads = _options.TrackReads;
        Usage = new UsageState(_clock);
    }

    /// <summary>Werte der Balken „Woche“ und „Kontext“: Die App gibt die
    /// Statuszeilen-Eingaben hinein (<see cref="UsageState.ApplyStatusLine"/>), der Tracker die Antworten und
    /// <c>/context</c> des Hauptprotokolls und den Wechsel der Hauptsitzung. Sperrt selbst; aufgerufen wird es unter der
    /// Sperre des Trackers und aus <c>HookSession.OnStatusLine</c> unter deren <c>_applyGate</c>. Die Sperrfolge ist
    /// überall <c>_applyGate</c> → Tracker → <c>UsageState</c>; <c>UsageState</c> ruft nichts zurück, eine Umkehr gibt es
    /// nicht.</summary>
    public UsageState Usage { get; }

    /// <summary>Zahl der laufenden Agenten der Hauptsitzung; dieselbe
    /// Zählung wie die Prüfung „fertig erst ohne laufende Agenten“ (<c>RunningMainAgents</c>), unter der Sperre.</summary>
    public int RunningMainAgentCount { get { lock (_gate) return RunningMainAgents(); } }

    /// <summary>Aktuelle Hauptsitzung (wie <see cref="TrackerSnapshot.SessionId"/>); nicht im Vertrag.</summary>
    public string? SessionId { get { lock (_gate) return _mainSessionId; } }
    /// <summary><c>cwd</c> der letzten Ereignisse der Hauptsitzung ohne <c>agent_id</c> (wie
    /// <see cref="TrackerSnapshot.Cwd"/>); nicht im Vertrag.</summary>
    public string? Cwd { get { lock (_gate) return _cwd; } }
    /// <summary>Hauptprotokoll, das der Tracker liest: <c>transcript_path</c> der letzten Ereignisse der Hauptsitzung ohne
    /// <c>agent_id</c> nach der Pfadregel, normalisiert; null, solange keins bekannt oder der Pfad gesperrt ist (nie der
    /// rohe Pfad). Nicht im Vertrag.</summary>
    public string? MainTranscript { get { lock (_gate) return _mainMonitor?.Path; } }
    public int Version { get { lock (_gate) return _version; } }
    /// <summary>Die Hauptsitzung arbeitet: ab <c>UserPromptSubmit</c> bzw. <c>PreToolUse</c> der Hauptsitzung bis
    /// <c>Stop</c>, <c>StopFailure</c>, <c>Notification</c> <c>idle_prompt</c> oder <c>SessionStart</c> (außer
    /// <c>compact</c>) und den Signalen des Hauptprotokolls (AgentTracker.Attention.cs); Grundlage des Zustands der
    /// Hauptsitzung. <see cref="ProcessExited"/> ändert ihn nicht.</summary>
    public bool MainWorking { get { lock (_gate) return _mainWorking; } }
    /// <summary>Ein <c>Stop</c> der Hauptsitzung hält „fertig“ wegen laufender Agenten zurück (Hinweis <c>agents-running</c>),
    /// und weder „fertig“ (auch aus dem Rückfall) noch neue Arbeit über Hooks, ein Wechsel, <c>SessionStart</c> (außer
    /// <c>compact</c>), <c>SessionEnd</c>, <c>StopFailure</c> oder das Ende von Claude haben das aufgehoben. Solange es gilt, gilt die Leiste „Claude wartet auf
    /// ‹n› Agenten“; der Publisher entfernt sie, sobald es nicht mehr gilt.</summary>
    public bool DoneHeld { get { lock (_gate) return _doneHeld; } }

    /// <summary>Claudes wiederkehrende Planungen, die seit dem letzten Abholen angeboten wurden: aus <c>session_crons</c> des <c>Stop</c> der Hauptsitzung, nur <c>recurring</c> mit gültigem
    /// Cron-Ausdruck, je Kennung einmal je Hauptsitzung, nach einem Wechsel der Hauptsitzung wieder (OfferSessionCrons in
    /// AgentTracker.Lifecycle.cs). Fremde Sitzungen, Agenten und Hintergrund-Sitzungen bieten nichts an. Nur der Publisher
    /// des Hauptfensters holt sie ab (wie <see cref="TakeNotices"/>); in der Reihenfolge der Meldungen.</summary>
    public IReadOnlyList<SessionCron> TakeOfferedCrons()
    {
        lock (_gate)
        {
            if (_pendingCrons.Count == 0) return [];
            var taken = _pendingCrons.ToArray();
            _pendingCrons.Clear();
            return taken;
        }
    }

    // ------------------------------------------------------------------ Hook-Ereignisse

    public void Apply(HookEvent e)
    {
        // InstructionsLoaded: keine Wirkung auf Sitzung, Aufmerksamkeit, Warten oder
        // Hintergrund-Sitzungen – Claude liest parallel zu einer offenen Freigabe, und ein Read in einem Unterordner löst
        // das Ereignis aus. Die Nutzung nimmt es an diesem Tracker vorbei.
        if (e.EventName == "InstructionsLoaded") return;
        lock (_gate)
        {
            var now = _clock();
            if (e.Origin.IsForeign)
            {
                // Hintergrund-Sitzung: nur ihre eigene Liste, kein UpdateSession, keine Syncs
                // (AgentTracker.Background.cs)
                ApplyBackground(e, now);
                if (e.EventName == "PostToolUse" && ArtifactCalls.IsCandidate(e.ToolName)) OnArtifactCall(e, now, background: true);
                // Nennungen wie ihre Werkzeugaufrufe
                if (e.EventName == "Stop" || (e.EventName == "SubagentStop" && IsBackgroundAnswerAgent(e)))
                    OnAnswerLinks(e, now, background: true);
                _version++;
                return;
            }
            UpdateSession(e, now);
            _foreignEvent = !IsMainEvent(e);
            try
            {
                ApplyToAttention(e, now);   // „wartet“, Sitzungszustand, Hauptprotokoll
                LinkWorkflowTranscript(e);  // agent_transcript_path im Ordner eines Laufs, vor SubagentStop
                FollowSessionTranscript(e, now);   // Protokoll nach /clear im Ordner der neuen Sitzung, vor SubagentStop
                // Team- und Aufgabendateien liest erst Poll; ein passender Hook macht es sofort
                if (!_foreignEvent) NoteTeamTrigger(e);
                switch (e.EventName)
                {
                    case "PreToolUse" when IsAgentTool(e.ToolName):
                        RememberSpawn(e.ToolInput, e.ToolUseId, NormalizeAgentId(e.AgentId), now);
                        break;
                    case "PostToolUse" when IsAgentTool(e.ToolName):
                        OnAgentCall(e, now);
                        break;
                    case "PreToolUse" or "PostToolUse" when e.ToolName == "SendMessage":
                        OnSendMessage(e, now);
                        break;
                    case "PostToolUse" when e.ToolName == "Workflow":
                        OnWorkflowStart(e, now);
                        break;
                    case "PostToolUse" when e.ToolName is "Edit" or "Write" or "NotebookEdit":
                        OnFileChange(e, now);   // Workfiles, auch für fremde Ereignisse
                        break;
                    case "PostToolUse" when ArtifactCalls.IsCandidate(e.ToolName):
                        OnArtifactCall(e, now, background: false);   // Artefakte
                        break;
                    case "SubagentStart":
                        OnSubagentStart(e, now);
                        break;
                    case "SubagentStop":
                        OnSubagentStop(e, now);
                        // Nennungen nur von einem Agenten, den der Tracker kennt (nie Claudes interner Hilfsagent)
                        if (FindAgent(e.AgentId) is not null) OnAnswerLinks(e, now, background: false);
                        break;
                    case "TeammateIdle":
                        OnTeammateIdle(e, now);
                        break;
                    case "UserPromptSubmit":
                        OnUserPromptSubmit(e, now);
                        break;
                    case "Stop":
                        OnStop(e, now);
                        OnAnswerLinks(e, now, background: false);   // Artefakte von Claude genannt
                        break;
                    case "StopFailure":
                        OnStopFailure(e, now);   // Hinweis main-error
                        break;
                    case "SessionStart":
                        OnSessionStart(e, now);
                        break;
                    case "SessionEnd":
                        OnSessionEnd(e, now);
                        break;
                }
                // Jedes Ereignis mit agent_id setzt das cwd dieses Agenten – nach dem Verteiler, damit
                // auch das anlegende SubagentStart zählt.
                if (!string.IsNullOrEmpty(e.Cwd) && FindAgent(e.AgentId) is { } agent) agent.Cwd = e.Cwd;
            }
            finally
            {
                _foreignEvent = false;
            }
            SyncMessages(now);   // ▶/◀ und Rundenzustand aus dem Zustand der Agenten, vor den Versionen der Läufe
            SyncSpawnLinks();    // Kind seinem Aufruf zugeordnet → Aufrufer berührt, vor den Versionen der Läufe
            SyncTeamVersion();   // Teams: Ende, CurrentSession nach einem Wechsel der Hauptsitzung
            SyncRunVersions();
            SyncFileAgents();   // Namen und Zähler der Agenten mit Workfiles
            SyncArtifactAgents();   // Name eines Agenten mit Artefakten
            CheckDoneFallback(now);   // Ruhe nach dem letzten Agenten beginnt mit seinem Ende (AgentTracker.Lifecycle.cs)
            _version++;
        }
    }

    // ------------------------------------------------------------------ Nachlesen (Timer)

    /// <summary>Durchsucht die Workflow-Läufe, liest neue Protokollzeilen (Agenten, dann Hauptprotokoll), prüft das Ende
    /// der Läufe; true, wenn sich etwas änderte.</summary>
    /// <param name="meter">Misst die Abschnitte dieses Aufrufs und das Warten auf die Sperre (Hänger-Diagnose, 2026-12-01; der
    /// Agenten-Takt des Hauptfensters); null = keine Messung. Ändert nichts am Ablauf.</param>
    public bool Poll(AgentTickMeter? meter = null)
    {
        meter?.Enter(AgentTickPart.Lock);
        lock (_gate)
        {
            meter?.Enter(AgentTickPart.Runs);
            var now = _clock();
            var before = _version;
            var runs = RunStamp();

            // Zuerst die Läufe: Journal und Ordner ordnen die Protokolle zu, die gleich danach gelesen werden.
            ScanWorkflows(now);

            meter?.Enter(AgentTickPart.Agents);
            foreach (var model in _agents.ToList())
            {
                if (model.IsFinal)
                {
                    // Finale Agenten noch FinalReadGrace lang nachlesen (die letzten Zeilen kommen nach dem Ende), dann
                    // den Tailer schließen (Position bleibt)
                    if (ReadAfterEnd(model, now)) _version++;
                    continue;
                }
                // .meta.json vor dem Protokoll: Die Zuordnung über toolUseId ersetzt den Abgleich über den Auftrag.
                if (PollMeta(model, now)) _version++;
                if (ReadTranscript(model, now)) _version++;
                if (model.MessageCount == 0 && model.Kind == AgentKind.Subagent &&
                    now - model.Started < _options.TranscriptSearch)
                {
                    TryRelocateTranscript(model);
                }
            }

            meter?.Enter(AgentTickPart.PollRest);
            // Nach der Agentenschleife (die .meta.json ist gelesen): Worktree-Branch aus dem cwd im Hintergrund.
            if (StartWorktreeReads()) _version++;

            // Nach den Agenten: Der Fehler eines Vordergrund-Agenten braucht dessen tool_use_id aus der .meta.json.
            meter?.Enter(AgentTickPart.MainTranscript);
            if (PollMainTranscript(now)) _version++;

            meter?.Enter(AgentTickPart.PollRest);
            if (StopMissingBackgroundAgents(now)) _version++;

            // Teams: Config der eigenen Sitzung höchstens 1/s bzw. sofort nach einem Hook, Zuordnung der Mitglieder
            meter?.Enter(AgentTickPart.Teams);
            if (PollTeams(now)) _version++;

            meter?.Enter(AgentTickPart.PollRest);
            // Zuletzt das Ende der Läufe (abgebrochen, Ruhe) und die Version je Lauf. Zeitabhängige
            // Zustandswechsel gibt es seit dem Wegfall der 4-s-Heuristik nicht mehr.
            CheckRunEnds(now);
            // Nachrichten: Frist „noch nicht aufgenommen“, dann was aus dem Zustand der Agenten folgt – vor
            // SyncRunVersions, damit der Laufrahmen des Agentenfensters im selben Takt folgt
            if (TickMessages(now)) _version++;
            if (SyncMessages(now)) _version++;
            // tool_use_id aus der .meta.json (oben in der Agentenschleife) → Aufrufer berührt; ReadMeta sieht nur die
            // Version des Kindes
            if (SyncSpawnLinks()) _version++;
            SyncTeamVersion();   // in jedem Takt
            SyncRunVersions();
            if (RunStamp() != runs) _version++;
            if (SyncFileAgents()) _version++;   // neuer Name (etwa aus der .meta.json) oder neue Version eines Agenten mit Workfiles
            if (SyncArtifactAgents()) _version++;
            // Zuletzt, nach allen Endzuständen dieses Takts: Rückfall „fertig“ nach 10 s Ruhe (nur ein Hinweis, keine Version)
            CheckDoneFallback(now);

            return _version != before;
        }
    }

    // ------------------------------------------------------------------ Ausgabe

    public TrackerSnapshot Snapshot()
    {
        lock (_gate)
        {
            var now = _clock();
            var agents = _agents.Select(a => Summarize(a, now)).ToList();
            var workflows = _workflows.Select(w => SummarizeRun(w, now)).ToList();   // Gates, Summen, Version je Lauf
            var active = agents.Count(a => IsActiveState(a.State))
                         + workflows.Count(w => w.State == "running" && w.AgentCount == 0);
            // WaitingCount = Zahl der Einträge von Attention().
            return new TrackerSnapshot(_mainSessionId, _cwd, agents, workflows, active,
                                       WaitingCount: _waits.Count + BackgroundWaitingCount(), _version, now, BackgroundSnapshot());
        }
    }

    public AgentDetail? GetDetail(string id)
    {
        lock (_gate)
        {
            if (!_byId.TryGetValue(id, out var a)) return null;
            var now = _clock();
            Dictionary<string, string>? spawned = null;   // tool_use_id → gestarteter Agent, erst beim ersten Agent-Schritt
            string? SpawnedOf(AgentEntry e)
            {
                if (e.Kind != EntryKind.Tool || !IsAgentTool(e.Title) || string.IsNullOrEmpty(e.ToolUseId)) return null;
                spawned ??= AgentsByToolUseId();
                return spawned.GetValueOrDefault(e.ToolUseId);
            }
            var entries = a.Entries.Select(e => new AgentEntryDto(
                Seq: e.Seq,
                Kind: e.Kind.ToString().ToLowerInvariant(),
                Title: e.Title,
                Text: e.Text,
                Detail: e.Detail,
                DetailStyle: e.DetailStyle.ToString().ToLowerInvariant(),
                Output: e.Output,
                Status: e.Status.ToString().ToLowerInvariant(),
                Tool: e.Kind == EntryKind.Tool ? e.Title : null,   // Title ist bei Tool der Werkzeugname
                Path: e.Path,
                Line: e.Line,
                Diff: e.Diff,              // Liste wird nie verändert, nur ersetzt
                SpawnedId: SpawnedOf(e))).ToList();   // nur Agent-Schritte
            // Dateien des Agenten: je Eintrag nur sein Touch; gelesene nur mit TrackReads
            var files = _workFiles.ForAgent(a.Id, NameOfFileAgent, IsCurrentSession, _trackReads);
            return new AgentDetail(Summarize(a, now), a.Briefing, a.Result, entries, files, RoundsOf(a));   // Runden
        }
    }

    /// <summary>Zustände, die als aktiv zählen (TrackerSnapshot.ActiveCount).</summary>
    private static bool IsActiveState(string state) => state is "running" or "waiting" or "idle";

    /// <summary>
    /// Angezeigter Zustand eines Agenten ("running", "waiting", "idle", "done", "error", "stopped", "ended"): "waiting",
    /// wenn der Agent eine offene Freigabe hat und sonst "running" oder "idle" wäre.
    /// </summary>
    private string EffectiveState(AgentModel a)
    {
        var state = LifeState(a);
        return state is "running" or "idle" && AttentionOf(a) is not null ? "waiting" : state;
    }

    private static string LifeState(AgentModel a)
    {
        return a.State switch
        {
            AgentState.Running => "running",
            AgentState.Idle => "idle",
            AgentState.Done => "done",
            AgentState.Error => "error",
            AgentState.Stopped => "stopped",
            _ => "ended",
        };
    }

    /// <summary>Art im Vertrag (<c>AgentSummary.Kind</c>) und im Protokoll.</summary>
    private static string KindName(AgentKind kind) => kind switch
    {
        AgentKind.Teammate => "teammate",
        AgentKind.WorkflowAgent => "workflow-agent",
        _ => "subagent",
    };

    private AgentSummary Summarize(AgentModel a, DateTimeOffset now)
    {
        var state = EffectiveState(a);
        var wait = state == "waiting" ? AttentionOf(a) : null;
        var (changedFiles, readFiles) = _workFiles.CountsFor(a.Id);
        return new AgentSummary(
            Id: a.Id,
            Kind: KindName(a.Kind),
            Name: a.Name,
            AgentType: a.AgentType,
            Description: a.Description,
            Task: a.Task,
            Model: ModelNames.Display(a.Model),   // resolvedModel → message.model → .meta.json, roh
            State: state,
            Attention: wait is null ? null : ToInfo(wait),
            Background: a.Background,
            ContextTokens: a.ContextTokens,
            OutputTokens: a.OutputTokens,
            Tools: a.ToolCount,
            PendingTools: a.PendingTools,
            Started: a.Started,
            Finished: a.Finished,
            LastTool: a.LastTool,
            LastText: a.LastText is null ? null : TextUtil.Clip(a.LastText, 400),
            Recent: a.Recent,   // unveränderliche Kopie im Modell (wird ersetzt, nie verändert)
            WorkflowKey: a.WorkflowKey,
            Phase: a.Phase,
            TeamName: a.TeamName,
            Color: a.Color,
            WorktreeBranch: a.WorktreeBranch ?? a.CwdBranch,   // .meta.json, sonst aus dem cwd
            Cwd: a.Cwd,
            SessionId: a.SessionId,
            CurrentSession: IsCurrentSession(a.SessionId),
            HasTranscript: a.HasTranscript,
            ChangedFiles: changedFiles,                  // Workfiles
            ReadFiles: _trackReads ? readFiles : 0,      // nur gelesene; ausgeblendet ohne workfiles.trackReads
            Round: a.Round,                              // Runde
            TeamKey: a.TeamKey,                          // Team-Rahmen
            CallerId: CallerIdOf(a),                     // Kennung des Aufrufers im Snapshot
            MessageCount: MessageCountOf(a),             // Einträge der Runden, nicht a.MessageCount
            Version: a.Version);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var t in _tailers.Values) t.Dispose();
            _tailers.Clear();
            foreach (var w in _workflows) w.Journal?.Dispose();
            _mainMonitor?.Dispose();
            _mainMonitor = null;
        }
    }
}
