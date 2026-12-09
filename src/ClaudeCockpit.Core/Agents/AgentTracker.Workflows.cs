// AgentTracker.Workflows.cs – Workflow-Läufe im AgentTracker
// Stand: 2026-10-30
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

public sealed partial class AgentTracker
{
    /// <summary>Größere Workflow-Dateien liest der Tracker nicht.</summary>
    private const int MaxStatusBytes = 4 * 1024 * 1024;
    /// <summary>Größere Skriptdateien liest der Tracker nicht: mehr Bytes ergeben in UTF-8 sicher mehr als
    /// <see cref="WorkflowScriptMeta.MaxScriptChars"/> Zeichen (höchstens drei Bytes je UTF-16-Zeichen), also kein
    /// lesbares <c>meta</c>.</summary>
    private const int MaxScriptBytes = 3 * WorkflowScriptMeta.MaxScriptChars;
    /// <summary>So lange nach dem Ende eines Laufs wird die Workflow-Datei noch versucht.</summary>
    private static readonly TimeSpan StatusFileGrace = TimeSpan.FromSeconds(10);
    /// <summary>Titel des Gates für Agenten ohne Phase (eine Phase ohne Eintrag in <c>meta.phases</c> hat ein eigenes Gate).</summary>
    private const string WithoutGateTitle = "Ohne Gate";

    /// <summary>Laufende Nummer für den runKey <c>run-&lt;n&gt;</c> (nur, wenn keine Kennung des Aufrufs gültig ist).</summary>
    private int _runNumber;

    // ------------------------------------------------------------------ Start (PostToolUse Workflow)

    /// <summary>
    /// Neuer Lauf. Schlüssel (runKey, Schnittstellen): der erste der Werte <c>runId</c>, <c>taskId</c>,
    /// <c>tool_use_id</c>, der <see cref="WebMessageParser.IsValidRunKey"/> erfüllt, sonst <c>run-&lt;n&gt;</c>; er ändert
    /// sich nie. <c>transcriptDir</c> nach der Pfadregel normalisiert; fehlt er, abgeleitet aus <c>transcript_path</c> und <c>session_id</c>:
    /// <c>&lt;ordner&gt;\&lt;session_id&gt;\subagents\workflows\&lt;runId&gt;</c> – nur mit sicheren Kennungen.
    /// Gates aus <c>meta.phases</c> von <c>tool_input.script</c>, sonst später aus der Datei unter <c>scriptPath</c>.
    /// <c>remote_launched</c> (Cloud) und ein Aufruf mit <c>error</c> legen keinen Lauf an.
    /// </summary>
    private void OnWorkflowStart(HookEvent e, DateTimeOffset now)
    {
        JsonElement? input = e.ToolInput is { ValueKind: JsonValueKind.Object } i ? i : null;
        JsonElement? resp = e.ToolResponse is { ValueKind: JsonValueKind.Object } r ? r : null;
        if (resp?.Str("status") == "remote_launched") { _log("Workflow läuft in der Cloud – nicht lokal beobachtbar"); return; }
        if (!string.IsNullOrEmpty(resp?.Str("error"))) { _log("Workflow mit Fehler gestartet – ignoriert"); return; }

        var runId = ExactText(resp, "runId");
        var taskId = ExactText(resp, "taskId");
        var toolUseId = NullIfEmpty(e.ToolUseId);
        var key = new[] { runId, taskId, toolUseId }.FirstOrDefault(WebMessageParser.IsValidRunKey);
        var sessionId = NullIfEmpty(e.SessionId);
        if (key is not null && _workflows.FirstOrDefault(w => w.Key == key) is { } known)
        {
            // Laufend: dasselbe Ereignis noch einmal bzw. kein zweiter Lauf. Beendet und eine andere Task (neue taskId bzw.
            // tool_use_id): Neustart mit resumeFromRunId.
            if (!known.IsRunning && (taskId != known.TaskId || toolUseId != known.ToolUseId))
                RestartRun(known, taskId, toolUseId, sessionId, RunPaths(e, resp, sessionId, runId, $"Workflow {key}"), now);
            return;
        }
        key ??= NextRunNumber();

        var owner = $"Workflow {key}";
        var (dir, journal, statusPath) = RunPaths(e, resp, sessionId, runId, owner);

        var name = resp?.Str("workflowName") is { Length: > 0 } workflowName ? workflowName
                 : input?.Str("name") is { Length: > 0 } inputName ? inputName
                 : "Workflow";
        var run = new WorkflowRun(key, name, now)
        {
            RunId = runId,
            TaskId = taskId,
            ToolUseId = toolUseId,
            SessionId = sessionId,
            TranscriptDir = dir,
            ScriptPath = CheckedPath(ExactText(resp, "scriptPath"), owner),
            StatusPath = statusPath,
            Journal = journal is null ? null : new JsonlTailer(journal),
            Phases = WorkflowScriptMeta.ReadPhases(input?.Str("script")),
        };
        _workflows.Add(run);
        _log($"Workflow gestartet: {key}");   // nur die Kennung, nie Pfade oder Namen aus Claudes Daten
        AddRunEntry(run, now);   // eine Zeile je Lauf in den Nachrichten; Neustart und Ende fügen nichts hinzu

        // Schon bekannte Agenten dieses Laufs (die Hooks überholen sich) zuordnen
        foreach (var a in _agents.Where(a => a.WorkflowKey is null && a.TranscriptPath is { } p && run.Contains(p)).ToList())
            AssignToRun(a, run, null);
    }

