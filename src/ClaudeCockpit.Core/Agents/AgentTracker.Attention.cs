// AgentTracker.Attention.cs – „wartet“, Sitzungszustand und Hauptprotokoll im AgentTracker
// Stand: 2026-12-22
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Transcripts;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>Schlüssel der Hauptsitzung unter den Quellen (keine normalisierte Agenten-Kennung ist leer).</summary>
    private const string MainSource = "";
    private const string MainSessionName = "Hauptsitzung";
    /// <summary>Anzeigename einer unbekannten <c>agent_id</c> ohne <c>agent_type</c>.</summary>
    private const string UnknownAgentName = "Agent";
    /// <summary>So viele Aufrufe des Hauptprotokolls merkt sich die Zuordnung <c>tool_use_id</c> → Werkzeug und Kurzform.</summary>
    private const int MaxMainToolUses = 500;

    /// <summary>Offene Freigaben je Quelle (<see cref="MainSource"/> oder normalisierte <c>agent_id</c>); je Quelle eine,
    /// die neueste Anfrage ersetzt die alte.</summary>
    private readonly Dictionary<string, OpenWait> _waits = new(StringComparer.Ordinal);
    /// <summary>Einfügereihenfolge der Freigaben (stabile Sortierung bei gleicher Zeit).</summary>
    private long _waitOrder;
    /// <summary>Zählt jedes Öffnen und Schließen einer Freigabe (Änderungserkennung in <see cref="Poll"/>).</summary>
    private int _waitChanges;

    private MainTranscriptMonitor? _mainMonitor;
    /// <summary>Roher <c>transcript_path</c>, für den der Monitor angelegt (bzw. als gesperrt erkannt) wurde.</summary>
    private string? _mainMonitorSource;
    /// <summary>Letzter <c>custom-title</c> bzw. <c>ai-title</c> des Hauptprotokolls seit dem Anlegen des Monitors; ein neues Hauptprotokoll setzt beide zurück.</summary>
    private string? _mainCustomTitle;
    private string? _mainAiTitle;
    /// <summary><c>tool_use_id</c> → Werkzeug, Kurzform und bei Read Pfad und <c>offset</c>.</summary>
    private readonly Dictionary<string, (string Tool, string Key, string? FilePath, int? Offset)> _mainToolUses = new(StringComparer.Ordinal);
    private readonly Queue<string> _mainToolUseOrder = new();

    /// <summary>Mindestens ein Hook-Ereignis kam an (<c>Hooks</c> „ok“; „off“ setzt die App).</summary>
    private bool _hooksSeen;
    private string? _sessionModel;
    private string? _sessionModelId;
    private string? _sessionEffort;
    /// <summary>Ultracode laut Hauptprotokoll, das zuletzt gelesene Signal gilt; null = unbekannt. Bleibt über
    /// <c>/clear</c> (gleicher Prozess, gemessen), <see cref="ClaudeStarted"/> setzt zurück.</summary>
    private bool? _sessionUltracode;
    private string? _sessionPermissionMode;
    /// <summary>Die Hauptsitzung arbeitet (seit <c>UserPromptSubmit</c>); vor dem ersten Ereignis frei.</summary>
    private bool _mainWorking;
    /// <summary>Das letzte <c>UserPromptSubmit</c> der Hauptsitzung begann mit „/“ (lokaler Befehl).</summary>
    private bool _mainPromptWasCommand;
    /// <summary>„Sitzung beendet“: <c>SessionEnd</c> außer <c>clear</c>/<c>resume</c> oder <see cref="ProcessExited"/>;
    /// gilt bis zum nächsten <c>SessionStart</c> der Hauptsitzung bzw. bis zum Wechsel der Hauptsitzung
    /// (<see cref="SetMainSession"/>; nach <see cref="ProcessExited"/> auch ohne <c>SessionStart</c>).</summary>
    private bool _sessionClosed;
    /// <summary>Zahl der <c>Stop</c> der Hauptsitzung (<see cref="OnStop"/>), über alle Hauptsitzungen dieses Trackers,
    /// nie zurückgesetzt.</summary>
    private int _mainTurns;

    // ------------------------------------------------------------------ Öffentlich

    public AttentionSnapshot Attention()
    {
        lock (_gate)
        {
            var items = _waits.Values.Select(w => (w.Since, w.Order, Item: ToItem(w)))
                .Concat(BackgroundWaitItems())
                .OrderBy(x => x.Since).ThenBy(x => x.Order)
                .Select(x => x.Item)
                .ToList();
            return new AttentionSnapshot(items.Count, items);
        }
    }

    /// <summary>Sitzungszustand für Statusleiste und Schalter.</summary>
    public SessionStateDto SessionState()
    {
        lock (_gate) return BuildSessionState();
    }

    /// <summary>Modelle, die das Cockpit gesehen hat: die Kennung der Hauptsitzung (roh, z. B. „claude-opus-5-5“, falls
    /// bekannt), dann die rohe Kennung jedes Agenten (<c>AgentModel.Model</c>: aufgelöstes Modell, Protokoll oder Alias der
    /// <c>.meta.json</c>), in der Reihenfolge des Trackers, mit Doppeln. Nichts fest verdrahtet.</summary>
    public IReadOnlyList<string> SeenModels()
    {
        lock (_gate)
        {
            var models = new List<string>();
            if (!string.IsNullOrEmpty(_sessionModelId)) models.Add(_sessionModelId);
            foreach (var agent in _agents)
                if (!string.IsNullOrEmpty(agent.Model)) models.Add(agent.Model);
            return models;
        }
    }

    private SessionStateDto BuildSessionState()
    {
        var reason = NotReadyCode();
        return new SessionStateDto(_sessionModel, _sessionModelId, _sessionEffort, _sessionPermissionMode,
                                   Ready: reason is null, NotReady: reason, Hooks: _hooksSeen ? "ok" : "pending",
                                   Turns: _mainTurns, Ultracode: _sessionUltracode);
    }

    /// <summary>Code des Grundes (NotReadyCodes), warum der Schalter gesperrt ist, in dieser Reihenfolge; null = bereit.
    /// Jede offene Freigabe sperrt: Auch die Dialoge
    /// von Subagenten und Teammates stehen im Terminal der Hauptsitzung. Den Grund bestimmt die
    /// Freigabe der Hauptsitzung, sonst die älteste. Finale Agenten haben keine (<see cref="ApplyToWaits"/>,
    /// <see cref="EndWaitOf"/>).</summary>
    private string? NotReadyCode()
    {
        if (!_hooksSeen) return NotReadyCodes.Starting;
        if (_sessionClosed) return NotReadyCodes.Ended;
        if (_waits.Count > 0)
        {
            var wait = _waits.TryGetValue(MainSource, out var main)
                ? main
                : _waits.Values.OrderBy(w => w.Since).ThenBy(w => w.Order).First();
            return wait.Kind == "question" ? NotReadyCodes.Question : NotReadyCodes.Permission;
        }
        return _mainWorking ? NotReadyCodes.Working : null;
    }

    // ------------------------------------------------------------------ Hook-Ereignisse

    /// <summary>
    /// Aus <see cref="Apply"/> nach <see cref="UpdateSession"/>: Hooks „ok“, Sitzungszustand
    /// (nur Ereignisse der Hauptsitzung selbst, ohne <c>agent_id</c>) und offene Freigaben. <c>SessionStart</c>
    /// <c>startup</c> beendet alle Freigaben, <c>SessionEnd</c> der Hauptsitzung außer <c>clear</c>/<c>resume</c> auch
    /// und setzt „Sitzung beendet“ (bei <c>clear</c>/<c>resume</c> endet nur die Freigabe der Hauptsitzung).
    /// </summary>
    private void ApplyToAttention(HookEvent e, DateTimeOffset now)
    {
        // Meldungen der Agentenansicht: Sie kommen aus dem eigenen
        // Prozess, betreffen aber andere Sitzungen – kein „fertig“, kein „wartet“, kein Sitzungszustand (gemessen (e)).
        if (IsAgentViewNotice(e)) return;
        _hooksSeen = true;   // den Monitor des Hauptprotokolls hat UpdateSession schon gesetzt (SetMainTranscript)
        // Team-Ereignisse ohne agent_id (vor 2.1.290, Doku hooks) gehören einem Teammate wie in OnTeammateIdle, nicht der
        // Hauptsitzung: Sie beenden ihre Freigabe nicht und ändern ihren Zustand nicht.
        var fromMain = IsFromMainSession(e) && !IsTeamEvent(e.EventName);
        if (fromMain) ApplyToSessionState(e, now);

        if (e.EventName == "SessionStart" && e.Source == "startup")
        {
            EndAllWaits();   // neuer Prozess
            return;
        }
        if (fromMain && e.EventName == "SessionEnd" && NullIfEmpty(e.Reason) is not ("clear" or "resume"))
        {
            CloseMainSession();
            return;
        }

        var source = NormalizeAgentId(e.AgentId) ?? (fromMain ? MainSource : null);
        if (source is not null) ApplyToWaits(source, e, now);
    }

    /// <summary>Ereignisse der Team-Hooks.</summary>
    private static bool IsTeamEvent(string eventName) => eventName is "TeammateIdle" or "TaskCreated" or "TaskCompleted";

    /// <summary><c>Notification</c> mit einem <c>notification_type</c>, der mit „agent_“ beginnt.</summary>
    private static bool IsAgentViewNotice(HookEvent e) =>
        e.EventName == "Notification" && e.NotificationType?.StartsWith("agent_", StringComparison.Ordinal) == true;

    private void ApplyToSessionState(HookEvent e, DateTimeOffset now)
    {
        if (e.EffortLevel is { } effort && EffortSignal.IsLevel(effort)) _sessionEffort = effort;
        if (!string.IsNullOrEmpty(e.PermissionMode)) _sessionPermissionMode = e.PermissionMode;
        switch (e.EventName)
        {
            case "SessionStart":
                if (!string.IsNullOrEmpty(e.Model)) SetSessionModel(e.Model);
                if (e.Source != "compact")
                {
                    _mainWorking = false;
                    ForgetDoneState();   // kein Rückfall „fertig“ über einen neuen Start (AgentTracker.Lifecycle.cs)
                }
                _sessionClosed = false;
                break;
            case "UserPromptSubmit":
                _mainWorking = true;
                NoteMainWorking();   // Rückfall „fertig“ entfällt, der nächste Stop entscheidet (AgentTracker.Lifecycle.cs)
                _mainPromptWasCommand = (e.Prompt ?? string.Empty).TrimStart().StartsWith('/');
                OnPromptLinks(e, now);   // Bezug „verlinkt“
                break;
            case "PreToolUse":
                // Runden ohne UserPromptSubmit: jedes PreToolUse der Hauptsitzung heißt „arbeitet“
                _mainWorking = true;
                NoteMainWorking();
                break;
            case "Stop":
            case "StopFailure":
            case "Notification" when e.NotificationType == "idle_prompt":
                _mainWorking = false;
                break;
        }
    }

    /// <summary>
    /// Freigaben einer Quelle: <c>PermissionRequest</c> öffnet bzw. ersetzt; <c>Notification</c>
    /// <c>permission_prompt</c> der Hauptsitzung öffnet nur, wenn keine Freigabe offen ist (Rückfall ohne Werkzeug und
    /// Kurzform; <c>Notification</c> trägt keine <c>agent_id</c>). Die Tool-Hooks derselben Quelle beenden eine
    /// Freigabe aus <c>PermissionRequest</c> nur, wenn sie zu ihrem Aufruf gehören: <c>PostToolUse</c> und
    /// <c>PostToolUseFailure</c> mit gleichem Werkzeug und gleicher Kurzform (bestätigt bzw. gescheitert), <c>PreToolUse</c>
    /// nie. Claude führt nebenläufig sichere Werkzeuge (Read, Grep, WebFetch, Agent …) parallel aus, während der Dialog
    /// offen ist; ihre Hooks gehören zu anderen Aufrufen. Das <c>PreToolUse</c> derselben Anfrage kommt ≈ 0,1 s davor und
    /// kann wegen der parallelen Verbindungen des HookServer danach ankommen (Vorklärungen 4); ein späterer Aufruf kommt
    /// erst nach dem Ergebnis, das die Freigabe schon beendet hat (<c>tool_result</c> im Protokoll). Jedes andere Ereignis
    /// derselben Quelle beendet sie – außer <c>Notification</c> und <c>SubagentStart</c> (kommt in echter Reihenfolge
    /// vor der Anfrage); <c>SubagentStop</c> die des Agenten. Der Rückfall aus <c>Notification</c> kennt kein Werkzeug
    /// und endet mit jedem Ereignis der Hauptsitzung außer <c>Notification</c> und <c>SubagentStart</c>, auch mit jedem
    /// Tool-Hook. Nichts öffnet eine Freigabe eines finalen Agenten (er wartet nicht mehr; sonst zählte sie, ohne an
    /// einer Kachel zu erscheinen und je zu enden) und, solange die Sitzung beendet ist, keine der Hauptsitzung oder einer
    /// unbekannten <c>agent_id</c> (eine Anfrage, die nach dem Ende ankommt; <see cref="CanOpenWait"/>).
    /// </summary>
    private void ApplyToWaits(string source, HookEvent e, DateTimeOffset now)
    {
        switch (e.EventName)
        {
            case "PermissionRequest" or "Notification" when !CanOpenWait(source):
                return;
            case "PermissionRequest":
                var tool = e.ToolName ?? string.Empty;
                SetWait(new OpenWait
                {
                    Source = source,
                    FallbackName = NullIfEmpty(e.AgentType) ?? UnknownAgentName,
                    Kind = tool == "AskUserQuestion" ? "question" : "permission",
                    Tool = tool,
                    Summary = AttentionText.Summary(e.ToolName, e.ToolInput),
                    Since = now,
                    Order = ++_waitOrder,
                });
                return;
            case "Notification":
                if (source == MainSource && e.NotificationType == "permission_prompt" && _waits.Count == 0)
                    SetWait(new OpenWait
                    {
                        Source = MainSource,
                        FallbackName = MainSessionName,
                        Kind = "permission",
                        Tool = string.Empty,
                        Summary = string.Empty,
                        Since = now,
                        Order = ++_waitOrder,
                        FromNotification = true,
                    });
                return;
            case "SubagentStart":
                return;
            case "PreToolUse" or "PostToolUse" or "PostToolUseFailure"
                when _waits.TryGetValue(source, out var open) && !open.FromNotification &&
                     (e.EventName == "PreToolUse" || !IsCallOf(open, e)):
                return;
        }
        EndWait(source);
    }

    /// <summary>Gehört der Tool-Hook zum Aufruf der Freigabe? Gleiches Werkzeug und gleiche Kurzform
    /// (<see cref="AttentionText.Summary"/>), wie beim <c>tool_result</c> im Protokoll.</summary>
    private static bool IsCallOf(OpenWait wait, HookEvent e) =>
        (e.ToolName ?? string.Empty) == wait.Tool && AttentionText.Summary(e.ToolName, e.ToolInput) == wait.Summary;

    /// <summary>Darf diese Quelle eine Freigabe öffnen? Nicht ein finaler Agent (auch über einen Alias seiner Kennung);
    /// solange „Sitzung beendet“ gilt, weder die Hauptsitzung noch eine unbekannte <c>agent_id</c> (sonst „◆ 1 wartet“
    /// ohne Kachel bis zum nächsten Sitzungsende). Ein bekannter, nicht finaler Agent darf weiter: Ein neuer Agent ist über
    /// <c>SubagentStart</c> vor seiner Anfrage bekannt.</summary>
    private bool CanOpenWait(string source) => source == MainSource
        ? !_sessionClosed
        : _byId.TryGetValue(source, out var agent) ? !agent.IsFinal : !_sessionClosed;

    /// <summary>Sitzung beendet (<c>SessionEnd</c> außer <c>clear</c>/<c>resume</c>, <see cref="ProcessExited"/>): alle
    /// Freigaben weg, nicht bereit bis zum nächsten <c>SessionStart</c>. true, wenn sich etwas änderte.</summary>
    private bool CloseMainSession()
    {
        var changed = !_sessionClosed;
        _sessionClosed = true;
        return EndAllWaits() | changed;
    }

    // ------------------------------------------------------------------ Freigaben

    private void SetWait(OpenWait wait)
    {
        _waits[wait.Source] = wait;
        _waitChanges++;
        TouchSource(wait.Source);
    }

    private bool EndWait(string source)
    {
        if (!_waits.Remove(source)) return false;
        _waitChanges++;
        TouchSource(source);
        return true;
    }

    private bool EndAllWaits()
    {
        var changed = false;
        foreach (var source in _waits.Keys.ToList()) changed |= EndWait(source);
        return changed;
    }

    /// <summary>Öffnen und Schließen einer Freigabe ändern <c>AgentSummary.State</c>/<c>Attention</c>.</summary>
    private void TouchSource(string source)
    {
        if (source != MainSource && _byId.TryGetValue(source, out var agent)) agent.Touch();
    }

    /// <summary>Offene Freigabe eines Agenten (auch über einen Alias seiner Kennung); null, wenn keine.</summary>
    private OpenWait? AttentionOf(AgentModel agent)
    {
        foreach (var wait in _waits.Values)
            if (wait.Source != MainSource && _byId.TryGetValue(wait.Source, out var owner) && ReferenceEquals(owner, agent))
                return wait;
        return null;
    }

    /// <summary>Ein finaler Agent wartet nicht mehr (Meldung, Abbruch, Sitzungsende; aus <see cref="FinishAgent"/>).</summary>
    private void EndWaitOf(AgentModel agent)
    {
        if (AttentionOf(agent) is { } wait) EndWait(wait.Source);
    }

    /// <summary>Ein <c>tool_result</c> im Protokoll des Agenten zum Aufruf seiner offenen Freigabe (gleiches Werkzeug,
    /// gleiche Kurzform, <see cref="AgentEntry.WaitKey"/>) beendet sie – bestätigt oder abgelehnt; die Tool-Hooks sind
    /// nur für wenige Werkzeuge registriert. Aus <c>ApplyLine</c>.</summary>
    private void EndWaitOnToolResult(AgentModel model, TranscriptLine line)
    {
        if (!line.IsUser || AttentionOf(model) is not { } wait) return;
        foreach (var block in line.Blocks)
        {
            if (block is ToolResultBlock result && model.FindTool(result.ToolUseId) is { Kind: EntryKind.Tool } entry &&
                entry.Title == wait.Tool && entry.WaitKey == wait.Summary)
            {
                EndWait(wait.Source);
                return;
            }
        }
    }

    private AttentionItem ToItem(OpenWait wait)
    {
        if (wait.Source == MainSource)
            return new AttentionItem(null, MainSessionName, wait.Kind, wait.Tool, wait.Summary, wait.Since);
        var agent = _byId.GetValueOrDefault(wait.Source);
        return new AttentionItem(agent?.Id ?? wait.Source, agent?.Name ?? wait.FallbackName, wait.Kind, wait.Tool, wait.Summary, wait.Since);
    }

    private static AttentionInfo ToInfo(OpenWait wait) => new(wait.Kind, wait.Tool, wait.Summary, wait.Since);

    // ------------------------------------------------------------------ Hauptprotokoll

    /// <summary>
    /// Hauptprotokoll: <c>transcript_path</c> eines Ereignisses der aktuellen Hauptsitzung ohne <c>agent_id</c> (nur aus
    /// <see cref="UpdateSession"/>, der einzigen Stelle, die es ableitet). Der Monitor wird beim ersten
    /// solchen Pfad angelegt und neu angelegt, wenn der Pfad wechselt (neue Hauptsitzung). Pfad nach der Pfadregel
    /// (Besitzer „Hauptprotokoll“; gesperrt → kein Monitor, keine Ausnahme); nach außen nur der geprüfte Pfad
    /// (<see cref="MainTranscript"/>). Eine vorhandene Datei wird ab ihrem jetzigen Ende gelesen – ihre Zeilen beschreiben
    /// frühere Zustände (<c>--resume</c>, <c>--continue</c>). Mit dem Monitor beginnt die Zuordnung <c>tool_use_id</c> →
    /// Werkzeug und Kurzform von vorn.
    /// </summary>
    private void SetMainTranscript(string raw)
    {
        if (string.Equals(raw, _mainMonitorSource, StringComparison.Ordinal)) return;
        _mainMonitorSource = raw;
        var path = CheckedPath(raw, "Hauptprotokoll");
        if (path is not null && _mainMonitor is { } current && string.Equals(current.Path, path, StringComparison.OrdinalIgnoreCase))
            return;   // dieselbe Datei, nur anders geschrieben
        _mainMonitor?.Dispose();
        _mainMonitor = null;
        _mainToolUses.Clear();
        _mainToolUseOrder.Clear();
        _mainOpenTools.Clear();   // neues Protokoll: kein Werkzeug der alten Datei läuft
        _mainCustomTitle = null;   // Titel gehören zum Protokoll
        _mainAiTitle = null;
        var existed = path is not null && File.Exists(path);
        _resumedTranscript = existed ? path : null;
        if (path is not null) _mainMonitor = new MainTranscriptMonitor(path, startAtEnd: existed);
    }

    /// <summary>Pfad des Hauptprotokolls, wenn es beim ersten <see cref="SetMainTranscript"/> dieser Datei schon bestand
    /// (<c>--continue</c>, <c>--resume</c>: ihre früheren Artefakt-Aufrufe liest der Dienst im Hintergrund nach), sonst null;
    /// eine neue Datei (neue Sitzung, <c>/clear</c>) setzt es zurück.</summary>
    public string? ResumedTranscript { get { lock (_gate) return _resumedTranscript; } }
    private string? _resumedTranscript;

    /// <summary>Aus <see cref="Poll"/> nach den Agentenprotokollen (die <c>tool_use_id</c> eines Vordergrund-Agenten kommt
    /// aus seiner <c>.meta.json</c>, die <c>PollMeta</c> dort liest). true, wenn sich Freigaben, Sitzungszustand oder ein
    /// Agent oder die Workfiles änderten.</summary>
    private bool PollMainTranscript(DateTimeOffset now)
    {
        if (_mainMonitor is not { } monitor) return false;
        var signals = monitor.Read(now);
        if (signals.Count == 0) return false;
        var state = BuildSessionState();
        var waits = _waitChanges;
        var files = _filesVersion;
        var agents = false;
        foreach (var signal in signals) agents |= ApplyMainSignal(signal, now);
        return agents || waits != _waitChanges || state != BuildSessionState() || files != _filesVersion;
    }

    private bool ApplyMainSignal(MainSignal signal, DateTimeOffset now)
    {
        if (signal is ModelSignal or UsageSignal or ToolUseSignal or ToolResultSignal or TeammateMessageSignal or TaskNotificationSignal)
            NoteMainTranscriptWork(now);
        switch (signal)
        {
            case ModelSignal model:
                SetSessionModel(model.ModelId);
                break;
            case EffortSignal effort:
                _sessionEffort = effort.Level;
                break;
            case UltracodeSignal ultracode:
                _sessionUltracode = ultracode.On;
                break;
            case ModelSwitchSignal modelSwitch:
                _sessionModel = modelSwitch.Display;
                _sessionModelId = null;
                break;
            case ToolUseSignal toolUse:
                RememberMainToolUse(toolUse);
                NoteMainToolOpen(toolUse.ToolUseId);   // läuft bis zu seinem tool_result
                break;
            case ToolResultSignal result:
                _mainOpenTools.Remove(result.ToolUseId);
                var known = _mainToolUses.TryGetValue(result.ToolUseId, out var call);
                if (_waits.TryGetValue(MainSource, out var wait) &&
                    (wait.FromNotification || (known && call.Tool == wait.Tool && call.Key == wait.Summary)))
                    EndWait(MainSource);
                // Gelesen ist eine Datei der Hauptsitzung erst mit einem Ergebnis ohne Fehler.
                if (known && !result.IsError && call.Tool == "Read" && call.FilePath is { } readPath)
                    RecordRead(MainFileAgent, _mainSessionId, result.ToolUseId, readPath, call.Offset, now);
                return ForegroundAgentResult(result, now);
            case InterruptSignal:
                _mainWorking = false;
                EndWait(MainSource);
                _mainOpenTools.Clear();   // abgebrochen: kein Werkzeug läuft mehr
                break;
            case LocalCommandSignal:
                if (_mainPromptWasCommand) _mainWorking = false;
                break;
            // Nutzung: Kontext der Hauptsitzung ohne Weiterleitung und aus /context;
            // eigene Version in Usage, kein Agent ändert sich.
            case UsageSignal usage:
                Usage.ApplyMainUsage(usage.Usage);
                break;
            case ContextReportSignal report:
                if (ContextReport.Parse(report.Markdown) is { } parsed) Usage.ApplyContextReport(parsed, report.At ?? now);
                break;
            // Titel: je Art der letzte; nur für die Statusdatei der Zentrale (MainTitle).
            case TitleSignal title:
                if (title.Custom) _mainCustomTitle = title.Title;
                else _mainAiTitle = title.Title;
                break;
        }
        return false;
    }

    /// <summary>Titel der Hauptsitzung für die Statusdatei der Zentrale: der letzte <c>custom-title</c>, sonst der letzte
    /// <c>ai-title</c> – dieselbe Regel wie im Archiv (<c>ArchiveCatalog</c>) und im Artefakt-Verzeichnis
    /// (<c>ArtifactFileScan</c>). Nur Zeilen, die nach dem Anlegen des Monitors ins Hauptprotokoll kamen (eine vorhandene
    /// Datei wird ab ihrem Ende gelesen); null ohne solche Zeile und nach einem Wechsel des Hauptprotokolls. Roh aus
    /// Claudes Daten: nie ins Protokoll. Thread-sicher.</summary>
    public string? MainTitle
    {
        get { lock (_gate) return _mainCustomTitle ?? _mainAiTitle; }
    }

    private void SetSessionModel(string modelId)
    {
        _sessionModelId = modelId;
        _sessionModel = ModelNames.Display(modelId);
    }

    private void RememberMainToolUse(ToolUseSignal toolUse)
    {
        if (!_mainToolUses.ContainsKey(toolUse.ToolUseId)) _mainToolUseOrder.Enqueue(toolUse.ToolUseId);
        _mainToolUses[toolUse.ToolUseId] = (toolUse.ToolName, toolUse.WaitKey, toolUse.FilePath, toolUse.Offset);
        while (_mainToolUseOrder.Count > MaxMainToolUses) _mainToolUses.Remove(_mainToolUseOrder.Dequeue());
    }

    /// <summary>
    /// Fehler eines Vordergrund-Agenten: ein <c>tool_result</c> mit <c>is_error</c> zur
    /// <c>tool_use_id</c> seines Aufrufs. Unterbrochen oder abgelehnt → gestoppt ohne Hinweis, sonst Fehler mit Hinweis
    /// <c>agent-error</c> (ohne Grund). Bei Hintergrund-Agenten meldet dieses <c>tool_result</c> nur den Start und ist nie
    /// ein Fehler. true, wenn sich der Agent änderte.
    /// </summary>
    private bool ForegroundAgentResult(ToolResultSignal result, DateTimeOffset now)
    {
        if (!result.IsError || FindByToolUseId(result.ToolUseId) is not { Background: false } agent) return false;
        var before = agent.Version;
        FinishAgent(agent, result.Interrupted || result.Rejected ? AgentState.Stopped : AgentState.Error, now, reason: null);
        return agent.Version != before;
    }

    /// <summary>Eine offene Freigabe bzw. Frage einer Quelle.</summary>
    private sealed class OpenWait
    {
        /// <summary><see cref="MainSource"/> oder die normalisierte <c>agent_id</c>.</summary>
        public required string Source { get; init; }
        /// <summary>Anzeigename, solange die Kennung keinem Agenten gehört: <c>agent_type</c> bzw. „Agent“.</summary>
        public required string FallbackName { get; init; }
        public required string Kind { get; init; }
        public required string Tool { get; init; }
        public required string Summary { get; init; }
        /// <summary>Uhr des Trackers beim Ereignis.</summary>
        public required DateTimeOffset Since { get; init; }
        public required long Order { get; init; }
        /// <summary>Rückfall aus <c>Notification</c> <c>permission_prompt</c>: endet zusätzlich mit jedem <c>tool_result</c>
        /// des Hauptprotokolls.</summary>
        public bool FromNotification { get; init; }
    }
}
