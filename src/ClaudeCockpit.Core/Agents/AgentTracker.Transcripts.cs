// AgentTracker.Transcripts.cs – Nachlesen der Agentenprotokolle im AgentTracker
// Stand: 2026-11-10
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

/// <summary>Protokoll eines Agenten der Hauptsitzung: Kennung, Art, Typ, Name wie im
/// Tracker, <paramref name="WorkflowName"/> = Name des Laufs bei Workflow-Agenten (sonst null), Pfad nach der Pfadregel
/// (normalisiert).</summary>
public sealed record AgentTranscriptInfo(string Id, AgentKind Kind, string AgentType, string Name, string? WorkflowName, string TranscriptPath);

public sealed partial class AgentTracker
{
    /// <summary>Die Agenten der aktuellen Hauptsitzung (auch beendete), deren Protokollpfad bekannt ist, in der Reihenfolge
    /// ihres Anlegens; ohne bekannte Hauptsitzung alle. Für den Reiter „Nutzung“.</summary>
    public IReadOnlyList<AgentTranscriptInfo> AgentTranscripts()
    {
        lock (_gate)
        {
            var list = new List<AgentTranscriptInfo>();
            foreach (var a in _agents)
            {
                if (a.TranscriptPath is not { } path || !IsCurrentSession(a.SessionId)) continue;
                var workflow = a.WorkflowKey is { } key ? _workflows.FirstOrDefault(w => w.Key == key)?.Name : null;
                list.Add(new AgentTranscriptInfo(a.Id, a.Kind, a.AgentType, a.Name, workflow, path));
            }
            return list;
        }
    }

    /// <summary>Liest die neuen vollständigen Zeilen. Ohne FlushPending: Claude schreibt ganze Zeilen, eine halbe wird
    /// beim nächsten Lesen vollständig – auch nach einem Restart, der an derselben Stelle weiterliest. Die erste
    /// gelesene Zeile setzt <see cref="AgentModel.HasTranscript"/>. true, wenn sich der Agent änderte.</summary>
    private bool ReadTranscript(AgentModel model, DateTimeOffset now)
    {
        if (!_tailers.TryGetValue(model.Id, out var tailer)) return false;
        var before = model.Version;
        var lines = tailer.ReadNewLines(now);
        foreach (var raw in lines) ApplyLine(model, raw, now);
        if (lines.Count > 0)
        {
            model.HasTranscript = true;   // auch Zeilen ohne message zählen
            // Wachstum des Laufs für den Rückfall „Ruhe“
            if (model.WorkflowKey is { } key && _workflows.FirstOrDefault(w => w.Key == key) is { } run) run.LastGrowth = now;
        }
        return model.Version != before;
    }

    private void ApplyLine(AgentModel model, string raw, DateTimeOffset now)
    {
        // Belege und Auftrag aus <teammate-message> – vor dem Zerlegen, denn
        // TranscriptLine verwirft Zeilen ohne message (queued_command)
        ApplyEvidence(model, raw);
        var line = TranscriptLine.Parse(raw);
        if (line is null) return;
        var hadBriefing = model.Briefing is not null;
        model.Apply(line, now);
        RecordAgentReads(model, now);   // Read mit Ergebnis ohne Fehler → Workfiles
        if (!hadBriefing && model.Briefing is not null && model.Kind == AgentKind.Subagent && !model.Background) MatchSpawn(model);
        EndWaitOnToolResult(model, line);   // tool_result zum Aufruf der offenen Freigabe
    }

    /// <summary>Ordnet Name/Beschreibung aus dem Agent-Aufruf über den Anfang des Auftrags zu – nur für
    /// Vordergrund-Agenten, deren Aufruf nicht schon über <c>toolUseId</c> der <c>.meta.json</c> bekannt ist; Hintergrund-Agenten und Teammates ordnet der Aufruf selbst zu.</summary>
    private void MatchSpawn(AgentModel model)
    {
        if (!string.IsNullOrEmpty(model.ToolUseId)) return;
        var key = TextUtil.Flatten(model.Briefing);
        if (key.Length == 0) return;
        if (key.Length > 120) key = key[..120];
        var spawn = _spawns.FirstOrDefault(s => !s.Claimed && s.Kind == AgentKind.Subagent && s.Prompt.StartsWith(key, StringComparison.Ordinal));
        if (spawn is not null) ApplySpawn(model, spawn);
    }

