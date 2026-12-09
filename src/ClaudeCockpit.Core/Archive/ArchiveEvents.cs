// ArchiveEvents.cs – Ereignisse einer Protokollzeile für den Strang des Archivs
// Zweck: Übersetzt eine Zeile einer Rohkopie (RawLine) in die Ereignisse, die der Strang zeigt. Jedes Ereignis trägt Zeile, Versatz, Länge und den Block in
//        message.content, aus dem es stammt – dieselbe Zahl wie die Textteile von ArchiveText.Parts: Jeder Teil
//        einer Zeile hat ein Ereignis mit seinem Block, so führt eine Fundstelle zu ihrem Ereignis.
// Stand: 2026-12-07
using System.Globalization;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Messages;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Archive;

/// <summary>Art eines Ereignisses im Strang.</summary>
public enum ArchiveEventKind
{
    Prompt, Text, Thinking, Tool, ToolResult, ToolOutput, FileChange, FileRead, AgentCall, AgentReturn, MessageOut,
    MessageIn, Result, Rejected, Interrupted, ApiError, Workflow, Attachment, StandardAttachment, LocalCommand, Other,
}

/// <summary>Ein Ereignis aus einer Zeile einer Rohkopie bzw. aus einer ausgelagerten Ausgabe.</summary>
/// <param name="LineNo">Zeile (1-basiert); 0 bei einer Datei aus <c>tool-results/</c>.</param>
/// <param name="Offset">Versatz der Zeile in Bytes.</param>
/// <param name="Length">Länge der Zeile bzw. der Datei in Bytes.</param>
/// <param name="Block">Block in <c>message.content</c> (wie <see cref="TextPart.Block"/>).</param>
/// <param name="Time"><c>timestamp</c> der Zeile.</param>
/// <param name="Title">Kurzer Kopf: Werkzeugname, Betreff, Anhangsart, Zeilentyp oder die Bezeichnung der Art.</param>
/// <param name="Text">Ganzer Text des Ereignisses (Werkzeug: Kurzform der Eingaben).</param>
/// <param name="Detail">Werkzeug: aufklappbare Eingaben (<see cref="ToolFormat.Detail"/>); sonst null.</param>
/// <param name="Path">Datei geändert/gelesen: Pfad aus den Eingaben; Werkzeugergebnis: Pfad der ausgelagerten Ausgabe
/// (nur zum Zuordnen); ausgelagerte Ausgabe: ihr relativer Pfad.</param>
/// <param name="Line">Zeile zum Öffnen (Read <c>offset</c>, Write 1, Ergebnis mit Patch: erste geänderte Zeile).</param>
/// <param name="Diff">Diff aus den Eingaben (Datei geändert) bzw. aus <c>structuredPatch</c> (Werkzeugergebnis).</param>
/// <param name="ToolUseId"><c>id</c> des <c>tool_use</c> bzw. <c>tool_use_id</c> des Ergebnisses.</param>
/// <param name="Counterpart">Gegenüber: Empfänger, Absender, Typ oder Name des Agenten.</param>
/// <param name="IsError">Fehler (<c>is_error</c>, abgelehnt, API-Fehler).</param>
/// <param name="Added">Ungekürzte Zahl der „+“-Zeilen von <see cref="Diff"/> (Datei geändert: aus den Eingaben;
/// Werkzeugergebnis: aus <c>structuredPatch</c>); sonst 0.</param>
/// <param name="Removed">Ungekürzte Zahl der „-“-Zeilen, wie <see cref="Added"/>.</param>
public sealed record ArchiveEvent(
    int LineNo, long Offset, int Length, int Block, DateTimeOffset? Time, ArchiveEventKind Kind, string Title, string Text,
    string? Detail, string? Path, int? Line, IReadOnlyList<DiffLine>? Diff, string? ToolUseId, string? Counterpart,
    bool IsError, int Added, int Removed);

public static class ArchiveEvents
{
    private const string TaskNotificationOpen = "<task-notification>";
    private const string PersistedOutputOpen = "<persisted-output>";
    private const string PersistedOutputPath = "Full output saved to: ";
    private const string TeammateTag = "<teammate-message";

