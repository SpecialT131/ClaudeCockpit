// MainTranscriptMonitor.cs – Signale aus dem Hauptprotokoll der Sitzung
// Zweck: Liest das Hauptprotokoll (transcript_path der Hauptsitzung, vom Tracker geprüft) nach und übersetzt jede
//        Zeile in wenige Signale für „wartet“, „bereit“ und den Sitzungszustand: Modell und Effort je Antwort,
//        Werkzeugaufrufe, Ergebnisse (abgelehnt, unterbrochen), Abbruchzeilen und Ausgaben lokaler Befehle.
// Stand: 2026-12-22
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Transcripts;

/// <summary>Ein Signal aus einer Zeile des Hauptprotokolls.</summary>
public abstract record MainSignal;

/// <summary><c>message.model</c> einer Antwort.</summary>
public sealed record ModelSignal(string ModelId) : MainSignal;

/// <summary>Effort-Stufe: oberstes Feld <c>effort</c> einer Antwort oder Ausgabe von <c>/effort</c>.</summary>
public sealed record EffortSignal(string Level) : MainSignal
{
    /// <summary>Die Stufen, die das Cockpit kennt.</summary>
    public static IReadOnlyList<string> Levels { get; } = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>true, wenn <paramref name="level"/> genau eine der <see cref="Levels"/> ist (Groß-/Kleinschreibung zählt).</summary>
    public static bool IsLevel(string? level) => level is not null && Levels.Contains(level, StringComparer.Ordinal);
}

/// <summary>Ultracode der Sitzung wurde ein- bzw. ausgeschaltet oder von Claude bestätigt:
/// Ausgabe von <c>/effort</c> und <c>/model</c> oder Anhang <c>ultra_effort_enter</c>/<c>ultra_effort_exit</c> mit dem
/// nächsten Prompt. Unabhängig von der Effort-Stufe.</summary>
public sealed record UltracodeSignal(bool On) : MainSignal;

/// <summary>Ausgabe von <c>/model</c>: „Set model to `Fable 5.1` …“ → Anzeigename „Fable 5.1“.</summary>
public sealed record ModelSwitchSignal(string Display) : MainSignal;

/// <summary>Ein <c>tool_use</c> einer Antwort; <paramref name="WaitKey"/> = <see cref="AttentionText.Summary"/> der
/// Eingabe (ordnet eine Freigabe ihrem Aufruf zu). Nur bei <c>Read</c>: <paramref name="FilePath"/> = <c>file_path</c> (streng gelesen, nicht leer, roh – der Tracker prüft ihn) und
/// <paramref name="Offset"/> = <c>offset</c> (nur als JSON-Ganzzahl).</summary>
public sealed record ToolUseSignal(string ToolUseId, string ToolName, string WaitKey, string? FilePath = null, int? Offset = null) : MainSignal;

/// <summary>Ein <c>tool_result</c>: Fehler, abgelehnt, unterbrochen (Annahme).</summary>
public sealed record ToolResultSignal(string ToolUseId, bool IsError, bool Rejected, bool Interrupted) : MainSignal;

/// <summary>Abbruchzeile „[Request interrupted by user for tool use]“ (<c>ForToolUse</c>) bzw. „[Request interrupted
/// by user]“.</summary>
public sealed record InterruptSignal(bool ForToolUse) : MainSignal;

/// <summary>Ausgabe eines lokalen Befehls <c>&lt;local-command-stdout&gt;</c>.</summary>
public sealed record LocalCommandSignal() : MainSignal;

/// <summary><c>message.usage</c> einer Antwort der Hauptsitzung. Eine Antwort kann in mehreren
/// Zeilen mit derselben <paramref name="MessageId"/> stehen; wer summiert, zählt je Kennung einmal.</summary>
public sealed record UsageSignal(string? MessageId, Usage Usage, string? Model) : MainSignal;

/// <summary>Markdown-Fassung von <c>/context</c>: Nutzerzeile mit <c>isMeta</c>, Text beginnt mit „## Context Usage“
/// (Claude Code 2.1.322; <see cref="ClaudeCockpit.Core.Usage.ContextReport"/>).</summary>
public sealed record ContextReportSignal(string Markdown, DateTimeOffset? At) : MainSignal;

/// <summary>Titel der Sitzung: Zeile <c>custom-title</c> mit <c>customTitle</c>
/// bzw. <c>ai-title</c> mit <c>aiTitle</c>
/// (Claudes Titel). Der Text ist roh aus Claudes Daten: nie ins Protokoll.</summary>
public sealed record TitleSignal(string Title, bool Custom) : MainSignal;

public sealed record TeammateMessageSignal() : MainSignal;

public sealed record TaskNotificationSignal() : MainSignal;

