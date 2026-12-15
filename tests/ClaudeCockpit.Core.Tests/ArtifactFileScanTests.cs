// ArtifactFileScanTests.cs – Bezüge und Sitzungsfakten aus einem Protokoll ab einem Versatz
// Stand: 2026-12-15
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactFileScanTests
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";
    private const string Cwd = @"C:\proj";

    private static readonly UTF8Encoding Utf8 = new(false);

    private static string Json(object o) => JsonSerializer.Serialize(o);

    private static string Use(string id, object input, string time, string name = "Artifact") =>
        Json(new
        {
            type = "assistant", sessionId = "s1", cwd = Cwd, timestamp = time,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input } } },
        });

    private static string Res(string id, object toolUseResult, string text, string time, string cwd = Cwd) =>
        Json(new
        {
            type = "user", sessionId = "s1", cwd, timestamp = time,
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text } } },
            toolUseResult,
        });

    private static string Publish(string id, string t1, string t2) =>
        Use(id, new { file_path = @"C:\x\seite.html" }, t1) + "\n" +
        Res(id, new { url = Link, path = @"C:\x\seite.html", artifact_id = Uuid, title = "Seite", updated = false, seq = 1 },
            $"Published C:\\x\\seite.html at {Link} (Version 1, version id x)", t2);

    private static string Prompt(string text, string time, string cwd = Cwd) =>
        Json(new { type = "user", sessionId = "s1", cwd, timestamp = time, message = new { role = "user", content = text } });

    private static string Filler(int i) =>
        Json(new { type = "assistant", sessionId = "s1", timestamp = "2026-11-19T10:00:00.000Z", message = new { role = "assistant", content = new object[] { new { type = "text", text = "Zeile " + i + new string('x', 150) } } } });

    private static ArtifactScanResult Scan(string content, long from = 0, bool agent = false, string? agentId = null, CancellationToken ct = default)
    {
        using var stream = new MemoryStream(Utf8.GetBytes(content));
        return ArtifactFileScan.Scan(stream, from, agent, agentId, ct);
    }

    private static long Bytes(string s) => Utf8.GetByteCount(s);

    private static ArtifactScanResult ScanBytes(byte[] content, long from = 0)
    {
        using var stream = new MemoryStream(content);
        return ArtifactFileScan.Scan(stream, from, false, null, CancellationToken.None);
    }

    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    private static byte[] B(params string[] parts) => [.. parts.SelectMany(p => Utf8.GetBytes(p))];

    private static byte[] Cat(params byte[][] parts) => [.. parts.SelectMany(p => p)];

    /// <summary>Eingabe roh wie bei Claude: Umlaute und Emoji unmaskiert als UTF-8 (JsonSerializer maskierte sie als \uXXXX).</summary>
    private static string RawPrompt(string text, string time) =>
        $$$"""{"type":"user","sessionId":"s1","cwd":"C:\\proj","timestamp":"{{{time}}}","message":{"role":"user","content":"{{{text}}}"}}""";

    private static string Crlf(string lines) => lines.Replace("\n", "\r\n");

    private static string Fillers(int from, int count)
    {
        var sb = new StringBuilder();
        for (var i = from; i < from + count; i++) sb.Append(Filler(i)).Append('\n');
        return sb.ToString();
    }

    private static DateTimeOffset At(string s) => DateTimeOffset.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void Liest_publish_read_open_und_Link()
    {
        const string prompt = "Bitte schau https://claude.ai/artifact/L1?x=1 an";
        var content = string.Join("\n",
            Prompt(prompt, "2026-11-19T10:00:00.000Z"),
            Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z"),
            Use("r1", new { action = "read", url = Link, path = "project/seite.html" }, "2026-11-19T10:00:03.000Z"),
            Res("r1", new { file_read = new { saved_to = @"C:\tmp\seite.html", size_bytes = 10, content_type = "text/html" } },
                "Read project/seite.html.", "2026-11-19T10:00:04.000Z"),
            Use("o1", new { action = "open", url = Link }, "2026-11-19T10:00:05.000Z"),
            Res("o1", new { opened = true, url = Link, artifact_id = Uuid, title = "Seite", owned = true },
                $"Opened the Artifact at {Link} for the user. Nothing was published or changed.", "2026-11-19T10:00:06.000Z",
                cwd: @"C:\proj\unter")) + "\n";

        var r = Scan(content);

        Assert.Equal(4, r.Refs.Count);
        var linked = r.Refs[0];
        Assert.Equal(ArtifactChange.Linked, linked.Call.Change);
        Assert.Equal("https://claude.ai/artifact/L1", linked.Call.Url);
        Assert.Equal(ArtifactPromptLinks.RefId("s1", prompt, "https://claude.ai/artifact/L1"), linked.Call.ToolUseId);
        Assert.Equal(At("2026-11-19T10:00:00.000Z"), linked.At);

        Assert.Equal((ArtifactChange.Created, "p1", At("2026-11-19T10:00:02.000Z")), (r.Refs[1].Call.Change, r.Refs[1].Call.ToolUseId, r.Refs[1].At));
        Assert.Equal((ArtifactChange.Read, "r1", At("2026-11-19T10:00:04.000Z")), (r.Refs[2].Call.Change, r.Refs[2].Call.ToolUseId, r.Refs[2].At));
        Assert.Equal((ArtifactChange.Opened, "o1", At("2026-11-19T10:00:06.000Z")), (r.Refs[3].Call.Change, r.Refs[3].Call.ToolUseId, r.Refs[3].At));
        Assert.Equal(Uuid, r.Refs[3].Call.Key);
        Assert.Equal("Seite", r.Refs[3].Call.Title);

        Assert.All(r.Refs, x => Assert.Equal("s1", x.SessionId));
        Assert.All(r.Refs, x => Assert.Null(x.AgentId));
        Assert.Equal([Cwd, Cwd, Cwd, @"C:\proj\unter"], r.Refs.Select(x => x.Cwd));
        Assert.Equal(Bytes(content), r.ResumeOffset);
        Assert.Equal(Bytes(content), r.BytesRead);
    }

    [Fact]
    public void Fakten_der_Sitzung()
    {
        var content = string.Join("\n",
            """{"type":"queue-operation","operation":"enqueue","timestamp":"2026-11-19T08:00:00.000Z","sessionId":"s1","content":"Erste Frage"}""",
            Prompt("Erste Frage\nzweite Zeile", "2026-11-19T08:00:01.000Z"),
            Prompt("Zweite Frage", "2026-11-19T08:05:00.000Z", cwd: @"C:\anders"),
            """{"type":"custom-title","customTitle":"Mein Titel","sessionId":"s1"}""",
            """{"type":"ai-title","aiTitle":"KI-Titel 1","sessionId":"s1"}""",
            """{"type":"custom-title","customTitle":"Mein Titel 2","sessionId":"s1"}""",
            """{"type":"ai-title","aiTitle":"KI-Titel 2","sessionId":"s1"}""",
            Json(new { type = "assistant", sessionId = "s1", cwd = @"C:\anders", timestamp = "2026-11-19T09:30:00.000Z", message = new { role = "assistant", content = new object[] { new { type = "text", text = "Antwort" } } } }),
            """{"type":"last-prompt","lastPrompt":"Zweite Frage","sessionId":"s1"}""") + "\n";

        var f = Scan(content).Facts;

        Assert.NotNull(f);
        Assert.Equal("s1", f!.SessionId);
        Assert.Equal(Cwd, f.Cwd);
        Assert.Equal("Mein Titel 2", f.CustomTitle);
        Assert.Equal("KI-Titel 2", f.AiTitle);
        Assert.Equal("Erste Frage\nzweite Zeile", f.FirstPrompt);
        Assert.Equal(At("2026-11-19T08:00:00.000Z"), f.First);
        Assert.Equal(At("2026-11-19T09:30:00.000Z"), f.Last);
    }

    [Fact]
    public void Agentenprotokoll_traegt_AgentId_ohne_erste_Eingabe_und_ohne_Auftrag()
    {
        var content = string.Join("\n",
            Prompt("Lies https://claude.ai/artifact/Auftrag", "2026-11-19T10:00:00.000Z"),
            Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z")) + "\n";

        var r = Scan(content, agent: true, agentId: "a1");

        var x = Assert.Single(r.Refs);
        Assert.Equal(ArtifactChange.Created, x.Call.Change);
        Assert.Equal("a1", x.AgentId);
        Assert.Null(r.Facts!.FirstPrompt);
        Assert.Equal("s1", r.Facts.SessionId);
    }

    [Fact]
    public void Ab_Versatz_nur_Neues()
    {
        var first = Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z") + "\n";
        var r1 = Scan(first);
        Assert.Equal("p1", Assert.Single(r1.Refs).Call.ToolUseId);
        Assert.Equal(Bytes(first), r1.ResumeOffset);

        var second = first + Publish("p2", "2026-11-19T10:01:01.000Z", "2026-11-19T10:01:02.000Z") + "\n";
        var r2 = Scan(second, r1.ResumeOffset);
        Assert.Equal("p2", Assert.Single(r2.Refs).Call.ToolUseId);
        Assert.Equal(Bytes(second), r2.ResumeOffset);
        Assert.Equal(Bytes(second) - Bytes(first), r2.BytesRead);

        var r3 = Scan(second, r2.ResumeOffset);
        Assert.Empty(r3.Refs);
        Assert.Equal(r2.ResumeOffset, r3.ResumeOffset);
        Assert.Equal(0, r3.BytesRead);
    }

    [Fact]
    public void Halbe_letzte_Zeile_bleibt_fuer_den_naechsten_Lauf()
    {
        var head = Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z") + "\n";
        var line = Prompt("Nimm https://claude.ai/artifact/H1", "2026-11-19T10:00:03.000Z");

        // Claude schreibt gerade: die Zeile ist halb
        var r1 = Scan(head + line[..(line.Length / 2)]);
        Assert.Equal("p1", Assert.Single(r1.Refs).Call.ToolUseId);
        Assert.Equal(Bytes(head), r1.ResumeOffset);

        // ganze Zeile, aber noch ohne „\n“ (auch nicht mit „\r“ allein): zählt noch nicht
        var r2 = Scan(head + line, r1.ResumeOffset);
        Assert.Empty(r2.Refs);
        Assert.Equal(Bytes(head), r2.ResumeOffset);
        var r3 = Scan(head + line + "\r", r1.ResumeOffset);
        Assert.Empty(r3.Refs);
        Assert.Equal(Bytes(head), r3.ResumeOffset);

        // fertig geschrieben: der Bezug kommt genau einmal
        var done = head + line + "\r\n";
        var r4 = Scan(done, r3.ResumeOffset);
        Assert.Equal(ArtifactChange.Linked, Assert.Single(r4.Refs).Call.Change);
        Assert.Equal(Bytes(done), r4.ResumeOffset);
    }

    [Fact]
    public void Offener_Aufruf_haelt_den_Versatz()
    {
        var before = Prompt("Hallo", "2026-11-19T10:00:00.000Z") + "\n";
        var use = Use("t1", new { file_path = @"C:\x\seite.html" }, "2026-11-19T10:00:01.000Z") + "\n";
        var after = Prompt("Weiter", "2026-11-19T10:00:02.000Z") + "\n";
        var content = before + use + after;

        var r1 = Scan(content);
        Assert.Empty(r1.Refs);
        Assert.True(r1.ResumeOffset <= Bytes(before), $"ResumeOffset {r1.ResumeOffset} liegt hinter dem offenen Aufruf");

        var grown = content + Res("t1", new { url = Link, artifact_id = Uuid, title = "Seite", updated = false, seq = 1 },
            $"Published at {Link}", "2026-11-19T10:00:09.000Z") + "\n";
        var r2 = Scan(grown, r1.ResumeOffset);
        var x = Assert.Single(r2.Refs);
        Assert.Equal("t1", x.Call.ToolUseId);
        Assert.Equal(At("2026-11-19T10:00:09.000Z"), x.At);
        Assert.Equal(Bytes(grown), r2.ResumeOffset);
        Assert.Single(r1.Refs.Concat(r2.Refs), y => y.Call.ToolUseId == "t1");
    }

    [Fact]
    public void Offener_Aufruf_ohne_Ergebnis_haelt_nicht_ewig()
    {
        // nach MaxOpenToolUseLines weiteren vollständigen Zeilen ohne Ergebnis ist der Aufruf vergessen
        const int max = ArtifactFileScan.MaxOpenToolUseLines;
        var before = Prompt("Hallo", "2026-11-19T10:00:00.000Z") + "\n";
        var use = Use("t1", new { file_path = @"C:\x\seite.html" }, "2026-11-19T10:00:01.000Z") + "\n";
        var res = Res("t1", new { url = Link, artifact_id = Uuid, title = "Seite", updated = false, seq = 1 },
            $"Published at {Link}", "2026-11-19T11:00:00.000Z") + "\n";

        // Ergebnis als letzte erlaubte weitere Zeile: zählt noch
        Assert.Equal("t1", Assert.Single(Scan(before + use + Fillers(0, max - 1) + res).Refs).Call.ToolUseId);

        // genau max weitere Zeilen ohne Ergebnis: noch offen, hält den Versatz
        Assert.Equal(Bytes(before), Scan(before + use + Fillers(0, max)).ResumeOffset);

        // eine Zeile mehr: vergessen – der Versatz rückt bis ans Ende, ein späteres Ergebnis zählt nicht
        var stale = before + use + Fillers(0, max + 1);
        Assert.Equal(Bytes(stale), Scan(stale).ResumeOffset);
        Assert.Empty(Scan(stale + res).Refs);
    }

    [Fact]
    public void Mehrbyte_UTF8_mit_BOM_und_CRLF_ab_Versatz_nur_Neues()
    {
        const string first = "Prüfe äöü 🎤 erst ohne Link";
        const string linked1 = "Prüfe äöü 🎤 https://claude.ai/artifact/U1";
        var part1 = Crlf(string.Join("\n",
            RawPrompt(first, "2026-11-19T10:00:00.000Z"),
            RawPrompt(linked1, "2026-11-19T10:00:01.000Z"),
            Publish("p1", "2026-11-19T10:00:02.000Z", "2026-11-19T10:00:03.000Z")) + "\n");
        Assert.NotEqual(part1.Length, Utf8.GetByteCount(part1));   // wirklich Mehrbyte-Zeichen, Zeichen ≠ Bytes
        var bytes1 = Cat(Bom, B(part1));

        var r1 = ScanBytes(bytes1);
        Assert.Equal([ArtifactChange.Linked, ArtifactChange.Created], r1.Refs.Select(x => x.Call.Change));
        Assert.Equal(ArtifactPromptLinks.RefId("s1", linked1, "https://claude.ai/artifact/U1"), r1.Refs[0].Call.ToolUseId);
        Assert.Equal(first, r1.Facts!.FirstPrompt);
        Assert.Equal(bytes1.Length, r1.ResumeOffset);

        const string linked2 = "Noch ß und 🎤🎤 https://claude.ai/artifact/U2";
        var part2 = Crlf(RawPrompt(linked2, "2026-11-19T10:01:00.000Z") + "\n" +
            Publish("p2", "2026-11-19T10:01:01.000Z", "2026-11-19T10:01:02.000Z") + "\n");
        var bytes2 = Cat(bytes1, B(part2));

        var r2 = ScanBytes(bytes2, r1.ResumeOffset);
        Assert.Equal(2, r2.Refs.Count);
        Assert.Equal(ArtifactPromptLinks.RefId("s1", linked2, "https://claude.ai/artifact/U2"), r2.Refs[0].Call.ToolUseId);
        Assert.Equal("p2", r2.Refs[1].Call.ToolUseId);
        Assert.Equal(bytes2.Length, r2.ResumeOffset);
        Assert.Equal(Utf8.GetByteCount(part2), r2.BytesRead);
        Assert.Empty(ScanBytes(bytes2, r2.ResumeOffset).Refs);
    }

    [Fact]
    public void Halbe_Zeile_mitten_in_einem_Mehrbyte_Zeichen()
    {
        var head = Cat(Bom, B(Crlf(RawPrompt("äöü 🎤 vorab", "2026-11-19T10:00:00.000Z") + "\n" +
            Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z") + "\n")));
        const string text = "Schau 🎤 https://claude.ai/artifact/U3 äöü";
        var lineText = RawPrompt(text, "2026-11-19T10:00:03.000Z");
        var line = B(lineText);
        var cut = Utf8.GetByteCount(lineText[..lineText.IndexOf("🎤", StringComparison.Ordinal)]) + 2;   // mitten im Emoji

        var r1 = ScanBytes(Cat(head, line[..cut]));
        Assert.Equal("p1", Assert.Single(r1.Refs).Call.ToolUseId);
        Assert.Equal(head.Length, r1.ResumeOffset);

        var done = Cat(head, line, B("\r\n"));
        var r2 = ScanBytes(done, r1.ResumeOffset);
        var x = Assert.Single(r2.Refs);
        Assert.Equal(ArtifactChange.Linked, x.Call.Change);
        Assert.Equal(ArtifactPromptLinks.RefId("s1", text, "https://claude.ai/artifact/U3"), x.Call.ToolUseId);
        Assert.Equal(done.Length, r2.ResumeOffset);
    }

    [Fact]
    public void Abbruch_liefert_Teilergebnis()
    {
        var content = Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z") + "\n";
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var r = Scan(content, ct: cts.Token);
            Assert.Empty(r.Refs);
            Assert.Equal(0, r.ResumeOffset);
        }

        // Abbruch mitten im Lesen: was bis dahin gelesen wurde, zählt; der Rest kommt im nächsten Lauf
        var sb = new StringBuilder(content);
        for (var i = 0; i < 2000; i++) sb.Append(Filler(i)).Append('\n');
        var tail = Publish("p2", "2026-11-19T10:05:01.000Z", "2026-11-19T10:05:02.000Z") + "\n";
        var tailStart = Utf8.GetByteCount(sb.ToString());
        sb.Append(tail);
        var all = sb.ToString();

        using var cancel = new CancellationTokenSource();
        using var stream = new CancelAfterReads(new MemoryStream(Utf8.GetBytes(all)), cancel, reads: 2);
        var partial = ArtifactFileScan.Scan(stream, 0, false, null, cancel.Token);
        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal("p1", Assert.Single(partial.Refs).Call.ToolUseId);
        Assert.InRange(partial.ResumeOffset, Bytes(content), tailStart);
        Assert.True(partial.BytesRead > 0);

        var rest = Scan(all, partial.ResumeOffset);
        Assert.Equal("p2", Assert.Single(rest.Refs).Call.ToolUseId);
        Assert.Equal(Bytes(all), rest.ResumeOffset);
    }

    [Fact]
    public void Kaputte_und_fremde_Zeilen_werfen_nicht()
    {
        var content = string.Join("\n",
            "{\"type\":\"assistant\", \"Artifact kaputt",
            """{"type":"api-request-blob","payload":"{\"name\":\"Artifact\"} https://claude.ai/artifact/Blob"}""",
            Publish("p1", "2026-11-19T10:00:01.000Z", "2026-11-19T10:00:02.000Z"),
            "[1,2,3]",
            "{{ nicht json https://claude.ai/artifact/X") + "\n";
        var r = Scan(content);
        Assert.Equal("p1", Assert.Single(r.Refs).Call.ToolUseId);
        Assert.Equal(Bytes(content), r.ResumeOffset);
    }

    // ---- Artefakte von Claude genannt

    private static string L(string id) => "https://claude.ai/artifact/" + id;

    /// <summary>Eine Textzeile Claudes; <paramref name="stopReason"/> null schreibt <c>"stop_reason":null</c> (älteres Format).</summary>
    private static string Answer(string text, string time, string? stopReason = "end_turn", string cwd = Cwd) =>
        Json(new
        {
            type = "assistant", sessionId = "s1", cwd, timestamp = time,
            message = new { role = "assistant", stop_reason = stopReason, content = new object[] { new { type = "text", text } } },
        });

    private static List<ArtifactRef> Mentioned(ArtifactScanResult r) => [.. r.Refs.Where(x => x.Call.Change == ArtifactChange.Mentioned)];

    [Fact]
    public void Nennung_aus_der_Antwort_am_Rundenende()
    {
        const string cwd = @"C:\proj\antwort";
        var answer = "[Titel B](" + L("b") + ") und " + L("c");
        var content = string.Join("\n",
            Prompt("Bitte veröffentliche", "2026-12-03T10:00:00.000Z"),
            Answer("Ich prüfe zuerst " + L("zw"), "2026-12-03T10:00:01.000Z", stopReason: "tool_use"),
            Use("b1", new { command = "dir" }, "2026-12-03T10:00:02.000Z", name: "Bash"),
            Res("b1", new { stdout = "ok " + L("aus") }, "ok", "2026-12-03T10:00:03.000Z"),
            Answer(answer, "2026-12-03T10:00:09.000Z", cwd: cwd)) + "\n";

        var r = Scan(content);

        var refs = Mentioned(r);
        Assert.Equal(2, refs.Count);
        Assert.Equal(r.Refs.Count, refs.Count);                                       // nichts sonst, auch kein Bezug auf „zw“
        Assert.Equal([(L("b"), "Titel B"), (L("c"), (string?)null)], refs.Select(x => (x.Call.Url, x.Call.Title)));
        Assert.All(refs, x => Assert.Equal(At("2026-12-03T10:00:09.000Z"), x.At));
        Assert.All(refs, x => Assert.Equal("s1", x.SessionId));
        Assert.All(refs, x => Assert.Equal(cwd, x.Cwd));
        Assert.All(refs, x => Assert.Null(x.AgentId));
        Assert.Equal([ArtifactMentions.RefId("s1", answer, L("b")), ArtifactMentions.RefId("s1", answer, L("c"))],
            refs.Select(x => x.Call.ToolUseId));
        Assert.Equal(Bytes(content), r.ResumeOffset);
    }

    [Fact]
    public void Zwischentext_Gedanke_Werkzeug_und_Nutzerzeile_zaehlen_nicht()
    {
        var content = string.Join("\n",
            Json(new
            {
                type = "assistant", sessionId = "s1", cwd = Cwd, timestamp = "2026-12-03T10:00:00.000Z",
                message = new { role = "assistant", stop_reason = "end_turn", content = new object[] { new { type = "thinking", thinking = "Plan: " + L("th") } } },
            }),
            Use("r1", new { action = "read", url = L("tu") }, "2026-12-03T10:00:01.000Z"),
            Answer("Noch ein Schritt mit " + L("zw"), "2026-12-03T10:00:02.000Z", stopReason: "tool_use"),
            Json(new
            {
                type = "user", sessionId = "s1", cwd = Cwd, timestamp = "2026-12-03T10:00:03.000Z", origin = new { kind = "task-notification" },
                message = new { role = "user", content = "<task-notification>\n<task-id>x1</task-id>\n<status>completed</status>\n<result>Fertig: " + L("tn") + "</result>\n</task-notification>" },
            }),
            Prompt("Schau dir " + L("ow") + " an", "2026-12-03T10:00:04.000Z")) + "\n";

        var r = Scan(content);

        Assert.Empty(Mentioned(r));
        var linked = Assert.Single(r.Refs);
        Assert.Equal(ArtifactChange.Linked, linked.Call.Change);
        Assert.Equal(L("ow"), linked.Call.Url);
    }

    [Fact]
    public void Nennung_im_Agentenprotokoll_traegt_den_Agenten()
    {
        var content = Answer("Fertig: [Bericht](" + L("ag") + ")", "2026-12-03T10:00:00.000Z") + "\n";
        var x = Assert.Single(Scan(content, agent: true, agentId: "a1").Refs);
        Assert.Equal(ArtifactChange.Mentioned, x.Call.Change);
        Assert.Equal("a1", x.AgentId);
        Assert.Equal("Bericht", x.Call.Title);
    }

    [Fact]
    public void Nennung_ohne_stop_reason_zaehlt()
    {
        // älteres Format: stop_reason null auf Textzeilen
        var content = Answer("Siehe " + L("alt"), "2026-12-03T10:00:00.000Z", stopReason: null) + "\n";
        var x = Assert.Single(Scan(content).Refs);
        Assert.Equal(ArtifactChange.Mentioned, x.Call.Change);
        Assert.Equal(L("alt"), x.Call.Url);
    }

    [Fact]
    public void Gleiche_Zeile_doppelt_zaehlt_einmal()
    {
        var line = Answer("Siehe " + L("d1"), "2026-12-03T10:00:00.000Z");
        var r = Scan(line + "\n" + line + "\n");
        Assert.Equal(L("d1"), Assert.Single(r.Refs).Call.Url);
    }

    [Fact]
    public void Weiterlesen_gibt_dieselbe_Kennung()
    {
        var head = Prompt("Hallo", "2026-12-03T10:00:00.000Z") + "\n";
        var content = head + Answer("Neu: [W](" + L("w1") + ")", "2026-12-03T10:00:05.000Z") + "\n";

        var full = Assert.Single(Scan(content).Refs);
        var resumed = Assert.Single(Scan(content, from: Bytes(head)).Refs);

        Assert.Equal(full.Call.ToolUseId, resumed.Call.ToolUseId);
        Assert.StartsWith(ArtifactMentions.RefIdPrefix, full.Call.ToolUseId);
        Assert.Equal(full.At, resumed.At);
    }

    [Fact]
    public void Leere_Datei_und_Versatz_hinter_dem_Ende()
    {
        var empty = Scan("");
        Assert.Empty(empty.Refs);
        Assert.Null(empty.Facts);
        Assert.Equal(0, empty.ResumeOffset);
        var beyond = Scan("{}\n", from: 100);
        Assert.Empty(beyond.Refs);
        Assert.Equal(100, beyond.ResumeOffset);
        Assert.Equal(0, beyond.BytesRead);
    }

    /// <summary>Stream, der beim <paramref name="reads"/>-ten Lesen das Token abbricht (Abbruch mitten in der Datei).</summary>
    private sealed class CancelAfterReads(Stream inner, CancellationTokenSource cts, int reads) : Stream
    {
        private int _reads;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (++_reads >= reads) cts.Cancel();
            return inner.Read(buffer, offset, count);
        }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    // ---- Fix „Artefakte nur mit kryptischem Namen“: Werkzeuge des Servers claude-artifacts im Protokoll (toolUseResult = Liste von Textteilen)
    [Fact]
    public void Server_publish_files_im_Protokoll_ergibt_Bezug_mit_Titel()
    {
        const string shortLink = "https://claude.ai/artifact/KurzLinkKurzLinkKurz01";
        const string name = "mcp__claude-artifacts__publish_files";
        var summary = Json(new { seq = 1, slug = Uuid, title = "Beispielbericht", url = shortLink });
        var parts = new object[] { new { type = "text", text = summary }, new { type = "text", text = "Once this session's watch …" } };
        // erst eine Nutzerzeile (cwd, erste Zeit) und mehr als FirstTimeLines Füllzeilen: die tool_use-Zeile (ohne Link, ohne
        // „"Artifact“) kommt dann nur noch über den Vorfilter ServerPrefix durch – wie in echten Protokollen
        var content = Prompt("Bitte veröffentlichen", "2026-12-04T09:59:00.000Z") + "\n" + Fillers(0, 70) +
                      Use("p1", new { title = "Beispielbericht", files = new[] { new { @as = "index.html", path = @"C:\x\a.html" } } }, "2026-12-04T10:00:00.000Z", name) + "\n" +
                      Res("p1", parts, summary, "2026-12-04T10:00:01.000Z") + "\n";
        var r = Scan(content);
        var only = Assert.Single(r.Refs);
        Assert.Equal((ArtifactChange.Created, Uuid, shortLink, "Beispielbericht"), (only.Call.Change, only.Call.Key, only.Call.Url, only.Call.Title));
    }
}