    /// <summary>Anfänge eines Nutzertexts aus einem lokalen Befehl oder dem Shell-Modus.</summary>
    private static readonly string[] LocalCommandStarts =
    [
        "<command-name>", "<command-message>", "<command-args>", "<local-command-stdout>", "<local-command-stderr>",
        "<local-command-caveat>", "<bash-input>", "<bash-stdout>", "<bash-stderr>",
    ];

    /// <summary>Ereignisse einer Zeile in der Reihenfolge der Blöcke (Regeln im Kopf). Wirft nie.</summary>
    /// <param name="isAgentTranscript">true für Protokolle von Subagenten, Teammates und Workflow-Agenten.</param>
    public static IReadOnlyList<ArchiveEvent> FromLine(RawLine line, bool isAgentTranscript)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (string.IsNullOrWhiteSpace(line.Json)) return [];
        try
        {
            using var doc = JsonDocument.Parse(line.Json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return [Broken(line)];
            var b = new Builder(line, Time(root), isAgentTranscript);
            var type = root.StrictStr("type");
            switch (type)
            {
                case "api-request" or "api-request-blob" or "api-request-shape":
                    break;
                case "assistant":
                    Assistant(root, b);
                    break;
                case "user":
                    User(root, b);
                    break;
                case "attachment":
                    Attachment(root, b);
                    break;
                case "system" when root.StrictStr("subtype") == "local_command" && root.TextOf("content") is { } output:
                    b.Add(ArchiveEventKind.LocalCommand, 0, ArchiveTexts.Current.EventCommand, output);
                    break;
                default:
                    OtherLine(root, type, b);
                    break;
            }
            return b.Events;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return [Broken(line)];
        }
    }

    /// <summary>Ereignis einer ausgelagerten Werkzeugausgabe (<c>tool-results/*.txt</c>). Das Werkzeugergebnis, das
    /// darauf verweist, trägt den Pfad in <see cref="ArchiveEvent.Path"/>.</summary>
    /// <param name="rel">Pfad relativ zu den Rohkopien (wie <c>files.rel</c>).</param>
    public static ArchiveEvent FromToolOutputFile(string rel, string text)
    {
        ArgumentNullException.ThrowIfNull(rel);
        ArgumentNullException.ThrowIfNull(text);
        var name = rel[(rel.LastIndexOfAny(['\\', '/']) + 1)..];
        var bytes = (int)Math.Min(Encoding.UTF8.GetByteCount(text), int.MaxValue);
        return new ArchiveEvent(0, 0, bytes, 0, null, ArchiveEventKind.ToolOutput, name, text, null, rel, null, null,
            null, null, false, 0, 0);
    }

    // --- Zeilenarten ---

    private static void Assistant(JsonElement root, Builder b)
    {
        if (!root.TryGet("message", out var message) || message.ValueKind != JsonValueKind.Object) return;
        if (!message.TryGet("content", out var content)) return;
        var apiError = root.Bool("isApiErrorMessage");
        if (content.ValueKind == JsonValueKind.String)
        {
            AssistantText(content.GetStringOrReplacement(), 0, apiError, b);
            return;
        }
        if (content.ValueKind != JsonValueKind.Array) return;
        var index = 0;
        foreach (var block in content.EnumerateArray())
        {
            switch (block.ValueKind == JsonValueKind.Object ? block.StrictStr("type") : null)
            {
                case "text":
                    AssistantText(TextField(block, "text"), index, apiError, b);
                    break;
                case "thinking":
                    if (TextField(block, "thinking") is { } thinking && ArchiveText.IsText(thinking))
                        b.Add(ArchiveEventKind.Thinking, index, ArchiveTexts.Current.EventThinking, thinking);
                    break;
                case "tool_use":
                    ToolUse(block, index, b);
                    break;
                default:
                    OtherBlock(block, index, b);
                    break;
            }
            index++;
        }
    }

    private static void AssistantText(string? text, int index, bool apiError, Builder b)
    {
        if (text is null || !ArchiveText.IsText(text)) return;
        if (apiError) b.Add(ArchiveEventKind.ApiError, index, ArchiveTexts.Current.EventApiError, text, isError: true);
        else b.Add(ArchiveEventKind.Text, index, ArchiveTexts.Current.EventText, text);
    }

