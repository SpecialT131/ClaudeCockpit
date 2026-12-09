// SendMessageCallTests.cs – Zerleger der SendMessage-Hooks: Absender, Empfänger,
//                          Text oder Steuernachricht, Ergebnis aus tool_response
// Stand: 2026-10-28
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Messages;

namespace ClaudeCockpit.Core.Tests;

public sealed class SendMessageCallTests
{
    /// <summary>Hook aus rohem JSON – nur so lässt sich ein einsames Ersatzzeichen als Escape (<c>\ud800</c>) schicken.</summary>
    private static HookEvent RawHook(string json) =>
        HookEvent.TryParse("PreToolUse", Encoding.UTF8.GetBytes(json), DateTimeOffset.Now)
        ?? throw new InvalidOperationException("Hook-JSON ungültig");

    private static SendMessageCall? Raw(string toolInput) =>
        SendMessageCall.From(RawHook(
            $$"""{"hook_event_name":"PreToolUse","session_id":"sess-1","tool_name":"SendMessage","tool_use_id":"toolu_r","tool_input":{{toolInput}}}"""));

    [Fact]
    public void Hauptsitzung_an_laufenden_Teammate_Pre_und_Post()
    {
        const string text = "Also write alpha-extra.txt containing extra.";
        var pre = SendMessageCall.From(T.Send("PreToolUse", "alpha", text, summary: "Zusatzauftrag alpha-extra.txt", toolUseId: "toolu_01PG"));
        Assert.Equal(new SendMessageCall(null, "alpha", "Zusatzauftrag alpha-extra.txt", text, null, null, "toolu_01PG", null, null, false), pre);
        var post = SendMessageCall.From(T.Send("PostToolUse", "alpha", text, summary: "Zusatzauftrag alpha-extra.txt",
            toolUseId: "toolu_01PG", response: T.InboxResponse("alpha", "5e07a9b1-ae67-4a5e-855a-9b420b75181c")));
        Assert.Equal(("5e07a9b1-ae67-4a5e-855a-9b420b75181c", false, (string?)null, false),
                     (post!.MsgId, post.Queued, post.ResumedAgentId, post.ToLead));
    }

