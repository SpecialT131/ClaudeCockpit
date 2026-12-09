// SendMessageCall.cs – Zerleger der Hooks PreToolUse/PostToolUse von SendMessage
// Zweck: Liest Absender (agent_id oder Hauptsitzung), Empfänger (to: Name, Agent-Kennung, „team-lead“ oder „main“),
//        summary, message als Text oder als Steuernachricht (shutdown_request/shutdown_response mit approve), die
//        tool_use_id und aus tool_response die Spuren der Zustellung (msg_id, „Message queued for delivery …“,
//        resumedAgentId/revivedAgentId). Grundlage für den ↪ und die Steuernachrichten im MessageLog.
// Stand: 2026-10-28
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Messages;

/// <summary>Ein Aufruf von <c>SendMessage</c>, zerlegt aus seinem Pre- oder Post-Hook.</summary>
/// <param name="SenderAgentId">Absender: <c>agent_id</c> des Hooks ohne „agent-“ (wie <c>AgentSummary.Id</c>);
/// null = Hauptsitzung.</param>
/// <param name="To">Empfänger roh aus <c>to</c>: Name eines Teammates, Agent-Kennung, „team-lead“ oder „main“; nie
/// leer.</param>
/// <param name="Summary">Zusammenfassung aus <c>summary</c> (ersetzend); leer oder nur Leerraum → null.</param>
/// <param name="Text">Text aus <c>message</c>, wenn es ein Text ist (ersetzend, auch ""); bei einer Steuernachricht
/// deren <c>reason</c> (oder null); sonst null.</param>
/// <param name="Control">„shutdown-request“, „shutdown-approved“, „shutdown-rejected“ (Werte von
/// <c>MessageItemDto.Control</c>) oder null.</param>
/// <param name="Approve">Nur bei <c>shutdown_response</c>: <c>approve</c> als JSON-Wahrheitswert; fehlt oder anders →
/// null (dann „shutdown-rejected“).</param>
/// <param name="ToolUseId"><c>tool_use_id</c> des Aufrufs.</param>
/// <param name="ResumedAgentId">Nur Post: <c>resumedAgentId</c>, sonst <c>revivedAgentId</c>, ohne „agent-“ – ein
/// fertiger Subagent wird mit der Nachricht fortgesetzt.</param>
/// <param name="MsgId">Nur Post: <c>msg_id</c> – die Nachricht liegt im Postfach eines Teammates.</param>
/// <param name="Queued">Nur Post: <c>message</c> der Antwort beginnt mit „Message queued for delivery“ – ein laufender
/// Subagent nimmt sie an seiner nächsten Werkzeugrunde auf.</param>
public sealed record SendMessageCall(string? SenderAgentId, string To, string? Summary, string? Text, string? Control,
    bool? Approve, string? ToolUseId, string? ResumedAgentId, string? MsgId, bool Queued)
{
    /// <summary>Wert von <see cref="Control"/> für eine Anfrage zum Herunterfahren.</summary>
    public const string ShutdownRequest = "shutdown-request";
    /// <summary>Wert von <see cref="Control"/> für eine Zusage.</summary>
    public const string ShutdownApproved = "shutdown-approved";
    /// <summary>Wert von <see cref="Control"/> für eine Absage (auch ohne gültiges <c>approve</c>).</summary>
    public const string ShutdownRejected = "shutdown-rejected";

    private const string QueuedPrefix = "Message queued for delivery";

    /// <summary>Die Nachricht geht an die Hauptsitzung: <c>to</c> ist „team-lead“ (gemessen) oder „main“; Groß-/Kleinschreibung zählt.</summary>
    public bool ToLead => To is "team-lead" or "main";

    /// <summary>
    /// Zerlegt einen Hook <c>PreToolUse</c> oder <c>PostToolUse</c> mit <c>tool_name</c> „SendMessage“; jedes andere
    /// Ereignis, ein <c>tool_input</c>, das kein Objekt ist, oder ein fehlendes, leeres oder ungültiges <c>to</c> ergibt
    /// null. Ebenso null bei einem <c>tool_response</c>-Objekt mit <c>success</c> genau <c>false</c> (nichts gesendet).
    /// Ein <c>tool_response</c>, das kein Objekt ist (etwa „Error: …“), lässt <see cref="MsgId"/>,
    /// <see cref="Queued"/> und <see cref="ResumedAgentId"/> leer.
    /// </summary>
    public static SendMessageCall? From(HookEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.EventName is not ("PreToolUse" or "PostToolUse") || e.ToolName != "SendMessage") return null;
        if (e.ToolInput is not { ValueKind: JsonValueKind.Object } input) return null;
        if (Exact(input, "to") is not { } to || string.IsNullOrWhiteSpace(to)) return null;

        string? text = null, control = null;
        bool? approve = null;
        if (input.TryGet("message", out var message))
        {
            if (message.ValueKind == JsonValueKind.String)
            {
                text = message.GetStringOrReplacement();
            }
            else if (message.ValueKind == JsonValueKind.Object)
            {
                switch (Exact(message, "type"))
                {
                    case "shutdown_request":
                        control = ShutdownRequest;
                        text = Reason(message);
                        break;
                    case "shutdown_response":
                        approve = message.TryGet("approve", out var a) && a.ValueKind is JsonValueKind.True or JsonValueKind.False
                            ? a.ValueKind == JsonValueKind.True
                            : null;
                        control = approve == true ? ShutdownApproved : ShutdownRejected;
                        text = Reason(message);
                        break;
                }
            }
        }

        string? resumed = null, msgId = null;
        var queued = false;
        if (e.ToolResponse is { ValueKind: JsonValueKind.Object } response)
        {
            if (response.TryGet("success", out var success) && success.ValueKind == JsonValueKind.False) return null;
            resumed = AgentTracker.NormalizeAgentId(Exact(response, "resumedAgentId"))
                      ?? AgentTracker.NormalizeAgentId(Exact(response, "revivedAgentId"));
            msgId = Exact(response, "msg_id") is { } id && !string.IsNullOrWhiteSpace(id) ? id : null;
            queued = Exact(response, "message") is { } m && m.StartsWith(QueuedPrefix, StringComparison.Ordinal);
        }

        return new SendMessageCall(
            SenderAgentId: AgentTracker.NormalizeAgentId(e.AgentId),
            To: to,
            Summary: input.TextOf("summary"),
            Text: text,
            Control: control,
            Approve: approve,
            ToolUseId: e.ToolUseId,
            ResumedAgentId: resumed,
            MsgId: msgId,
            Queued: queued);
    }

    /// <summary>Feld als gültiger JSON-Text (streng); fehlt, kein Text oder einsames Ersatzzeichen → null.</summary>
    private static string? Exact(JsonElement o, string name) =>
        o.TryGet(name, out var v) && v.TryGetString(out var s) ? s : null;

    /// <summary><c>reason</c> einer Steuernachricht, ersetzend; kein Text → null.</summary>
    private static string? Reason(JsonElement message) =>
        message.TryGet("reason", out var r) ? r.GetStringOrReplacement() : null;
}