public sealed partial class MainTranscriptMonitor : IDisposable
{
    private const string InterruptedForToolUse = "[Request interrupted by user for tool use]";
    private const string Interrupted = "[Request interrupted by user]";
    internal const string InterruptedPrefix = "[Request interrupted by user";
    private const string LocalStdoutOpen = "<local-command-stdout>";
    private const string LocalStdoutClose = "</local-command-stdout>";
    private const string CrossSessionMessage = "Another Claude session sent a message";
    private const string TeammateMessageTag = "<teammate-message";
    private const string TaskNotificationTag = "<task-notification>";
    private const string RejectedToolUseResult = "User rejected tool use";
    private static readonly string[] RejectedTexts =
    [
        "The user doesn't want to proceed with this tool use.",
        "Permission for this tool use was denied.",               // (2.1.293, 2.1.304)
    ];

    private readonly JsonlTailer _tailer;

    /// <param name="checkedPath">Pfad des Hauptprotokolls, der die Pfadregel schon bestanden hat (der Tracker prüft
    /// <c>transcript_path</c> über <c>CheckedPath</c>).</param>
    /// <param name="startAtEnd">true: ab der jetzigen Länge lesen (fortgesetzte Sitzung; die alten Zeilen beschreiben
    /// frühere Zustände); fehlt die Datei, ist die Länge 0.</param>
    public MainTranscriptMonitor(string checkedPath, bool startAtEnd)
    {
        ArgumentException.ThrowIfNullOrEmpty(checkedPath);
        Path = checkedPath;
        _tailer = new JsonlTailer(checkedPath, startAtEnd ? CurrentLength(checkedPath) : 0);
    }

    public string Path { get; }

    /// <summary>Signale aller seit dem letzten Aufruf vollständig geschriebenen Zeilen, in Reihenfolge. Wirft nie;
    /// einen Lesefehler fängt der <see cref="JsonlTailer"/> (Zeilen bis zum Fehler, der nächste Aufruf liest weiter).</summary>
    public IReadOnlyList<MainSignal> Read(DateTimeOffset now)
    {
        var lines = _tailer.ReadNewLines(now);
        if (lines.Count == 0) return [];
        var signals = new List<MainSignal>();
        foreach (var line in lines) signals.AddRange(ParseLine(line));
        return signals;
    }

    public void Dispose() => _tailer.Dispose();

    private static long CurrentLength(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    // --- Zeilen ---

    /// <summary>Signale einer Protokollzeile; rein, wirft nie. Kaputte, halbe und fremde Zeilen ergeben nichts.</summary>
    public static IReadOnlyList<MainSignal> ParseLine(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var signals = new List<MainSignal>();
            Collect(doc.RootElement, signals);
            return signals;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return []; // ArgumentException: rohes einsames Ersatzzeichen im Text (kein Escape)
        }
    }

    private static void Collect(JsonElement root, List<MainSignal> signals)
    {
        if (root.ValueKind != JsonValueKind.Object || root.Bool("isSidechain")) return;
        switch (root.StrictStr("type"))
        {
            case "assistant": CollectAssistant(root, signals); break;
            case "user": CollectUser(root, signals); break;
            case "system": CollectSystem(root, signals); break;
            case "attachment": CollectAttachment(root, signals); break;
            // Titel: Form wie im Archiv (ArchiveCatalog) und im Artefakt-Verzeichnis (ArtifactFileScan).
            case "custom-title":
                if (root.TextOf("customTitle") is { } custom) signals.Add(new TitleSignal(custom, Custom: true));
                break;
            case "ai-title":
                if (root.TextOf("aiTitle") is { } ai) signals.Add(new TitleSignal(ai, Custom: false));
                break;
        }
    }

    private static void CollectAssistant(JsonElement root, List<MainSignal> signals)
    {
        if (!root.TryGet("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;
        if (msg.TextOf("model") is { } model && !ModelNames.IsSynthetic(model)) signals.Add(new ModelSignal(model));
        if (root.TextOf("effort") is { } effort && EffortSignal.IsLevel(effort)) signals.Add(new EffortSignal(effort));
        if (msg.TryGet("usage", out var u) && u.ValueKind == JsonValueKind.Object && !ModelNames.IsSynthetic(msg.TextOf("model")))
            signals.Add(new UsageSignal(msg.TextOf("id"),
                new Usage(u.Long("input_tokens"), u.Long("cache_read_input_tokens"), u.Long("cache_creation_input_tokens"), u.Long("output_tokens")),
                msg.TextOf("model")));
        if (!msg.TryGet("content", out var content) || content.ValueKind != JsonValueKind.Array) return;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || block.StrictStr("type") != "tool_use") continue;
            if (!block.TryGet("id", out var idValue) || !idValue.TryGetString(out var id) || id.Length == 0) continue;
            var name = block.TextOf("name") ?? string.Empty;
            JsonElement? input = block.TryGet("input", out var i) ? i : null;
            var (path, offset) = name == "Read" && input is { } readInput ? ReadTarget(readInput) : (null, null);
            signals.Add(new ToolUseSignal(id, name, AttentionText.Summary(name, input), path, offset));
        }
    }

