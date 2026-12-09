// ArchiveCatalog.cs – Katalog einer Sitzung aus den Rohkopien: Hauptsitzung und Agenten, Familie, Kopf
// Zweck: Liest eine Sitzung (<projekt>\<sitzung>.jsonl, frühere Fassungen daneben, <sitzung>\subagents\**) über eine
//        IArchiveSource und liefert je Protokoll einen CatalogAgent – die Hauptsitzung erscheint wie ein Agent –
//        samt Familie, Zustand am Ende und Kopf der Sitzung (Titel, Arbeitsordner, Branch, Zeitraum). Rein lesend,
//        wirft nie bei kaputten, leeren oder fehlenden Dateien.
// Stand: 2026-11-19
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Rolle eines Protokolls in seiner Sitzung.</summary>
public enum AgentRole { Main, Subagent, Teammate, WorkflowAgent }

/// <summary>Zustand am Ende.</summary>
public enum ArchiveAgentState { Done, Error, Stopped, Unknown }

/// <summary>Ein Protokoll im Katalog (Hauptsitzung oder Agent, auch eine frühere Fassung).</summary>
/// <param name="Key"><c>&lt;sitzung&gt;/main</c> bzw. <c>&lt;sitzung&gt;/&lt;agentId&gt;</c>; frühere Fassung mit
/// <c>#&lt;zeitstempel&gt;</c>.</param>
/// <param name="CallerKey">Key des Aufrufers im Katalog; null = Hauptsitzung selbst oder unbekannt.</param>
/// <param name="CallerHint">Kennung des unbekannten Aufrufs (toolUseId), sonst null.</param>
/// <param name="ToolUseId">id des Aufrufs, der den Agenten startete (Subagent: .meta.json; Teammate: der Aufruf mit
/// seinem name).</param>
/// <param name="RunId">Lauf <c>wf_&lt;id&gt;</c> (Ordner des Protokolls).</param>
/// <param name="WorkflowName">Name des Workflows dieses Laufs.</param>
/// <param name="FileRel">Pfad des Protokolls in der Quelle.</param>
public sealed record CatalogAgent(
    string Key, string SessionId, AgentRole Role, string Name, string? AgentType, string? Description, string? CallerKey,
    string? CallerHint, string? ToolUseId, string? TeamName, string? RunId, string? WorkflowName, string? Phase,
    string? Model, DateTimeOffset? Started, DateTimeOffset? Ended, ArchiveAgentState State, string FileRel,
    bool OlderVersion);

/// <summary>Eine Sitzung im Katalog; <see cref="Agents"/> beginnt mit der Hauptsitzung (wenn vorhanden), dann ihre
/// früheren Fassungen, dann die Agenten nach Beginn.</summary>
/// <param name="ProjectDir">Claudes Projektordner (erstes Glied von <c>FileRel</c>).</param>
public sealed record CatalogSession(
    string SessionId, string ProjectDir, string? Cwd, DateTimeOffset? Started, DateTimeOffset? LastLine, string? Title,
    string? GitBranch, IReadOnlyList<CatalogAgent> Agents);

public static class ArchiveCatalog
{
    /// <summary>Name der Hauptsitzung (wie im Agentenfenster).</summary>
    public const string MainName = "Hauptsitzung";

    /// <summary>Kennung der Hauptsitzung im Key.</summary>
    public const string MainId = "main";

    /// <summary>Höchstens so groß wird eine <c>.meta.json</c> gelesen (wie der Tracker).</summary>
    internal const int MaxMetaBytes = 64 * 1024;

    /// <summary>Höchstens so groß wird <c>wf_&lt;lauf&gt;.json</c> gelesen (wie der Tracker).</summary>
    internal const int MaxStatusBytes = 4 * 1024 * 1024;

    private const string AgentPrefix = "agent-";
    private const string JsonlExtension = ".jsonl";
    private const string FallbackName = "Agent";
    private const string TeammateKind = "in_process_teammate";
    private const string SyntheticModel = "<synthetic>";
    private const int TailLines = 32;
    private const int MaxTitleChars = 200;

