// TranscriptEvidenceTests.cs – Belege für aufgenommene Nachrichten aus Protokollzeilen der Empfänger: queued_command, <teammate-message>, origin.kind „human“
// Stand: 2026-10-28
using System.Text.Json;
using ClaudeCockpit.Core.Messages;

namespace ClaudeCockpit.Core.Tests;

public sealed class TranscriptEvidenceTests
{
    private const string TaskAssignment =
        """{"type":"task_assignment","taskId":"1","subject":"alpha.txt schreiben","assignedBy":"team-lead"}""";

    [Fact]
    public void queued_command_eines_laufenden_Subagenten_ist_Beleg()
    {
        Assert.Equal(new TranscriptEvidence("queued-command", "Also write extra.txt containing extra.", null, null,
                         new DateTimeOffset(2026, 10, 27, 9, 45, 4, 516, TimeSpan.Zero)),
                     Assert.Single(TranscriptEvidence.ParseAll(T.Queued("Also write extra.txt containing extra."))));
    }

    [Fact]
    public void Mehrere_Nachrichten_in_einer_Zeile_Protokollnachrichten_zählen_nicht()   // Abschnitt 4 (alpha, t = 25,74)
    {
        var line = T.UserLine(T.TeammateTag("team-lead", "Zusatzauftrag alpha-extra.txt", "Also write alpha-extra.txt containing extra.")
            + "\n\n" + T.TeammateTag("team-lead", null, TaskAssignment)
            + "\n\n" + T.TeammateTag("beta", "Gruss", "Hallo alpha, hier beta.", color: "green"));
        var all = TranscriptEvidence.ParseAll(line);
        Assert.Equal(new (string?, string?, string)[]
                     {
                         ("team-lead", "Zusatzauftrag alpha-extra.txt", "Also write alpha-extra.txt containing extra."),
                         ("beta", "Gruss", "Hallo alpha, hier beta."),
                     },
                     all.Select(e => (e.FromTeammate, e.Summary, e.Text)).ToArray());
        Assert.All(all, e => Assert.Equal("teammate-message", e.Kind));
        Assert.All(all, e => Assert.Equal(new DateTimeOffset(2026, 10, 27, 9, 47, 40, 909, TimeSpan.Zero), e.At));
    }

    [Fact]
    public void Erster_Auftrag_eines_Teammates_ohne_Hülle()
    {
        const string body = "Du bist Teammate \"alpha\" in einem Team mit dem Teammate \"beta\".\n\n" +
                            "Deine Anweisungen:\n1. Schreibe die Datei alpha.txt.\n2. Antworte beta knapp.";
        var line = T.UserLine(T.TeammateTag("team-lead", "Teammate alpha", body), "2026-10-27T09:47:25.862Z");
        Assert.Equal(new TranscriptEvidence("teammate-message", body, "team-lead", "Teammate alpha",
                         new DateTimeOffset(2026, 10, 27, 9, 47, 25, 862, TimeSpan.Zero)),
                     Assert.Single(TranscriptEvidence.ParseAll(line)));
    }