    private static void ToolUse(JsonElement block, int index, Builder b)
    {
        var id = block.StrictStr("id");
        var name = block.Str("name") ?? string.Empty;
        var input = block.TryGet("input", out var i) ? i : default;
        var summary = ToolFormat.Summary(input);
        switch (name)
        {
            case "Edit" or "Write" or "NotebookEdit":
                var (added, removed) = InputCounts(name, input);
                b.Add(ArchiveEventKind.FileChange, index, name, summary, detail: Detail(name, input),
                    path: InputPath(name, input), line: name == "Write" ? 1 : null, diff: InputDiff(name, input), toolUseId: id,
                    added: added, removed: removed);
                break;
            case "Read":
                b.Add(ArchiveEventKind.FileRead, index, name, summary, detail: Detail(name, input),
                    path: InputPath(name, input), line: ReadLine(input), toolUseId: id);
                break;
            case "Agent" or "Task":
                var agentType = input.TextOf("subagent_type");
                b.Add(ArchiveEventKind.AgentCall, index, input.TextOf("description") ?? agentType ?? name,
                    InputText(input, "prompt") ?? summary, toolUseId: id, counterpart: input.TextOf("name") ?? agentType);
                break;
            case "SendMessage":
                b.Add(ArchiveEventKind.MessageOut, index, input.TextOf("summary") ?? string.Empty, MessageText(input),
                    toolUseId: id, counterpart: input.TextOf("to"));
                break;
            case "Workflow":
                b.Add(ArchiveEventKind.Workflow, index, input.TextOf("name") ?? name, summary, toolUseId: id);
                break;
            default:
                b.Add(ArchiveEventKind.Tool, index, name, summary, detail: Detail(name, input), toolUseId: id);
                break;
        }
    }

    private static void User(JsonElement root, Builder b)
    {
        if (!root.TryGet("message", out var message) || message.ValueKind != JsonValueKind.Object) return;
        if (!message.TryGet("content", out var content)) return;
        if (content.ValueKind == JsonValueKind.String)
        {
            UserText(content.GetStringOrReplacement(), 0, root, b);
            return;
        }
        if (content.ValueKind != JsonValueKind.Array) return;

        // Felder der Zeile (toolUseResult, toolDenialKind, permissionDecision) gelten nur bei genau einem tool_result.
        var results = 0;
        foreach (var block in content.EnumerateArray())
            if (block.ValueKind == JsonValueKind.Object && block.StrictStr("type") == "tool_result") results++;

        var index = 0;
        foreach (var block in content.EnumerateArray())
        {
            switch (block.ValueKind)
            {
                case JsonValueKind.String:
                    UserText(block.GetStringOrReplacement(), index, root, b);
                    break;
                case JsonValueKind.Object:
                    switch (block.StrictStr("type"))
                    {
                        case "text":
                            UserText(TextField(block, "text"), index, root, b);
                            break;
                        case "tool_result":
                            ToolResult(root, block, index, results == 1, b);
                            break;
                        case "image":
                            break;
                        default:
                            OtherBlock(block, index, b);
                            break;
                    }
                    break;
            }
            index++;
        }
    }

    private static void UserText(string? text, int index, JsonElement root, Builder b)
    {
        if (text is null || !ArchiveText.IsText(text)) return;
        var t = text.TrimStart();
        if (t.StartsWith(MainTranscriptMonitor.InterruptedPrefix, StringComparison.Ordinal))
            b.Add(ArchiveEventKind.Interrupted, index, ArchiveTexts.Current.EventInterrupted, text);
        else if (t.StartsWith(TaskNotificationOpen, StringComparison.Ordinal))
            TaskNotification(t, index, b);
        else if (text.Contains(TeammateTag, StringComparison.Ordinal))
            TeammateMessages(text, index, b);
        else if (LocalCommandStarts.Any(s => t.StartsWith(s, StringComparison.Ordinal)))
            b.Add(ArchiveEventKind.LocalCommand, index, Tag(t, "command-name") ?? ArchiveTexts.Current.EventCommand, text);
        else if (root.Bool("isCompactSummary"))
            b.Add(ArchiveEventKind.Other, index, ArchiveTexts.Current.EventSummary, text);
        else if (root.Bool("isMeta") || t.StartsWith("<system-reminder>", StringComparison.Ordinal))
            b.Add(ArchiveEventKind.Other, index, ArchiveTexts.Current.EventNote, text);
        else if (b.IsAgentTranscript && IsHuman(root))
            b.Add(ArchiveEventKind.MessageIn, index, ArchiveTexts.Current.EventYou, text);
        else
            b.Add(ArchiveEventKind.Prompt, index, b.IsAgentTranscript ? ArchiveTexts.Current.EventPrompt : ArchiveTexts.Current.EventYou, text);
    }