    /// <summary>Katalog der Sitzung zu <paramref name="mainRel"/> (<c>&lt;projekt&gt;\&lt;sitzung&gt;.jsonl</c>). Die
    /// Hauptdatei darf fehlen (dann ohne Hauptsitzung). Wirft nie wegen des Inhalts oder fehlender Dateien; nach einem Abbruch
    /// über <paramref name="ct"/> <see cref="OperationCanceledException"/>.</summary>
    public static CatalogSession ReadSession(IArchiveSource src, string mainRel, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(mainRel);
        var (projectDir, sessionId) = SplitMain(mainRel.Replace('/', '\\'));
        var stem = projectDir.Length == 0 ? sessionId : $@"{projectDir}\{sessionId}";

        var entries = new List<Entry>();
        foreach (var rel in SafeFiles(src, stem))
            if (Classify(rel, stem) is { } entry) entries.Add(entry);
        var journals = new Dictionary<string, Journal>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
        {
            ct.ThrowIfCancellationRequested();
            e.Facts = Scan(src, e.Rel, !e.IsMain, ct);
            if (!e.IsMain) e.Meta = ReadMeta(src, e.MetaRel);
            if (e.RunDir is { } runDir && !journals.ContainsKey(runDir)) journals[runDir] = ReadJournal(src, $@"{runDir}\journal.jsonl");
        }
        // Aktuelle Dateien vor früheren Fassungen; darin die Hauptsitzung zuerst.
        var ordered = entries.OrderBy(e => e.Stamp is not null).ThenBy(e => !e.IsMain).ThenBy(e => e.Rel, StringComparer.OrdinalIgnoreCase).ToList();
        // Je Aufruf-id alle Dateien: Das Protokoll eines Kindes kann den eigenen Aufruf als Kopie des Verlaufs enthalten; gesucht wird die erste Datei, die nicht das Kind selbst ist.
        var calls = new Dictionary<string, List<(Entry File, AgentCallFact Call)>>(StringComparer.Ordinal);
        var outcomes = new Dictionary<string, ArchiveAgentState>(StringComparer.Ordinal);
        var notifications = new Dictionary<string, ArchiveAgentState>(StringComparer.Ordinal);
        var runs = new Dictionary<string, (Entry File, string? Name)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in ordered)
        {
            foreach (var c in e.Facts.Calls)
            {
                if (!calls.TryGetValue(c.Id, out var list)) calls[c.Id] = list = [];
                list.Add((e, c));
            }
            foreach (var (id, state) in e.Facts.Outcomes) outcomes.TryAdd(id, state);
            foreach (var (id, state) in e.Facts.Notifications) notifications.TryAdd(id, state);
            foreach (var (run, name) in e.Facts.Runs) runs.TryAdd(run, (e, name));
        }
        var main = ordered.FirstOrDefault(e => e.IsMain && e.Stamp is null);
        var mainKey = main is null ? null : Key(sessionId, MainId, null);
        var statuses = new Dictionary<string, (string? Status, string? Name)>(StringComparer.OrdinalIgnoreCase);