    /// <summary>Pfad und <c>offset</c> eines Read: <c>file_path</c> nur als gültiger, nicht leerer JSON-Text,
    /// <c>offset</c> nur als JSON-Ganzzahl (sonst null).</summary>
    private static (string? Path, int? Offset) ReadTarget(JsonElement input)
    {
        var path = input.TryGet("file_path", out var p) && p.TryGetString(out var s) && s.Length > 0 ? s : null;
        int? offset = input.TryGet("offset", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var n) ? n : null;
        return (path, offset);
    }

    private static void CollectUser(JsonElement root, List<MainSignal> signals)
    {
        if (!root.TryGet("message", out var msg) || msg.ValueKind != JsonValueKind.Object) return;
        if (!msg.TryGet("content", out var content)) return;
        if (content.ValueKind == JsonValueKind.String)
        {
            var text = content.GetStringOrReplacement();
            if (root.Bool("isMeta") && ContextReport.IsReportText(text))
            {
                DateTimeOffset? at = root.TextOf("timestamp") is { } ts && DateTimeOffset.TryParse(ts, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;
                signals.Add(new ContextReportSignal(text!, at));
                return;
            }
            CollectText(text, signals);
            if (IsTeammateMessage(text)) signals.Add(new TeammateMessageSignal());
            if (IsTaskNotification(text)) signals.Add(new TaskNotificationSignal());
            return;
        }
        if (content.ValueKind != JsonValueKind.Array) return;

        // Felder der Zeile (toolUseResult, toolDenialKind, permissionDecision) stehen je Zeile einmal: sie gelten nur,
        // wenn die Zeile genau ein tool_result hat.
        var results = 0;
        foreach (var block in content.EnumerateArray())
            if (block.ValueKind == JsonValueKind.Object && block.StrictStr("type") == "tool_result") results++;

        var teammate = false;
        var notification = false;
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object) continue;
            switch (block.StrictStr("type"))
            {
                case "tool_result":
                    if (ToolResult(root, block, lineFields: results == 1) is { } result) signals.Add(result);
                    break;
                case "text":
                    var blockText = block.TextOf("text");
                    CollectText(blockText, signals);
                    teammate |= IsTeammateMessage(blockText);
                    notification |= IsTaskNotification(blockText);
                    break;
            }
        }
        if (teammate) signals.Add(new TeammateMessageSignal());   // je Zeile höchstens eins
        if (notification) signals.Add(new TaskNotificationSignal());
    }

    /// <summary>Meldung eines Hintergrund-Agenten: Text enthält den Starttag <c>&lt;task-notification&gt;</c>.</summary>
    private static bool IsTaskNotification(string? text) =>
        !string.IsNullOrEmpty(text) && text.Contains(TaskNotificationTag, StringComparison.Ordinal);

    /// <summary>Nachricht eines Teammates bzw. einer anderen Sitzung an die Hauptsitzung:
    /// Text beginnt mit „Another Claude session sent a message“ oder enthält einen Starttag
    /// <c>&lt;teammate-message</c>. Mehr prüft das Signal nicht.</summary>
    private static bool IsTeammateMessage(string? text) =>
        !string.IsNullOrEmpty(text) &&
        (text.TrimStart().StartsWith(CrossSessionMessage, StringComparison.Ordinal) ||
         text.Contains(TeammateMessageTag, StringComparison.Ordinal));

    /// <summary>Anhang: nur der Wechsel von Ultracode, unabhängig von <c>reminderType</c> (full, carried nach dem
    /// Verdichten). <c>workflow_keyword_request</c> (Stichwort im Prompt) gilt nur für einen Zug und zählt nicht.</summary>
    private static void CollectAttachment(JsonElement root, List<MainSignal> signals)
    {
        if (!root.TryGet("attachment", out var attachment) || attachment.ValueKind != JsonValueKind.Object) return;
        switch (attachment.StrictStr("type"))
        {
            case "ultra_effort_enter": signals.Add(new UltracodeSignal(true)); break;
            case "ultra_effort_exit": signals.Add(new UltracodeSignal(false)); break;
        }
    }

    private static void CollectSystem(JsonElement root, List<MainSignal> signals)
    {
        if (root.StrictStr("subtype") != "local_command") return;
        if (root.TryGet("content", out var content) && content.ValueKind == JsonValueKind.String)
            CollectLocalCommand(content.GetStringOrReplacement(), signals);
    }

    /// <summary>Textinhalt einer user-Zeile: Abbruchzeile oder Ausgabe eines lokalen Befehls, je nur am
    /// Anfang – ein Prompt, der den Text bloß erwähnt, zählt nicht.</summary>
    private static void CollectText(string? text, List<MainSignal> signals)
    {
        if (string.IsNullOrEmpty(text)) return;
        var t = text.TrimStart();
        if (t.StartsWith(InterruptedForToolUse, StringComparison.Ordinal)) signals.Add(new InterruptSignal(true));
        else if (t.StartsWith(Interrupted, StringComparison.Ordinal)) signals.Add(new InterruptSignal(false));
        else CollectLocalCommand(t, signals);
    }

    private static void CollectLocalCommand(string? text, List<MainSignal> signals)
    {
        if (string.IsNullOrEmpty(text)) return;
        var t = text.TrimStart();
        if (!t.StartsWith(LocalStdoutOpen, StringComparison.Ordinal)) return;
        var output = t[LocalStdoutOpen.Length..];
        var close = output.IndexOf(LocalStdoutClose, StringComparison.Ordinal);
        if (close >= 0) output = output[..close];
        output = output.TrimStart();

        if (EffortOutput().Match(output) is { Success: true } effort) signals.Add(new EffortSignal(effort.Groups[1].Value));
        else if (ModelOutput().Match(output) is { Success: true } model && model.Groups[1].Value.Trim() is { Length: > 0 } display)
            signals.Add(new ModelSwitchSignal(display));
        if (UltracodeOutput().Match(output) is { Success: true } ultracode)
            signals.Add(new UltracodeSignal(ultracode.Groups[1].Value == "on"));
        signals.Add(new LocalCommandSignal());
    }

    private static ToolResultSignal? ToolResult(JsonElement root, JsonElement block, bool lineFields)
    {
        if (!block.TryGet("tool_use_id", out var idValue) || !idValue.TryGetString(out var id) || id.Length == 0) return null;
        var isError = block.Bool("is_error");
        var text = FirstResultText(block)?.TrimStart() ?? string.Empty;
        var interrupted = isError && text.StartsWith(InterruptedPrefix, StringComparison.Ordinal);
        return new ToolResultSignal(id, isError, IsRejected(root, isError, text, lineFields), interrupted);
    }

    /// <summary>
    /// Abgelehnt, in dieser Reihenfolge:
    /// <c>permissionDecision.decision</c> entscheidet, wenn vorhanden (<c>reject</c> → abgelehnt, auch durch eine Regel;
    /// sonst nicht); sonst <c>toolDenialKind</c> (jeder Wert), <c>toolUseResult</c> „User rejected tool use“ oder –
    /// nur mit <c>is_error</c> – der Text beginnt mit einem der festen Texte von Claude.
    /// </summary>
    internal static bool IsRejected(JsonElement root, bool isError, string text, bool lineFields)
    {
        if (lineFields)
        {
            if (root.TryGet("permissionDecision", out var decision) && decision.ValueKind == JsonValueKind.Object
                && decision.TryGet("decision", out var d) && d.TryGetString(out var value))
                return value == "reject";
            if (root.TextOf("toolDenialKind") is not null) return true;
            if (root.TryGet("toolUseResult", out var r) && r.TryGetString(out var resultText) && resultText == RejectedToolUseResult)
                return true;
        }
        return isError && RejectedTexts.Any(p => text.StartsWith(p, StringComparison.Ordinal));
    }

    /// <summary>Text eines tool_result: <c>content</c> als Text oder der erste Textblock der Liste.</summary>
    private static string? FirstResultText(JsonElement block)
    {
        if (!block.TryGet("content", out var c)) return null;
        if (c.ValueKind == JsonValueKind.String) return c.GetStringOrReplacement();
        if (c.ValueKind != JsonValueKind.Array) return null;
        foreach (var part in c.EnumerateArray())
            if (part.ValueKind == JsonValueKind.Object && part.StrictStr("type") == "text") return part.TextOf("text");
        return null;
    }

    [GeneratedRegex(@"^Set effort level to (low|medium|high|xhigh|max)\b", RegexOptions.CultureInvariant)]
    private static partial Regex EffortOutput();

    /// <summary>„Ultracode on (…)“ und „Ultracode off. …“ am Anfang oder als Zusatz „· Ultracode on“ einer Ausgabe von
    /// <c>/effort</c> bzw. <c>/model</c>.</summary>
    [GeneratedRegex(@"^(?:Set (?:effort level|model) to [^\r\n]*· )?Ultracode (on|off)\b", RegexOptions.CultureInvariant)]
    private static partial Regex UltracodeOutput();

    [GeneratedRegex(@"^Set model to `([^`]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex ModelOutput();
}