    /// <summary>Je <c>&lt;teammate-message&gt;</c> ein Ereignis (TranscriptEvidence liest die Zeile; die Belege einer
    /// Zeile gehören zum ersten Block mit einem solchen Tag). Nur Protokollnachrichten des Teams (task_assignment,
    /// idle_notification …, die TranscriptEvidence auslässt) → ein Ereignis Sonstiges.</summary>
    private static void TeammateMessages(string text, int index, Builder b)
    {
        if (b.MessagesTaken)
        {
            b.Add(ArchiveEventKind.Other, index, ArchiveTexts.Current.EventLogMessage, text);
            return;
        }
        b.MessagesTaken = true;
        var found = false;
        foreach (var e in TranscriptEvidence.ParseAll(b.Line.Json))
        {
            if (e.Kind != TranscriptEvidence.KindTeammateMessage) continue;
            b.Add(ArchiveEventKind.MessageIn, index, e.Summary ?? e.FromTeammate ?? string.Empty, e.Text, counterpart: e.FromTeammate);
            found = true;
        }
        if (!found) b.Add(ArchiveEventKind.Other, index, ArchiveTexts.Current.EventLogMessage, text);
    }

    /// <summary>Meldung eines Hintergrund-Agenten → Ergebnis des Agenten.</summary>
    private static void TaskNotification(string text, int index, Builder b) =>
        b.Add(ArchiveEventKind.AgentReturn, index, Tag(text, "summary") ?? ArchiveTexts.Current.EventBackgroundTask, Tag(text, "result") ?? text,
            toolUseId: Tag(text, "tool-use-id"), isError: Tag(text, "status") == "failed");

    private static void ToolResult(JsonElement root, JsonElement block, int index, bool lineFields, Builder b)
    {
        var id = block.StrictStr("tool_use_id");
        var isError = block.Bool("is_error");
        var text = ResultText(block);
        var t = text.TrimStart();
        if (MainTranscriptMonitor.IsRejected(root, isError, t, lineFields))
        {
            b.Add(ArchiveEventKind.Rejected, index, ArchiveTexts.Current.EventRejected, text, toolUseId: id, isError: true);
            return;
        }
        if (isError && t.StartsWith(MainTranscriptMonitor.InterruptedPrefix, StringComparison.Ordinal))
        {
            b.Add(ArchiveEventKind.Interrupted, index, ArchiveTexts.Current.EventInterrupted, text, toolUseId: id, isError: true);
            return;
        }
        JsonElement? result = lineFields && root.TryGet("toolUseResult", out var r) ? r : null;
        if (result is { ValueKind: JsonValueKind.Object } agent && agent.StrictStr("agentId") is not null &&
            agent.StrictStr("status") == "completed")
        {
            var agentType = agent.TextOf("agentType");
            b.Add(ArchiveEventKind.AgentReturn, index, agentType ?? ArchiveTexts.Current.EventAgent, text, toolUseId: id, counterpart: agentType, isError: isError);
            return;
        }
        var patch = result is { } value ? PatchHunk.ListFrom(value) : null;
        var hasPatch = patch is { Count: > 0 };
        var (added, removed) = hasPatch ? DiffBuilder.CountPatch(patch!) : (0, 0);
        b.Add(ArchiveEventKind.ToolResult, index, ArchiveTexts.Current.EventResult, text, path: PersistedPath(t),
            line: hasPatch ? patch![0].FirstChangedLine : null, diff: hasPatch ? DiffBuilder.FromPatch(patch!) : null,
            toolUseId: id, isError: isError, added: added, removed: removed);
    }

