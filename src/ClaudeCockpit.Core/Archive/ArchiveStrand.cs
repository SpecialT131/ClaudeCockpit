// ArchiveStrand.cs – Strang eines Agenten und seine Dateiliste aus den Ereignissen der Rohkopien
// Zweck: ReadEvents sammelt die Ereignisse eines Agenten mit ihrer Datei (Protokoll, ausgelagerte Ausgaben in
//        <sitzung>\tool-results\, beim Workflow-Agenten das result im Journal); Build macht daraus die Einträge des
//        Strangs, Files die Dateiliste (5.5). Rein bis auf das Lesen über IArchiveSource; wirft nie
//        wegen des Inhalts.
// Stand: 2026-12-07
using System.Text;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Ein Eintrag im Strang.</summary>
/// <param name="Id">Stelle in der Liste (0-basiert).</param>
/// <param name="Output">Ergebnis eines Werkzeugs (ganz, bei ausgelagerter Ausgabe deren Text).</param>
/// <param name="Counterpart">Name des Gegenübers (Kind, Empfänger, Absender) aus den Ereignissen.</param>
/// <param name="CounterpartKey">Key des Kindes im Katalog, wenn bekannt.</param>
/// <param name="Events">Stellen der beteiligten Ereignisse in der Liste, aus der der Strang gebaut wurde.</param>
/// <param name="Added">Ungekürzte Zahl der „+“-Zeilen zu <see cref="Diff"/>; 0 ohne Diff.</param>
/// <param name="Removed">Ungekürzte Zahl der „-“-Zeilen zu <see cref="Diff"/>; 0 ohne Diff.</param>
public sealed record StrandItem(
    int Id, ArchiveEventKind Kind, DateTimeOffset? Time, string Title, string Text, string? Detail, string? Output,
    bool IsError, string? Path, int? Line, IReadOnlyList<DiffLine>? Diff, string? Counterpart, string? CounterpartKey,
    IReadOnlyList<int> Events, int Added, int Removed)
{
    /// <summary>true: Der Titel ist der feste Titel „abgelehnt“/„unterbrochen“ (der Kopf selbst, kein Aufruf); false: Titel aus
    /// Claudes Daten (z. B. Werkzeugname). Die Seite entscheidet danach, nie am Wortlaut des Titels. Lebt nur im Speicher.</summary>
    public bool OwnTitle { get; init; }
}

/// <summary>Eine Datei des Agenten: geändert (+n −m, Einträge der Änderungen) oder nur gelesen.</summary>
public sealed record StrandFile(string Path, int Added, int Removed, IReadOnlyList<int> ChangeItems, bool OnlyRead);

/// <summary>Ein Ereignis mit der Datei, aus der es stammt (Pfad in der Quelle).</summary>
public sealed record SourcedEvent(string FileRel, ArchiveEvent Event);

/// <summary>Was der Durchgang von <see cref="ArchiveStrand.ReadEvents(IArchiveSource, CatalogSession, CatalogAgent, out StrandFacts)"/>
/// nebenbei findet: letzter gitBranch und Lauf je Workflow-Aufruf.</summary>
public sealed record StrandFacts(string? GitBranch, IReadOnlyDictionary<string, string> RunByToolUse);

/// <summary>Workflow-Lauf eines Eintrags „▶ Workflow ‹Name›“.</summary>
public sealed record ArchiveWorkflowRun(string? Name, string RunId, IReadOnlyList<ArchiveRunPhase> Phases);

/// <summary>Eine Phase des Laufs (Titel aus wf_‹lauf›.json; null ohne Phasen oder für Agenten ohne bekannte Phase).</summary>
public sealed record ArchiveRunPhase(string? Title, IReadOnlyList<ArchiveRunAgent> Agents);

/// <summary>Ein Agent des Laufs (Key im Katalog, Name bzw. Label).</summary>
public sealed record ArchiveRunAgent(string Key, string Name);

public static class ArchiveStrand
{
    /// <summary>Titel des Ergebnisses eines Agenten (in der Sprache des Prozesses, der den Strang baut).</summary>
    public static string ResultTitle => ArchiveTexts.Current.EventResult;

    private const string ToolResultsFolder = "tool-results";

    /// <summary>So viele Zeilen mit „gitBranch“ im Text merkt sich ReadEvents für den Branch.</summary>
    internal const int BranchCandidates = 8;