    private static void ApplySpawn(AgentModel model, PendingSpawn spawn, bool exact = false)
    {
        spawn.Claimed = true;
        if (spawn.CallerId != model.Id)
        {
            if (exact) model.CallerId = spawn.CallerId;
            else model.CallerId ??= spawn.CallerId;
        }
        if (!model.NameFixed && SpawnName(spawn.Name, spawn.Description, model.AgentType) is { } name) model.Name = name;
        if (!string.IsNullOrWhiteSpace(spawn.Description)) model.Description = spawn.Description;
    }

    /// <summary>Sucht ein fehlendes Protokoll im Ordner des bekannten (geprüften) Pfads. Ohne Pfad – nie bekannt oder
    /// gesperrt – keine Suche; der Treffer geht vor dem Lesen durch die Pfadregel.</summary>
    private void TryRelocateTranscript(AgentModel model)
    {
        if (model.TranscriptPath is not { } current) return;
        if (File.Exists(current)) return;
        if (!IsSafeId(model.Id)) return;   // Kennung ins Suchmuster nur mit sicheren Zeichen
        var dir = Path.GetDirectoryName(current);
        if (dir is null || !Directory.Exists(dir)) return;
        try
        {
            var hit = CheckedPath(Directory.EnumerateFiles(dir, $"*{model.Id}*.jsonl").FirstOrDefault(), $"Agent {model.Id}");
            if (hit is null || string.Equals(hit, current, StringComparison.OrdinalIgnoreCase)) return;
            _byPath.Remove(current);
            _tailers.Remove(model.Id, out var old);
            old?.Dispose();
            model.TranscriptPath = hit;
            _byPath[hit] = model;
            _tailers[model.Id] = new JsonlTailer(hit);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (ArgumentException) { }   // Sonderzeichen im Suchmuster
    }

    // ------------------------------------------------------------------ Protokoll folgt der Sitzung

    /// <summary>
    /// Aus <see cref="Apply"/> vor dem Verteiler, für jedes Ereignis eines bekannten Subagenten oder Teammates (nicht für
    /// Workflow-Agenten: eigener Ordner je Lauf, <see cref="LinkWorkflowTranscript"/>). Läuft ein Agent über
    /// <c>/clear</c> hinaus, schreibt Claude seine weiteren Zeilen in den <c>subagents</c>-Ordner der neuen Sitzung, unter
    /// demselben Dateinamen. Neuer Ort ist
    /// <c>agent_transcript_path</c> (nennt Claude im <c>SubagentStop</c>; die Datei darf noch fehlen, die letzten Zeilen
    /// kommen erst nach dem Hook), sonst derselbe Dateiname im <c>subagents</c>-Ordner der Sitzung des Ereignisses –
    /// abgeleitet nur, wenn die Datei schon da ist. Beide nach der Pfadregel (<see cref="CheckedPath"/>). Kein Wechsel auf
    /// einen Pfad, den schon ein Agent hat oder hatte – auch dieser nicht: Ein verspätetes Ereignis der alten Sitzung holte
    /// ihn sonst zurück, und die alte Datei würde von vorn gelesen –, und keiner in einen Workflow-Ordner. Beim Wechsel
    /// zuerst die alte Datei zu Ende lesen, dann den Tailer auf die neue setzen, von vorn (gemessen setzt sie die alte ohne
    /// Überschneidung fort: keine gemeinsame <c>uuid</c>, die erste neue Zeile hängt an der letzten alten); der alte Pfad
    /// bleibt in <c>_byPath</c>. Ein finaler Agent liest die neue Datei noch <see cref="FinalReadGrace"/> ab jetzt (spätes
    /// <c>SubagentStop</c>). <see cref="AgentModel.SessionId"/> bleibt (Gruppe „Frühere Sitzung“), die <c>.meta.json</c>
    /// am neuen Ort beginnt <see cref="SyncMetaPath"/> von vorn. Ins Protokoll nur die Kennung.
    /// </summary>
    private void FollowSessionTranscript(HookEvent e, DateTimeOffset now)
    {
        if (FindAgent(e.AgentId) is not { Kind: not AgentKind.WorkflowAgent } model || model.TranscriptPath is not { } current) return;
        var owner = $"Agent {model.Id}";
        string? next;
        if (!string.IsNullOrEmpty(e.AgentTranscriptPath))
        {
            next = CheckedPath(e.AgentTranscriptPath, owner);
        }
        else
        {
            if (SubagentDir(e.TranscriptPath, e.SessionId) is not { } dir) return;
            next = CheckedPath(Path.Combine(dir, Path.GetFileName(current)), owner);
            // ohne Dateizugriff, solange der Agent in seiner Sitzung bleibt (der Regelfall)
            if (next is null || string.Equals(next, current, StringComparison.OrdinalIgnoreCase) || !File.Exists(next)) return;
        }
        if (next is null || string.Equals(next, current, StringComparison.OrdinalIgnoreCase)) return;
        if (_byPath.ContainsKey(next) || FindWorkflowForPath(next) is not null || WorkflowPath().IsMatch(next)) return;

        ReadTranscript(model, now);   // Rest der alten Datei
        if (_tailers.Remove(model.Id, out var old)) old.Dispose();
        model.TranscriptPath = next;
        _byPath[next] = model;
        _tailers[model.Id] = new JsonlTailer(next);
        if (model.IsFinal && (model.FinalReadUntil is not { } until || until < now + FinalReadGrace))
            model.FinalReadUntil = now + FinalReadGrace;
        _log($"Protokoll folgt der Sitzung: Agent {model.Id}");
    }

    // ------------------------------------------------------------------ .meta.json

    /// <summary>Größere <c>.meta.json</c> liest der Tracker nicht (gemessen wenige hundert Byte).</summary>
    private const int MaxMetaBytes = 64 * 1024;

    /// <summary>
    /// Aus <see cref="Poll"/>: die <c>.meta.json</c> neben dem Protokoll versuchen, bis sie einmal gelesen ist – längstens
    /// <see cref="TrackerOptions.TranscriptSearch"/> ab der Zuordnung des Pfads, nicht ab dem Start des Agenten (setzt
    /// die Suche oder der Workflow-Teil den Pfad später, beginnt die Frist dann). Für jeden Agenten
    /// mit geprüftem Pfad, auch Workflow-Agenten; unabhängig davon, ob das Protokoll schon da ist. true, wenn sich der
    /// Agent änderte.
    /// </summary>
    private bool PollMeta(AgentModel model, DateTimeOffset now)
    {
        SyncMetaPath(model, now);
        if (model.MetaRead || model.TranscriptPath is null || now - model.MetaSince >= _options.TranscriptSearch) return false;
        return ReadMeta(model);
    }

    /// <summary>Ein neuer Protokollpfad beginnt das Lesen der <c>.meta.json</c> von vorn (Frist ab jetzt).</summary>
    private static void SyncMetaPath(AgentModel model, DateTimeOffset now)
    {
        if (string.Equals(model.MetaForPath, model.TranscriptPath, StringComparison.OrdinalIgnoreCase)) return;
        model.MetaForPath = model.TranscriptPath;
        model.MetaSince = now;
        model.MetaRead = false;
    }

    /// <summary>Beim <c>SubagentStop</c> die <c>.meta.json</c> noch einmal lesen, auch wenn sie schon gelesen ist:
    /// Worktree-Felder können erst am Ende dastehen.</summary>
    private void RereadMeta(AgentModel model, DateTimeOffset now)
    {
        SyncMetaPath(model, now);
        ReadMeta(model);
    }

    /// <summary>
    /// Liest die <c>.meta.json</c> zum geprüften Protokollpfad (<see cref="AgentMeta.MetaPathFor"/>, auch sie nach der
    /// Pfadregel, Besitzer „Agent &lt;id&gt;“) und wendet sie an. Fehlt sie, ist sie halb geschrieben oder gerade nicht
    /// lesbar, bleibt sie offen (nächster Versuch); gelesen, zu groß oder gesperrt → <see cref="AgentModel.MetaRead"/>.
    /// true, wenn sich der Agent änderte.
    /// </summary>
    private bool ReadMeta(AgentModel model)
    {
        if (model.TranscriptPath is not { } transcript) return false;
        if (CheckedPath(AgentMeta.MetaPathFor(transcript), $"Agent {model.Id}") is not { } path)
        {
            model.MetaRead = true;
            return false;
        }
        var text = ReadSmallText(path, MaxMetaBytes, out var tooLarge);
        if (tooLarge) model.MetaRead = true;
        if (text is null || AgentMeta.Parse(text) is not { } meta) return false;
        model.MetaRead = true;
        var before = model.Version;
        ApplyMeta(model, meta);
        return model.Version != before;
    }

    private static string? ReadSmallText(string path, int maxBytes, out bool tooLarge)
    {
        tooLarge = false;
        if (!File.Exists(path)) return null;   // der übliche Fall bis zum Anlegen: ohne Ausnahme
        var (result, text) = SmallTextFile.Read(path, maxBytes);
        tooLarge = result == SmallTextResult.TooLarge;
        return result == SmallTextResult.Ok ? text : null;
    }

    /// <summary>
    /// Wirkung der <c>.meta.json</c>. Werte aus dem Agent-Aufruf
    /// (<c>tool_response</c>) haben Vorrang, die Meta füllt Lücken: <c>taskKind</c> <c>in_process_teammate</c> → Teammate
    /// (Hintergrund); <c>name</c> nur, solange der Name noch der Typ ist (Teammate unverändert, sonst nach
    /// <see cref="SpawnName"/>); <c>color</c>, <c>teamName</c> nur, wenn leer; <c>worktreeBranch</c>/<c>worktreePath</c>;
    /// <c>model</c> als Rückfall (<see cref="AgentModel.MetaModel"/>); <c>workflowPhase</c> als Phase, wenn das Journal
    /// keine nennt. <c>toolUseId</c>: <see cref="AgentModel.ToolUseId"/>,
    /// wenn leer, und bei Vordergrund-Agenten Name, Beschreibung und Aufrufer aus dem gemerkten Aufruf
    /// mit genau dieser <c>tool_use_id</c> – ersetzt den Abgleich über den Auftrag.
    /// </summary>
    private void ApplyMeta(AgentModel model, AgentMeta meta)
    {
        model.Meta = meta;
        if (meta.TaskKind == "in_process_teammate" && model.Kind == AgentKind.Subagent)
        {
            model.Kind = AgentKind.Teammate;
            model.Background = true;   // Vertrag: Hintergrund-Agent oder Teammate
        }
        if (!model.NameFixed && meta.Name is { } name && model.Name == model.AgentType)
            model.Name = model.Kind == AgentKind.Teammate ? name : SpawnName(name, null, model.AgentType) ?? name;
        model.Color ??= meta.Color;
        model.TeamName ??= meta.TeamName;
        if (meta.WorktreeBranch is { } branch) model.WorktreeBranch = branch;
        if (meta.WorktreePath is { } worktree) model.WorktreePath = worktree;
        if (meta.Model is { } metaModel) model.MetaModel = metaModel;
        if (meta.WorkflowPhase is { } phase && !model.PhaseFromJournal) model.Phase = phase;
        if (meta.ToolUseId is not { } toolUseId) return;
        if (string.IsNullOrEmpty(model.ToolUseId)) model.ToolUseId = toolUseId;
        // Die tool_use_id ist eindeutig: auch ein Aufruf, den der Abgleich über den Auftrag schon (womöglich einem
        // anderen Agenten mit gleichem Anfang) zugeschlagen hat, gehört diesem Agenten.
        if (model.Kind == AgentKind.Subagent && !model.Background &&
            _spawns.LastOrDefault(s => s.Kind == AgentKind.Subagent && s.ToolUseId == toolUseId) is { } spawn)
            ApplySpawn(model, spawn, exact: true);   // Aufrufer dieses Aufrufs ersetzt einen geratenen
    }

    // ------------------------------------------------------------------ Pfadregel

    /// <summary>Besitzer, deren gesperrter Pfad schon im Protokoll steht (einmal je Besitzer).</summary>
    private readonly HashSet<string> _blockedPathOwners = new(StringComparer.Ordinal);

    private string? CheckedPath(string? path, string owner)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (UrlPolicy.CheckLocalPath(path) is { } ok) return ok;
        if (_blockedPathOwners.Add(owner)) _log($"Pfad gesperrt: {owner}");
        return null;
    }
}
