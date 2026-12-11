// AgentTracker.Lifecycle.cs – Lebenslauf der Agenten im AgentTracker
// Stand: 2026-12-10
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary><c>agent_type</c> der Workflow-Agenten in <c>SubagentStart</c>/<c>SubagentStop</c>.</summary>
    private const string WorkflowSubagentType = "workflow-subagent";

    /// <summary>So lange darf ein gelisteter Hintergrund-Subagent in <c>background_tasks</c> fehlen, bevor er als
    /// gestoppt gilt; fängt Hooks ab, die sich überholen.</summary>
    private static readonly TimeSpan BackgroundStopGrace = TimeSpan.FromSeconds(5);

    /// <summary>So lange nach dem Ende liest <see cref="Poll"/> das Protokoll eines finalen Agenten noch nach (Konstante,
    /// keine Option): Gemessen (Claude Code 2.1.309, 2026-10-23) stehen die letzten Zeilen – Antwort mit
    /// <c>message.model</c> und <c>usage</c> – erst 0,05–0,25 s nach dem <c>SubagentStop</c> auf der Platte, bei
    /// einem Agenten mit Werkzeugaufruf die Schlussantwort ≈ 5 s danach. Workflow-Agenten lesen
    /// zusätzlich, solange ihr Lauf läuft, und die Frist zählt dann ab dem Ende des Laufs (<see cref="ReadAfterEnd"/>).</summary>
    private static readonly TimeSpan FinalReadGrace = TimeSpan.FromSeconds(10);

    private readonly List<TrackerNotice> _notices = [];

    // ------------------------------------------------------------------ Sitzungen, fremde Ereignisse

    /// <summary>Aktuelle Hauptsitzung (die Sitzung im Terminal); null, solange keine bekannt ist.</summary>
    private string? _mainSessionId;
    /// <summary>Alle bisherigen Hauptsitzungen.</summary>
    private readonly HashSet<string> _mainSessions = new(StringComparer.Ordinal);
    /// <summary>Das Ereignis, das <see cref="Apply"/> gerade verarbeitet, ist fremd: verarbeiten, aber keine Hinweise.</summary>
    private bool _foreignEvent;
    /// <summary>Die Hauptsitzung endete mit <c>SessionEnd</c> <c>clear</c> oder <c>resume</c> oder Claude endete
    /// (<see cref="ProcessExited"/>), und seitdem kam weder ein <c>SessionStart</c> noch ein
    /// Wechsel: Das nächste Ereignis ohne <c>agent_id</c> einer anderen Sitzung wird Hauptsitzung (ohne
    /// <c>curl.exe</c> fehlt <c>SessionStart</c>).</summary>
    private bool _mainSessionEnded;
    /// <summary>Die Hauptsitzung endete mit <c>SessionEnd</c> <c>clear</c> (Teil von <see cref="_mainSessionEnded"/>): Ein
    /// Wechsel ohne <c>SessionStart</c> (ohne <c>curl.exe</c>) gilt dann als Wechsel über <c>/clear</c> – für den Rückfall
    /// der Aufgabenliste.</summary>
    private bool _mainSessionCleared;

    /// <summary>
    /// Hauptsitzung aus den Ereignissen: <c>SessionStart</c> setzt sie (neuer Prozess, <c>/clear</c>, <c>/resume</c> …),
    /// vor dem ersten <c>SessionStart</c> bestimmt sie das erste Ereignis ohne <c>agent_id</c>. Danach wechselt sie mit
    /// <c>SessionStart</c> und, nach <c>SessionEnd</c> <c>clear</c>/<c>resume</c> der Hauptsitzung oder
    /// <see cref="ProcessExited"/> (<see cref="_mainSessionEnded"/>), mit dem nächsten Ereignis ohne <c>agent_id</c> einer anderen Sitzung – wie ein
    /// <c>SessionStart</c> mit <c>clear</c>/<c>resume</c>, also ohne Agenten zu beenden. <see cref="Cwd"/> und das
    /// Hauptprotokoll (<see cref="SetMainTranscript"/>, die einzige Stelle, die es aus den Ereignissen ableitet)
    /// kommen nur aus Ereignissen der aktuellen Hauptsitzung ohne <c>agent_id</c>.
    /// </summary>
    private void UpdateSession(HookEvent e, DateTimeOffset now)
    {
        var session = NullIfEmpty(e.SessionId);
        var withoutAgent = string.IsNullOrEmpty(e.AgentId);
        if (session is not null && (e.EventName == "SessionStart" ||
                                    (withoutAgent && (_mainSessionId is null || (_mainSessionEnded && session != _mainSessionId)))))
            SetMainSession(session, e, now);
        if (withoutAgent && session is not null && session == _mainSessionId)
        {
            if (!string.IsNullOrEmpty(e.Cwd)) _cwd = e.Cwd;
            if (!string.IsNullOrEmpty(e.TranscriptPath)) SetMainTranscript(e.TranscriptPath);
        }
    }

    /// <summary>Setzt die Hauptsitzung; die einzige Stelle, an der sie sich ändert. Bei einem Wechsel beginnt der Abgleich
    /// mit <c>background_tasks</c> für alle Agenten von vorn (<see cref="AgentModel.ListedRunning"/>,
    /// <see cref="AgentModel.MissingSince"/>): Die Listen beziehen sich auf die Elternsitzung
    /// (Doku <i>hooks</i>), und ob ein nach <c>/clear</c> weiterlaufender Agent in der Liste der neuen Sitzung steht, ist
    /// nicht gemessen – fehlend ist er erst wieder, nachdem er dort mit <c>running</c> stand. Agenten und Läufe, deren
    /// <c>CurrentSession</c> sich dadurch ändert (auch beim ersten Setzen), bekommen eine neue Version (Detailansicht und
    /// Agentenfenster folgen den Versionen); die Workfiles eine neue <see cref="FilesVersion"/>, die
    /// Nachrichten eine neue <see cref="MessagesVersion"/> und alle Agenten mit Einträgen eine neue Version. Ein
    /// Wechsel über <c>/clear</c> (<c>SessionStart</c> <c>clear</c>, ohne <c>SessionStart</c> nach <c>SessionEnd</c>
    /// <c>clear</c>) hält die bisherige Aufgabenliste, bis der Zeiger der neuen Sitzung eine Liste nennt.</summary>
    private void SetMainSession(string session, HookEvent e, DateTimeOffset now)
    {
        var viaClear = e.EventName == "SessionStart" ? e.Source == "clear" : _mainSessionEnded && _mainSessionCleared;
        _mainSessionEnded = false;
        _mainSessionCleared = false;
        if (session == _mainSessionId) return;
        if (_mainSessionId is not null)
            _log($"Sitzung gewechselt: {_mainSessionId} → {session} ({e.EventName}{(e.EventName == "SessionStart" ? " " + e.Source : " nach SessionEnd")})");
        var agentsCurrent = _agents.Select(a => IsCurrentSession(a.SessionId)).ToArray();
        var runsCurrent = _workflows.Select(w => IsCurrentSession(w.SessionId)).ToArray();
        _mainSessionId = session;
        // Nutzung: gleich mit dem Wechsel, noch im Hook-Ereignis – nie
        // erst im Takt, sonst verwürfe es den Kontext, den eine Statuszeile der neuen Sitzung inzwischen gesetzt hat.
        Usage.SetMainSession(session);
        _mainSessions.Add(session);
        _sessionClosed = false;   // eine neue Hauptsitzung ist nicht beendet (nach ProcessExited ohne SessionStart)
        BumpFiles();   // CurrentSession der Workfiles kippt
        _artifacts.Bump();   // CurrentSession der Artefakte kippt
        BumpMessages();   // ebenso die der Nachrichten
        HoldTaskList(viaClear, now);   // Aufgabenliste nach /clear ohne Flackern
        _offeredCronOrder.Clear();
        _offeredCronIds.Clear();      // Claudes Planungen: je Hauptsitzung neu angeboten
        _pendingCrons.Clear();         // Angebote der alten Sitzung gelten nicht mehr
        ForgetDoneState();             // kein Rückfall „fertig“ für die alte Sitzung
        for (var i = 0; i < _agents.Count; i++)
        {
            var a = _agents[i];
            a.ListedRunning = false;
            a.MissingSince = null;
            if (IsCurrentSession(a.SessionId) != agentsCurrent[i]) a.Touch();
        }
        for (var i = 0; i < _workflows.Count; i++)   // Abgleich der Läufe ebenso
        {
            var w = _workflows[i];
            w.ListedRunning = false;
            w.MissingSince = null;
            if (IsCurrentSession(w.SessionId) != runsCurrent[i]) w.Touch();
        }
    }

    /// <summary>
    /// Ereignis der Hauptsitzung, also nicht fremd. Fremd ist es nur, wenn eine Hauptsitzung bekannt
    /// ist (vorher ist nichts fremd), es eine <c>session_id</c> trägt, die keine bisherige
    /// Hauptsitzung ist, und es nicht zu einem Agenten gehört, dessen eigene Sitzung eine Hauptsitzung ist – so bleibt
    /// ein Agent der alten Hauptsitzung nach <c>/clear</c> eigen, und ein Agent einer fremden Sitzung bleibt fremd.
    /// Fremde Ereignisse werden verarbeitet, lösen aber keine Hinweise aus (<see cref="AddNotice"/>).
    /// </summary>
    private bool IsMainEvent(HookEvent e)
    {
        if (_mainSessionId is null || string.IsNullOrEmpty(e.SessionId) || _mainSessions.Contains(e.SessionId)) return true;
        return FindAgent(e.AgentId) is { SessionId: { } own } && _mainSessions.Contains(own);
    }

    /// <summary>Ereignis der Hauptsitzung selbst: ohne <c>agent_id</c> und aus der aktuellen Hauptsitzung (bzw. ohne
    /// <c>session_id</c>). Nur ein solches <c>Stop</c> meldet „fertig“ und gleicht <c>background_tasks</c> ab, nur ein
    /// solches <c>SessionEnd</c> beendet die Agenten.</summary>
    private bool IsFromMainSession(HookEvent e) =>
        string.IsNullOrEmpty(e.AgentId) && (string.IsNullOrEmpty(e.SessionId) || e.SessionId == _mainSessionId);

    /// <summary><c>CurrentSession</c> eines Agenten oder Laufs: seine Sitzung ist die aktuelle Hauptsitzung; true,
    /// solange keine Hauptsitzung bekannt ist oder die Sitzung fehlt.</summary>
    private bool IsCurrentSession(string? sessionId) =>
        _mainSessionId is null || sessionId is null || sessionId == _mainSessionId;

    private void OnSessionStart(HookEvent e, DateTimeOffset now)
    {
        if (e.Source != "startup") return;
        EndAllRuns(now);
        EndAllAgents(now);
        EndAllTeams(endedInSession: null);
    }

    private void OnSessionEnd(HookEvent e, DateTimeOffset now)
    {
        if (!IsFromMainSession(e)) return;
        var reason = NullIfEmpty(e.Reason);
        NoteMainSessionEnd(reason, now);
        ForgetDoneState();   // kein Rückfall „fertig“ nach dem Sitzungsende
        _mainSessionEnded = reason is "clear" or "resume";
        _mainSessionCleared = reason == "clear";
        if (!_mainSessionEnded)
        {
            EndAllRuns(now);
            EndAllAgents(now);
            EndAllTeams(_mainSessionId);
        }
        AddNotice(new TrackerNotice("session-end", null, null, reason));
    }

    public void ProcessExited()
    {
        lock (_gate)
        {
            var now = _clock();
            ForgetDoneState();   // die Agenten enden gleich mit Claude: kein Rückfall „fertig“
            var changed = EndAllRuns(now);
            changed |= EndAllAgents(now);
            EndAllTeams(_mainSessionId);
            if (CloseMainSession() | changed) _version++;
            _mainSessionEnded = true;
            _mainSessionCleared = false;   // der nächste Wechsel ist ein neuer Prozess, kein /clear
            if (SyncMessages(now)) _version++;   // ◀ und Rundenzustand gleich
            SyncTeamVersion();
            SyncRunVersions();
        }
    }

    /// <summary>Ende des Prozesses bzw. der Sitzung: nicht finale Subagenten und Workflow-Agenten → gestoppt, Teammates →
    /// beendet. true, wenn sich ein Agent änderte.</summary>
    private bool EndAllAgents(DateTimeOffset now)
    {
        var changed = false;
        foreach (var a in _agents.Where(a => !a.IsFinal).ToList())
        {
            FinishAgent(a, a.Kind == AgentKind.Teammate ? AgentState.Ended : AgentState.Stopped, now, reason: null);
            changed = true;
        }
        return changed;
    }

    // ------------------------------------------------------------------ Stop, Abgleich mit background_tasks

    private void OnStop(HookEvent e, DateTimeOffset now)
    {
        if (!IsFromMainSession(e)) return;
        _mainTurns++;
        if (e.BackgroundTasks is { } tasks)
        {
            ReconcileBackgroundTasks(tasks, now);
            ReconcileWorkflowTasks(tasks, now);
        }
        OfferSessionCrons(e);   // „Als Aufgabe behalten“
        // Hat der Rückfall gemeldet, zuerst die Zeilen des Hauptprotokolls lesen, die vor diesem Stop
        // geschrieben wurden (wie der Takt); sonst hinge es am 300-ms-Takt, ob ihre Arbeit den Rückfall noch aufhebt.
        if (_doneByFallback) PollMainTranscript(now);
        var alreadyDone = _doneByFallback;
        ForgetDoneState();
        var running = RunningMainAgents();
        if (running > 0)
        {
            _doneHeld = true;
            _log($"Stop der Hauptsitzung: {running} Agenten laufen, kein Hinweis „fertig“");
            AddNotice(new TrackerNotice("agents-running", null, null, null) { Count = running });
            return;
        }
        if (!alreadyDone) AddNotice(new TrackerNotice("done", null, null, null));
    }

    // ------------------------------------------------------------------ „fertig“ erst ohne laufende Agenten (Nachtrag)

    /// <summary>So lange muss die Hauptsitzung nach dem Ende ihres letzten laufenden Agenten ruhig bleiben, bis der
    /// Rückfall „fertig“ meldet.</summary>
    private static readonly TimeSpan DoneFallbackQuiet = TimeSpan.FromSeconds(10);

    /// <summary>Ein <c>Stop</c> der Hauptsitzung meldete wegen laufender Agenten kein „fertig“; seitdem arbeitete die
    /// Hauptsitzung nicht (<see cref="NoteMainWorking"/>), und die Sitzung wechselte und endete nicht.</summary>
    private bool _doneHeld;
    /// <summary>Seit wann (mit <see cref="_doneHeld"/>) kein Agent der Hauptsitzung mehr läuft und die Hauptsitzung auch im
    /// Hauptprotokoll ruhig ist (<see cref="NoteMainTranscriptWork"/>); null, solange einer läuft.</summary>
    private DateTimeOffset? _doneQuietSince;
    /// <summary>Der Rückfall hat „fertig“ gemeldet, und die Hauptsitzung arbeitete seitdem nicht – weder über Hooks noch im
    /// Hauptprotokoll: Der nächste <c>Stop</c> ohne laufende Agenten meldet es nicht noch einmal (etwa nach einer Runde, die
    /// nur künstliche Zeilen schrieb).</summary>
    private bool _doneByFallback;
    /// <summary>Werkzeugaufrufe der Hauptsitzung, die laufen: <c>tool_use</c> im Hauptprotokoll ohne <c>tool_result</c>. Solange einer läuft, greift der Rückfall nie.
    /// Höchstens <see cref="MaxMainToolUses"/> Kennungen; leer nach jedem <c>Stop</c>, Abbruch, neuen Protokoll und mit
    /// <see cref="ForgetDoneState"/>.</summary>
    private readonly HashSet<string> _mainOpenTools = new(StringComparer.Ordinal);

    /// <summary>
    /// Laufende Agenten der Hauptsitzung: nur aus der aktuellen
    /// Hauptsitzung (<see cref="IsCurrentSession"/>; Agenten fremder Sitzungen, einer früheren Hauptsitzung und – nie im
    /// Tracker – Hintergrund-Sitzungen zählen nicht). Subagenten und Workflow-Agenten, die nicht final sind; Teammates nur in
    /// einer laufenden Runde (läuft und die Runde ist nicht zu Ende – nach <c>SubagentStop</c> oder <c>TeammateIdle</c> ist
    /// er untätig, Gruppe „Untätig“); dazu je ein laufender Workflow-Lauf, in dem gerade kein Agent läuft (zwischen zwei
    /// Phasen oder vor dem ersten Agenten). Hintergrund-Shells sind keine Agenten und zählen nie.
    /// </summary>
    private int RunningMainAgents()
    {
        var count = 0;
        foreach (var a in _agents)
            if (IsCurrentSession(a.SessionId) && IsRunningAgent(a)) count++;
        foreach (var run in _workflows)
            if (run.IsRunning && IsCurrentSession(run.SessionId) && !_agents.Any(a => a.WorkflowKey == run.Key && !a.IsFinal))
                count++;
        return count;
    }

    private static bool IsRunningAgent(AgentModel a) =>
        a.Kind == AgentKind.Teammate ? a.State == AgentState.Running && !a.RoundEnded : !a.IsFinal;

    /// <summary>Die Hauptsitzung arbeitet (<c>UserPromptSubmit</c>, <c>PreToolUse</c>; AgentTracker.Attention.cs): Der
    /// Rückfall entfällt, der nächste <c>Stop</c> entscheidet neu und darf wieder „fertig“ melden.</summary>
    private void NoteMainWorking()
    {
        ResetDoneHold();
        _doneByFallback = false;
    }

    /// <summary>
    /// Arbeit der Hauptsitzung im Hauptprotokoll: eine Antwortzeile, ein Werkzeugaufruf oder -ergebnis oder eine Nachricht eines Teammates. Läuft die Ruhe des Rückfalls schon, beginnt sie von vorn; hat der Rückfall „fertig“ schon
    /// gemeldet, gilt er nicht mehr, damit der echte <c>Stop</c> danach „fertig“ meldet. Das Zurückhalten selbst
    /// (<see cref="_doneHeld"/>) bleibt, kein Hinweis entsteht, <see cref="_mainWorking"/> ändert sich nicht.
    /// </summary>
    private void NoteMainTranscriptWork(DateTimeOffset now)
    {
        if (_doneQuietSince is not null) _doneQuietSince = now;
        if (!_doneByFallback) return;
        _doneByFallback = false;
        _log("Rückfall „fertig“ aufgehoben: die Hauptsitzung arbeitet im Hauptprotokoll");
    }

    /// <summary>Kein Rückfall mehr (neue Arbeit, neuer <c>Stop</c>, Wechsel oder Ende der Sitzung, Ende von Claude).</summary>
    private void ResetDoneHold()
    {
        _doneHeld = false;
        _doneQuietSince = null;
    }

    /// <summary>Wechsel, Ende oder neuer Start der Hauptsitzung, <c>StopFailure</c>, Ende von Claude: weder Rückfall noch
    /// Sperre gegen ein doppeltes „fertig“.</summary>
    private void ForgetDoneState()
    {
        ResetDoneHold();
        _doneByFallback = false;
        _mainOpenTools.Clear();   // ein Stop beendet alle Werkzeuge seiner Runde; Wechsel und Ende ebenso
    }

    /// <summary>Ein <c>tool_use</c> der Hauptsitzung läuft bis zu seinem <c>tool_result</c>; mehr als
    /// <see cref="MaxMainToolUses"/> offene Kennungen merkt der Tracker nicht.</summary>
    private void NoteMainToolOpen(string toolUseId)
    {
        if (_mainOpenTools.Count < MaxMainToolUses) _mainOpenTools.Add(toolUseId);
    }

    /// <summary>Die Hauptsitzung ist mitten in einer Runde: eine Freigabe oder Frage der Hauptsitzung ist
    /// offen (<c>_waits</c>, AgentTracker.Attention.cs), oder ein Werkzeug läuft (<see cref="_mainOpenTools"/>). Ein
    /// <c>PreToolUse</c> ohne Ergebnis braucht keinen eigenen Fall: Es hebt das Zurückhalten ohnehin auf
    /// (<see cref="NoteMainWorking"/>).</summary>
    private bool MainSessionBusy() => _waits.ContainsKey(MainSource) || _mainOpenTools.Count > 0;

    private void CheckDoneFallback(DateTimeOffset now)
    {
        if (!_doneHeld) return;
        if (_mainWorking)   // sichere Richtung; NoteMainWorking hat den Rückfall dann schon aufgehoben
        {
            ResetDoneHold();
            return;
        }
        if (RunningMainAgents() > 0 || MainSessionBusy())   // die Ruhe beginnt erst nach Agenten, Freigabe und Werkzeug
        {
            _doneQuietSince = null;
            return;
        }
        _doneQuietSince ??= now;
        if (now - _doneQuietSince.Value < DoneFallbackQuiet) return;
        ResetDoneHold();
        _doneByFallback = true;
        _log("Hinweis „fertig“ nach dem Ende der Agenten (Rückfall nach 10 s Ruhe)");
        AddNotice(new TrackerNotice("done", null, null, null));
    }

    // ------------------------------------------------------------------ Claudes Planungen

    /// <summary>Höchstzahl der angebotenen, noch nicht abgeholten Planungen; was darüber kommt, bietet ein späterer
    /// <c>Stop</c> an (die Kennung bleibt bis dahin neu).</summary>
    private const int MaxPendingCrons = HookEvent.MaxSessionCrons;

    /// <summary>Kennungen der Planungen, die das Cockpit in der aktuellen Hauptsitzung schon angeboten hat; ein Wechsel der
    /// Hauptsitzung leert sie (<see cref="SetMainSession"/>).</summary>
    private readonly HashSet<string> _offeredCronIds = new(StringComparer.Ordinal);

    /// <summary>Reihenfolge der Kennungen in <see cref="_offeredCronIds"/>.</summary>
    private readonly Queue<string> _offeredCronOrder = new();

    /// <summary>Höchstzahl gemerkter Kennungen je Hauptsitzung.</summary>
    private const int MaxOfferedCronIds = 200;

    /// <summary>Angebotene Planungen, die <see cref="TakeOfferedCrons"/> noch nicht abgeholt hat.</summary>
    private readonly List<SessionCron> _pendingCrons = [];

    /// <summary><c>session_crons</c> eines <c>Stop</c> der Hauptsitzung: angeboten wird jede
    /// wiederkehrende Planung (<c>recurring</c>) mit gültigem Cron-Ausdruck (<see cref="CronExpression.TryParse"/>), deren
    /// Kennung diese Hauptsitzung noch nicht angeboten hat. Einmalige Planungen und ungültige Ausdrücke zählen nicht als
    /// angeboten (wird dieselbe Kennung später wiederkehrend gemeldet, folgt das Angebot dann). Aufrufer prüft die
    /// Hauptsitzung (<see cref="OnStop"/>); Hintergrund-Sitzungen erreichen diese Stelle nie (<see cref="Apply"/>).</summary>
    private void OfferSessionCrons(HookEvent e)
    {
        foreach (var cron in e.SessionCrons)
        {
            if (!cron.Recurring || _offeredCronIds.Contains(cron.Id) || !CronExpression.TryParse(cron.Schedule, out _, out _)) continue;
            if (_pendingCrons.Count >= MaxPendingCrons) break;
            _offeredCronIds.Add(cron.Id);
            _offeredCronOrder.Enqueue(cron.Id);
            if (_offeredCronOrder.Count > MaxOfferedCronIds) _offeredCronIds.Remove(_offeredCronOrder.Dequeue());
            _pendingCrons.Add(cron);
        }
    }

    /// <summary>Höchstlänge des Grundes im Hinweis <c>main-error</c>.</summary>
    private const int MaxMainErrorReason = 200;

    private void OnStopFailure(HookEvent e, DateTimeOffset now)   // now: einheitlich mit den übrigen Zweigen von Apply
    {
        if (!IsFromMainSession(e)) return;
        ForgetDoneState();   // die Runde endete mit Fehler: kein späteres „fertig“ aus dem Rückfall
        var reason = TextUtil.CleanLine(e.LastAssistantMessage, MaxMainErrorReason);
        if (reason.Length == 0) reason = TextUtil.CleanLine(e.Payload.Str("error"), MaxMainErrorReason);
        AddNotice(new TrackerNotice("main-error", null, null, reason.Length == 0 ? null : reason));
    }

    /// <summary>
    /// Abgleich mit <c>background_tasks</c> eines <c>Stop</c> der Hauptsitzung. Ein nicht
    /// finaler Hintergrund-Subagent, der schon einmal mit <c>status</c> <c>running</c> gelistet war und jetzt fehlt,
    /// fehlt ab jetzt (<see cref="AgentModel.MissingSince"/>); <see cref="StopMissingBackgroundAgents"/> stoppt ihn nach
    /// <see cref="BackgroundStopGrace"/>. Wieder gelistet → fehlt nicht mehr. Einträge mit <c>type</c> <c>teammate</c>
    /// zählen nie als Subagent; unbekannte <c>type</c> stören nicht (Kennungen sind eindeutig). Kennungen normalisiert.
    /// Ein Wechsel der Hauptsitzung setzt die Merker zurück.
    /// </summary>
    private void ReconcileBackgroundTasks(IReadOnlyList<BackgroundTask> tasks, DateTimeOffset now)
    {
        var present = new HashSet<AgentModel>();
        var running = new HashSet<AgentModel>();
        foreach (var t in tasks)
        {
            if (t.Type == "teammate" || FindAgent(t.Id) is not { } agent) continue;
            present.Add(agent);
            if (t.Status == "running") running.Add(agent);
        }
        foreach (var a in _agents.Where(a => a.Kind == AgentKind.Subagent && a.Background && !a.IsFinal))
        {
            if (running.Contains(a)) a.ListedRunning = true;
            if (present.Contains(a)) a.MissingSince = null;
            else if (a.ListedRunning) a.MissingSince ??= now;
        }
    }

    /// <summary>Aus <see cref="Poll"/>: Hintergrund-Subagenten, die seit <see cref="BackgroundStopGrace"/> in
    /// <c>background_tasks</c> fehlen, sind gestoppt. true, wenn einer gestoppt wurde.</summary>
    private bool StopMissingBackgroundAgents(DateTimeOffset now)
    {
        var stopped = false;
        foreach (var a in _agents.Where(a => !a.IsFinal && a.MissingSince is { } since && now - since >= BackgroundStopGrace).ToList())
        {
            FinishAgent(a, AgentState.Stopped, now, reason: null);
            stopped = true;
        }
        return stopped;
    }

    private static bool IsAgentTool(string? tool) => tool is "Agent" or "Task";

    // ------------------------------------------------------------------ Kennungen

    internal static string? NormalizeAgentId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return id.StartsWith("agent-", StringComparison.Ordinal) && id.Length > "agent-".Length ? id["agent-".Length..] : id;
    }

    /// <summary>Agent zu einer rohen Kennung (auch über einen Alias, etwa einen Workflow-Agenten aus dem Ordner-Scan).</summary>
    private AgentModel? FindAgent(string? rawId) =>
        NormalizeAgentId(rawId) is { } id && _byId.TryGetValue(id, out var a) ? a : null;

    /// <summary>Jüngster Agent mit dieser <c>tool_use_id</c> des Agent-Aufrufs.</summary>
    private AgentModel? FindByToolUseId(string? toolUseId) =>
        string.IsNullOrEmpty(toolUseId) ? null : _agents.LastOrDefault(a => a.ToolUseId == toolUseId);

    /// <summary>Tabelle <c>tool_use_id</c> des Agent-Aufrufs → Kennung des Agenten für <c>AgentEntryDto.SpawnedId</c>: einmal je <see cref="GetDetail"/> statt einer Suche je Eintrag; bei mehreren gewinnt der
    /// jüngste wie in <see cref="FindByToolUseId"/>.</summary>
    private Dictionary<string, string> AgentsByToolUseId()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in _agents)
            if (!string.IsNullOrEmpty(a.ToolUseId)) map[a.ToolUseId] = a.Id;   // _agents in Anlagefolge: der jüngste zuletzt
        return map;
    }

    /// <summary>Aufrufer im Vertrag: die Kennung, unter der der Aufrufer
    /// im Snapshot steht – über <c>_byId</c> aufgelöst wie in <see cref="CallerOf"/> (eine zweite Kennung desselben Agenten
    /// zeigt auf dessen <c>Id</c>); unbekannt → die gespeicherte Kennung, null = Hauptsitzung bzw. Lauf.</summary>
    private string? CallerIdOf(AgentModel a) =>
        a.CallerId is { } caller && _byId.TryGetValue(caller, out var c) ? c.Id : a.CallerId;

    /// <summary>
    /// Am Ende von <see cref="Apply"/> und in <see cref="Poll"/>: Bekommt ein
    /// Agent seine <c>tool_use_id</c> oder einen (anderen) Aufrufer – gleich auf welchem Weg (Agent-Aufruf, Teammate alter
    /// Form, <c>.meta.json</c>) –, berührt das den Aufrufer, bei einem Wechsel den alten und den neuen: Der Agent-Schritt in
    /// dessen Detailansicht nennt jetzt den gestarteten Agenten (<c>SpawnedId</c>), und ohne neue Version schickte der
    /// <c>DetailFollower</c> nichts. true, wenn ein Agent berührt wurde (<see cref="Poll"/> erhöht dann die Version).
    /// </summary>
    private bool SyncSpawnLinks()
    {
        var touched = false;
        foreach (var a in _agents)
        {
            var link = (a.ToolUseId, a.CallerId);
            if (link == a.SeenSpawnLink) continue;
            var oldCaller = a.SeenSpawnLink.CallerId;
            a.SeenSpawnLink = link;
            touched |= TouchCaller(link.CallerId);
            if (!string.Equals(oldCaller, link.CallerId, StringComparison.Ordinal)) touched |= TouchCaller(oldCaller);
        }
        return touched;
    }

    /// <summary>Berührt den Agenten zu dieser Kennung (auch über eine zweite Kennung); null oder unbekannt → false.</summary>
    private bool TouchCaller(string? callerId)
    {
        if (callerId is null || !_byId.TryGetValue(callerId, out var caller)) return false;
        caller.Touch();
        return true;
    }

    /// <summary>Nur solche Kennungen gehen in Pfade und Suchmuster; gemessen bestehen sie aus
    /// Buchstaben, Ziffern und „-“.</summary>
    private static bool IsSafeId(string id) => SafeId().IsMatch(id);

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,128}\z", RegexOptions.CultureInvariant)]
    private static partial Regex SafeId();

    /// <summary>Echter JSON-Text eines Feldes (Kennungen genau, nie ersetzend).</summary>
    private static string? ExactText(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGet(name, out var v) && v.TryGetString(out var s) && s.Length > 0 ? s : null;

    // ------------------------------------------------------------------ Agent-Aufruf (PreToolUse/PostToolUse Agent|Task)

    private void RememberSpawn(JsonElement? input, string? toolUseId, string? callerId, DateTimeOffset now)
    {
        if (input is not { ValueKind: JsonValueKind.Object } i) return;
        var prompt = TextUtil.Flatten(i.Str("prompt"));
        if (prompt.Length == 0) return;
        if (_spawns.Any(s => s.Prompt == prompt && s.ToolUseId == toolUseId)) return;
        _spawns.Add(new PendingSpawn(prompt, i.Str("name"), i.Str("description"), i.Str("subagent_type"), toolUseId, now)
        {
            CallerId = callerId,
        });
        TrimSpawns();
    }

    private void TrimSpawns()
    {
        if (_spawns.Count > 200) _spawns.RemoveRange(0, _spawns.Count - 200);
    }

    /// <summary>
    /// <c>PostToolUse</c> des Agent-Aufrufs: Kennung aus <c>tool_response.agentId</c>, sonst
    /// <c>agent_id</c> ohne „@“. <c>status</c> <c>async_launched</c> legt einen
    /// Hintergrund-Subagenten an, <c>teammate_spawned</c> einen Teammate; jeder andere Status (Vordergrund,
    /// <c>completed</c>) reichert nur einen bekannten Agenten an. Ohne verwendbare Kennung merkt sich ein Teammate als
    /// <see cref="PendingSpawn"/>, den ein späteres <c>SubagentStart</c> mit seinem Namen als <c>agent_type</c> übernimmt.
    /// </summary>
    private void OnAgentCall(HookEvent e, DateTimeOffset now)
    {
        JsonElement? input = e.ToolInput is { ValueKind: JsonValueKind.Object } i ? i : null;
        JsonElement? resp = e.ToolResponse is { ValueKind: JsonValueKind.Object } r ? r : null;
        var status = resp?.Str("status");
        var teammate = status == "teammate_spawned";
        var launched = teammate || status == "async_launched";

        // Der gemerkte Aufruf aus dem PreToolUse gehört zu diesem Aufruf, nicht zu einem späteren Vordergrund-Agenten.
        if (!string.IsNullOrEmpty(e.ToolUseId))
            foreach (var s in _spawns.Where(s => s.ToolUseId == e.ToolUseId)) s.Claimed = true;

        var type = teammate
            ? resp?.Str("agent_type") ?? input?.Str("subagent_type")
            : input?.Str("subagent_type") ?? resp?.Str("agentType");
        if (!string.IsNullOrEmpty(type) && _options.SkipAgentTypes.Contains(type)) return;

        var callerId = NormalizeAgentId(e.AgentId);   // agent_id des Aufrufs = Aufrufer; ohne = Hauptsitzung
        var rawId = ExactText(resp, "agentId");
        if (rawId is null && ExactText(resp, "agent_id") is { } alt && !alt.Contains('@')) rawId = alt;
        var id = NormalizeAgentId(rawId);
        if (id is null)
        {
            if (teammate && resp?.Str("name") is { Length: > 0 } name)
            {
                _spawns.Add(new PendingSpawn(TextUtil.Flatten(input?.Str("prompt")), name, input?.Str("description"), type, e.ToolUseId, now)
                {
                    Kind = AgentKind.Teammate,
                    Color = resp?.Str("color"),
                    TeamName = resp?.Str("team_name"),
                    CallerId = callerId,
                });
                TrimSpawns();
            }
            return;
        }

        var agent = FindAgent(id);
        if (agent is null)
        {
            if (!launched) return;   // Vordergrund: kommt erst am Ende, der Agent ist über SubagentStart bekannt
            agent = CreateAgent(id, teammate ? AgentKind.Teammate : AgentKind.Subagent,
                                string.IsNullOrEmpty(type) ? "agent" : type, e, now, ResolveSubagentTranscript(e, id));
        }
        // Der Aufruf nennt das Kind genau (agentId der Antwort): ein über den Auftrag geratener Aufrufer wird berichtigt. Ohne agent_id (Hauptsitzung) bleibt ein bekannter Aufrufer.
        if (callerId is not null && callerId != agent.Id) agent.CallerId = callerId;
        Enrich(agent, e, input, resp, teammate, launched, type);
        // ▶ schon jetzt mit dem Auftrag des Aufrufs; Vordergrund-Agenten erst aus
        // dem Protokoll (SyncMessages)
        if (launched) AddBriefing(agent, input?.Str("prompt"), input?.Str("description"), now);
    }

    private static void Enrich(AgentModel agent, HookEvent e, JsonElement? input, JsonElement? resp, bool teammate, bool launched, string? type)
    {
        if (launched) agent.Background = true;
        if (string.IsNullOrEmpty(agent.ToolUseId) && !string.IsNullOrEmpty(e.ToolUseId)) agent.ToolUseId = e.ToolUseId;
        if (resp?.Str("resolvedModel") is { Length: > 0 } resolved) agent.ResolvedModel = resolved;
        if (teammate)
        {
            var name = resp?.Str("name");
            if (agent.Kind == AgentKind.Subagent) agent.Kind = AgentKind.Teammate;
            if (!string.IsNullOrEmpty(type) && (agent.AgentType == "agent" || agent.AgentType == name)) agent.AgentType = type;
            if (!agent.NameFixed && !string.IsNullOrEmpty(name)) agent.Name = name;
            if (resp?.Str("color") is { Length: > 0 } color) agent.Color = color;
            if (resp?.Str("team_name") is { Length: > 0 } team) agent.TeamName = team;
        }
        else
        {
            if (!string.IsNullOrEmpty(type) && agent.AgentType == "agent") agent.AgentType = type;
            if (!agent.NameFixed && SpawnName(input?.Str("name"), input?.Str("description"), type ?? agent.AgentType) is { } name)
                agent.Name = name;
        }
        if (!agent.NameFixed && (input?.Str("description") ?? resp?.Str("description")) is { Length: > 0 } description)
            agent.Description = description;
        agent.SetTaskHint(input?.Str("prompt"));
    }

    /// <summary>Anzeigename aus dem Aufruf: <c>name</c> – als „name (typ)“, wenn er vom Typ
    /// abweicht –, sonst <c>description</c>, sonst der Typ.</summary>
    internal static string? SpawnName(string? name, string? description, string? type)
    {
        if (!string.IsNullOrWhiteSpace(name))
            return string.IsNullOrEmpty(type) || string.Equals(name, type, StringComparison.Ordinal) ? name : $"{name} ({type})";
        if (!string.IsNullOrWhiteSpace(description)) return description;
        return string.IsNullOrWhiteSpace(type) ? null : type;
    }

    // ------------------------------------------------------------------ SubagentStart / SubagentStop / TeammateIdle

    /// <summary>Bekannte Kennung → neue Runde;
    /// unbekannte → anlegen (Rückfall). Ein fortgesetzter Subagent (seine Runde war beendet) belegt den ältesten
    /// offenen ↪ an ihn.</summary>
    private void OnSubagentStart(HookEvent e, DateTimeOffset now)
    {
        var id = NormalizeAgentId(e.AgentId);
        if (id is null) return;
        if (_byId.TryGetValue(id, out var known))
        {
            var resumed = known.RoundEnded;
            known.Restart(now);
            if (resumed) ConfirmByResume(known, now);
            return;
        }
        CreateFromHook(e, id, now);
    }

    /// <summary>Anlage aus <c>SubagentStart</c> bzw. <c>SubagentStop</c> mit <c>agent_type</c> (Rückfall ohne Aufruf).
    /// Workflow-Agenten (<c>workflow-subagent</c>) bekommen keinen geratenen Protokollpfad: Liegt <c>agent_transcript_path</c> im Ordner eines Laufs, gehören sie zu ihm, sonst vorläufig zum
    /// einzigen laufenden Lauf ihrer Sitzung, sonst zu keinem. Ein
    /// gemerkter Teammate alter Form mit diesem Namen wird übernommen.</summary>
    private AgentModel? CreateFromHook(HookEvent e, string id, DateTimeOffset now)
    {
        var type = string.IsNullOrEmpty(e.AgentType) ? "agent" : e.AgentType;
        if (_options.SkipAgentTypes.Contains(type)) return null;

        var workflow = type == WorkflowSubagentType;
        var path = workflow ? CheckedPath(e.AgentTranscriptPath, $"Agent {id}") : ResolveSubagentTranscript(e, id);
        if (path is not null && _byPath.TryGetValue(path, out var existing))
        {
            // Protokoll ist schon bekannt (Workflow-Scan war schneller) → nur die Kennung zuordnen
            _byId[id] = existing;
            return existing;
        }

        var pending = workflow ? null : _spawns.LastOrDefault(s => !s.Claimed && s.Kind == AgentKind.Teammate && s.Name == type);
        if (pending is not null) pending.Claimed = true;
        var model = CreateAgent(id, pending is not null ? AgentKind.Teammate : workflow ? AgentKind.WorkflowAgent : AgentKind.Subagent,
                                pending?.SubagentType ?? type, e, now, path);
        if (pending is not null)
        {
            model.Background = true;
            model.Name = pending.Name!;
            model.Color = pending.Color;
            model.TeamName = pending.TeamName;
            model.Description = pending.Description;
            model.ToolUseId = pending.ToolUseId;
            model.CallerId = pending.CallerId;
        }
        if (workflow && model.WorkflowKey is null && SingleRunningRun(e.SessionId) is { } run)
        {
            model.WorkflowKey = run.Key;
            model.ProvisionalRun = true;   // nur vorläufig: EndRun beendet ihn nicht
        }
        return model;
    }

    /// <summary>Teammate → Ende der Runde, Zustand bleibt; Subagent und Workflow-Agent → Ende der Runde und
    /// fertig (aus Fehler nicht zurück); unbekannt ohne <c>agent_type</c> → ignorieren, mit → anlegen und fertig.
    /// Vorher die <c>.meta.json</c> noch einmal und das Protokoll. Ein Teammate,
    /// der das Herunterfahren zugesagt hat (<c>shutdown_response</c> mit <c>approve: true</c>), ist mit einem
    /// <c>SubagentStop</c> ohne <c>last_assistant_message</c> beendet – ohne Rundenende, also ohne Ergebnis.</summary>
    private void OnSubagentStop(HookEvent e, DateTimeOffset now)
    {
        var model = FindAgent(e.AgentId);
        // _byPath kennt nur geprüfte, normalisierte Pfade; nachschlagen ohne Dateizugriff
        if (model is null && UrlPolicy.CheckLocalPath(e.AgentTranscriptPath) is { } path) _byPath.TryGetValue(path, out model);
        if (model is null)
        {
            if (string.IsNullOrEmpty(e.AgentType) || NormalizeAgentId(e.AgentId) is not { } id) return;
            model = CreateFromHook(e, id, now);
            if (model is null) return;
        }
        RereadMeta(model, now);
        if (model is { Kind: AgentKind.Teammate, ShutdownApproved: true, IsFinal: false } &&
            string.IsNullOrWhiteSpace(e.LastAssistantMessage))
        {
            FinishAgent(model, AgentState.Ended, now, reason: null);   // liest vorher nach; die Spanne endet mit Finish
            _log($"Teammate beendet: {model.Id}");
            return;
        }
        if (!model.IsFinal) ReadTranscript(model, now);
        model.EndRound(e.LastAssistantMessage, now);
        if (model.Kind != AgentKind.Teammate) FinishAgent(model, AgentState.Done, now, reason: null);
    }

    private void OnTeammateIdle(HookEvent e, DateTimeOffset now)
    {
        var model = FindAgent(e.AgentId);
        if (model is null && !string.IsNullOrEmpty(e.TeammateName))
            model = _agents.LastOrDefault(a => a.Kind == AgentKind.Teammate && a.Name == e.TeammateName);
        if (model is null || model.Kind == AgentKind.WorkflowAgent) return;
        if (model.State is not (AgentState.Running or AgentState.Idle or AgentState.Done)) return;
        if (model.Kind == AgentKind.Subagent)
        {
            model.Kind = AgentKind.Teammate;
            model.Background = true;
        }
        model.SetIdle(now);
    }

    // ------------------------------------------------------------------ Meldungen (UserPromptSubmit)

    /// <summary>
    /// Meldungen <c>&lt;task-notification&gt;</c>: Agent über <c>task-id</c> = Kennung, sonst <c>tool-use-id</c> =
    /// <c>ToolUseId</c>; Ende der Runde mit <c>result</c>, dann nach <c>status</c> (<see cref="EndStateOf"/>):
    /// <c>completed</c> → fertig, <c>stopped</c>/<c>killed</c> → gestoppt (Abbruch, kein Hinweis), alles andere → Fehler
    /// mit Hinweis. Teammates beenden nur die Runde. Meldungen ohne bekannten Agenten gehören dem
    /// Workflow-Teil. Dazu die Bestätigung eines Abbruchs. Die
    /// zweite Meldung eines mit <c>SendMessage</c> fortgesetzten Subagenten trägt die <c>tool_use_id</c> des
    /// <c>SendMessage</c> – sie gehört dessen Empfänger, nicht dem Workflow-Teil. Gehört eine Meldung über ihre
    /// <c>tool-use-id</c> zu einer früheren Runde als der laufenden (<see cref="NotificationRound"/>; etwa die erste
    /// Meldung, die erst nach dem <c>SubagentStart</c> der Fortsetzung kommt), beendet sie nichts: Ihre Runde endete schon
    /// (eine neue Runde beginnt nur nach dem Rundenende), ihr Ergebnis bekäme sie nicht mehr (<see cref="AgentModel.EndRound"/>
    /// einmal je Runde), und „fertig“ wäre für den wieder laufenden Agenten falsch.
    /// </summary>
    private void OnUserPromptSubmit(HookEvent e, DateTimeOffset now)
    {
        var prompt = e.Prompt;
        if (string.IsNullOrEmpty(prompt)) return;
        foreach (var n in TaskNotification.ParseAll(prompt))
        {
            var agent = FindAgent(n.TaskId) ?? FindByToolUseId(n.ToolUseId) ?? FindBySendToolUse(n.ToolUseId);
            if (agent is null)
            {
                OnRunNotification(n, now);   // Workflow-Lauf
                continue;
            }
            if (!agent.IsFinal) ReadTranscript(agent, now);
            if (NotificationRound(agent, n.ToolUseId) is { } round && round < agent.Round) continue;   // verspätet
            agent.EndRound(n.Result, now);
            if (agent.Kind == AgentKind.Teammate) continue;
            FinishAgent(agent, EndStateOf(n.Status, fromFile: false) ?? AgentState.Error, now, n.Status);
        }
        CheckStoppedByUser(prompt, now);
    }

    /// <summary>„Background agent "&lt;x&gt;" was stopped by the user.“: der jüngste laufende Hintergrund-Subagent mit
    /// Beschreibung bzw. Name &lt;x&gt; ist gestoppt.</summary>
    private void CheckStoppedByUser(string prompt, DateTimeOffset now)
    {
        var m = StoppedByUser().Match(prompt.Trim());
        if (!m.Success) return;
        var label = m.Groups[1].Value;
        var agent = _agents.LastOrDefault(a => a.Kind == AgentKind.Subagent && a.Background && a.State == AgentState.Running &&
                                               (a.Description == label || a.Name == label));
        if (agent is not null) FinishAgent(agent, AgentState.Stopped, now, reason: null);
    }

    [GeneratedRegex("^Background agent \"(.+)\" was stopped by the user\\.\\z", RegexOptions.CultureInvariant)]
    private static partial Regex StoppedByUser();

    /// <summary>
    /// Endzustand zu einem <c>status</c> – die eine Abbildung für Meldungen (<c>&lt;task-notification&gt;</c> von Agenten
    /// und Läufen) und die Workflow-Datei <c>wf_&lt;lauf&gt;.json</c>: <c>completed</c> → fertig, <c>killed</c> →
    /// gestoppt, <c>failed</c>/<c>error</c> → Fehler. Eine Meldung kommt nur am Ende: dort zusätzlich <c>stopped</c> →
    /// gestoppt und jeder andere Wert → Fehler (belegt sind bei Agenten <c>completed</c>, <c>stopped</c>,
    /// bei Hintergrund-Befehlen <c>completed</c>, <c>failed</c>, <c>killed</c>, bei Läufen <c>completed</c>). Die
    /// Workflow-Datei kann einen Zwischenstand tragen (etwa eine Pause, nicht gemessen): Jeder andere Wert – auch
    /// <c>stopped</c>, dort nie beobachtet – beendet nichts (null); das Ende kommt dann über die Meldung bzw. „Ruhe“.
    /// </summary>
    private static AgentState? EndStateOf(string? status, bool fromFile) => status switch
    {
        "completed" => AgentState.Done,
        "killed" => AgentState.Stopped,
        "failed" or "error" => AgentState.Error,
        "stopped" when !fromFile => AgentState.Stopped,
        _ => fromFile ? null : AgentState.Error,
    };

    // ------------------------------------------------------------------ Endzustand, Hinweise

    /// <summary>Endzustand setzen: vorher einmal nachlesen (ohne FlushPending) und eine offene Freigabe des
    /// Agenten beenden. Der Tailer bleibt danach noch <see cref="FinalReadGrace"/> offen: <see cref="Poll"/>
    /// liest die letzten Zeilen nach, die erst nach dem Ende auf die Platte kommen, und schließt ihn dann (er bleibt in
    /// <c>_tailers</c> und behält seine Position; <c>Restart</c> liest dort weiter). Beim Übergang
    /// nach Fehler ein Hinweis <c>agent-error</c> mit <paramref name="reason"/> (nicht, wenn schon Fehler).</summary>
    private void FinishAgent(AgentModel agent, AgentState state, DateTimeOffset now, string? reason)
    {
        var wasError = agent.State == AgentState.Error;
        var wasFinal = agent.IsFinal;
        if (!wasFinal) ReadTranscript(agent, now);
        agent.Finish(state, now);
        if (agent.IsFinal)
        {
            if (!wasFinal) agent.FinalReadUntil = now + FinalReadGrace;
            EndWaitOf(agent);
        }
        if (!wasError && agent.State == AgentState.Error) AddNotice(new TrackerNotice("agent-error", agent.Id, agent.Name, reason));
    }

    /// <summary>Aus <see cref="Poll"/> für einen finalen Agenten: bis <see cref="AgentModel.FinalReadUntil"/> neue
    /// Protokollzeilen lesen – Modell, Tokens, Werkzeuge, letzte Antwort und Arbeitszeilen ändern sich (mit der Version
    /// wie sonst), Zustand, Endzeit und Ergebnis nicht (<see cref="AgentModel.Apply"/> fasst sie nicht an). Ein
    /// Workflow-Agent liest weiter, solange sein Lauf läuft, und danach bis <see cref="FinalReadGrace"/> nach dessen Ende
    /// (die späte Frist gilt): Gemessen kamen die letzten Zeilen ≈ 5 s nach dem <c>SubagentStop</c>, genau zum Ende des
    /// Laufs – bei einem Agenten einer frühen Phase also weit nach seiner eigenen Frist. Beim Ablauf der Frist noch ein
    /// letztes Mal lesen (Zeilen seit dem letzten Takt), dann den Tailer schließen. true, wenn sich der Agent änderte.</summary>
    private bool ReadAfterEnd(AgentModel model, DateTimeOffset now)
    {
        if (model.FinalReadUntil is not { } until) return false;
        if (model.WorkflowKey is { } key && _workflows.FirstOrDefault(w => w.Key == key) is { } run)
        {
            if (run.IsRunning) return ReadTranscript(model, now);
            if (run.Finished is { } ended && ended + FinalReadGrace > until) until = ended + FinalReadGrace;
        }
        if (now < until) return ReadTranscript(model, now);
        var changed = ReadTranscript(model, now);
        model.FinalReadUntil = null;
        if (_tailers.TryGetValue(model.Id, out var tailer)) tailer.Dispose();
        return changed;
    }

    /// <summary>Hinweis merken – nur aus Ereignissen der Hauptsitzung (<see cref="IsMainEvent"/>); während ein fremdes
    /// Ereignis verarbeitet wird, entfällt er (auch <c>agent-error</c> aus einer fremden Meldung).</summary>
    private void AddNotice(TrackerNotice notice)
    {
        if (_foreignEvent) return;
        _notices.Add(notice);
    }

    /// <summary>Hinweise für die App seit dem letzten Aufruf, in ihrer Reihenfolge; leert die Liste.</summary>
    public IReadOnlyList<TrackerNotice> TakeNotices()
    {
        lock (_gate)
        {
            if (_notices.Count == 0) return [];
            var notices = _notices.ToArray();
            _notices.Clear();
            return notices;
        }
    }

    // ------------------------------------------------------------------ Anlegen und Verfolgen

    /// <summary>Legt einen Agenten an. Die Sitzung ist die des Ereignisses, das ihn anlegt; liegt das Protokoll in
    /// einem Workflow-Lauf, ist er ein Workflow-Agent. Ins Protokoll nur Art und Kennung.</summary>
    private AgentModel CreateAgent(string id, AgentKind kind, string type, HookEvent e, DateTimeOffset now, string? transcriptPath)
    {
        var run = transcriptPath is null ? null : FindWorkflowForPath(transcriptPath);
        if (kind == AgentKind.Subagent && (run is not null || (transcriptPath is not null && WorkflowPath().IsMatch(transcriptPath))))
            kind = AgentKind.WorkflowAgent;
        var model = new AgentModel(id, kind, type, now)
        {
            SessionId = NullIfEmpty(e.SessionId),
            TranscriptPath = transcriptPath,
            WorkflowKey = run?.Key,
        };
        Track(model);
        _log($"Agent angelegt: {KindName(kind)} {id}");
        return model;
    }

    /// <summary><c>agent_transcript_path</c> oder, nur mit sicherer Kennung, der übliche Ort
    /// <c>&lt;Ordner des Hauptprotokolls&gt;\&lt;session_id&gt;\subagents\agent-&lt;id&gt;.jsonl</c> – beides nach der Pfadregel
    /// (<see cref="CheckedPath"/>, Besitzer „Agent &lt;id&gt;“): gesperrt → null, also kein Tailer und keine Suche.</summary>
    private string? ResolveSubagentTranscript(HookEvent e, string agentId)
    {
        var owner = $"Agent {agentId}";
        if (!string.IsNullOrEmpty(e.AgentTranscriptPath)) return CheckedPath(e.AgentTranscriptPath, owner);
        if (!IsSafeId(agentId)) return null;
        var dir = SubagentDir(e.TranscriptPath, e.SessionId);
        return dir is null ? null : CheckedPath(Path.Combine(dir, $"agent-{agentId}.jsonl"), owner);
    }

    /// <summary>Ordner der Subagenten-Protokolle neben dem Hauptprotokoll; die <c>session_id</c> geht wie eine
    /// Agenten-Kennung nur mit sicheren Zeichen in den Pfad (gemessen eine UUID).</summary>
    private static string? SubagentDir(string? mainTranscript, string? sessionId)
    {
        if (string.IsNullOrEmpty(mainTranscript) || string.IsNullOrEmpty(sessionId) || !IsSafeId(sessionId)) return null;
        var parent = Path.GetDirectoryName(mainTranscript);
        return parent is null ? null : Path.Combine(parent, sessionId, "subagents");
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private void Track(AgentModel model)
    {
        _agents.Add(model);
        _byId[model.Id] = model;
        if (model.TranscriptPath is { } p)
        {
            _byPath[p] = model;
            _tailers[model.Id] = new JsonlTailer(p);
        }
    }

    /// <summary>Gemerkter Agent-Aufruf: für Vordergrund-Agenten (Zuordnung über den Anfang des Auftrags) und für
    /// Teammates alter Form ohne Kennung (<see cref="Kind"/> Teammate, Zuordnung über den Namen).</summary>
    private sealed class PendingSpawn(string prompt, string? name, string? description, string? subagentType, string? toolUseId, DateTimeOffset at)
    {
        public string Prompt { get; } = prompt;
        public string? Name { get; } = name;
        public string? Description { get; } = description;
        public string? SubagentType { get; } = subagentType;
        public string? ToolUseId { get; } = toolUseId;
        public DateTimeOffset At { get; } = at;
        public AgentKind Kind { get; init; } = AgentKind.Subagent;
        public string? Color { get; init; }
        public string? TeamName { get; init; }
        /// <summary>Normalisierte <c>agent_id</c> des Aufrufs; null = Hauptsitzung.</summary>
        public string? CallerId { get; init; }
        public bool Claimed { get; set; }
    }
}
