// WorkFileEvents.cs – Datei-Ereignisse der Workfiles: Änderungen aus dem Hook PostToolUse Edit|Write|NotebookEdit und
//                     Lesezugriffe aus den Protokollen (Read), als Eingabe für WorkFileTracker
// Stand: 2026-11-11
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Files;

/// <summary>Eine Änderung einer Datei (Edit, Write, NotebookEdit) aus dem Hook.</summary>
public sealed record WorkFileChange(string AgentId, string? SessionId, string? ToolUseId, string Tool, string RawPath,
    string? WriteType /* "create" | "update" */, bool Staged, IReadOnlyList<PatchHunk>? Patch, string? CreatedContent, DateTimeOffset At);

/// <summary>Ein Lesezugriff.</summary>
public sealed record WorkFileRead(string AgentId, string? SessionId, string? ToolUseId, string RawPath, int? Offset, DateTimeOffset At);

public static class WorkFileEvents
{
    /// <summary>
    /// <c>PostToolUse</c> mit <c>tool_name</c> Edit, Write oder NotebookEdit → Änderung, sonst null. <c>tool_response</c>
    /// muss ein Objekt sein (ein Fehlertext ergibt null) und darf kein nicht leeres <c>error</c> tragen. Pfad streng
    /// gelesen: der erste gültige, nicht leere Wert aus <c>tool_input.file_path</c> und <c>tool_response.filePath</c>; keiner → null. <c>AgentId</c> ohne „agent-“, ohne
    /// <c>agent_id</c> „main“. <c>WriteType</c> nur „create“/„update“ eines Write; <c>Staged</c> nur bei JSON
    /// <c>true</c>; <c>Patch</c> aus <c>structuredPatch</c> (NotebookEdit: null). <c>CreatedContent</c> nur bei
    /// „create“ ohne Patch (fehlend oder leer): <c>tool_input.content</c> ganz, ersetzend gelesen.
    /// </summary>
    public static WorkFileChange? FromHook(HookEvent e, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.EventName != "PostToolUse" || e.ToolName is not { } tool || tool is not ("Edit" or "Write" or "NotebookEdit")) return null;
        if (e.ToolResponse is not { ValueKind: JsonValueKind.Object } response || HasError(response)) return null;

        var notebook = tool == "NotebookEdit";
        var input = e.ToolInput ?? default;
        var path = PathOf(input, notebook ? "notebook_path" : "file_path") ?? PathOf(response, notebook ? "notebook_path" : "filePath");
        if (path is null) return null;

        var writeType = tool == "Write" && response.TryGet("type", out var t) && t.TryGetString(out var type) && type is "create" or "update"
            ? type
            : null;
        var patch = notebook ? null : PatchHunk.ListFrom(response);
        var created = writeType == "create" && patch is not { Count: > 0 } && input.TryGet("content", out var c)
            ? c.GetStringOrReplacement()
            : null;

        return new WorkFileChange(
            AgentId: AgentTracker.NormalizeAgentId(e.AgentId) ?? "main",
            SessionId: NullIfEmpty(e.SessionId),
            ToolUseId: NullIfEmpty(e.ToolUseId),
            Tool: tool,
            RawPath: path,
            WriteType: writeType,
            Staged: response.Bool("staged"),
            Patch: patch,
            CreatedContent: created,
            At: now);
    }

    /// <summary>Pfad streng gelesen (<see cref="Json.TryGetString"/>); fehlend, kein Text, ungültiger Text oder nur
    /// Leerraum → null.</summary>
    private static string? PathOf(JsonElement container, string name) =>
        container.TryGet(name, out var v) && v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    /// <summary>Ein <c>error</c>, das etwas meldet: nicht leerer Text (ersetzend) oder ein anderer Wert außer
    /// <c>null</c> und <c>false</c>.</summary>
    private static bool HasError(JsonElement response)
    {
        if (!response.TryGet("error", out var error)) return false;
        return error.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(error.GetStringOrReplacement()),
            JsonValueKind.Null or JsonValueKind.False or JsonValueKind.Undefined => false,
            _ => true,
        };
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;
}
