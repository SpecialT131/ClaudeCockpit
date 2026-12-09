// ArtifactTranscriptReaderTests.cs – Nachlesen der Artefakt-Aufrufe aus Claudes Protokollen (Hauptprotokoll und subagents\)
// Stand: 2026-12-03
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactTranscriptReaderTests : IDisposable
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";

    private readonly TempDir _tmp = new();
    private string Main => _tmp.Combine("projects", "demo", "sess-1.jsonl");

    public void Dispose() => _tmp.Dispose();

    private static string Json(object o) => JsonSerializer.Serialize(o);

    private static string Use(string id, string name = "Artifact", string time = "2026-11-11T10:00:00.000Z", object? input = null) =>
        Json(new
        {
            type = "assistant", sessionId = "sess-1", timestamp = time,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input = input ?? new { file_path = @"C:\x\seite.html" } } } },
        });

    private static string Result(string id, string time = "2026-11-11T10:00:05.000Z", bool withResult = true) =>
        withResult
            ? Json(new
            {
                type = "user", sessionId = "sess-1", timestamp = time,
                message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = "Published C:\\x\\seite.html at " + Link + " (Version 1, version id x)" } } },
                toolUseResult = new { url = Link, path = @"C:\x\seite.html", artifact_id = Uuid, title = "Prüfung", updated = false, owned = true, version = "1-abcd" },
            })
            : Json(new
            {
                type = "user", sessionId = "sess-1", timestamp = time,
                message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = "Published C:\\x\\seite.html at " + Link } } },
            });

    private static string Blob(string id) =>
        Json(new { type = "api-request-blob", payload = "{\"tools\":[{\"name\":\"Artifact\"}] " + id + "}" });

    [Fact]
    public void Paart_tool_use_und_tool_result_mit_toolUseResult()
    {
        T.Append(Main, Use("t1"), Result("t1"));
        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);
        var c = Assert.Single(r.Calls);
        Assert.Equal("t1", c.Call.ToolUseId);
        Assert.Equal(Uuid, c.Call.Key);
        Assert.Equal("Prüfung", c.Call.Title);
        Assert.Equal(ArtifactChange.Created, c.Call.Change);
        Assert.Equal("sess-1", c.SessionId);
        Assert.Null(c.AgentId);
        Assert.Equal(1, r.Files);
    }

    [Fact]
    public void Doppelte_Zeilen_und_api_request_blob_ergeben_einen_Aufruf()
    {
        T.Append(Main, Use("t1"), Blob("t1"), Use("t1"), Result("t1", withResult: false), Blob("t1"), Result("t1"), Result("t1"));
        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);
        Assert.Equal("t1", Assert.Single(r.Calls).Call.ToolUseId);
    }

    [Fact]
    public void Ergebniszeile_ohne_Werkzeugnamen_wird_gepaart()
    {
        // Die user-Zeile trägt nur tool_use_id, weder „"Artifact“ noch den Namen der Docs-Werkzeuge.
        var line = Result("t1");
        Assert.DoesNotContain("\"Artifact", line);
        Assert.DoesNotContain("mcp__claude_ai_Claude_Docs__", line);
        T.Append(Main, Use("t1"), Result("t1"));
        Assert.Single(ArtifactTranscriptReader.Read(Main, CancellationToken.None).Calls);
    }

    [Fact]
    public void Zeit_aus_der_Ergebniszeile()
    {
        T.Append(Main, Use("t1", time: "2026-11-11T10:00:00.000Z"), Result("t1", time: "2026-11-11T10:00:07.000Z"));
        var c = Assert.Single(ArtifactTranscriptReader.Read(Main, CancellationToken.None).Calls);
        Assert.Equal(DateTimeOffset.Parse("2026-11-11T10:00:07.000Z"), c.At);
    }

    [Fact]
    public void Agentenprotokoll_liefert_AgentId()
    {
        T.Append(Main, T.UserText("Hauptsitzung"));
        var agent = _tmp.Combine("projects", "demo", "sess-1", "subagents", "agent-a1b2.jsonl");
        T.Append(agent, Use("t9"), Result("t9"));
        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);
        var c = Assert.Single(r.Calls);
        Assert.Equal("a1b2", c.AgentId);
        Assert.Equal(2, r.Files);
    }

    [Fact]
    public void Agentenordner_mit_unsicherer_Sitzungskennung_wird_nicht_gelesen()
    {
        // Pfadregel: der Sitzungsname geht nur mit Buchstaben, Ziffern, „_“ und „-“ in den abgeleiteten Pfad („sess.1“ hat einen Punkt).
        var main = _tmp.Combine("projects", "demo", "sess.1.jsonl");
        T.Append(main, T.UserText("Hauptsitzung"));
        T.Append(_tmp.Combine("projects", "demo", "sess.1", "subagents", "agent-a1b2.jsonl"), Use("t9"), Result("t9"));
        var r = ArtifactTranscriptReader.Read(main, CancellationToken.None);
        Assert.Empty(r.Calls);
        Assert.Equal(1, r.Files);
    }

    [Fact]
    public void Quickstart_im_Protokoll_liefert_Typen()
    {
        var use = Use("q1", input: new { action = "quickstart", intent = "other" });
        var res = Json(new
        {
            type = "user", sessionId = "sess-1", timestamp = "2026-11-11T10:00:01.000Z",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = "q1", content = "ok" } } },
            toolUseResult = new { quickstart = new { intent = "other", types = new[] { new { title = "Slides", type_url = "https://claude.ai/artifact/typ1" } } } },
        });
        T.Append(Main, use, res);
        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);
        var t = Assert.Single(r.Types);
        Assert.Equal("Slides", t.Title);
        Assert.Empty(r.Calls);
    }

    [Fact]
    public void Liest_nur_Zeilen_mit_Bezug_und_bricht_ab()
    {
        var lines = new List<string>();
        for (var i = 0; i < 10_000; i++) lines.Add(T.UserText("Zeile " + i));
        lines.Insert(100, Use("t1")); lines.Insert(101, Result("t1"));
        lines.Insert(5000, Use("t2")); lines.Insert(5001, Result("t2"));
        lines.Insert(9000, Use("t3")); lines.Insert(9001, Result("t3"));
        T.Append(Main, [.. lines]);
        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);
        Assert.Equal(3, r.Calls.Count);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelled = ArtifactTranscriptReader.Read(Main, cts.Token);
        Assert.Empty(cancelled.Calls);
        Assert.Empty(cancelled.Types);
    }

    [Fact]
    public void Kaputte_Zeile_wird_uebersprungen()
    {
        T.Append(Main, "{\"type\":\"assistant\", \"Artifact kaputt", Use("t1"), "{{ nicht json \"Artifact", Result("t1"));
        Assert.Single(ArtifactTranscriptReader.Read(Main, CancellationToken.None).Calls);
    }

    [Fact]
    public void Nachlesen_liefert_gelesen_und_verlinkt()
    {
        const string prompt = "Lies bitte https://claude.ai/artifact/Verlinkt1";
        var line = Json(new { type = "user", sessionId = "sess-1", timestamp = "2026-11-11T09:59:00.000Z", message = new { role = "user", content = prompt } });
        var read = Use("r1", input: new { action = "read", url = Link, path = "project/seite.html" });
        var readResult = Json(new
        {
            type = "user", sessionId = "sess-1", timestamp = "2026-11-11T10:00:05.000Z",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = "r1", content = "Read project/seite.html." } } },
            toolUseResult = new { file_read = new { saved_to = @"C:\tmp\seite.html", size_bytes = 10 } },
        });
        T.Append(Main, line, read, readResult);

        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);

        Assert.Equal(2, r.Calls.Count);
        var linked = r.Calls[0];
        Assert.Equal(ArtifactChange.Linked, linked.Call.Change);
        Assert.Equal("https://claude.ai/artifact/Verlinkt1", linked.Call.Url);
        Assert.Equal(ArtifactPromptLinks.RefId("sess-1", prompt, "https://claude.ai/artifact/Verlinkt1"), linked.Call.ToolUseId);
        Assert.Equal("sess-1", linked.SessionId);
        Assert.Equal(DateTimeOffset.Parse("2026-11-11T09:59:00.000Z"), linked.At);
        Assert.Equal(ArtifactChange.Read, r.Calls[1].Call.Change);
        Assert.Equal(Link, r.Calls[1].Call.Url);
    }

    [Fact]
    public void Link_im_Auftrag_an_einen_Agenten_zaehlt_nicht()
    {
        T.Append(Main, T.UserText("Hauptsitzung"));
        var agent = _tmp.Combine("projects", "demo", "sess-1", "subagents", "agent-a1b2.jsonl");
        T.Append(agent, Json(new { type = "user", isSidechain = true, sessionId = "sess-1", message = new { role = "user", content = "Lies https://claude.ai/artifact/Auftrag1" } }));
        Assert.Empty(ArtifactTranscriptReader.Read(Main, CancellationToken.None).Calls);
    }

    [Fact]
    public void Nennung_aus_Agentenprotokoll_kommt_mit_Agent()
    {
        T.Append(Main, T.UserText("Hauptsitzung ohne Link"));
        var agent = _tmp.Combine("projects", "demo", "sess-1", "subagents", "agent-a7.jsonl");
        const string text = "Fertig: https://claude.ai/artifact/Genannt1";
        T.Append(agent, Json(new
        {
            type = "assistant", sessionId = "sess-1", timestamp = "2026-12-03T10:00:00.000Z",
            message = new { role = "assistant", stop_reason = "end_turn", content = new object[] { new { type = "text", text } } },
        }));

        var r = ArtifactTranscriptReader.Read(Main, CancellationToken.None);

        var c = Assert.Single(r.Calls);
        Assert.Equal(ArtifactChange.Mentioned, c.Call.Change);
        Assert.Equal("a7", c.AgentId);
        Assert.Equal("sess-1", c.SessionId);
        Assert.Equal("https://claude.ai/artifact/Genannt1", c.Call.Url);
        Assert.Equal(ArtifactMentions.RefId("sess-1", text, "https://claude.ai/artifact/Genannt1"), c.Call.ToolUseId);
        Assert.Equal(2, r.Files);
    }

    [Fact]
    public void Fehlende_Datei_ergibt_leer()
    {
        var r = ArtifactTranscriptReader.Read(_tmp.Combine("gibt-es-nicht", "x.jsonl"), CancellationToken.None);
        Assert.Empty(r.Calls);
        Assert.Empty(r.Types);
        Assert.Equal(0, r.Files);
    }
}