    /// <summary>
    /// Neustart eines beendeten Laufs: Claude Code 2.1.309 startet einen gestoppten Lauf mit
    /// <c>resumeFromRunId</c> und <c>scriptPath</c> neu – gleiche <c>runId</c> (also derselbe Lauf, derselbe Ordner und
    /// dasselbe Journal), neue <c>taskId</c> und <c>tool_use_id</c> (Lauf mit echtem Claude Code, 2026-10-23). Der Lauf
    /// läuft wieder: Ende, Grund und Endzahlen fallen weg, die neue Task gilt für Meldungen und den Abgleich, die Laufzeit
    /// zählt ab jetzt (wie <c>durationMs</c> der Workflow-Datei), das Journal wird ab der gemerkten Position weitergelesen.
    /// Die Workflow-Datei, die jetzt schon da ist, gehört zum früheren Start; sie zählt erst wieder, wenn Claude sie neu
    /// schreibt (<see cref="WorkflowRun.StaleStatus"/>). Gestoppte und fehlerhafte Agenten des Laufs merkt er sich: ein
    /// neuer Agent mit gleichem Journal-<c>key</c> (sonst gleichem <c>label</c> und Gate) ersetzt sie
    /// (<see cref="ReplacePredecessor"/>); fertige bleiben. Die Mitglieder beim Neustart zählen nicht für „Ruhe“
    /// (<see cref="CheckRunEnds"/>). Sitzung des Neustarts und – wenn er einen anderen Ordner nennt – Ordner, Journal
    /// und Workflow-Datei kommen aus dem neuen Aufruf (nicht gemessen: nach <c>/clear</c> könnte Claude den fortgesetzten
    /// Lauf unter der neuen Sitzung ablegen; im Lauf mit Claude Code 2.1.309 blieb alles gleich).
    /// </summary>
    private void RestartRun(WorkflowRun run, string? taskId, string? toolUseId, string? sessionId,
                            (string? Dir, string? Journal, string? StatusPath) paths, DateTimeOffset now)
    {
        if (sessionId is not null) run.SessionId = sessionId;
        var moved = paths.Dir is not null && !string.Equals(paths.Dir, run.TranscriptDir, StringComparison.OrdinalIgnoreCase);
        if (moved)
        {
            run.Journal?.Dispose();
            run.TranscriptDir = paths.Dir;
            run.Journal = paths.Journal is null ? null : new JsonlTailer(paths.Journal);
            run.StatusPath = paths.StatusPath;
        }
        run.State = WorkflowRunState.Running;
        run.Finished = null;
        run.DoneReason = null;
        run.Totals = null;
        run.StatusRead = false;
        run.StaleStatus = run.StatusPath is { } path ? FileStamp(path) : null;
        run.TaskId = taskId;
        run.ToolUseId = toolUseId;
        run.Started = now;
        run.LastGrowth = now;
        run.LastScan = DateTimeOffset.MinValue;
        run.ListedRunning = false;
        run.MissingSince = null;
        run.Replaceable.Clear();
        run.Replaceable.AddRange(_agents.Where(a => a.WorkflowKey == run.Key && a.State is AgentState.Stopped or AgentState.Error));
        run.MembersAtRestart.Clear();
        run.MembersAtRestart.UnionWith(_agents.Where(a => a.WorkflowKey == run.Key).Select(a => a.Id));
        _provisionalLeft.RemoveAll(i => i.RunKey == run.Key);   // der Lauf läuft wieder: seine vorläufigen Agenten auch
        run.Touch();
        _log(moved ? $"Workflow neu gestartet: {run.Key} (anderer Ordner)" : $"Workflow neu gestartet: {run.Key}");   // nur die Kennung
    }

    /// <summary>Ordner (<c>transcriptDir</c>, sonst abgeleitet), Journal und Workflow-Datei eines Laufs aus dem
    /// <c>PostToolUse</c>; alle nach der Pfadregel, der Ordner normalisiert ohne abschließenden Trenner.</summary>
    private (string? Dir, string? Journal, string? StatusPath) RunPaths(HookEvent e, JsonElement? resp, string? sessionId,
                                                                       string? runId, string owner)
    {
        var dir = ExactText(resp, "transcriptDir") is { } given
            ? CheckedPath(given, owner)
            : CheckedPath(DerivedTranscriptDir(e.TranscriptPath, sessionId, runId), owner);
        if (dir is not null) dir = Path.TrimEndingDirectorySeparator(dir);
        var journal = dir is null ? null : CheckedPath(Path.Combine(dir, "journal.jsonl"), owner);
        var statusPath = dir is not null && runId is not null ? CheckedPath(WorkflowFiles.StatusFilePath(dir, runId), owner) : null;
        return (dir, journal, statusPath);
    }

