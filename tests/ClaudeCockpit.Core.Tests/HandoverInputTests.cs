// Zweck: nur oberste Ebene, nur Strings, große tool_response, zu tiefe Verschachtelung stumm.
// Stand: 2026-12-21
using System.Text;
using ClaudeCockpit.Core.Handover;

namespace ClaudeCockpit.Core.Tests;

public sealed class HandoverInputTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void TryRead_oberste_Ebene()
    {
        var r = HandoverInput.TryRead(B("{\"hook_event_name\":\"PostToolUse\",\"session_id\":\"s1\",\"agent_id\":\"a1\",\"source\":\"x\"}"));
        Assert.Equal(new HandoverInput("PostToolUse", "s1", "a1", "x"), r);

        var number = HandoverInput.TryRead(B("{\"hook_event_name\":\"Stop\",\"session_id\":5}"));
        Assert.Equal(new HandoverInput("Stop", null, null, null), number);

        Assert.Null(HandoverInput.TryRead(B("[1]")));
        Assert.Null(HandoverInput.TryRead(B("{\"session_id\":\"s1\"}")));
        Assert.Null(HandoverInput.TryRead(B("{")));
        Assert.Null(HandoverInput.TryRead([]));
    }

    [Fact]
    public void TryRead_findet_agent_id_hinter_großer_tool_response()
    {
        var big = new string('x', 2 * 1024 * 1024);
        var json = "{\"hook_event_name\":\"PostToolUse\",\"tool_response\":{\"a\":\"" + big + "\",\"b\":[{\"c\":[1,2,{\"d\":null}]}]},\"agent_id\":\"a1\"}";
        Assert.Equal("a1", HandoverInput.TryRead(B(json))!.AgentId);
    }

    [Fact]
    public void Verschachteltes_agent_id_zählt_nicht()
    {
        var r = HandoverInput.TryRead(B("{\"tool_input\":{\"agent_id\":\"x\"},\"session_id\":\"s1\",\"hook_event_name\":\"PreToolUse\"}"));
        Assert.Null(r!.AgentId);
        Assert.Equal("s1", r.SessionId);
    }

    [Fact]
    public void Zu_tiefe_Verschachtelung_stumm_ohne_Ausnahme()
    {
        var deep = new string('[', 100) + new string(']', 100);
        var json = "{\"hook_event_name\":\"PostToolUse\",\"tool_response\":" + deep + "}";
        Assert.Null(HandoverInput.TryRead(B(json)));
    }
}