    [Fact]
    public void Teammate_an_Teammate_trägt_seine_agent_id()   // Abschnitt 3 (beta an alpha bzw. alpha an beta)
    {
        const string text = "Hallo beta, hier alpha. alpha.txt und alpha-extra.txt sind geschrieben. Wie geht es dir?";
        var hook = T.Send("PreToolUse", "beta", text, summary: "Antwort an beta", agentId: "aalpha-cff203da8f363c22", agentType: "alpha");
        Assert.Equal("Hallo beta, hier alpha. alpha.txt und alpha-extra.…", hook.ToolInput!.Value.GetProperty("content").GetString());
        var call = SendMessageCall.From(hook)!;
        Assert.Equal(("aalpha-cff203da8f363c22", "beta", text), (call.SenderAgentId, call.To, call.Text));
        Assert.NotEqual(hook.ToolInput!.Value.GetProperty("content").GetString(), call.Text);   // nie der gekürzte content

        var fromBeta = SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo alpha, hier beta.", summary: "Gruß an alpha senden",
            agentId: "abeta-408c51120d2b1db7", agentType: "beta", response: T.InboxResponse("alpha", "fde553f6", sender: "beta")))!;
        Assert.Equal(("abeta-408c51120d2b1db7", "alpha", "Gruß an alpha senden", "fde553f6"),
                     (fromBeta.SenderAgentId, fromBeta.To, fromBeta.Summary, fromBeta.MsgId));

        Assert.Equal("a1", SendMessageCall.From(T.Send("PreToolUse", "alpha", "x", agentId: "agent-a1"))!.SenderAgentId);
        Assert.Null(SendMessageCall.From(T.Send("PreToolUse", "alpha", "x", agentId: "  "))!.SenderAgentId);
    }

    [Fact]
    public void An_den_Lead()   // Abschnitt 3: „team-lead“ gemessen, „main“ laut Werkzeugbeschreibung
    {
        foreach (var (to, toLead) in new[] { ("team-lead", true), ("main", true), ("alpha", false), ("a85f816def3e3d17f", false), ("Team-Lead", false) })
        {
            var call = SendMessageCall.From(T.Send("PreToolUse", to, "Hallo", agentId: "aalpha-cff203da8f363c22"))!;
            Assert.Equal((to, toLead), (call.To, call.ToLead));
        }
    }

    [Fact]
    public void Laufender_Subagent_bekommt_Message_queued()   // Abschnitt 4 (S, t = 11,67)
    {
        const string id = "a85f816def3e3d17f";
        var hook = T.Send("PostToolUse", id, "Also write extra.txt containing extra.", response: T.QueuedResponse(id));
        var call = SendMessageCall.From(hook)!;
        Assert.Equal((true, (string?)null, (string?)null, id), (call.Queued, call.ResumedAgentId, call.MsgId, call.To));
        Assert.Equal("agent", T.Send("PreToolUse", id, "x").ToolInput!.Value.GetProperty("recipient_kind").GetString());
    }

    [Fact]
    public void Fertiger_Subagent_wird_fortgesetzt()   // Abschnitt 4
    {
        const string id = "a85f816def3e3d17f";
        var call = SendMessageCall.From(T.Send("PostToolUse", id, "Noch etwas", response: T.ResumedResponse(id)))!;
        Assert.Equal((id, false, (string?)null), (call.ResumedAgentId, call.Queued, call.MsgId));

        var revivedOnly = SendMessageCall.From(T.Send("PostToolUse", id, "Noch etwas",
            response: new { success = true, message = "Resuming agent a85f816", revivedAgentId = id }))!;
        Assert.Equal(id, revivedOnly.ResumedAgentId);

        Assert.Equal("a85f", SendMessageCall.From(T.Send("PostToolUse", "agent-a85f", "x", response: T.ResumedResponse("agent-a85f")))!.ResumedAgentId);
        Assert.Equal("a85f", SendMessageCall.From(T.Send("PostToolUse", "a85f", "x",
            response: new { success = true, resumedAgentId = 7, revivedAgentId = "agent-a85f" }))!.ResumedAgentId);   // keine Zahl als Kennung
    }

    [Fact]
    public void Steuernachrichten_als_Objekt()   // Abschnitt 7 (T, Herunterfahren); Werte = DTO-Werte
    {
        static (string?, string?, bool?) Of(HookEvent e) => SendMessageCall.From(e) is { } c ? (c.Control, c.Text, c.Approve) : throw new Xunit.Sdk.XunitException("null");

        var request = T.Send("PreToolUse", "alpha", T.ShutdownRequest("Team wird beendet"), summary: "Herunterfahren");
        Assert.Equal("Team wird beendet", request.ToolInput!.Value.GetProperty("content").GetString());
        Assert.Equal(("shutdown-request", "Team wird beendet", (bool?)null), Of(request));
        Assert.Equal(("shutdown-request", "Team wird beendet", (bool?)null), Of(T.Send("PostToolUse", "alpha", T.ShutdownRequest("Team wird beendet"),
            response: new { success = true, message = "Shutdown request sent to alpha. Request ID: shutdown-1@alpha", request_id = "shutdown-1@alpha", target = "alpha" })));

        const string alpha = "aalpha-cff203da8f363c22";
        var approved = T.Send("PreToolUse", "team-lead", T.ShutdownResponse("shutdown-1@alpha", true), agentId: alpha, agentType: "alpha");
        Assert.True(approved.ToolInput!.Value.GetProperty("approve").GetBoolean());   // auch oben in tool_input, ohne content
        Assert.False(approved.ToolInput!.Value.TryGetProperty("content", out _));
        Assert.Equal(("shutdown-approved", (string?)null, (bool?)true), Of(approved));
        Assert.Equal(("shutdown-rejected", "mitten in der Arbeit", (bool?)false),
                     Of(T.Send("PreToolUse", "team-lead", T.ShutdownResponse("shutdown-1@alpha", false, "mitten in der Arbeit"), agentId: alpha)));
        Assert.Equal(("shutdown-rejected", (string?)null, (bool?)null),
                     Of(T.Send("PreToolUse", "team-lead", T.ShutdownResponse("shutdown-1@alpha", null), agentId: alpha)));
        Assert.Equal(("shutdown-rejected", (string?)null, (bool?)null),
                     Of(T.Send("PreToolUse", "team-lead", new { type = "shutdown_response", request_id = "r", approve = "true" }, agentId: alpha)));

        // Andere Objekte: nie JSON-Text als Text
        Assert.Equal(((string?)null, (string?)null, (bool?)null),
                     Of(T.Send("PreToolUse", "team-lead", new { type = "plan_approval_response", request_id = "r", approve = true }, agentId: alpha)));
        Assert.Equal(((string?)null, (string?)null, (bool?)null), Of(T.Send("PreToolUse", "alpha", new { reason = "ohne type" })));
        Assert.Equal(((string?)null, (string?)null, (bool?)null), Of(T.Send("PreToolUse", "alpha", new { type = 5, reason = "x" })));
        Assert.Equal(((string?)null, (string?)null, (bool?)null), Of(T.Send("PreToolUse", "alpha", new[] { "a", "b" })));
    }

    [Fact]
    public void tool_response_als_JSON_Text_und_Fehler()
    {
        var asText = SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo",
            response: JsonSerializer.Serialize(T.InboxResponse("alpha", "m-1"))))!;
        Assert.Equal(("m-1", false), (asText.MsgId, asText.Queued));

        var error = SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo", response: "Error: No agent named alpha"))!;
        Assert.Equal(((string?)null, false, (string?)null, "Hallo"), (error.MsgId, error.Queued, error.ResumedAgentId, error.Text));

        Assert.Null(SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo", response: new { success = false, message = "Message queued for delivery" })));
        Assert.NotNull(SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo", response: new { success = "false" })));   // nur JSON false
        Assert.NotNull(SendMessageCall.From(T.Send("PostToolUse", "alpha", "Hallo", response: new[] { 1, 2 })));
    }

    [Fact]
    public void Texte_ersetzend_Kennungen_streng()
    {
        var replaced = Raw("""{"to":"alpha","summary":"a\ud800","message":"a\ud800"}""")!;
        Assert.Equal(("a�", "a�"), (replaced.Summary, replaced.Text));

        Assert.Null(Raw("""{"to":"alpha","summary":"","message":"x"}""")!.Summary);
        Assert.Null(Raw("""{"to":"alpha","summary":"  ","message":"x"}""")!.Summary);
        Assert.Null(Raw("""{"to":"alpha","summary":5,"message":"x"}""")!.Summary);
        Assert.Equal("", Raw("""{"to":"alpha","message":""}""")!.Text);
        Assert.Null(Raw("""{"to":"alpha","content":"Hallo"}""")!.Text);   // nur content (gekürzt) zählt nicht
        Assert.Null(Raw("""{"to":"alpha","message":42}""")!.Text);

        Assert.Null(Raw("""{"message":"x"}"""));
        Assert.Null(Raw("""{"to":"","message":"x"}"""));
        Assert.Null(Raw("""{"to":"   ","message":"x"}"""));
        Assert.Null(Raw("""{"to":5,"message":"x"}"""));
        Assert.Null(Raw("""{"to":"a\ud800","message":"x"}"""));

        var strictIds = SendMessageCall.From(RawHook(
            """{"hook_event_name":"PostToolUse","tool_name":"SendMessage","tool_input":{"to":"a1","message":"x"},"tool_response":{"success":true,"msg_id":"m\ud800","resumedAgentId":"a\ud800","revivedAgentId":"a1","message":"Message queued for delivery\ud800"}}"""))!;
        Assert.Equal(((string?)null, "a1", false), (strictIds.MsgId, strictIds.ResumedAgentId, strictIds.Queued));
        Assert.Null(SendMessageCall.From(RawHook(
            """{"hook_event_name":"PostToolUse","tool_name":"SendMessage","tool_input":{"to":"a1","message":"x"},"tool_response":{"msg_id":""}}"""))!.MsgId);

        var shutdown = Raw("""{"to":"team-lead","message":{"type":"shutdown_response","approve":false,"reason":"r\ud800"}}""")!;
        Assert.Equal(("shutdown-rejected", "r�"), (shutdown.Control, shutdown.Text));
        Assert.Null(Raw("""{"to":"team-lead","message":{"type":"shutdown_request\ud800","reason":"x"}}""")!.Control);
    }

    [Fact]
    public void Andere_Ereignisse_ergeben_null()
    {
        Assert.Null(SendMessageCall.From(T.Hook("PreToolUse", new { hook_event_name = "PreToolUse", tool_name = "Agent", tool_input = new { to = "alpha", message = "x" } })));
        Assert.Null(SendMessageCall.From(T.Hook("SubagentStart", new { hook_event_name = "SubagentStart", tool_name = "SendMessage", tool_input = new { to = "alpha", message = "x" } })));
        Assert.Null(SendMessageCall.From(T.Hook("PreToolUse", new { hook_event_name = "PreToolUse", tool_name = "SendMessage" })));
        Assert.Null(SendMessageCall.From(T.Hook("PreToolUse", new { hook_event_name = "PreToolUse", tool_name = "SendMessage", tool_input = "{\"to\":\"alpha\"}" })));
        Assert.Null(SendMessageCall.From(T.Hook("PreToolUse", new { hook_event_name = "PreToolUse", tool_name = "SendMessage", tool_input = new[] { "alpha" } })));
        Assert.Null(SendMessageCall.From(T.Hook("PreToolUse", new { hook_event_name = "PreToolUse", tool_name = "sendmessage", tool_input = new { to = "alpha", message = "x" } })));
    }
}