    /// <summary>Länge und Schreibzeit einer Datei (Skript des Laufs, Workflow-Datei); null, wenn sie fehlt oder nicht
    /// lesbar ist.</summary>
    private static (long Length, DateTime Written)? FileStamp(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Nach dem Neustart eines Laufs (<see cref="RestartRun"/>): Ein neuer Agent ersetzt einen gemerkten gestoppten oder
    /// fehlerhaften Agenten des Laufs – mit gleichem Journal-<c>key</c>, wenn beide einen haben (so setzt Claude Code
    /// 2.1.309 einen Agenten fort), sonst mit gleichem <c>label</c> und gleichem Gate; je neuer Agent höchstens
    /// einen, bei mehreren den ältesten. Der alte verschwindet aus der Agentenliste (Kachel und Zeile im Fenster); seine
    /// Kennung bleibt bekannt, damit ein spätes Ereignis oder der Ordner-Scan ihn nicht neu anlegt.
    /// </summary>
    private void ReplacePredecessor(WorkflowRun run, AgentModel model)
    {
        if (run.Replaceable.Count == 0 || (model.JournalKey is null && model.Label is null)) return;
        var phases = run.Phases ?? [];
        var gate = GateKey(model, phases);
        var old = run.Replaceable
            .Where(a => !ReferenceEquals(a, model) && a.WorkflowKey == run.Key && a.State is AgentState.Stopped or AgentState.Error &&
                        (model.JournalKey is { } key && a.JournalKey is not null
                            ? a.JournalKey == key
                            : model.Label is { } label && a.Label == label && GateKey(a, phases) == gate))
            .OrderBy(a => a.Started)
            .FirstOrDefault();
        if (old is null) return;
        run.Replaceable.Remove(old);
        _agents.Remove(old);
        if (_tailers.Remove(old.Id, out var tailer)) tailer.Dispose();
        _log($"Agent ersetzt: {KindName(old.Kind)} {old.Id} → {model.Id}");
    }

    /// <summary>Gate eines Agenten als Vergleichswert: Index in <c>meta.phases</c>, sonst der eigene Phasentitel, sonst
    /// „Ohne Gate“ (wie <see cref="BuildGates"/>).</summary>
    private static string GateKey(AgentModel a, IReadOnlyList<WorkflowPhase> phases)
    {
        var index = GateIndex(a, phases);
        return index >= 0 ? $"#{index}" : OwnPhaseTitle(a) is { } title ? "=" + title : "-";
    }

    /// <summary><c>run-&lt;n&gt;</c> mit der nächsten freien Nummer.</summary>
    private string NextRunNumber()
    {
        string key;
        do key = $"run-{++_runNumber}"; while (_workflows.Any(w => w.Key == key));
        return key;
    }

    /// <summary>Ordner eines Laufs ohne <c>transcriptDir</c>: neben dem Hauptprotokoll, nur mit sicherer
    /// <c>session_id</c> (wie <see cref="SubagentDir"/>) und einer <c>runId</c> nach der Zeichenregel ohne „:“.</summary>
    private static string? DerivedTranscriptDir(string? mainTranscript, string? sessionId, string? runId)
    {
        if (!IsSafeRunId(runId) || SubagentDir(mainTranscript, sessionId) is not { } subagents) return null;
        return Path.Combine(subagents, "workflows", runId!);
    }

    /// <summary>Eine <c>runId</c>, die in einen Pfad gehen darf.</summary>
    private static bool IsSafeRunId(string? runId) => WebMessageParser.IsValidRunKey(runId) && !runId!.Contains(':');

    /// <summary>Lauf, in dessen Ordner ein (geprüfter, normalisierter) Agentenpfad liegt – auch ein beendeter.</summary>
    private WorkflowRun? FindWorkflowForPath(string path) => _workflows.FirstOrDefault(w => w.Contains(path));

    /// <summary>Genau ein laufender Lauf dieser Sitzung, sonst null (vorläufige Zuordnung beim <c>SubagentStart</c>).</summary>
    private WorkflowRun? SingleRunningRun(string? sessionId)
    {
        var session = NullIfEmpty(sessionId);
        var running = _workflows.Where(w => w.IsRunning && w.SessionId == session).Take(2).ToList();
        return running.Count == 1 ? running[0] : null;
    }

    // ------------------------------------------------------------------ Zuordnung der Workflow-Agenten

    /// <summary>
    /// Ordnet einen Agenten einem Lauf zu: Art Workflow-Agent, <c>WorkflowKey</c>; ohne Protokollpfad den übergebenen
    /// (<c>&lt;TranscriptDir&gt;\agent-&lt;id&gt;.jsonl</c>). Journal und Pfad sind endgültig und korrigieren eine
    /// vorläufige Zuordnung aus <c>SubagentStart</c> (<see cref="AgentModel.ProvisionalRun"/> fällt weg). Teammates
    /// gehören nie zu einem Lauf.
    /// </summary>
    private void AssignToRun(AgentModel model, WorkflowRun run, string? transcriptPath)
    {
        if (model.Kind == AgentKind.Teammate) return;
        model.Kind = AgentKind.WorkflowAgent;
        model.WorkflowKey = run.Key;
        model.ProvisionalRun = false;
        if (transcriptPath is not null && model.TranscriptPath is null) AttachTranscript(model, transcriptPath);
    }

    /// <summary>Protokollpfad nachträglich setzen und verfolgen (nicht, wenn ein anderer Agent ihn schon hat).</summary>
    private void AttachTranscript(AgentModel model, string path)
    {
        if (_byPath.TryGetValue(path, out var other) && !ReferenceEquals(other, model)) return;
        model.TranscriptPath = path;
        _byPath[path] = model;
        if (!_tailers.ContainsKey(model.Id)) _tailers[model.Id] = new JsonlTailer(path);
    }

    /// <summary>Vor dem Verteiler: <c>agent_transcript_path</c> eines bekannten Agenten
    /// (<c>…\wf_&lt;lauf&gt;\agent-&lt;id&gt;.jsonl</c>) ordnet ihn dem Lauf mit dieser <c>RunId</c> bzw. diesem
    /// <c>TranscriptDir</c> zu – so liest <c>SubagentStop</c> sein Protokoll noch vor dem Ende.</summary>
    private void LinkWorkflowTranscript(HookEvent e)
    {
        if (string.IsNullOrEmpty(e.AgentTranscriptPath) || FindAgent(e.AgentId) is not { } model) return;
        if (CheckedPath(e.AgentTranscriptPath, $"Agent {model.Id}") is { } path && FindWorkflowForPath(path) is { } run)
            AssignToRun(model, run, path);
    }

    /// <summary>Workflow-Agent aus Journal oder Ordner anlegen (läuft, Sitzung des Laufs, Uhr des Trackers).</summary>
    private AgentModel? CreateWorkflowAgent(string id, WorkflowRun run, string? transcriptPath, DateTimeOffset now)
    {
        if (_options.SkipAgentTypes.Contains(WorkflowSubagentType)) return null;
        var model = new AgentModel(id, AgentKind.WorkflowAgent, WorkflowSubagentType, now)
        {
            SessionId = run.SessionId,
            WorkflowKey = run.Key,
            TranscriptPath = transcriptPath is not null && !_byPath.ContainsKey(transcriptPath) ? transcriptPath : null,
        };
        Track(model);
        _log($"Agent angelegt: {KindName(AgentKind.WorkflowAgent)} {id}");
        return model;
    }

    // ------------------------------------------------------------------ Scan (Poll)

    /// <summary>
    /// Aus <see cref="Poll"/>, vor den Agentenprotokollen: laufende Läufe nach
    /// <see cref="TrackerOptions.WorkflowScanInterval"/> ganz scannen – Phasen aus <c>scriptPath</c>, Journal, Ordner,
    /// Workflow-Datei (je Scan nur <c>File.Exists</c>); beendete nur noch die Workflow-Datei, bis
    /// <see cref="StatusFileGrace"/> nach dem Ende.
    /// </summary>
    private void ScanWorkflows(DateTimeOffset now)
    {
        foreach (var run in _workflows.ToList())
        {
            if (now - run.LastScan < _options.WorkflowScanInterval) continue;
            if (run.IsRunning)
            {
                run.LastScan = now;
                ReadScriptPhases(run);
                ScanRunFiles(run, now);
                ReadStatusFile(run, now);
            }
            else if (!run.StatusRead && run.Finished is { } end && now - end <= StatusFileGrace)
            {
                run.LastScan = now;
                ReadStatusFile(run, now);
            }
        }
        SettleProvisional(now);
    }

    /// <summary>Agenten, die beim Ende ihres Laufs nur vorläufig zugeordnet waren (<see cref="EndRun"/>): Agent, Lauf,
    /// Endzustand des Laufs, Zeitpunkt des Endes.</summary>
    private readonly List<(AgentModel Agent, string RunKey, AgentState State, DateTimeOffset Ended)> _provisionalLeft = [];

    /// <summary>
    /// Am Ende jedes Scan-Durchgangs: Ein Agent, der beim Ende seines Laufs nur vorläufig zugeordnet war und den bis dahin
    /// kein Scan eines anderen Laufs umgehängt hat (Merker <see cref="AgentModel.ProvisionalRun"/> noch gesetzt,
    /// <c>WorkflowKey</c> unverändert), endet wie ein fest zugeordneter (Regel von <see cref="EndRun"/>); sonst läuft er im
    /// neuen Lauf weiter. Erst, wenn seit dem Ende mindestens <see cref="TrackerOptions.WorkflowScanInterval"/> vergangen
    /// ist: Jeder laufende Lauf ist spätestens so lange nach seinem letzten Scan wieder fällig, und
    /// <see cref="ScanWorkflows"/> scannt vor diesem Aufruf – damit hatte jeder andere Lauf seinen Scan, auch wenn die App
    /// schneller pollt (300 ms) als gescannt wird (900 ms).
    /// </summary>
    private void SettleProvisional(DateTimeOffset now)
    {
        if (_provisionalLeft.Count == 0) return;
        foreach (var item in _provisionalLeft.Where(i => now - i.Ended >= _options.WorkflowScanInterval).ToList())
        {
            _provisionalLeft.Remove(item);
            var a = item.Agent;
            if (a.IsFinal || !a.ProvisionalRun || a.WorkflowKey != item.RunKey) continue;
            FinishAgent(a, item.State, now, reason: null);
        }
    }

    /// <summary>
    /// Neue Zeilen aus <c>journal.jsonl</c>, dann die Dateien
    /// <c>agent-*.jsonl</c> der obersten Ebene des Ordners mit der
    /// Kennung aus dem Dateinamen. Jede neue Journalzeile zählt als Wachstum (Rückfall „Ruhe“).
    /// </summary>
    private void ScanRunFiles(WorkflowRun run, DateTimeOffset now)
    {
        if (run.Journal is { } journal)
        {
            var lines = journal.ReadNewLines(now);
            if (lines.Count > 0) run.LastGrowth = now;
            foreach (var line in lines)
            {
                if (WorkflowFiles.ParseJournalLine(line) is not { } entry) continue;
                if (entry.Type == "started") OnJournalStarted(run, entry, now);
                else if (entry.Type == "result") OnJournalResult(run, entry, now);
            }
        }

        if (run.TranscriptDir is not { } dir) return;
        List<FileInfo> files;
        try
        {
            if (!Directory.Exists(dir)) return;
            files = new DirectoryInfo(dir).EnumerateFiles("agent-*.jsonl", SearchOption.TopDirectoryOnly)
                .Where(f => f.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.CreationTimeUtc)
                .ToList();
        }
        catch (IOException) { return; }
        catch (UnauthorizedAccessException) { return; }
        catch (ArgumentException) { return; }

        foreach (var f in files)
        {
            if (CheckedPath(f.FullName, $"Workflow {run.Key}") is not { } path) continue;
            if (_byPath.TryGetValue(path, out var known))
            {
                AssignToRun(known, run, null);
                continue;
            }
            var stem = Path.GetFileNameWithoutExtension(f.Name);
            if (NormalizeAgentId(stem) is not { } id || id == stem) continue;   // „agent-.jsonl“
            if (FindAgent(id) is { } agent) AssignToRun(agent, run, path);
            else CreateWorkflowAgent(id, run, path, now);
        }
    }

    /// <summary>
    /// <c>started</c>: Agent <c>agentId</c> (normalisiert) suchen oder anlegen, dem Lauf zuordnen. <c>label</c> setzt den
    /// Namen fest (der Name aus dem Auftrag ist nur Rückfall ohne Journalzeile); <c>phase</c> ist der
    /// Titel, eine Zahl der Index in <c>meta.phases</c>; beides hat Vorrang vor <c>workflowPhase</c> der
    /// <c>.meta.json</c>.
    /// </summary>
    private void OnJournalStarted(WorkflowRun run, JournalEntry entry, DateTimeOffset now)
    {
        if (JournalAgent(run, entry, now) is not { } model) return;
        if (entry.Key is { } journalKey) model.JournalKey = journalKey;
        if (entry.Label is { } label)
        {
            model.Name = label;
            model.NameFixed = true;
            model.Label = label;
        }
        if (entry.Phase is { } phase)
        {
            model.PhaseFromJournal = true;
            model.PhaseIndex = null;
            model.Phase = phase;
            run.NotePhase(phase);   // Reihenfolge des ersten Auftretens im Journal (Gates ohne Eintrag in meta.phases)
        }
        else if (entry.PhaseIndex is { } index)
        {
            model.PhaseFromJournal = true;
            model.PhaseIndex = index;
            model.Phase = run.Phases is { } phases && index >= 0 && index < phases.Count ? phases[index].Title : null;
        }
        ReplacePredecessor(run, model);   // nach einem Neustart: gestoppten Vorgänger mit gleichem key (sonst label und Gate) ersetzen
    }

    /// <summary><c>result</c>: Ergebnis (Text bzw. kompaktes JSON, schon gekürzt) und fertig; ein Agent mit Fehler,
    /// gestoppt oder beendet bleibt, wie er ist. Das Ergebnis hat Vorrang vor <c>last_assistant_message</c>, auch wenn
    /// <c>SubagentStop</c> die Runde schon beendet hat – gemessen kommt es meist erst danach.</summary>
    private void OnJournalResult(WorkflowRun run, JournalEntry entry, DateTimeOffset now)
    {
        if (JournalAgent(run, entry, now) is not { } model) return;
        if (model.State is AgentState.Error or AgentState.Stopped or AgentState.Ended) return;
        if (!model.IsFinal) ReadTranscript(model, now);
        model.SetResult(entry.Result, now);
        FinishAgent(model, AgentState.Done, now, reason: null);
    }

    /// <summary>Agent einer Journalzeile: über die Kennung, sonst über den Pfad <c>&lt;TranscriptDir&gt;\agent-&lt;id&gt;.jsonl</c>
    /// (nur mit sicherer Kennung), sonst neu; dem Lauf zugeordnet.</summary>
    private AgentModel? JournalAgent(WorkflowRun run, JournalEntry entry, DateTimeOffset now)
    {
        if (NormalizeAgentId(entry.AgentId) is not { } id) return null;
        var path = run.TranscriptDir is { } dir && IsSafeId(id)
            ? CheckedPath(Path.Combine(dir, $"agent-{id}.jsonl"), $"Workflow {run.Key}")
            : null;
        var model = FindAgent(id) ?? (path is not null && _byPath.TryGetValue(path, out var known) ? known : null);
        if (model is null) return CreateWorkflowAgent(id, run, path, now);
        AssignToRun(model, run, path);
        return model;
    }

    /// <summary>Phasen aus der Datei unter <c>scriptPath</c>, solange keine bekannt sind: bei jedem Scan neu versucht, bis
    /// gelesen oder der Lauf endet. Eine gelesene Datei ohne lesbares <c>meta</c> wird erst wieder gelesen, wenn sie sich
    /// ändert (Länge oder Schreibzeit); fehlt sie oder ist sie gerade gesperrt, beim nächsten Scan.</summary>
    private void ReadScriptPhases(WorkflowRun run)
    {
        if (run.Phases is not null || run.ScriptPath is not { } path) return;
        if (FileStamp(path) is not { } stamp || run.ScriptStamp == stamp) return;
        var text = ReadSmallText(path, MaxScriptBytes, out var tooLarge);
        if (text is null && !tooLarge) return;
        run.ScriptStamp = stamp;
        if (text is not null && WorkflowScriptMeta.ReadPhases(text) is { } phases)
        {
            run.Phases = phases;
            run.Touch();
        }
    }

    /// <summary>
    /// Workflow-Datei <c>wf_&lt;lauf&gt;.json</c>: Endzahlen, und wenn noch keine Gates
    /// bekannt sind, deren <c>phases</c> (Zuordnung über den Titel). Ihr <c>status</c> beendet den Lauf
    /// (<see cref="EndStateOf"/>: <c>completed</c> → fertig, <c>killed</c> → gestoppt ohne Hinweis – so schreibt Claude
    /// Code 2.1.309 den Stopp über <c>/workflows</c>, ohne Meldung –, <c>failed</c>/<c>error</c> → Fehler; „Workflow-Datei“).
    /// Jeder andere oder kein <c>status</c> ist während des Laufs ein Zwischenstand: kein Ende, kein Hinweis, Summen live;
    /// die Datei zählt erst wieder, wenn Claude sie neu schreibt (<see cref="WorkflowRun.StaleStatus"/>). Halb
    /// geschrieben oder kaputt → Live-Werte bleiben, nächster Scan; über <see cref="MaxStatusBytes"/> → nie gelesen.
    /// </summary>
    private void ReadStatusFile(WorkflowRun run, DateTimeOffset now)
    {
        if (run.StatusRead || run.StatusPath is not { } path || !File.Exists(path)) return;
        if (run.StaleStatus is { } stale)
        {
            // Datei eines früheren Starts (Neustart): erst wieder, wenn Claude sie neu schreibt
            if (FileStamp(path) is not { } stamp || stamp == stale) return;
            run.StaleStatus = null;
        }
        var text = ReadSmallText(path, MaxStatusBytes, out var tooLarge);
        if (tooLarge)
        {
            run.StatusRead = true;
            return;
        }
        if (text is null || WorkflowFiles.ParseStatus(text) is not { } totals) return;
        var end = EndStateOf(totals.Status, fromFile: true);
        if (end is null && run.IsRunning)
        {
            // Zwischenstand (anderer oder kein status): Der Lauf läuft weiter, die Summen bleiben live, kein Hinweis; die
            // Datei zählt erst wieder, wenn Claude sie neu schreibt.
            run.StaleStatus = FileStamp(path);
            return;
        }
        run.StatusRead = true;
        run.Totals = totals;
        if (run.Phases is not { Count: > 0 } && totals.Phases.Count > 0) run.Phases = totals.Phases;
        run.Touch();
        // killed = Stopp über /workflows → x (Claude schickt dabei keine Meldung)
        if (end is { } state) EndRun(run, RunStateOf(state), "Workflow-Datei", now, totals.Status);
    }

    // ------------------------------------------------------------------ Ende eines Laufs

    /// <summary>
    /// Meldung <c>&lt;task-notification&gt;</c> ohne bekannten Agenten: Lauf über
    /// <c>task-id</c> = <c>TaskId</c>, sonst <c>tool-use-id</c> = <c>tool_use_id</c> des Aufrufs; Zustand nach
    /// <see cref="EndStateOf"/> wie bei Agenten (<c>completed</c> → fertig, <c>stopped</c>/<c>killed</c> → gestoppt,
    /// alles andere → Fehler mit Hinweis).
    /// </summary>
    private void OnRunNotification(TaskNotification n, DateTimeOffset now)
    {
        var run = (n.TaskId is { } taskId ? _workflows.FirstOrDefault(w => w.TaskId == taskId) : null)
                  ?? (n.ToolUseId is { } toolUseId ? _workflows.LastOrDefault(w => w.ToolUseId == toolUseId) : null);
        if (run is null) return;
        SetRunResult(run, n.Result);   // Ergebnis des Laufs als Text seiner Zeile
        EndRun(run, RunStateOf(EndStateOf(n.Status, fromFile: false) ?? AgentState.Error), "Meldung", now, n.Status);
    }

    /// <summary>Endzustand eines Agenten (<see cref="EndStateOf"/>) als Zustand eines Laufs.</summary>
    private static WorkflowRunState RunStateOf(AgentState state) => state switch
    {
        AgentState.Done => WorkflowRunState.Done,
        AgentState.Error => WorkflowRunState.Error,
        _ => WorkflowRunState.Stopped,
    };

    /// <summary>
    /// Ende eines Laufs: vorher Journal und Ordner ein letztes Mal lesen (wie <see cref="FinishAgent"/> das Protokoll),
    /// dann Zustand, Zeit und Grund; nicht finale Agenten des Laufs → fertig, wenn der Lauf fertig ist, sonst gestoppt –
    /// nur endgültig zugeordnete: Ein nur vorläufig zugeordneter Agent (<see cref="AgentModel.ProvisionalRun"/>) gehört
    /// womöglich zu einem anderen Lauf, dessen Scan ihn gleich umhängt.
    /// Ein Fehler meldet <c>agent-error</c> mit dem Workflownamen und dem Status, nur aus der
    /// Hauptsitzung. Ein beendeter Lauf bleibt beendet – einzige Ausnahme wie bei Agenten: aus „fertig“ wird noch ein
    /// Fehler. true, wenn sich der Lauf änderte.
    /// </summary>
    private bool EndRun(WorkflowRun run, WorkflowRunState state, string reason, DateTimeOffset now, string? status)
    {
        if (!run.IsRunning)
        {
            if (run.State != WorkflowRunState.Done || state != WorkflowRunState.Error) return false;
            run.State = state;
            run.DoneReason = reason;
            run.Touch();
            _log($"Workflow beendet: {run.Key} ({reason})");
            NoticeRunError(run, status);
            return true;
        }

        ScanRunFiles(run, now);
        run.State = state;
        run.Finished = now;
        run.DoneReason = reason;
        run.Touch();
        var agentState = state == WorkflowRunState.Done ? AgentState.Done : AgentState.Stopped;
        foreach (var a in _agents.Where(a => a.WorkflowKey == run.Key && !a.IsFinal).ToList())
        {
            if (a.ProvisionalRun) _provisionalLeft.Add((a, run.Key, agentState, now));   // frühestens nach einem Scan-Intervall, s. SettleProvisional
            else FinishAgent(a, agentState, now, reason: null);
        }
        run.Journal?.Dispose();   // Position bleibt; gelesen wird nur noch die Workflow-Datei
        _log($"Workflow beendet: {run.Key} ({reason})");
        if (state == WorkflowRunState.Error) NoticeRunError(run, status);
        return true;
    }

    /// <summary>Hinweis <c>agent-error</c> für einen Lauf; nur, wenn er zur Hauptsitzung gehört (in <see cref="Apply"/>
    /// prüft das zusätzlich <see cref="AddNotice"/>, in <see cref="Poll"/> nur diese Bedingung).</summary>
    private void NoticeRunError(WorkflowRun run, string? status)
    {
        if (_mainSessionId is null || run.SessionId is null || _mainSessions.Contains(run.SessionId))
            AddNotice(new TrackerNotice("agent-error", null, run.Name, status));
    }

    /// <summary>Sitzungsende, neuer Prozess, Ende von Claude: laufende Läufe gestoppt („Sitzungsende“).
    /// true, wenn sich ein Lauf änderte.</summary>
    private bool EndAllRuns(DateTimeOffset now)
    {
        var changed = false;
        foreach (var run in _workflows.Where(w => w.IsRunning).ToList())
            changed |= EndRun(run, WorkflowRunState.Stopped, "Sitzungsende", now, null);
        return changed;
    }

    /// <summary>
    /// Abgleich mit <c>background_tasks</c> eines <c>Stop</c> der Hauptsitzung für Läufe: Eintrag mit <c>id</c> = <c>TaskId</c> (nicht <c>teammate</c>) und
    /// <c>status</c> <c>running</c> → gelistet; ein gelisteter Lauf, der fehlt, fehlt ab jetzt und ist nach
    /// <see cref="BackgroundStopGrace"/> gestoppt („abgebrochen“, <see cref="CheckRunEnds"/>).
    /// </summary>
    private void ReconcileWorkflowTasks(IReadOnlyList<BackgroundTask> tasks, DateTimeOffset now)
    {
        foreach (var run in _workflows.Where(w => w.IsRunning && w.TaskId is not null))
        {
            var entry = tasks.FirstOrDefault(t => t.Type != "teammate" && t.Id == run.TaskId);
            if (entry is not null)
            {
                if (entry.Status == "running") run.ListedRunning = true;
                run.MissingSince = null;
            }
            else if (run.ListedRunning)
            {
                run.MissingSince ??= now;
            }
        }
    }

    /// <summary>
    /// Aus <see cref="Poll"/>, nach den Agentenprotokollen: gelistete Läufe, die seit <see cref="BackgroundStopGrace"/>
    /// fehlen → gestoppt („abgebrochen“); Rückfall: alle Agenten des Laufs final (mindestens einer) und
    /// <see cref="TrackerOptions.WorkflowIdle"/> ohne Wachstum in Journal und Protokollen → fertig („Ruhe“). Nach einem
    /// Neustart zählen nur Agenten, die beim Neustart noch nicht zum Lauf gehörten: Die alten sind alle final, ein
    /// fortgesetzter Lauf ohne neue Agenten endete sonst nach <c>workflowIdleSeconds</c> als „fertig“.
    /// </summary>
    private void CheckRunEnds(DateTimeOffset now)
    {
        foreach (var run in _workflows.Where(w => w.IsRunning).ToList())
        {
            if (run.MissingSince is { } since && now - since >= BackgroundStopGrace)
            {
                EndRun(run, WorkflowRunState.Stopped, "abgebrochen", now, null);
                continue;
            }
            var members = _agents.Where(a => a.WorkflowKey == run.Key && !run.MembersAtRestart.Contains(a.Id)).ToList();
            if (members.Count > 0 && members.All(a => a.IsFinal) && now - run.LastGrowth >= _options.WorkflowIdle)
                EndRun(run, WorkflowRunState.Done, "Ruhe", now, null);
        }
    }

    // ------------------------------------------------------------------ Version je Lauf

    /// <summary>Am Ende von <see cref="Apply"/>, <see cref="Poll"/> und <see cref="ProcessExited"/>: Die Version eines
    /// Laufs steigt, wenn sich Mitglieder oder deren Versionen geändert haben (Änderungen des Laufs selbst zählt
    /// <see cref="WorkflowRun.Touch"/>) – ein eigener Zähler, keine Summe (eine korrigierte Zuordnung ließe sie fallen).
    /// Dabei merkt sich der Lauf die Phasen seiner Agenten, die nicht aus dem Journal kamen (<c>workflowPhase</c> der
    /// <c>.meta.json</c>), für die Reihenfolge der Gates (<see cref="WorkflowRun.NotePhase"/>).</summary>
    private void SyncRunVersions()
    {
        foreach (var run in _workflows)
        {
            var members = _agents.Where(a => a.WorkflowKey == run.Key).ToList();
            foreach (var a in members) run.NotePhase(a.Phase);
            var stamp = members.Select(a => (a.Id, a.Version)).ToArray();
            if (stamp.SequenceEqual(run.MemberStamp)) continue;
            run.MemberStamp = stamp;
            run.Touch();
        }
    }

    /// <summary>Summe der Laufversionen und Zahl der Läufe; steigt bei jeder Änderung eines Laufs (für die Rückgabe von
    /// <see cref="Poll"/>, nicht für den Vertrag).</summary>
    private long RunStamp()
    {
        long stamp = _workflows.Count;
        foreach (var run in _workflows) stamp += run.Version;
        return stamp;
    }

    // ------------------------------------------------------------------ Ausgabe

    public WorkflowView? GetWorkflow(string runKey)
    {
        lock (_gate)
        {
            var run = _workflows.FirstOrDefault(w => w.Key == runKey);
            if (run is null) return null;
            var now = _clock();
            return new WorkflowView(SummarizeRun(run, now), RunMembers(run).Select(a => Summarize(a, now)).ToList());
        }
    }

    /// <summary>Agenten eines Laufs nach <c>Started</c> (bei gleicher Zeit in der Reihenfolge des Anlegens).</summary>
    private List<AgentModel> RunMembers(WorkflowRun run) =>
        _agents.Where(a => a.WorkflowKey == run.Key).OrderBy(a => a.Started).ToList();

    /// <summary>
    /// Lauf → Vertrag. Summen: solange die Workflow-Datei fehlt, <c>TotalTokens</c> = Σ
    /// <c>ContextTokens</c>, <c>TotalToolCalls</c> = Σ Werkzeugaufrufe der Agenten des Laufs, <c>DurationMs</c> =
    /// (Ende bzw. Uhr) − Start – gemessen stimmt das mit den Endzahlen überein; danach die Werte der Datei.
    /// </summary>
    private WorkflowSummary SummarizeRun(WorkflowRun run, DateTimeOffset now)
    {
        var members = RunMembers(run);
        var totals = run.Totals;
        var end = run.Finished ?? now;
        return new WorkflowSummary(
            Key: run.Key,
            Name: run.Name,
            RunId: run.RunId,
            TaskId: run.TaskId,
            State: run.State switch
            {
                WorkflowRunState.Running => "running",
                WorkflowRunState.Done => "done",
                WorkflowRunState.Error => "error",
                _ => "stopped",
            },
            AgentCount: members.Count,
            DoneCount: members.Count(a => a.State == AgentState.Done),
            Started: run.Started,
            Finished: run.Finished,
            DoneReason: run.DoneReason,
            Gates: BuildGates(run, members),
            TotalTokens: totals?.TotalTokens ?? members.Sum(a => a.ContextTokens),
            TotalToolCalls: totals?.TotalToolCalls ?? members.Sum(a => a.ToolCount),
            DurationMs: totals?.DurationMs ?? (long)Math.Max(0, (end - run.Started).TotalMilliseconds),
            SessionId: run.SessionId,
            CurrentSession: IsCurrentSession(run.SessionId),
            Version: run.Version);
    }

    /// <summary>
    /// Gates nach Index: zuerst die Phasen aus <c>meta.phases</c> bzw. der Workflow-Datei (0-basiert wie dort), dahinter
    /// fortlaufend je Phase ohne Eintrag dort ein eigenes Gate (Titel getrimmt, ohne Beschreibung) in der Reihenfolge
    /// ihres ersten Auftretens – Doku <i>workflows</i>, „Edit a saved script“: „A <c>phase()</c> title with no entry gets
    /// a progress group of its own.“; solche Gates gibt es nur, solange sie belegt sind.
    /// „Ohne Gate“ (Index -1) zuletzt, nur für Agenten ohne Phase (auch eine Zahl außerhalb von <c>meta.phases</c>) und
    /// nur, wenn belegt. Zustand: ohne Agenten "pending"; "done", wenn alle Agenten final sind und der Lauf zu Ende ist
    /// oder ein späteres Gate Agenten hat; sonst "running". <c>Done</c> zählt nur fertige Agenten (ein Fehler ist final,
    /// aber nicht fertig).
    /// </summary>
    private static List<GateSummary> BuildGates(WorkflowRun run, List<AgentModel> members)
    {
        var phases = run.Phases ?? [];
        var titles = phases.Select(p => (p.Title, p.Detail)).ToList();

        // Phasen ohne Eintrag: gemerkte Reihenfolge, Rückfall Reihenfolge der Agenten (Phase noch nicht gemerkt)
        var unknown = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in members)
            if (GateIndex(a, phases) < 0 && OwnPhaseTitle(a) is { } t) unknown.Add(t);
        var extra = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in run.PhaseOrder.Concat(members.Select(OwnPhaseTitle).OfType<string>()))
        {
            if (!unknown.Contains(t) || extra.ContainsKey(t)) continue;
            extra[t] = titles.Count;
            titles.Add((t, null));
        }