        var agents = new List<CatalogAgent>();
        foreach (var e in ordered)
        {
            var key = Key(sessionId, e.Id, e.Stamp);
            if (e.IsMain)
            {
                agents.Add(new CatalogAgent(key, sessionId, AgentRole.Main, MainName, null, null, null, null, null, null,
                    null, null, null, e.Facts.Model, e.Facts.First, e.Facts.Last, e.Facts.EndState, e.Rel, e.Stamp is not null));
                continue;
            }
            var meta = e.Meta;
            var journal = e.RunDir is { } dir ? journals[dir] : null;
            var started = journal is not null && journal.Started.TryGetValue(e.Id, out var s) ? s : null;
            (Entry File, AgentCallFact Call)? byId = null;
            if (meta?.ToolUseId is { } tuid && calls.TryGetValue(tuid, out var found))
                foreach (var hit in found)
                    if (hit.File != e && (byId is null || (byId.Value.File.Meta?.IsFork == true && hit.File.Meta?.IsFork != true)))
                        byId = hit;
            // parentAgentId nennt den Aufrufer direkt.
            var parent = meta?.ParentAgentId is { } pid
                ? ordered.FirstOrDefault(o => o != e && !o.IsMain && string.Equals(o.Id, pid, StringComparison.Ordinal))
                : null;
            var role = meta?.TaskKind == TeammateKind ? AgentRole.Teammate
                : e.RunId is null ? AgentRole.Subagent
                : started is null && byId is not null ? AgentRole.Subagent
                : AgentRole.WorkflowAgent;

            string? callerKey = null, callerHint = null, toolUseId = meta?.ToolUseId, workflowName = null, phase = null;
            AgentCallFact? call = byId?.Call;
            string name;
            switch (role)
            {
                case AgentRole.Teammate:
                    var teammateName = meta?.Name ?? meta?.AgentType;
                    var named = teammateName is null ? null : FindNamedCall(ordered, teammateName, e, e.Facts.First);
                    call = named?.Call;
                    toolUseId = named?.Call.Id;
                    callerKey = named is { } n ? Key(sessionId, n.File) : mainKey;
                    name = teammateName ?? call?.Name ?? FallbackName;
                    break;
                case AgentRole.WorkflowAgent:
                    var runCaller = runs.TryGetValue(e.RunId!, out var r) ? r : ((Entry File, string? Name)?)null;
                    callerKey = runCaller is { } rc && rc.File != e ? Key(sessionId, rc.File) : mainKey;
                    name = started?.Label ?? meta?.Description ?? meta?.AgentType ?? FallbackName;
                    break;
                default:
                    if (parent is not null) callerKey = Key(sessionId, parent);
                    else if (byId is { } b) callerKey = Key(sessionId, b.File);
                    else callerHint = meta?.ToolUseId;
                    name = AgentTracker.SpawnName(call?.Name ?? meta?.Name, call?.Description ?? meta?.Description,
                        call?.Type ?? meta?.AgentType) ?? FallbackName;
                    break;
            }
            if (e.RunId is { } runId)
            {
                if (!statuses.TryGetValue(runId, out var status))
                    statuses[runId] = status = ReadStatus(src, $@"{stem}\workflows\{runId}.json");
                workflowName = status.Name ?? (runs.TryGetValue(runId, out var rn) ? rn.Name : null);
                phase = started?.Phase ?? meta?.WorkflowPhase;
            }
            var state = EndState(e, toolUseId, notifications, outcomes, journal, e.RunId is { } id2 ? statuses[id2].Status : null);
            agents.Add(new CatalogAgent(key, sessionId, role, name, call?.Type ?? meta?.AgentType,
                call?.Description ?? meta?.Description, callerKey, callerHint, toolUseId, meta?.TeamName, e.RunId,
                workflowName, phase, e.Facts.Model ?? meta?.Model, e.Facts.First, e.Facts.Last, state, e.Rel,
                e.Stamp is not null));
        }