    [Fact]
    public void Steuer_und_Protokollnachrichten_sind_kein_Beleg()   // Abschnitte 3, 6, 7
    {
        Assert.Empty(TranscriptEvidence.ParseAll(T.UserLine(T.TeammateTag("team-lead", null, TaskAssignment))));
        Assert.Empty(TranscriptEvidence.ParseAll(T.UserLine(T.TeammateTag("team-lead", null,
            """{"type":"shutdown_request","requestId":"shutdown-1@alpha","from":"team-lead","reason":"Team wird beendet"}""" +
            "\n\nThis is a shutdown request. Reply with SendMessage and \"approve\": true to exit."))));
        Assert.Empty(TranscriptEvidence.ParseAll(T.TeammateMsg("alpha",
            null, """{"type":"idle_notification","from":"alpha","idleReason":"available","summary":"[to beta] Antwort"}""", color: "blue")));
        Assert.Empty(TranscriptEvidence.ParseAll(T.TeammateMsg("team-lead", null, "  \r\n" + TaskAssignment + "\r\n")));

        // Keine Protokollnachricht: kein JSON, kein Objekt, type kein Text
        Assert.Equal("{kein json", Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("beta", "Kaputt", "{kein json"))).Text);
        Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("beta", null, """{"type":3}""")));
        Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("beta", null, """{"subject":"ohne type"}""")));
        Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("beta", null, """["type","x"]""")));
        Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("beta", null, "Antwort:\n" + TaskAssignment)));   // JSON erst in Zeile 2
    }

    [Fact]
    public void Erster_Auftrag_als_TeammateMsg()
    {
        var e = Assert.Single(TranscriptEvidence.ParseAll(T.TeammateMsg("team-lead", "Teammate alpha", "Auftrag")));
        Assert.Equal(("teammate-message", "Auftrag", "team-lead", "Teammate alpha"), (e.Kind, e.Text, e.FromTeammate, e.Summary));
    }

    [Fact]
    public void Nachricht_des_Nutzers_über_das_Panel()
    {
        Assert.Equal(new TranscriptEvidence("human", "Antworte nur mit: angekommen", null, null,
                         new DateTimeOffset(2026, 10, 27, 9, 53, 50, 915, TimeSpan.Zero)),
                     Assert.Single(TranscriptEvidence.ParseAll(T.Human("Antworte nur mit: angekommen", "2026-10-27T09:53:50.915Z"))));

        var blocks = T.UserLine(new object[]
        {
            new { type = "text", text = "Zeile eins" },
            new { type = "tool_result", tool_use_id = "toolu_x", content = "zählt nicht" },
            new { type = "image", text = "zählt auch nicht" },
            new { type = "text", text = "Zeile zwei" },
        }, originKind: "human");
        Assert.Equal("Zeile eins\nZeile zwei", Assert.Single(TranscriptEvidence.ParseAll(blocks)).Text);

        // Ganzer Text, auch mit einem Tag darin – „human“ geht vor
        var withTag = "Bitte prüfen: " + T.TeammateTag("beta", "x", "y");
        var human = Assert.Single(TranscriptEvidence.ParseAll(T.Human(withTag)));
        Assert.Equal(("human", withTag), (human.Kind, human.Text));

        // Annahme: Panel an einen laufenden Hintergrund-Subagenten
        var queued = Assert.Single(TranscriptEvidence.ParseAll(T.Queued("Bitte auch hell prüfen", originKind: "human")));
        Assert.Equal(("human", "Bitte auch hell prüfen", (string?)null), (queued.Kind, queued.Text, queued.FromTeammate));
        var originInLine = Assert.Single(TranscriptEvidence.ParseAll(
            """{"type":"attachment","origin":{"kind":"human"},"attachment":{"type":"queued_command","prompt":"Hallo"}}"""));
        Assert.Equal(("human", "Hallo", (DateTimeOffset?)null), (originInLine.Kind, originInLine.Text, originInLine.At));

        Assert.Empty(TranscriptEvidence.ParseAll(T.Human("   ")));
        Assert.Empty(TranscriptEvidence.ParseAll(T.UserLine(new object[] { new { type = "tool_result", content = "x" } }, originKind: "human")));
    }

    [Fact]
    public void Andere_Zeilen_sind_kein_Beleg()
    {
        var tag = T.TeammateTag("team-lead", "Zusatz", "Bitte X");
        string[] lines =
        [
            // Fortsetzung eines fertigen Subagenten: Beleg ist dort das SubagentStart
            T.UserLine("The coordinator sent a message while you were working:\nAlso write extra.txt containing extra.\n\n" +
                       "Address this before completing your current task.", originKind: "coordinator"),
            T.UserLine("Schreibe s01.txt und s02.txt."),                              // Auftrag eines Subagenten
            T.AssistantText("msg_1", tag),                                           // Antwort des Modells
            JsonSerializer.Serialize(new
            {
                type = "api-request-blob", sessionId = "s", agentId = "aalpha", hash = "h",
                message = new { role = "user", content = tag + "<system-reminder>Hinweis</system-reminder>" },
            }),
            T.ToolResult("toolu_1", tag),                                            // tool_result zählt nicht
            """{"type":"attachment","attachment":{"type":"edited_text_file","prompt":"queued_command"}}""",
            """{"type":"attachment","attachment":"queued_command"}""",
            """{"type":"user","attachment":{"type":"queued_command","prompt":"x"}}""",
            """{"type":"user","message":"<teammate-message teammate_id=\"beta\">\nA\n</teammate-message>"}""",
            """{"type":"attachment","attachment":{"type":"queued_command","origin":{"kind":"coordinator"}}}""",
            """{"type":"attachment","attachment":{"type":"queued_command","prompt":5}}""",
            T.Queued(""),
            T.Queued("  "),
            """{"type":"attachment","attachment":{"type":"queued_command","prompt":"Al""",       // halbe Zeile
            "{\"type\":\"attachment\",\"attachment\":{\"type\":\"queued_command\",\"prompt\":\"a\ud800\"}}",   // rohes einsames Ersatzzeichen
            "",
            " ",
            "[]",
            """["queued_command","teammate-message"]""",
            "\"queued_command\"",
            """{"type":"attachment\ud800","attachment":{"type":"queued_command","prompt":"x"}}""",
        ];
        foreach (var line in lines)
            Assert.Empty(TranscriptEvidence.ParseAll(line));
        Assert.Empty(TranscriptEvidence.ParseAll(null!));
    }

    [Fact]
    public void Tag_tolerant()
    {
        static IReadOnlyList<TranscriptEvidence> Of(string content) => TranscriptEvidence.ParseAll(T.UserLine(content));

        Assert.Empty(Of("<teammate-message teammate_id=\"beta\" summary=\"x\">\nHallo"));                       // ohne Ende-Tag
        Assert.Empty(Of("<teammate-message teammate_id=\"beta\""));                                             // ohne „>“
        Assert.Empty(Of("<teammate-messages teammate_id=\"beta\">\nA\n</teammate-message>"));                   // anderer Name
        var next = Assert.Single(Of("<teammate-message summary=\"x\">\nA\n</teammate-message>\n" +
                                    "<teammate-message teammate_id=\"\">\nB\n</teammate-message>\n" + T.TeammateTag("beta", null, "C")));
        Assert.Equal(("beta", (string?)null, "C"), (next.FromTeammate, next.Summary, next.Text));                // ohne bzw. leere teammate_id übergangen
        Assert.Empty(Of(T.TeammateTag("beta", "leer", "  \n ")));                                                // leerer Inhalt

        // Annahme: Claude maskiert Attribute wie in <task-notification>; der Inhalt bleibt roh
        var masked = Assert.Single(Of(T.TeammateTag("be&amp;ta", "A &amp; B &quot;x&quot; &#39;y&#39; &apos;z&apos; &lt;b&gt; &amp;lt;", "Körper &amp; roh")));
        Assert.Equal(("be&ta", "A & B \"x\" 'y' 'z' <b> &lt;", "Körper &amp; roh"), (masked.FromTeammate, masked.Summary, masked.Text));
        Assert.Equal("Gruß an alpha senden", Assert.Single(Of(T.TeammateTag("beta", "Gruß an alpha senden", "Hallo", "green"))).Summary);
        Assert.Equal("a > b", Assert.Single(Of(T.TeammateTag("beta", "a > b", "Text"))).Summary);              // „>“ im Wert
        Assert.Null(Assert.Single(Of(T.TeammateTag("beta", "", "Text"))).Summary);
        Assert.Null(Assert.Single(Of(T.TeammateTag("beta", "  ", "Text"))).Summary);
        Assert.Equal("erste", Assert.Single(Of("<teammate-message teammate_id=\"beta\" summary=\"erste\" summary=\"zweite\">\nT\n</teammate-message>")).Summary);
        Assert.Equal("beta", Assert.Single(Of("<teammate-message\nteammate_id=\"beta\">T</teammate-message>")).FromTeammate);

        Assert.Empty(Of(T.TeammateTag("beta", new string('s', 5000), "Text")));                                // Starttag über 4096 Zeichen
        Assert.Single(Of(T.TeammateTag("beta", new string('s', 4000), "Text")));

        Assert.Null(Assert.Single(TranscriptEvidence.ParseAll(T.UserText(T.TeammateTag("beta", null, "A")))).At);   // ohne timestamp
        Assert.Null(Assert.Single(TranscriptEvidence.ParseAll(T.UserLine(T.TeammateTag("beta", null, "A"), timestamp: "gestern"))).At);

        var big = new string('x', 1 << 20);
        Assert.Equal(big, Assert.Single(Of(T.TeammateTag("beta", "Groß", big))).Text);                           // gekürzt wird erst im MessageLog
    }

    [Fact]
    public void Zitierter_Tag_im_Text_bleibt_ganz()   // Ende-Tag mit Tiefe
    {
        static IReadOnlyList<TranscriptEvidence> Of(string content) => TranscriptEvidence.ParseAll(T.UserLine(content));

        const string quoted = "Zerlege Zeilen wie <teammate-message teammate_id=\"x\">Hi</teammate-message> und melde dich.";
        var e = Assert.Single(Of(T.TeammateTag("team-lead", "Zerleger", quoted)));
        Assert.Equal(("team-lead", "Zerleger", quoted), (e.FromTeammate, e.Summary, e.Text));

        // zweifach verschachtelt (auch „<teammate-message>“ ohne Attribute zählt), danach ein zweiter Tag
        const string nested = "A <teammate-message teammate_id=\"x\">B <teammate-message>C</teammate-message> D</teammate-message> E";
        Assert.Equal(new (string?, string)[] { ("team-lead", nested), ("beta", "Zweite") },
                     Of(T.TeammateTag("team-lead", null, nested) + "\n\n" + T.TeammateTag("beta", null, "Zweite"))
                         .Select(x => (x.FromTeammate, x.Text)).ToArray());

        // als Starttag zählt nur der Name gefolgt von Leerraum oder „>“
        const string noTag = "Suche nach <teammate-messages und <teammate-message\" im Code";
        Assert.Equal(noTag, Assert.Single(Of(T.TeammateTag("beta", null, noTag))).Text);

        // nur ein zitierter Starttag im Text: kein Ende auf Tiefe 0 → es gilt das erste Ende-Tag, der Text
        // bleibt ganz (sonst fehlten Beleg und, beim ersten Tag eines Teammates, sein Auftrag)
        const string startOnly = "Suche nach <teammate-message teammate_id=\"x\"> im Code";
        Assert.Equal(startOnly, Assert.Single(Of(T.TeammateTag("beta", null, startOnly))).Text);

        // Grenze: zwei Tags hintereinander, der erste ohne Ende-Tag: ein Beleg des
        // ersten bis zum Ende-Tag des zweiten; sein Text trifft keinen ↪ (nie ein falsches Häkchen)
        var unclosed = Assert.Single(Of("<teammate-message teammate_id=\"a\">\nHallo\n\n" + T.TeammateTag("beta", null, "Zweite")));
        Assert.Equal("a", unclosed.FromTeammate);
        Assert.StartsWith("Hallo", unclosed.Text, StringComparison.Ordinal);
    }
}