        var byGate = new List<AgentModel>[titles.Count];
        for (var i = 0; i < byGate.Length; i++) byGate[i] = [];
        var without = new List<AgentModel>();
        foreach (var a in members)
        {
            var index = GateIndex(a, phases);
            if (index < 0 && OwnPhaseTitle(a) is { } t && extra.TryGetValue(t, out var e)) index = e;
            if (index >= 0) byGate[index].Add(a);
            else without.Add(a);
        }

        var ended = !run.IsRunning;
        var gates = new GateSummary[titles.Count];
        var laterHasAgents = false;
        for (var i = titles.Count - 1; i >= 0; i--)
        {
            gates[i] = Gate(i, titles[i].Title, titles[i].Detail, byGate[i], ended || laterHasAgents);
            laterHasAgents |= byGate[i].Count > 0;
        }
        var list = new List<GateSummary>(gates);
        if (without.Count > 0) list.Add(Gate(-1, WithoutGateTitle, null, without, ended));
        return list;
    }

    /// <summary>Titel der Phase eines Agenten für ein eigenes Gate (getrimmt); null ohne Phase oder bei einer Zahl im
    /// Journal (die gilt nur als Index in <c>meta.phases</c>).</summary>
    private static string? OwnPhaseTitle(AgentModel a) =>
        a.PhaseIndex is null && a.Phase?.Trim() is { Length: > 0 } title ? title : null;

    private static GateSummary Gate(int index, string title, string? detail, List<AgentModel> agents, bool closed)
    {
        var state = agents.Count == 0 ? "pending" : closed && agents.All(a => a.IsFinal) ? "done" : "running";
        return new GateSummary(index, title, detail, state, agents.Count, agents.Count(a => a.State == AgentState.Done),
                               agents.Select(a => a.Id).ToArray());
    }

    /// <summary>Gate eines Agenten unter <c>meta.phases</c>: Zahl aus dem Journal → Index; sonst Titel seiner Phase
    /// (Journal, sonst <c>workflowPhase</c> der <c>.meta.json</c>) ordinal nach Trim; nicht gefunden oder ohne Phase → -1
    /// (dann ein eigenes Gate bzw. „Ohne Gate“, <see cref="BuildGates"/>).</summary>
    private static int GateIndex(AgentModel a, IReadOnlyList<WorkflowPhase> phases)
    {
        if (a.PhaseIndex is { } n) return n >= 0 && n < phases.Count ? n : -1;
        var title = a.Phase?.Trim();
        if (string.IsNullOrEmpty(title)) return -1;
        for (var i = 0; i < phases.Count; i++)
            if (string.Equals(phases[i].Title.Trim(), title, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Workflow-Pfad ohne bekannten Lauf (ein Subagent mit solchem Protokoll ist ein Workflow-Agent,
    /// <see cref="CreateAgent"/>): nur das Ende <c>…\subagents\workflows\wf_&lt;lauf&gt;\agent-&lt;id&gt;.jsonl</c>. Verankert, damit ein Ordner „workflows“ oder „wf_…“ weiter oben – etwa
    /// <c>CLAUDE_CONFIG_DIR=D:\workflows\claude</c> – keine Subagenten zu Workflow-Agenten macht;
    /// <c>\z</c> statt <c>$</c> wie in <see cref="WebMessageParser"/>.</summary>
    [GeneratedRegex(@"[\\/]subagents[\\/]workflows[\\/]wf_[^\\/]+[\\/]agent-[^\\/]+\.jsonl\z", RegexOptions.IgnoreCase)]
    private static partial Regex WorkflowPath();
}

/// <summary>Zustand eines Laufs (Vertrag <c>WorkflowSummary.State</c>).</summary>
internal enum WorkflowRunState { Running, Done, Error, Stopped }

/// <summary>Ein Workflow-Lauf im <see cref="AgentTracker"/>; nicht im Vertrag (Ausgabe über <c>WorkflowSummary</c>).
/// Alle Pfade haben die Pfadregel bestanden und sind normalisiert.</summary>
internal sealed class WorkflowRun(string key, string name, DateTimeOffset started)
{
    /// <summary>runKey; ändert sich nie.</summary>
    public string Key { get; } = key;
    public string Name { get; } = name;
    /// <summary>Start des Laufs; ein Neustart (<c>resumeFromRunId</c>) setzt ihn neu.</summary>
    public DateTimeOffset Started { get; set; } = started;
    public string? RunId { get; init; }
    /// <summary><c>taskId</c> des Aufrufs; ein Neustart bringt eine neue.</summary>
    public string? TaskId { get; set; }
    /// <summary><c>tool_use_id</c> des Workflow-Aufrufs (Rückfall für die Zuordnung der Meldung); ein Neustart bringt eine neue.</summary>
    public string? ToolUseId { get; set; }
    /// <summary>Sitzung des Laufs; ein Neustart bringt die Sitzung seines Aufrufs.</summary>
    public string? SessionId { get; set; }
    /// <summary>Ordner des Laufs ohne abschließenden Trenner (<c>…\subagents\workflows\wf_&lt;lauf&gt;</c>); ein Neustart mit
    /// anderem Ordner bringt ihn samt <see cref="Journal"/> und <see cref="StatusPath"/>.</summary>
    public string? TranscriptDir { get; set; }
    public string? ScriptPath { get; init; }
    /// <summary>Workflow-Datei <c>…\&lt;sitzung&gt;\workflows\wf_&lt;lauf&gt;.json</c>.</summary>
    public string? StatusPath { get; set; }
    public JsonlTailer? Journal { get; set; }

    /// <summary>Gates; null = noch kein lesbares <c>meta</c> und keine Workflow-Datei.</summary>
    public IReadOnlyList<WorkflowPhase>? Phases { get; set; }

    private readonly List<string> _phaseOrder = [];
    private readonly HashSet<string> _phaseSeen = new(StringComparer.Ordinal);
    /// <summary>Phasentitel der Agenten des Laufs (getrimmt) in der Reihenfolge ihres ersten Auftretens: aus dem Journal
    /// beim Lesen der Zeile, sonst beim Abgleich der Versionen. Ordnet die Gates der Phasen ohne Eintrag in
    /// <see cref="Phases"/>; nicht im Vertrag (ändert die Version nicht – die Gates ändern sich erst mit den Agenten).</summary>
    public IReadOnlyList<string> PhaseOrder => _phaseOrder;

    /// <summary>Merkt einen Phasentitel (getrimmt; leer und schon bekannte zählen nicht).</summary>
    public void NotePhase(string? title)
    {
        var trimmed = title?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && _phaseSeen.Add(trimmed)) _phaseOrder.Add(trimmed);
    }

    /// <summary>Länge und Schreibzeit der zuletzt gelesenen Skriptdatei ohne lesbares <c>meta</c>.</summary>
    public (long Length, DateTime Written)? ScriptStamp { get; set; }
    public WorkflowRunState State { get; set; } = WorkflowRunState.Running;
    public bool IsRunning => State == WorkflowRunState.Running;
    public DateTimeOffset? Finished { get; set; }
    public string? DoneReason { get; set; }
    /// <summary>Endzahlen aus der Workflow-Datei.</summary>
    public WorkflowTotals? Totals { get; set; }
    /// <summary>Die Workflow-Datei ist gelesen (oder zu groß): nicht mehr versuchen.</summary>
    public bool StatusRead { get; set; }
    /// <summary>Länge und Schreibzeit einer Workflow-Datei, die nicht (mehr) zählt – beim Neustart die des früheren
    /// Starts, während des Laufs ein Zwischenstand ohne beendenden <c>status</c>: Sie wird erst wieder gelesen, wenn
    /// Claude sie neu schreibt; null = keine solche Datei.</summary>
    public (long Length, DateTime Written)? StaleStatus { get; set; }
    /// <summary>Gestoppte und fehlerhafte Agenten beim letzten Neustart; ein neuer Agent mit gleichem Journal-<c>key</c>
    /// (sonst gleichem <c>label</c> und Gate) ersetzt einen von ihnen.</summary>
    public List<AgentModel> Replaceable { get; } = [];
    /// <summary>Kennungen der Mitglieder beim letzten Neustart; sie zählen nicht für „Ruhe“ (<c>CheckRunEnds</c>).</summary>
    public HashSet<string> MembersAtRestart { get; } = new(StringComparer.Ordinal);
    public DateTimeOffset LastScan { get; set; } = DateTimeOffset.MinValue;
    /// <summary>Letztes Wachstum in Journal oder Protokollen der Agenten (Rückfall „Ruhe“).</summary>
    public DateTimeOffset LastGrowth { get; set; } = started;
    /// <summary>Abgleich mit <c>background_tasks</c>: schon einmal mit <c>running</c> gelistet.</summary>
    public bool ListedRunning { get; set; }
    /// <summary>Seit wann der gelistete Lauf in <c>background_tasks</c> fehlt.</summary>
    public DateTimeOffset? MissingSince { get; set; }
    /// <summary>Mitglieder und ihre Versionen beim letzten Abgleich (<c>SyncRunVersions</c>).</summary>
    public (string Id, int Version)[] MemberStamp { get; set; } = [];
    /// <summary>Vertrag <c>WorkflowSummary.Version</c>: eigener Zähler je Lauf.</summary>
    public int Version { get; private set; }

    public void Touch() => Version++;

    /// <summary>Liegt ein (normalisierter) Agentenpfad in diesem Lauf? Sein Ordner ist <see cref="TranscriptDir"/> oder
    /// heißt wie die <see cref="RunId"/>.</summary>
    public bool Contains(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir)) return false;
        if (TranscriptDir is not null && string.Equals(dir, TranscriptDir, StringComparison.OrdinalIgnoreCase)) return true;
        return RunId is not null && string.Equals(Path.GetFileName(dir), RunId, StringComparison.OrdinalIgnoreCase);
    }
}
