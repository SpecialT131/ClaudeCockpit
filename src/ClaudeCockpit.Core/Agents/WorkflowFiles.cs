// WorkflowFiles.cs – Dateien eines Workflow-Laufs: Zeilen aus journal.jsonl, die Workflow-Datei wf_<lauf>.json, ihr Pfad
// Zweck: Rein, ohne Dateizugriff. Das Lesen der Dateien (Pfadregel,
//        Größe, FileShare) und die Wirkung im AgentTracker macht der Tracker.
//        - journal.jsonl im transcriptDir des Laufs: {"type":"launched"}, {"type":"started","key","agentId",
//          "label","phase"} – phase ist der Titel der Phase, kein Index –, {"type":"result","key","agentId","result"}
//          mit result als Text oder Objekt. agentId ist die Hook-agent_id.
//        - workflows\wf_<lauf>.json: entsteht erst am Ende des Laufs; status, totalTokens, totalToolCalls,
//          durationMs, phases[] (title, detail). workflowProgress (phaseIndex dort 1-basiert) wird nicht gebraucht.
//        Format undokumentiert: unbekannte Felder werden ignoriert, falsche Typen gelten als
//        fehlend, halb geschriebene Zeilen und Dateien ergeben null.
// Stand: 2026-12-06
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Agents;

/// <summary>Eine Zeile aus <c>journal.jsonl</c>. <see cref="Phase"/> = <c>phase</c> als Text (Titel),
/// <see cref="PhaseIndex"/> = <c>phase</c> als ganze Zahl (roh, nie beobachtet); <see cref="Result"/> = <c>result</c>
/// als Text bzw. kompaktes JSON, gekürzt wie <see cref="TranscriptLine.MaxResultChars"/>.</summary>
public sealed record JournalEntry(string Type, string? AgentId, string? Key, string? Label, string? Phase, int? PhaseIndex, string? Result);

/// <summary>Endstand eines Laufs aus <c>wf_&lt;lauf&gt;.json</c>; fehlende oder falsche Werte sind null,
/// <see cref="Phases"/> ist nie null.</summary>
public sealed record WorkflowTotals(string? Status, long? TotalTokens, int? TotalToolCalls, long? DurationMs, IReadOnlyList<WorkflowPhase> Phases);