        var sorted = agents
            .OrderBy(a => a.Role != AgentRole.Main)
            .ThenBy(a => a.Role == AgentRole.Main ? DateTimeOffset.MinValue : a.Started ?? DateTimeOffset.MaxValue)
            .ThenBy(a => a.OlderVersion)
            .ThenBy(a => a.Key, StringComparer.Ordinal)
            .ToList();
        var mainFacts = main?.Facts;
        var title = mainFacts?.CustomTitle ?? mainFacts?.AiTitle ?? PromptTitle(mainFacts?.FirstPrompt);
        DateTimeOffset? lastLine = agents.Count == 0 ? null : agents.Max(a => a.Ended);
        DateTimeOffset? firstLine = mainFacts?.First ?? (agents.Count == 0 ? null : agents.Min(a => a.Started));
        return new CatalogSession(sessionId, projectDir, mainFacts?.Cwd ?? entries.Select(e => e.Facts.Cwd).FirstOrDefault(c => c is not null),
            firstLine, lastLine, title, mainFacts?.GitBranch, sorted);
    }

    /// <summary>id des Aufrufs → Key des gestarteten Agenten (für <see cref="ArchiveStrand.Build"/>); die jetzige
    /// Fassung geht einer früheren vor.</summary>
    public static IReadOnlyDictionary<string, string> ToolUseToChild(CatalogSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in session.Agents.OrderBy(a => a.OlderVersion))
            if (a.Role != AgentRole.Main && a.ToolUseId is { } id) map.TryAdd(id, a.Key);
        return map;
    }

    /// <summary>Pfad der Familie von der obersten bekannten Wurzel bis zum Agenten selbst (letztes Glied); bricht an
    /// einem Zyklus oder einem unbekannten Aufrufer ab; leer, wenn der Key fehlt.</summary>
    public static IReadOnlyList<CatalogAgent> PathTo(CatalogSession session, string key)
    {
        ArgumentNullException.ThrowIfNull(session);
        var byKey = new Dictionary<string, CatalogAgent>(StringComparer.Ordinal);
        foreach (var a in session.Agents) byKey.TryAdd(a.Key, a);
        var path = new List<CatalogAgent>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var k = key; k is not null && seen.Add(k) && byKey.TryGetValue(k, out var agent); k = agent.CallerKey)
            path.Add(agent);
        path.Reverse();
        return path;
    }

    /// <summary>Agenten, deren Aufrufer <paramref name="key"/> ist, in der Reihenfolge des Katalogs.</summary>
    public static IReadOnlyList<CatalogAgent> Children(CatalogSession session, string key)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.Agents.Where(a => a.CallerKey == key && a.Key != key).ToList();
    }

    // --- Dateien einordnen ---

    private static (string ProjectDir, string SessionId) SplitMain(string rel)
    {
        var cut = rel.LastIndexOf('\\');
        var projectDir = cut < 0 ? string.Empty : rel[..cut];
        var name = rel[(cut + 1)..];
        if (name.EndsWith(JsonlExtension, StringComparison.OrdinalIgnoreCase)) name = name[..^JsonlExtension.Length];
        var marker = name.IndexOf(ArchiveSync.VersionMarker, StringComparison.OrdinalIgnoreCase);
        return (projectDir, marker >= 0 ? name[..marker] : name);
    }

    /// <summary>Hauptprotokoll bzw. seine Fassung oder ein <c>agent-*.jsonl</c> unter <c>subagents\</c>; sonst null.</summary>
    private static Entry? Classify(string rel, string stem)
    {
        if (rel.EndsWith(ArchiveSync.PartSuffix, StringComparison.OrdinalIgnoreCase)) return null;
        if (!rel.EndsWith(JsonlExtension, StringComparison.OrdinalIgnoreCase)) return null;
        if (!rel.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = rel[stem.Length..];
        if (rest.Equals(JsonlExtension, StringComparison.OrdinalIgnoreCase))
            return new Entry { Rel = rel, Id = MainId, IsMain = true };
        if (rest.StartsWith(ArchiveSync.VersionMarker, StringComparison.OrdinalIgnoreCase) && !rest.Contains('\\'))
            return new Entry { Rel = rel, Id = MainId, IsMain = true, Stamp = rest[ArchiveSync.VersionMarker.Length..^JsonlExtension.Length] };
        if (!rest.StartsWith(@"\subagents\", StringComparison.OrdinalIgnoreCase)) return null;

        var cut = rel.LastIndexOf('\\');
        var dir = rel[..cut];
        var name = rel[(cut + 1)..^JsonlExtension.Length];
        if (!name.StartsWith(AgentPrefix, StringComparison.OrdinalIgnoreCase) || name.Length == AgentPrefix.Length) return null;
        var id = name[AgentPrefix.Length..];
        string? stamp = null;
        var marker = id.IndexOf(ArchiveSync.VersionMarker, StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            stamp = id[(marker + ArchiveSync.VersionMarker.Length)..];
            id = id[..marker];
            if (id.Length == 0) return null;
        }
        // Laufordner …\subagents\workflows\wf_<lauf>
        var dirName = dir[(dir.LastIndexOf('\\') + 1)..];
        string? runId = null, runDir = null;
        if (dirName.StartsWith("wf_", StringComparison.OrdinalIgnoreCase)
            && dir.EndsWith($@"\subagents\workflows\{dirName}", StringComparison.OrdinalIgnoreCase))
        {
            runId = dirName;
            runDir = dir;
        }
        return new Entry { Rel = rel, Id = id, Stamp = stamp, RunId = runId, RunDir = runDir, MetaRel = $@"{dir}\{AgentPrefix}{id}.meta.json" };
    }

    private static IEnumerable<string> SafeFiles(IArchiveSource src, string stem)
    {
        try
        {
            return src.Files(stem).ToList();
        }
        catch (Exception e) when (IsReadError(e))
        {
            return [];
        }
    }

    private static string Key(string sessionId, string id, string? stamp) =>
        stamp is null ? $"{sessionId}/{id}" : $"{sessionId}/{id}#{stamp}";

    private static string Key(string sessionId, Entry e) => Key(sessionId, e.Id, e.Stamp);

    /// <summary>Agent-Aufruf mit <c>name</c> = <paramref name="name"/> in einer anderen Datei: der letzte mit Zeit ≤
    /// <paramref name="first"/>, bei gleicher Zeit die jetzige Datei zuerst; ohne passende Zeit der erste.</summary>
    private static (Entry File, AgentCallFact Call)? FindNamedCall(List<Entry> ordered, string name, Entry self, DateTimeOffset? first)
    {
        (Entry File, AgentCallFact Call)? any = null, best = null;
        foreach (var e in ordered)
        {
            if (e == self) continue;
            foreach (var c in e.Facts.Calls)
            {
                if (!string.Equals(c.Name, name, StringComparison.Ordinal)) continue;
                any ??= (e, c);
                if (first is { } f && c.Time is { } t && t <= f && (best is null || t > best.Value.Call.Time)) best = (e, c);
            }
        }
        return best ?? any;
    }

    private static ArchiveAgentState EndState(Entry e, string? toolUseId, Dictionary<string, ArchiveAgentState> notifications,
        Dictionary<string, ArchiveAgentState> outcomes, Journal? journal, string? runStatus)
    {
        if (toolUseId is not null)
        {
            if (notifications.TryGetValue(toolUseId, out var n)) return n;
            if (outcomes.TryGetValue(toolUseId, out var o)) return o;
        }
        if (journal is not null)
        {
            if (journal.Results.ContainsKey(e.Id)) return ArchiveAgentState.Done;
            switch (runStatus)
            {
                case "killed": return ArchiveAgentState.Stopped;
                case "failed" or "error": return ArchiveAgentState.Error;
            }
        }
        return e.Facts.EndState;
    }

    /// <summary>Titel aus der ersten Eingabe: ihre erste nicht leere Zeile, gekürzt auf <see cref="MaxTitleChars"/> Zeichen;
    /// sonst null. Auch für die Titel der Gespräche im Artefakt-Verzeichnis (Stufe C).</summary>
    internal static string? PromptTitle(string? prompt)
    {
        var line = TextUtil.FirstLine(prompt);
        return line.Length == 0 ? null : TextUtil.Clip(line, MaxTitleChars);
    }

    // --- Dateien lesen ---

    /// <summary>Liest eine Datei mit höchstens <paramref name="maxBytes"/> Bytes als UTF-8 (ersetzend); zu groß,
    /// fehlend oder nicht lesbar → null.</summary>
    internal static string? ReadSmall(IArchiveSource src, string rel, int maxBytes)
    {
        try
        {
            if (!src.Exists(rel)) return null;
            using var stream = src.Open(rel);
            var buffer = new byte[maxBytes + 1];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = stream.Read(buffer, total, buffer.Length - total)) > 0) total += read;
            return total > maxBytes ? null : new UTF8Encoding(false, false).GetString(buffer, 0, total);
        }
        catch (Exception e) when (IsReadError(e))
        {
            return null;
        }
    }

    internal static bool IsReadError(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException;

    private static AgentMeta? ReadMeta(IArchiveSource src, string? rel) =>
        rel is not null && ReadSmall(src, rel, MaxMetaBytes) is { } json ? AgentMeta.Parse(json) : null;

    /// <summary>Titel der Phasen aus <c>‹runId›.json</c> in Reihenfolge der Datei über den
    /// vorhandenen Leser <see cref="WorkflowFiles.ParseStatus"/>. Fehlt die Datei oder sind keine Phasen darin, null. Wirft nie.</summary>
    internal static IReadOnlyList<string?>? ReadPhases(IArchiveSource src, string rel) =>
        ReadSmall(src, rel, MaxStatusBytes) is { } json && WorkflowFiles.ParseStatus(json)?.Phases is { Count: > 0 } phases
            ? phases.Select(p => (string?)p.Title).ToList()
            : null;

    private static (string? Status, string? Name) ReadStatus(IArchiveSource src, string rel)
    {
        if (ReadSmall(src, rel, MaxStatusBytes) is not { } json) return (null, null);
        var status = WorkflowFiles.ParseStatus(json)?.Status;
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('﻿'));
            return (status, doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.TextOf("workflowName") : null);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return (status, null);
        }
    }

    /// <summary><c>journal.jsonl</c> eines Laufs: Einträge „started“ (label, phase) und „result“ (die Zeile und der
    /// ganze Text) je Agent (Kennung ohne „agent-“; das letzte result gilt). Kaputte Zeilen entfallen; wirft nie.</summary>
    internal static Journal ReadJournal(IArchiveSource src, string rel)
    {
        var journal = new Journal();
        try
        {
            if (!src.Exists(rel)) return journal;
            using var stream = src.Open(rel);
            foreach (var line in ArchiveLineReader.Read(stream))
            {
                if (WorkflowFiles.ParseJournalLine(line.Json) is not { AgentId: { } raw } entry) continue;
                var id = raw.StartsWith(AgentPrefix, StringComparison.Ordinal) ? raw[AgentPrefix.Length..] : raw;
                if (entry.Type == "started") journal.Started[id] = new JournalStarted(entry.Label, entry.Phase);
                else if (entry.Type == "result" && FullResult(line.Json) is { } text) journal.Results[id] = new JournalResult(line, text);
            }
        }
        catch (Exception e) when (IsReadError(e))
        {
            // was bis dahin gelesen wurde
        }
        return journal;
    }

    /// <summary><c>result</c> einer Journal-Zeile ungekürzt (Text bzw. JSON); fehlt oder JSON null → null.</summary>
    private static string? FullResult(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('﻿'));
            if (!doc.RootElement.TryGet("result", out var r) || r.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            return Json.Compact(r);
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Liest ein Protokoll einmal und sammelt, was der Katalog braucht (Regeln im Kopf). Wirft nie wegen des Inhalts oder fehlender Dateien; nur ein Abbruch
    /// wirft <see cref="OperationCanceledException"/>.</summary>
    private static FileFacts Scan(IArchiveSource src, string rel, bool isAgent, CancellationToken ct)
    {
        var facts = new FileFacts();
        var tail = new Queue<RawLine>(TailLines);
        DateTimeOffset? lastSeen = null;
        try
        {
            using var stream = src.Open(rel);
            foreach (var line in ArchiveLineReader.Read(stream))
            {
                ct.ThrowIfCancellationRequested();
                if (tail.Count == TailLines) tail.Dequeue();
                tail.Enqueue(line);
                var json = line.Json;
                var wanted = facts.First is null
                    || (facts.Cwd is null && json.Contains("\"cwd\"", StringComparison.Ordinal))
                    || (facts.Model is null && json.Contains("\"assistant\"", StringComparison.Ordinal))
                    || json.Contains("\"ai-title\"", StringComparison.Ordinal)
                    || json.Contains("\"custom-title\"", StringComparison.Ordinal)
                    || json.Contains("\"tool_use\"", StringComparison.Ordinal)
                    || (json.Contains("\"tool_result\"", StringComparison.Ordinal)
                        && (json.Contains("\"is_error\":true", StringComparison.Ordinal) || json.Contains("\"status\"", StringComparison.Ordinal)))
                    || json.Contains("task-notification", StringComparison.Ordinal)
                    || (!isAgent && facts.FirstPrompt is null && json.Contains("\"user\"", StringComparison.Ordinal));
                if (!wanted) continue;
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) continue;
                    var ts = Apply(doc.RootElement, line, isAgent, facts);
                    if (ts is not null) lastSeen = ts;
                }
                catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
                {
                    // kaputte Zeile: zählt nicht
                }
            }
        }
        catch (Exception e) when (IsReadError(e))
        {
            // Datei fehlt oder ist gesperrt: was bis dahin gelesen wurde
        }
        ReadTail(tail, isAgent, facts);
        facts.Last ??= lastSeen;
        return facts;
    }

    /// <summary>Wertet eine geparste Zeile aus; liefert ihren Zeitstempel.</summary>
    private static DateTimeOffset? Apply(JsonElement root, RawLine line, bool isAgent, FileFacts facts)
    {
        var ts = Timestamp(root);
        facts.First ??= ts;
        facts.Cwd ??= root.TextOf("cwd");
        switch (root.StrictStr("type"))
        {
            case "ai-title":
                facts.AiTitle = root.TextOf("aiTitle") ?? facts.AiTitle;
                break;
            case "custom-title":
                facts.CustomTitle = root.TextOf("customTitle") ?? facts.CustomTitle;
                break;
            case "assistant":
                facts.Model ??= ModelOf(root);
                foreach (var block in Blocks(root))
                {
                    if (block.StrictStr("type") != "tool_use" || block.StrictStr("id") is not { } id) continue;
                    var input = block.TryGet("input", out var i) && i.ValueKind == JsonValueKind.Object ? i : default;
                    switch (block.Str("name"))
                    {
                        case "Agent" or "Task":
                            facts.Calls.Add(new AgentCallFact(id, Input(input, "description"), Input(input, "subagent_type"), Input(input, "name"), ts));
                            break;
                    }
                }
                break;
            case "user":
                UserLine(root, line, isAgent, facts);
                break;
            case "attachment":
                if (root.TryGet("attachment", out var a) && a.ValueKind == JsonValueKind.Object && a.TextOf("prompt") is { } prompt)
                    Notifications(prompt, facts);
                break;
        }
        return ts;
    }

    private static void UserLine(JsonElement root, RawLine line, bool isAgent, FileFacts facts)
    {
        if (!isAgent && facts.FirstPrompt is null)
            facts.FirstPrompt = ArchiveEvents.FromLine(line, false).FirstOrDefault(e => e.Kind == ArchiveEventKind.Prompt)?.Text;
        if (!root.TryGet("message", out var message) || !message.TryGet("content", out var content)) return;
        if (content.ValueKind == JsonValueKind.String)
        {
            Notifications(content.GetStringOrReplacement(), facts);
            return;
        }
        if (content.ValueKind != JsonValueKind.Array) return;
        var results = content.EnumerateArray().Count(b => b.ValueKind == JsonValueKind.Object && b.StrictStr("type") == "tool_result");
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object) continue;
            var type = block.StrictStr("type");
            if (type == "text")
            {
                Notifications(block.TryGet("text", out var t) ? t.GetStringOrReplacement() : null, facts);
                continue;
            }
            if (type != "tool_result" || block.StrictStr("tool_use_id") is not { } id) continue;
            var isError = block.Bool("is_error");
            var text = ResultText(block).TrimStart();
            var lineFields = results == 1;
            JsonElement? result = lineFields && root.TryGet("toolUseResult", out var r) && r.ValueKind == JsonValueKind.Object ? r : null;
            if (MainTranscriptMonitor.IsRejected(root, isError, text, lineFields)
                || (isError && text.StartsWith(MainTranscriptMonitor.InterruptedPrefix, StringComparison.Ordinal)))
                facts.Outcomes[id] = ArchiveAgentState.Stopped;
            else if (isError)
                facts.Outcomes[id] = ArchiveAgentState.Error;
            else if (result is { } ok && ok.StrictStr("status") == "completed")
                facts.Outcomes[id] = ArchiveAgentState.Done;
            if (result is { } wf && wf.StrictStr("runId") is { Length: > 0 } runId)
                facts.Runs[runId] = wf.TextOf("workflowName");
        }
    }

    /// <summary>Meldungen <c>&lt;task-notification&gt;</c> in einem Text: tool-use-id → Zustand (completed, failed,
    /// killed).</summary>
    private static void Notifications(string? text, FileFacts facts)
    {
        if (text is null) return;
        var at = 0;
        while ((at = text.IndexOf("<task-notification>", at, StringComparison.Ordinal)) >= 0)
        {
            var end = text.IndexOf("</task-notification>", at, StringComparison.Ordinal);
            var body = end < 0 ? text[at..] : text[at..end];
            at += "<task-notification>".Length;
            if (Tag(body, "tool-use-id") is not { } id) continue;
            switch (Tag(body, "status"))
            {
                case "completed": facts.Notifications[id] = ArchiveAgentState.Done; break;
                case "failed": facts.Notifications[id] = ArchiveAgentState.Error; break;
                case "killed": facts.Notifications[id] = ArchiveAgentState.Stopped; break;
            }
        }
    }

    /// <summary>Die letzten Zeilen rückwärts: Zeitstempel, Branch, Modell und Zustand am Ende.</summary>
    private static void ReadTail(Queue<RawLine> tail, bool isAgent, FileFacts facts)
    {
        string? branch = null, model = null;
        DateTimeOffset? last = null;
        ArchiveAgentState? state = null;
        foreach (var line in tail.Reverse())
        {
            try
            {
                using var doc = JsonDocument.Parse(line.Json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                last ??= Timestamp(root);
                branch ??= root.TextOf("gitBranch");
                if (root.StrictStr("type") == "assistant") model ??= ModelOf(root);
            }
            catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
            {
                continue;
            }
            if (state is null)
            {
                var events = ArchiveEvents.FromLine(line, isAgent);
                for (var i = events.Count - 1; i >= 0 && state is null; i--) state = Decide(events[i].Kind);
            }
        }
        facts.Last = last;
        facts.GitBranch = branch;
        facts.Model = model ?? facts.Model;
        facts.EndState = state ?? ArchiveAgentState.Unknown;
    }

    /// <summary>Zustand aus dem letzten zählenden Ereignis; null = zählt nicht (weiter rückwärts).</summary>
    private static ArchiveAgentState? Decide(ArchiveEventKind kind) => kind switch
    {
        ArchiveEventKind.Text => ArchiveAgentState.Done,
        ArchiveEventKind.Interrupted or ArchiveEventKind.Rejected => ArchiveAgentState.Stopped,
        ArchiveEventKind.ApiError => ArchiveAgentState.Error,
        ArchiveEventKind.Thinking or ArchiveEventKind.Attachment or ArchiveEventKind.StandardAttachment
            or ArchiveEventKind.Other or ArchiveEventKind.LocalCommand => null,
        _ => ArchiveAgentState.Unknown,
    };

    // --- JSON-Hilfen ---

    private static DateTimeOffset? Timestamp(JsonElement root) =>
        root.StrictStr("timestamp") is { } s && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var t) ? t : null;

    private static string? ModelOf(JsonElement root) =>
        root.TryGet("message", out var m) && m.ValueKind == JsonValueKind.Object && m.TextOf("model") is { } model && model != SyntheticModel
            ? model
            : null;

    private static IEnumerable<JsonElement> Blocks(JsonElement root)
    {
        if (!root.TryGet("message", out var m) || m.ValueKind != JsonValueKind.Object) yield break;
        if (!m.TryGet("content", out var c) || c.ValueKind != JsonValueKind.Array) yield break;
        foreach (var block in c.EnumerateArray())
            if (block.ValueKind == JsonValueKind.Object) yield return block;
    }

    private static string? Input(JsonElement input, string name) =>
        input.ValueKind == JsonValueKind.Object ? input.TextOf(name) : null;

    private static string ResultText(JsonElement block)
    {
        if (!block.TryGet("content", out var c)) return string.Empty;
        if (c.ValueKind == JsonValueKind.String) return c.GetStringOrReplacement() ?? string.Empty;
        if (c.ValueKind != JsonValueKind.Array) return string.Empty;
        var texts = new List<string>();
        foreach (var item in c.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && item.StrictStr("type") == "text" && item.TryGet("text", out var t)
                && t.GetStringOrReplacement() is { } s)
                texts.Add(s);
        return string.Join("\n", texts);
    }

    private static string? Tag(string text, string name)
    {
        var open = $"<{name}>";
        var start = text.IndexOf(open, StringComparison.Ordinal);
        if (start < 0) return null;
        start += open.Length;
        var end = text.IndexOf($"</{name}>", start, StringComparison.Ordinal);
        if (end < 0) return null;
        var inner = text[start..end].Trim();
        return inner.Length > 0 ? inner : null;
    }

    // --- Daten ---

    private sealed record AgentCallFact(string Id, string? Description, string? Type, string? Name, DateTimeOffset? Time);

    internal sealed record JournalStarted(string? Label, string? Phase);

    internal sealed record JournalResult(RawLine Line, string Text);

    internal sealed class Journal
    {
        public Dictionary<string, JournalStarted> Started { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, JournalResult> Results { get; } = new(StringComparer.Ordinal);
    }

    private sealed class FileFacts
    {
        public DateTimeOffset? First { get; set; }
        public DateTimeOffset? Last { get; set; }
        public string? Cwd { get; set; }
        public string? GitBranch { get; set; }
        public string? Model { get; set; }
        public string? AiTitle { get; set; }
        public string? CustomTitle { get; set; }
        public string? FirstPrompt { get; set; }
        public ArchiveAgentState EndState { get; set; } = ArchiveAgentState.Unknown;
        public List<AgentCallFact> Calls { get; } = [];
        public Dictionary<string, ArchiveAgentState> Outcomes { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, ArchiveAgentState> Notifications { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string?> Runs { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class Entry
    {
        public required string Rel { get; init; }
        public required string Id { get; init; }
        public string? Stamp { get; init; }
        public bool IsMain { get; init; }
        public string? RunId { get; init; }
        public string? RunDir { get; init; }
        public string? MetaRel { get; init; }
        public FileFacts Facts { get; set; } = new();
        public AgentMeta? Meta { get; set; }
    }
}