    private static void Attachment(JsonElement root, Builder b)
    {
        if (!root.TryGet("attachment", out var attachment) || attachment.ValueKind != JsonValueKind.Object) return;
        var type = attachment.StrictStr("type");
        if (type == "queued_command" && attachment.TextOf("prompt") is { } prompt)
        {
            var t = prompt.TrimStart();
            if (t.StartsWith(TaskNotificationOpen, StringComparison.Ordinal)) TaskNotification(t, 0, b);
            else if (b.IsAgentTranscript)
                b.Add(ArchiveEventKind.MessageIn, 0, IsHuman(attachment) || IsHuman(root) ? ArchiveTexts.Current.EventYou : ArchiveTexts.Current.EventMessage, prompt);
            else b.Add(ArchiveEventKind.Prompt, 0, ArchiveTexts.Current.EventYou, prompt);
            return;
        }
        var parts = new List<TextPart>();
        ArchiveText.AttachmentParts(attachment, parts);
        if (parts.Count == 0) return;
        var kind = ArchiveText.IsStandardAttachment(type) ? ArchiveEventKind.StandardAttachment : ArchiveEventKind.Attachment;
        b.Add(kind, 0, type ?? "attachment", ArchiveText.IndexText(parts));
    }

    /// <summary>Zeile anderen Typs: Sonstiges mit ihren Textteilen (Titel = Typ, bei system mit Untertyp).</summary>
    private static void OtherLine(JsonElement root, string? type, Builder b)
    {
        var parts = new List<TextPart>();
        ArchiveText.OtherParts(root, parts);
        if (parts.Count == 0) return;
        var title = type ?? ArchiveTexts.Current.EventUnknown;
        if (type == "system" && root.StrictStr("subtype") is { Length: > 0 } subtype) title = $"system/{subtype}";
        b.Add(ArchiveEventKind.Other, 0, title, ArchiveText.IndexText(parts));
    }

    /// <summary>Block unbekannter Art mit Text (redacted_thinking ohne Base64, server_tool_use …) → Sonstiges.</summary>
    private static void OtherBlock(JsonElement block, int index, Builder b)
    {
        var parts = new List<TextPart>();
        ArchiveText.BlockParts(block, index, parts);
        if (parts.Count == 0) return;
        var title = block.ValueKind == JsonValueKind.Object ? block.Str("type") ?? ArchiveTexts.Current.EventBlock : ArchiveTexts.Current.EventBlock;
        b.Add(ArchiveEventKind.Other, index, title, ArchiveText.IndexText(parts));
    }

    private static ArchiveEvent Broken(RawLine line) =>
        new(line.LineNo, line.Offset, line.Length, 0, null, ArchiveEventKind.Other, ArchiveTexts.Current.EventOther, line.Json, null, null,
            null, null, null, null, false, 0, 0);

    // --- Hilfen ---