    /// <summary>Ereignisse eines Agenten in Reihenfolge: die Zeilen seines Protokolls, danach die ausgelagerten
    /// Ausgaben, auf die seine Werkzeugergebnisse verweisen (<c>&lt;sitzung&gt;\tool-results\&lt;name&gt;</c>), beim
    /// Workflow-Agenten zuletzt das <c>result</c> aus <c>journal.jsonl</c> als Ereignis Result (Zeile des Journals).
    /// Fehlende oder gesperrte Dateien fehlen still.</summary>
    public static IReadOnlyList<SourcedEvent> ReadEvents(IArchiveSource src, CatalogSession session, CatalogAgent agent) =>
        ReadEvents(src, session, agent, out _);

    /// <summary>Wie <see cref="ReadEvents(IArchiveSource, CatalogSession, CatalogAgent)"/>, dazu aus demselben Durchgang
    /// (nie die ganze Datei ein zweites Mal) <see cref="StrandFacts"/>:
    /// <list type="bullet">
    /// <item>der letzte <c>gitBranch</c> der Zeilen: Zeilen, deren Text <c>"gitBranch"</c>
    /// enthält, merkt er sich (die letzten <see cref="BranchCandidates"/>) und liest danach nur sie von hinten, bis eine das
    /// Feld auf oberster Ebene trägt;</item>
    /// <item>die Läufe der Workflow-Aufrufe: eine Zeile mit <c>"runId"</c> im Text wird gelesen;
    /// trägt sie ein <c>tool_result</c> und <c>toolUseResult.runId</c>, gilt tool_use_id → runId.</item>
    /// </list></summary>
    public static IReadOnlyList<SourcedEvent> ReadEvents(IArchiveSource src, CatalogSession session, CatalogAgent agent,
        out StrandFacts facts)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(agent);
        var isAgent = agent.Role != AgentRole.Main;
        var list = new List<SourcedEvent>();
        var candidates = new Queue<RawLine>();
        var runs = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = src.Open(agent.FileRel);
            foreach (var line in ArchiveLineReader.Read(stream))
            {
                if (line.Json.Contains("\"gitBranch\"", StringComparison.Ordinal))
                {
                    candidates.Enqueue(line);
                    if (candidates.Count > BranchCandidates) candidates.Dequeue();
                }
                if (line.Json.Contains("\"runId\"", StringComparison.Ordinal))
                    RunOf(line, runs);
                foreach (var e in ArchiveEvents.FromLine(line, isAgent))
                    list.Add(new SourcedEvent(agent.FileRel, e));
            }
        }
        catch (Exception e) when (ArchiveCatalog.IsReadError(e))
        {
            // was bis dahin gelesen wurde
        }
        string? gitBranch = null;
        foreach (var line in candidates.Reverse())
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(line.Json);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                    && ClaudeCockpit.Core.Text.Json.TextOf(doc.RootElement, "gitBranch") is { } branch)
                {
                    gitBranch = branch;
                    break;
                }
            }
            catch (Exception e) when (e is System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
            {
                // nächste Zeile
            }
        }
        facts = new StrandFacts(gitBranch, runs);

        var folder = session.ProjectDir.Length == 0
            ? $@"{session.SessionId}\{ToolResultsFolder}\"
            : $@"{session.ProjectDir}\{session.SessionId}\{ToolResultsFolder}\";
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in list.Where(e => e.Event is { Kind: ArchiveEventKind.ToolResult, Path: not null }).ToList())
        {
            if (FileName(e.Event.Path!) is not { } name || !seen.Add(name)) continue;
            var rel = folder + name;
            if (ReadText(src, rel) is { } text) list.Add(new SourcedEvent(rel, ArchiveEvents.FromToolOutputFile(rel, text)));
        }

        if (agent is { Role: AgentRole.WorkflowAgent, RunId: not null } && agent.FileRel.LastIndexOf('\\') is var cut and > 0)
        {
            var journalRel = agent.FileRel[..cut] + @"\journal.jsonl";
            var journal = ArchiveCatalog.ReadJournal(src, journalRel);
            if (journal.Results.TryGetValue(AgentId(agent), out var result))
            {
                var line = result.Line;
                list.Add(new SourcedEvent(journalRel, new ArchiveEvent(line.LineNo, line.Offset, line.Length, 0, agent.Ended,
                    ArchiveEventKind.Result, ResultTitle, result.Text, null, null, null, null, null, null, false, 0, 0)));
            }
        }
        return list;
    }

    /// <summary>Einträge des Strangs aus <paramref name="events"/> (Regeln im Kopf).</summary>
    /// <param name="toolUseToChild">id eines Agent-Aufrufs → Key des Kindes (<see cref="ArchiveCatalog.ToolUseToChild"/>).</param>
    /// <param name="isAgentTranscript">true für Subagenten, Teammates und Workflow-Agenten: letzter Text = Ergebnis.</param>
    public static IReadOnlyList<StrandItem> Build(IReadOnlyList<ArchiveEvent> events,
        IReadOnlyDictionary<string, string> toolUseToChild, bool isAgentTranscript)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(toolUseToChild);
        var n = events.Count;

        // Kopf je Aufruf (erstes Vorkommen der id) und Kopf jedes Ereignisses
        var calls = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
            if (IsCall(events[i].Kind) && events[i].ToolUseId is { } id) calls.TryAdd(id, i);
        var head = new int[n];
        for (var i = 0; i < n; i++)
            head[i] = IsCallResult(events[i].Kind) && events[i].ToolUseId is { } id && calls.TryGetValue(id, out var c) ? c : i;
        var persisted = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < n; i++)
            if (events[i] is { Kind: ArchiveEventKind.ToolResult, Path: { } p } && FileName(p) is { } name) persisted.TryAdd(name, i);
        for (var i = 0; i < n; i++)
            if (events[i] is { Kind: ArchiveEventKind.ToolOutput, Path: { } p } && FileName(p) is { } name
                && persisted.TryGetValue(name, out var r))
                head[i] = head[r];

        var groups = new Dictionary<int, List<int>>();
        var order = new List<int>();
        for (var i = 0; i < n; i++)
        {
            if (!groups.TryGetValue(head[i], out var members))
            {
                groups[head[i]] = members = [];
                order.Add(head[i]);
            }
            members.Add(i);
        }

        var lastText = -1;
        if (isAgentTranscript && !events.Any(e => e.Kind == ArchiveEventKind.Result))
            for (var i = n - 1; i >= 0 && lastText < 0; i--)
                if (events[i].Kind == ArchiveEventKind.Text) lastText = i;

        var items = new List<StrandItem>(order.Count);
        foreach (var h in order) items.Add(Item(items.Count, events, h, groups[h], h == lastText, toolUseToChild));
        return items;
    }

    /// <summary>Dateiliste (Regeln im Kopf): geänderte Dateien in der Reihenfolge ihrer ersten Änderung, danach die nur
    /// gelesenen in der Reihenfolge des ersten Lesens.</summary>
    public static IReadOnlyList<StrandFile> Files(IReadOnlyList<StrandItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var changed = new Dictionary<string, FileAcc>(SessionPaths.PathComparer);
        var read = new Dictionary<string, FileAcc>(SessionPaths.PathComparer);
        var changedOrder = new List<FileAcc>();
        var readOrder = new List<FileAcc>();
        foreach (var item in items)
        {
            if (item.Path is not { } raw || item.IsError) continue;
            var path = UrlPolicy.CheckLocalPath(raw) ?? raw;
            if (item.Kind == ArchiveEventKind.FileChange)
            {
                if (!changed.TryGetValue(path, out var acc))
                {
                    changed[path] = acc = new FileAcc(path);
                    changedOrder.Add(acc);
                }
                acc.Items.Add(item.Id);
                acc.Added += item.Added;
                acc.Removed += item.Removed;
            }
            else if (item.Kind == ArchiveEventKind.FileRead)
            {
                if (!read.TryGetValue(path, out var acc))
                {
                    read[path] = acc = new FileAcc(path);
                    readOrder.Add(acc);
                }
                acc.Items.Add(item.Id);
            }
        }
        var files = changedOrder.Select(a => new StrandFile(a.Path, a.Added, a.Removed, a.Items, false)).ToList();
        foreach (var a in readOrder)
            if (!changed.ContainsKey(a.Path)) files.Add(new StrandFile(a.Path, 0, 0, a.Items, true));
        return files;
    }

    // --- Einträge ---

    private static StrandItem Item(int id, IReadOnlyList<ArchiveEvent> events, int headIndex, List<int> members,
        bool isResult, IReadOnlyDictionary<string, string> toolUseToChild)
    {
        var head = events[headIndex];
        var kind = head.Kind;
        string? output = null, toolOutput = null;
        int? line = null;
        IReadOnlyList<DiffLine>? diff = null;
        (int Added, int Removed)? counts = null;
        var isError = false;
        foreach (var m in members)
        {
            var e = events[m];
            isError |= e.IsError;
            if (m == headIndex) continue;
            switch (e.Kind)
            {
                case ArchiveEventKind.ToolOutput:
                    toolOutput ??= e.Text;
                    break;
                case ArchiveEventKind.Rejected or ArchiveEventKind.Interrupted or ArchiveEventKind.ToolResult:
                    output = e.Text;
                    line ??= e.Line;
                    if (diff is null && e.Diff is not null)
                    {
                        diff = e.Diff;
                        counts = (e.Added, e.Removed);   // Zähler gehören zu dem Ereignis, dessen Diff gezeigt wird
                    }
                    if (e.Kind != ArchiveEventKind.ToolResult && IsCall(kind)) kind = e.Kind;
                    break;
            }
        }
        if (isResult) kind = ArchiveEventKind.Result;
        var counterpartKey = head.ToolUseId is { } tuid && toolUseToChild.TryGetValue(tuid, out var key) ? key : null;
        var path = head.Kind is ArchiveEventKind.FileChange or ArchiveEventKind.FileRead ? head.Path : null;
        var (added, removed) = counts ?? (head.Added, head.Removed);
        var ownTitle = !isResult && head.Kind is ArchiveEventKind.Rejected or ArchiveEventKind.Interrupted;
        return new StrandItem(id, kind, head.Time, isResult ? ResultTitle : head.Title, head.Text, head.Detail,
            toolOutput ?? output, isError, path, line ?? head.Line, diff ?? head.Diff, head.Counterpart, counterpartKey, members,
            added, removed) { OwnTitle = ownTitle };
    }

    private static bool IsCall(ArchiveEventKind kind) => kind is ArchiveEventKind.Tool or ArchiveEventKind.FileChange
        or ArchiveEventKind.FileRead or ArchiveEventKind.AgentCall or ArchiveEventKind.MessageOut or ArchiveEventKind.Workflow;

    private static bool IsCallResult(ArchiveEventKind kind) =>
        kind is ArchiveEventKind.ToolResult or ArchiveEventKind.Rejected or ArchiveEventKind.Interrupted;

    /// <summary>tool_use_id → runId aus einer Zeile mit <c>toolUseResult.runId</c> und einem <c>tool_result</c>. Wirft nie.</summary>
    private static void RunOf(RawLine line, Dictionary<string, string> runs)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(line.Json);
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object
                || !root.TryGet("toolUseResult", out var result) || result.ValueKind != System.Text.Json.JsonValueKind.Object
                || result.StrictStr("runId") is not { Length: > 0 } runId
                || !root.TryGet("message", out var message) || !message.TryGet("content", out var content)
                || content.ValueKind != System.Text.Json.JsonValueKind.Array)
                return;
            foreach (var block in content.EnumerateArray())
            {
                if (block.StrictStr("type") == "tool_result" && block.StrictStr("tool_use_id") is { Length: > 0 } id)
                {
                    runs[id] = runId;
                    return;
                }
            }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or ArgumentException or InvalidOperationException)
        {
            // keine Zuordnung
        }
    }

    /// <summary>Dateiname aus einem Pfad mit „\“ oder „/“; nur ein gültiger Name ohne „..“, sonst null. Dieselbe Regel
    /// bestimmt im Index den Besitzer einer ausgelagerten Ausgabe.</summary>
    internal static string? FileName(string path)
    {
        var name = path[(path.LastIndexOfAny(['\\', '/']) + 1)..].Trim();
        return name.Length == 0 || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ? null : name;
    }

    private static string AgentId(CatalogAgent agent) => AgentIdOf(agent.Key);

    /// <summary>Agent-id aus einem Key <c>&lt;sitzung&gt;/&lt;id&gt;[#&lt;fassung&gt;]</c> (auch für den Index).</summary>
    internal static string AgentIdOf(string key)
    {
        var id = key[(key.IndexOf('/') + 1)..];
        var hash = id.IndexOf('#');
        return hash < 0 ? id : id[..hash];
    }

    private static string? ReadText(IArchiveSource src, string rel)
    {
        try
        {
            if (!src.Exists(rel)) return null;
            using var stream = src.Open(rel);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (ArchiveCatalog.IsReadError(e))
        {
            return null;
        }
    }

    private sealed class FileAcc(string path)
    {
        public string Path { get; } = path;
        public int Added { get; set; }
        public int Removed { get; set; }
        public List<int> Items { get; } = [];
    }
}
