// AgentMeta.cs – Inhalt der .meta.json neben einem Agentenprotokoll (agent-<id>.meta.json)
// Stand: 2026-11-06
using System.Text.Json;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Agents;

public sealed record AgentMeta(
    string? Name,
    string? Description,
    string? AgentType,
    string? Color,
    string? TeamName,
    string? TaskKind,
    string? Model,
    string? WorktreeBranch,
    string? WorktreePath,
    string? WorkflowPhase,
    string? ToolUseId)
{
    /// <summary><c>isFork</c> = true: Fork eines Agenten (Archiv, Familie).</summary>
    public bool IsFork { get; init; }

    /// <summary><c>parentAgentId</c>: Agent-id (ohne „agent-“) des aufrufenden Agenten, bei verschachtelten Subagenten und
    /// Forks (echte Daten: 15 Metas, Messung 2026-11-06).</summary>
    public string? ParentAgentId { get; init; }

    /// <summary>
    /// Parst den Inhalt einer <c>.meta.json</c>; null bei kaputtem oder halbem JSON und wenn die Wurzel kein Objekt ist.
    /// Nur JSON-Texte zählen (Zahlen, Wahrheitswerte, Objekte → null), leere bzw. nur aus Leerraum bestehende Texte →
    /// null. Anzeigetexte ersetzend gelesen (einsames Ersatzzeichen → U+FFFD); Werte, die genau stimmen müssen
    /// (<c>toolUseId</c> als Kennung, <c>taskKind</c> als Vergleichswert, <c>worktreePath</c> als Pfad), streng: ein
    /// ungültiger Text gilt als fehlend. Ein BOM am Anfang wird übergangen. Wirft nie.
    /// </summary>
    public static AgentMeta? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            var m = doc.RootElement;
            if (m.ValueKind != JsonValueKind.Object) return null;
            return new AgentMeta(
                Name: Display(m, "name"),
                Description: Display(m, "description"),
                AgentType: Display(m, "agentType"),
                Color: Display(m, "color"),
                TeamName: Display(m, "teamName"),
                TaskKind: Exact(m, "taskKind"),
                Model: Display(m, "model"),
                WorktreeBranch: Display(m, "worktreeBranch"),
                WorktreePath: Exact(m, "worktreePath"),
                WorkflowPhase: Display(m, "workflowPhase"),
                ToolUseId: Exact(m, "toolUseId"))
            {
                IsFork = m.TryGet("isFork", out var fork) && fork.ValueKind == JsonValueKind.True,
                ParentAgentId = Exact(m, "parentAgentId"),
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            return null; // ArgumentException: rohes einsames Ersatzzeichen im Text (kein Escape)
        }
    }

    /// <summary>Pfad der Metadaten neben einem Protokoll: <c>…\agent-&lt;id&gt;.jsonl</c> →
    /// <c>…\agent-&lt;id&gt;.meta.json</c>. Reine Zeichenkettenarbeit; der Tracker prüft das Ergebnis mit der
    /// Pfadregel, bevor er liest.</summary>
    public static string MetaPathFor(string transcriptPath) => Path.ChangeExtension(transcriptPath, ".meta.json");

    private static string? Display(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.GetStringOrReplacement() is { } s && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static string? Exact(JsonElement m, string name) =>
        m.TryGet(name, out var v) && v.TryGetString(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
