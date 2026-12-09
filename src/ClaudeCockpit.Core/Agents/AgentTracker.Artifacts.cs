// AgentTracker.Artifacts.cs – Artefakte im AgentTracker: Aufrufe von Artifact, ArtifactData und den Claude-Docs-Werkzeugen aus
//                             dem Hook PostToolUse (Hauptsitzung, Agenten und Hintergrund-Sitzungen) und aus dem Nachlesen
// Stand: 2026-12-03
using System.Buffers;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Hooks;

namespace ClaudeCockpit.Core.Agents;

/// <summary>Ein Live-Bezug aus einem Hook für das Artefakt-Verzeichnis (<see cref="AgentTracker.TakeCatalogRefs"/>):
/// <paramref name="ProjectDir"/> = Claudes Projektordner seines Hooks (Name des Elternordners von <c>transcript_path</c>, nur
/// sichere Zeichen), null = unbekannt (dann gilt das Projekt der Hauptsitzung).</summary>
public sealed record LiveCatalogRef(ArtifactRef Ref, string? ProjectDir)
{
    /// <summary>
    /// Bezüge je Projekt für einen Commit: <see cref="ProjectDir"/>, sonst <paramref name="mainProject"/>;
    /// Projekte in der Reihenfolge ihres ersten Bezugs, ohne Rücksicht auf Groß-/Kleinschreibung zusammengefasst (wie
    /// <c>COLLATE NOCASE</c> im Verzeichnis; der Name ist der des ersten Bezugs), je Projekt in der Reihenfolge der Bezüge.
    /// Ohne beides warten die Bezüge in <c>Held</c> auf das Projekt der Hauptsitzung.
    /// </summary>
    public static (IReadOnlyList<(string Project, IReadOnlyList<ArtifactRef> Refs)> Batches, IReadOnlyList<LiveCatalogRef> Held)
        ByProject(IReadOnlyList<LiveCatalogRef> refs, string? mainProject)
    {
        ArgumentNullException.ThrowIfNull(refs);
        var order = new List<string>();
        var groups = new Dictionary<string, List<ArtifactRef>>(StringComparer.OrdinalIgnoreCase);
        var held = new List<LiveCatalogRef>();
        foreach (var r in refs)
        {
            if (r is null) continue;
            var project = r.ProjectDir ?? mainProject;
            if (string.IsNullOrEmpty(project))
            {
                held.Add(r);
                continue;
            }
            if (!groups.TryGetValue(project, out var list))
            {
                groups[project] = list = [];
                order.Add(project);
            }
            list.Add(r.Ref);
        }
        return ([.. order.Select(p => (p, (IReadOnlyList<ArtifactRef>)groups[p]))], held);
    }