    private static DateTimeOffset? Time(JsonElement root) =>
        root.StrictStr("timestamp") is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)
            ? t
            : null;

    private static string? TextField(JsonElement block, string name) =>
        block.TryGet(name, out var v) ? v.GetStringOrReplacement() : null;

    private static string? InputText(JsonElement input, string name) =>
        input.TryGet(name, out var v) ? v.GetStringOrReplacement() : null;

    private static string? Detail(string tool, JsonElement input) =>
        ToolFormat.Detail(tool, input).Text is { Length: > 0 } detail ? detail : null;

    /// <summary>Pfad aus den Eingaben (Edit, Write, Read: <c>file_path</c>; NotebookEdit: <c>notebook_path</c>), nur als
    /// gültiger, nicht leerer JSON-Text (wie AgentModel; geöffnet wird nur nach der Pfadregel).</summary>
    private static string? InputPath(string tool, JsonElement input)
    {
        var field = tool == "NotebookEdit" ? "notebook_path" : "file_path";
        return input.TryGet(field, out var v) && v.TryGetString(out var path) && path.Length > 0 ? path : null;
    }

    /// <summary>Diff aus den Eingaben: Edit aus <c>old_string</c>/<c>new_string</c>, Write aus <c>content</c>,
    /// NotebookEdit aus <c>new_source</c>.</summary>
    private static IReadOnlyList<DiffLine>? InputDiff(string tool, JsonElement input)
    {
        switch (tool)
        {
            case "Edit":
                var oldText = InputText(input, "old_string");
                var newText = InputText(input, "new_string");
                return oldText is null && newText is null ? null : DiffBuilder.FromStrings(oldText ?? string.Empty, newText ?? string.Empty);
            case "Write":
                return InputText(input, "content") is { } content ? DiffBuilder.FromContent(content) : null;
            default:
                return InputText(input, "new_source") is { } source ? DiffBuilder.FromContent(source) : null;
        }
    }

    /// <summary>Ungekürzte Zähler zu <see cref="InputDiff"/>: Edit nach <see cref="DiffBuilder.CountStrings"/>, Write
    /// und NotebookEdit die Zeilen von <c>content</c> bzw. <c>new_source</c>.</summary>
    private static (int Added, int Removed) InputCounts(string tool, JsonElement input)
    {
        switch (tool)
        {
            case "Edit":
                var oldText = InputText(input, "old_string");
                var newText = InputText(input, "new_string");
                return oldText is null && newText is null ? (0, 0) : DiffBuilder.CountStrings(oldText ?? string.Empty, newText ?? string.Empty);
            case "Write":
                return InputText(input, "content") is { } content ? (DiffBuilder.CountLines(content), 0) : (0, 0);
            default:
                return InputText(input, "new_source") is { } source ? (DiffBuilder.CountLines(source), 0) : (0, 0);
        }
    }

    /// <summary>Zeile eines Read: <c>max(1, offset ?? 1)</c>, <c>offset</c> nur als JSON-Ganzzahl (wie AgentModel).</summary>
    private static int ReadLine(JsonElement input) =>
        Math.Max(1, input.TryGet("offset", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var n) ? n : 1);

    /// <summary>Text einer gesendeten Nachricht: <c>message</c> als Text, als Objekt (Protokollnachricht) roh.</summary>
    private static string MessageText(JsonElement input)
    {
        if (!input.TryGet("message", out var m)) return string.Empty;
        return m.ValueKind == JsonValueKind.String ? m.GetStringOrReplacement() ?? string.Empty : Json.Compact(m);
    }

    /// <summary>Text eines tool_result: <c>content</c> als Text bzw. die Textblöcke der Liste mit „\n“ (Bilder fehlen).</summary>
    private static string ResultText(JsonElement block)
    {
        if (!block.TryGet("content", out var c)) return string.Empty;
        if (c.ValueKind == JsonValueKind.String) return c.GetStringOrReplacement() ?? string.Empty;
        if (c.ValueKind != JsonValueKind.Array) return string.Empty;
        var texts = new List<string>();
        foreach (var item in c.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && item.StrictStr("type") == "text" && TextField(item, "text") is { } s)
                texts.Add(s);
        return string.Join("\n", texts);
    }

    /// <summary>Pfad der ausgelagerten Ausgabe aus „&lt;persisted-output&gt; … Full output saved to: ‹Pfad›“;
    /// sonst null.</summary>
    private static string? PersistedPath(string text)
    {
        if (!text.StartsWith(PersistedOutputOpen, StringComparison.Ordinal)) return null;
        var at = text.IndexOf(PersistedOutputPath, StringComparison.Ordinal);
        if (at < 0) return null;
        var start = at + PersistedOutputPath.Length;
        var end = text.IndexOf('\n', start);
        var path = (end < 0 ? text[start..] : text[start..end]).Trim();
        return path.Length > 0 ? path : null;
    }

    /// <summary>Inhalt des ersten <c>&lt;name&gt;…&lt;/name&gt;</c> ohne Leerraum am Rand; fehlt → null.</summary>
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

    internal static bool IsHuman(JsonElement e) =>
        e.TryGet("origin", out var origin) && origin.StrictStr("kind") == "human";

    /// <summary>Sammelt die Ereignisse einer Zeile.</summary>
    private sealed class Builder(RawLine line, DateTimeOffset? time, bool isAgentTranscript)
    {
        public RawLine Line { get; } = line;
        public bool IsAgentTranscript { get; } = isAgentTranscript;
        public bool MessagesTaken { get; set; }
        public List<ArchiveEvent> Events { get; } = [];

        public void Add(ArchiveEventKind kind, int block, string title, string text, string? detail = null,
            string? path = null, int? line = null, IReadOnlyList<DiffLine>? diff = null, string? toolUseId = null,
            string? counterpart = null, bool isError = false, int added = 0, int removed = 0) =>
            Events.Add(new ArchiveEvent(Line.LineNo, Line.Offset, Line.Length, block, time, kind, title, text, detail,
                path, line, diff, toolUseId, counterpart, isError, added, removed));
    }
}