public static class WorkflowFiles
{
    /// <summary>
    /// Eine Zeile aus <c>journal.jsonl</c>; null bei leerer, kaputter oder halb geschriebener Zeile, wenn die Wurzel
    /// kein Objekt ist oder <c>type</c> kein nicht leerer, gültiger Text ist. Unbekannte Typen ergeben einen Eintrag
    /// (der Tracker übergeht sie). Kennungen streng (<c>agentId</c>, <c>key</c>: nur gültige JSON-Texte, sonst null;
    /// <c>agentId</c> roh, normalisiert wird im Tracker), Anzeigetexte ersetzend (<c>label</c>, <c>phase</c>; einsames
    /// Ersatzzeichen → U+FFFD; leer bzw. nur Leerraum → null). <c>phase</c> als ganze Zahl (Int32) → <c>PhaseIndex</c>,
    /// jede andere Zahl → beides null. <c>result</c>: Text ersetzend, sonst <see cref="Json.Compact"/> (Objekt, Array,
    /// Zahl, Wahrheitswert), JSON <c>null</c> oder fehlend → null; länger als <see cref="TranscriptLine.MaxResultChars"/>
    /// → gekürzt mit „\n… (gekürzt)“, nie mitten in einem Ersatzpaar. Ein BOM am Anfang wird übergangen. Wirft nie.
    /// </summary>
    public static JournalEntry? ParseJournalLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line.TrimStart('\uFEFF'));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var type = Exact(root, "type");
            if (type is null) return null;

            string? phase = null;
            int? phaseIndex = null;
            if (root.TryGet("phase", out var p))
            {
                if (p.ValueKind == JsonValueKind.Number) phaseIndex = p.TryGetInt32(out var i) ? i : null;
                else phase = Display(p);
            }

            string? result = null;
            if (root.TryGet("result", out var r) && r.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                result = CutResult(r.ValueKind == JsonValueKind.String ? r.GetStringOrReplacement() ?? string.Empty : Json.Compact(r));

            return new JournalEntry(
                Type: type,
                AgentId: Exact(root, "agentId"),
                Key: Exact(root, "key"),
                Label: root.TryGet("label", out var l) ? Display(l) : null,
                Phase: phase,
                PhaseIndex: phaseIndex,
                Result: result);
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null; // ArgumentException: rohes einsames Ersatzzeichen im Text (kein Escape)
        }
    }

    /// <summary>
    /// Inhalt von <c>wf_&lt;lauf&gt;.json</c>; null bei leerem, kaputtem oder halbem JSON und wenn die Wurzel kein
    /// Objekt ist. <c>status</c> nur als gültiger, nicht leerer Text; <c>totalTokens</c>, <c>totalToolCalls</c>,
    /// <c>durationMs</c> nur als nicht negative ganze JSON-Zahl (ein Text mit Ziffern zählt nicht), sonst null.
    /// <c>phases</c>: Objekte mit Text-<c>title</c> (optional Text-<c>detail</c>) und Texte als Titel, wie
    /// <see cref="WorkflowScriptMeta.ReadPhases"/>; anderes entfällt; kein Array → leer. Ein BOM wird übergangen. Wirft nie.
    /// </summary>
    public static WorkflowTotals? ParseStatus(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            var phases = new List<WorkflowPhase>();
            if (root.TryGet("phases", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        if (Display(item) is { } title) phases.Add(new WorkflowPhase(title, null));
                    }
                    else if (item.ValueKind == JsonValueKind.Object && item.TryGet("title", out var t)
                             && t.ValueKind == JsonValueKind.String && Display(t) is { } title)
                    {
                        var detail = item.TryGet("detail", out var d) && d.ValueKind == JsonValueKind.String ? Display(d) : null;
                        phases.Add(new WorkflowPhase(title, detail));
                    }
                }
            }

            var toolCalls = Count(root, "totalToolCalls");
            return new WorkflowTotals(
                Status: Exact(root, "status"),
                TotalTokens: Count(root, "totalTokens"),
                TotalToolCalls: toolCalls is <= int.MaxValue ? (int?)toolCalls : null,
                DurationMs: Count(root, "durationMs"),
                Phases: phases.ToArray());
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// Pfad der Workflow-Datei zu einem Lauf: <c>&lt;transcriptDir&gt;\..\..\..\workflows\&lt;runId&gt;.json</c>.
    /// null, wenn <paramref name="runId"/> die Zeichenregel des runKey nicht erfüllt
    /// (<see cref="WebMessageParser.IsValidRunKey"/>) oder <c>:</c> enthält (die Kennung geht in
    /// einen Dateinamen), wenn <paramref name="transcriptDir"/> kein voll qualifizierter Pfad ist oder keine drei Ebenen
    /// darüber hat. Ergebnis normalisiert (<c>..</c> aufgelöst, <c>\</c>), ohne Dateizugriff; vor dem Lesen geht es wie
    /// jeder Pfad aus Claudes Daten durch die Pfadregel (Tracker, <c>CheckedPath</c>). Wirft nie.
    /// </summary>
    public static string? StatusFilePath(string transcriptDir, string runId)
    {
        if (!WebMessageParser.IsValidRunKey(runId) || runId.Contains(':')) return null;
        if (string.IsNullOrEmpty(transcriptDir) || !Path.IsPathFullyQualified(transcriptDir)) return null;
        try
        {
            var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(transcriptDir));
            var session = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(dir)));
            return string.IsNullOrEmpty(session) ? null : Path.Combine(session, "workflows", runId + ".json");
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static string? Exact(JsonElement root, string name) =>
        root.TryGet(name, out var v) && v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static string? Display(JsonElement v) =>
        v.ValueKind == JsonValueKind.String && v.GetStringOrReplacement() is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static long? Count(JsonElement root, string name) =>
        root.TryGet(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= 0 ? n : null;

    /// <summary>Kürzt auf <see cref="TranscriptLine.MaxResultChars"/> Zeichen plus Hinweis; ein Ersatzpaar an der
    /// Grenze fällt ganz weg (kein einsames Ersatzzeichen).</summary>
    private static string CutResult(string text) => TextUtil.Truncate(text, TranscriptLine.MaxResultChars);
}