    /// <summary>Claudes Projektordner aus <paramref name="transcriptPath"/> (Name des Elternordners); null, wenn er fehlt oder andere
    /// Zeichen als A–Z, a–z, 0–9, „-“ und „_“ trägt oder länger als 255 Zeichen ist (Kopf von AgentTracker.Artifacts.cs).</summary>
    internal static string? ProjectDirOf(string? transcriptPath)
    {
        if (string.IsNullOrEmpty(transcriptPath)) return null;
        string? name;
        try
        {
            name = Path.GetFileName(Path.GetDirectoryName(transcriptPath));
        }
        catch (ArgumentException)
        {
            return null;
        }
        if (string.IsNullOrEmpty(name) || name.Length > 255) return null;
        foreach (var c in name)
            if (c is not ((>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-' or '_')) return null;
        return name;
    }
}

public sealed partial class AgentTracker
{
    /// <summary>Höchstens so viele Live-Bezüge warten auf <see cref="TakeCatalogRefs"/> (die ältesten fallen weg).</summary>
    internal const int MaxCatalogRefs = 5_000;

    private readonly ArtifactTracker _artifacts = new();
    /// <summary>Agenten mit Artefakten und der Name, den die Schnappschüsse zuletzt von ihnen zeigten (<see cref="SyncArtifactAgents"/>).</summary>
    private readonly Dictionary<string, string?> _artifactAgents = new(StringComparer.Ordinal);
    /// <summary>Live-Bezüge aus Hooks für das Artefakt-Verzeichnis, älteste zuerst (<see cref="TakeCatalogRefs"/>).</summary>
    private readonly Queue<LiveCatalogRef> _catalogRefs = new();

    /// <summary>Alle Artefakte der Sitzung (neueste zuerst); <c>Version</c> = <see cref="ArtifactsVersion"/>.</summary>
    public ArtifactSnapshot Artifacts()
    {
        lock (_gate)
            return _artifacts.Snapshot(IsCurrentSession, id => FindAgent(id)?.Name, BackgroundArtifactName, _clock());
    }

    /// <summary>Stand der Artefakte; steigt nur bei einer Änderung, die <see cref="Artifacts"/> anders ausfallen ließe.</summary>
    public int ArtifactsVersion { get { lock (_gate) return _artifacts.Version; } }

    public bool MarkArtifactSeen(string key)
    {
        lock (_gate) return _artifacts.MarkSeen(key);
    }

    /// <summary>Seit dem letzten Abholen aus Hooks neu angelegte Artefakte;
    /// nur der Publisher des Hauptfensters holt sie ab.</summary>
    public IReadOnlyList<ArtifactCreatedNotice> TakeCreatedArtifacts()
    {
        lock (_gate) return _artifacts.TakeCreated();
    }

    /// <summary>Eintrag über Schlüssel, <c>artifact_id</c> oder Link (<see cref="ArtifactTracker.Lookup"/>); null, wenn unbekannt.</summary>
    public ArtifactLookup? LookupArtifact(string keyOrAlias)
    {
        lock (_gate) return _artifacts.Lookup(keyOrAlias);
    }

    public IReadOnlyList<LiveCatalogRef> TakeCatalogRefs()
    {
        lock (_gate)
        {
            if (_catalogRefs.Count == 0) return [];
            var taken = _catalogRefs.ToArray();
            _catalogRefs.Clear();
            return taken;
        }
    }

    /// <summary>Claudes Projektordner der Hauptsitzung: Name des Ordners von <see cref="MainTranscript"/>
    /// (<c>…\projects\‹projekt›\‹sitzung›.jsonl</c>); null, solange kein Hauptprotokoll bekannt ist.</summary>
    public string? MainProjectDir
    {
        get
        {
            lock (_gate)
            {
                if (_mainMonitor?.Path is not { } path) return null;
                var name = Path.GetFileName(Path.GetDirectoryName(path));
                return string.IsNullOrEmpty(name) ? null : name;
            }
        }
    }

    /// <summary>Aufrufe und Typen aus dem Nachlesen der Protokolle (Hintergrund-Thread); Aufrufe, die schon aus dem Hook kamen,
    /// zählen nicht noch einmal. Nachgelesenes geht nie in <see cref="TakeCatalogRefs"/>.</summary>
    public void ApplyArtifactBackfill(IReadOnlyList<BackfilledArtifactCall> calls, IReadOnlyList<ArtifactTypeInfo> types)
    {
        lock (_gate)
        {
            _artifacts.ApplyTypes(types);
            foreach (var c in calls)
            {
                var agentId = NormalizeAgentId(c.AgentId);
                if (_artifacts.Apply(c.Call, new ArtifactSource(c.At, c.SessionId, agentId, null, true))) RememberArtifactAgent(agentId);
            }
        }
    }

    /// <summary>whoName einer Hintergrund-Sitzung ist nur die Kurzkennung; „Hintergrund-Sitzung …“ setzt die Seite davor.</summary>
    private static string? BackgroundArtifactName(string? job) =>
        HookOrigin.IsValidJobId(job) ? job : null;

    /// <summary><c>PostToolUse</c> eines Artefakt-Werkzeugs (aus <see cref="Apply"/>, auch für Hintergrund-Sitzungen).</summary>
    private void OnArtifactCall(HookEvent e, DateTimeOffset now, bool background)
    {
        var toolName = e.ToolName;
        if (toolName is null) return;
        var types = ArtifactCalls.QuickstartTypes(toolName, e.ToolInput, e.ToolResponse);
        if (types.Count > 0) _artifacts.ApplyTypes(types);
        var response = e.ToolResponse;
        var text = response is { ValueKind: JsonValueKind.String } r ? r.GetString() : null;
        if (ArtifactCalls.Interpret(toolName, e.ToolUseId ?? "", e.ToolInput, response, text, isError: false) is not { } call) return;
        var agent = background ? null : FindAgent(e.AgentId);
        var source = new ArtifactSource(now,
            agent?.SessionId ?? e.SessionId,
            background ? null : agent?.Id ?? NormalizeAgentId(e.AgentId),
            background ? e.Origin.JobId ?? "" : null,
            Backfilled: false);
        RememberCatalogRef(call, source, e.Cwd, e.TranscriptPath);
        if (_artifacts.Apply(call, source)) RememberArtifactAgent(source.AgentId);
    }

    /// <summary><c>UserPromptSubmit</c> der eigenen Hauptsitzung (aus <c>ApplyToSessionState</c>, nur ohne <c>agent_id</c> und aus
    /// der aktuellen Hauptsitzung; Hintergrund-Sitzungen erreichen es nie): jeder Artefakt-Link im <c>prompt</c> ist ein Bezug
    /// „verlinkt“ (Regeln im Kopf).</summary>
    private void OnPromptLinks(HookEvent e, DateTimeOffset now)
    {
        var prompt = e.Prompt;
        if (string.IsNullOrEmpty(prompt) || !ArtifactPromptLinks.HasLinkCandidate(prompt)) return;
        if (prompt.TrimStart().StartsWith('/')) return;   // lokaler Befehl (wie _mainPromptWasCommand)
        var session = NullIfEmpty(e.SessionId) ?? _mainSessionId;
        foreach (var (text, link) in ArtifactPromptLinks.FromLine(PromptLine(prompt), isAgentTranscript: false))
        {
            var call = ArtifactPromptLinks.Call(link, ArtifactPromptLinks.RefId(session, text, link));
            var source = new ArtifactSource(now, session, null, null, Backfilled: false);
            RememberCatalogRef(call, source, e.Cwd, e.TranscriptPath);
            _artifacts.Apply(call, source);
        }
    }

    /// <summary><c>Stop</c> bzw. <c>SubagentStop</c> (aus <see cref="Apply"/>, nach <c>OnStop</c> bzw. <c>OnSubagentStop</c>; für
    /// Hintergrund-Sitzungen aus dem fremden Zweig mit <paramref name="background"/>): jeder Artefakt-Link in
    /// <c>last_assistant_message</c> ist ein Bezug „genannt“ mit der Kennung <see cref="ArtifactMentions.RefId"/> über Sitzung,
    /// Text und Link (Regeln im Kopf). Nur in den Tracker, nie in <see cref="TakeCatalogRefs"/>; keine Protokollzeile.</summary>
    private void OnAnswerLinks(HookEvent e, DateTimeOffset now, bool background)
    {
        var text = e.LastAssistantMessage;
        if (string.IsNullOrEmpty(text) || !ArtifactPromptLinks.HasLinkCandidate(text)) return;
        var agent = background ? null : FindAgent(e.AgentId);
        var session = agent?.SessionId ?? e.SessionId;
        var agentId = background ? null : agent?.Id ?? NormalizeAgentId(e.AgentId);
        var job = background ? e.Origin.JobId ?? "" : null;
        foreach (var mention in ArtifactMentions.Find(text))
        {
            var call = ArtifactMentions.Call(mention.Link, mention.Title, ArtifactMentions.RefId(session, text, mention.Link));
            if (_artifacts.Apply(call, new ArtifactSource(now, session, agentId, job, Backfilled: false))) RememberArtifactAgent(agentId);
        }
    }

    /// <summary>Ob das <c>SubagentStop</c> einer Hintergrund-Sitzung von einem echten Agenten kommt: mit <c>agent_type</c> und nicht in
    /// <c>skipAgentTypes</c> (ohne Typ ist es Claudes interner Hilfsagent; die Agenten einer Hintergrund-Sitzung kennt der Tracker
    /// nicht, wie bei <c>OnSubagentStop</c> zählt dann nur der Typ).</summary>
    private bool IsBackgroundAnswerAgent(HookEvent e) =>
        !string.IsNullOrEmpty(e.AgentType) && !_options.SkipAgentTypes.Contains(e.AgentType);

    /// <summary>Eine Nutzerzeile des Hauptprotokolls mit <paramref name="prompt"/> als Text (für die Regeln von
    /// <see cref="ArtifactPromptLinks.FromLine"/>); ohne Reflexion geschrieben.</summary>
    private static RawLine PromptLine(string prompt)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("type", "user");
            w.WriteStartObject("message");
            w.WriteString("role", "user");
            w.WriteString("content", prompt);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return new RawLine(0, 0, buffer.WrittenCount, Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    /// <summary>Merkt einen Bezug aus einem Hook für <see cref="TakeCatalogRefs"/> samt Projektordner aus
    /// <paramref name="transcriptPath"/>; die ältesten fallen über <see cref="MaxCatalogRefs"/> weg.</summary>
    private void RememberCatalogRef(ArtifactCall call, ArtifactSource source, string? cwd, string? transcriptPath)
    {
        var reference = new ArtifactRef(call, source.At, NullIfEmpty(source.SessionId), source.AgentId, NullIfEmpty(cwd));
        _catalogRefs.Enqueue(new LiveCatalogRef(reference, LiveCatalogRef.ProjectDirOf(transcriptPath)));
        if (_catalogRefs.Count > MaxCatalogRefs) _catalogRefs.Dequeue();
    }

    private void RememberArtifactAgent(string? agentId)
    {
        if (agentId is not null) _artifactAgents[agentId] = FindAgent(agentId)?.Name;
    }

    /// <summary>Am Ende von <see cref="Apply"/> und <see cref="Poll"/>: Hat ein Agent mit Artefakten einen neuen Namen (etwa aus der <c>.meta.json</c>), steigt die Version der Artefakte; true bei einer Änderung.</summary>
    private bool SyncArtifactAgents()
    {
        if (_artifactAgents.Count == 0) return false;
        List<(string Id, string? Name)>? updates = null;
        foreach (var (id, name) in _artifactAgents)
        {
            var now = FindAgent(id)?.Name;
            if (now != name) (updates ??= []).Add((id, now));
        }
        if (updates is null) return false;
        foreach (var (id, name) in updates) _artifactAgents[id] = name;
        _artifacts.Bump();
        return true;
    }
}
