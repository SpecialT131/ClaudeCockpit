// WorkflowFilesTests.cs
// Stand: 2026-12-09
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class WorkflowFilesTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    // ---------- Journalzeilen ----------

    [Fact]
    public void Journalzeilen()
    {
        var entries = File.ReadAllLines(FixturePath("workflow-journal.jsonl")).Select(WorkflowFiles.ParseJournalLine).ToList();
        Assert.Equal(5, entries.Count);
        Assert.Equal(new JournalEntry("launched", null, null, null, null, null, null), entries[0]);
        Assert.Equal(new JournalEntry("started", "ad30737481664d7ed", "v2:2dac7f3e", "warten", "Eins", null, null), entries[1]);
        Assert.Equal(new JournalEntry("started", "a5c1e0b7d2f94a316", "v2:91b04c2d", "prüfen", "Zwei", null, null), entries[2]);
        Assert.Equal(new JournalEntry("result", "ad30737481664d7ed", "v2:2dac7f3e", null, null, null, "ZWEI"), entries[3]);
        // result als Objekt → kompaktes JSON
        Assert.Equal(new JournalEntry("result", "a5c1e0b7d2f94a316", "v2:91b04c2d", null, null, null,
            """{"befunde":[{"datei":"a.cs","zeile":3}],"ok":true}"""), entries[4]);
    }

    [Theory]
    [InlineData("""{"type":"started","agentId":"a1","label":"x""")]   // halb geschrieben
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("\"started\"")]
    [InlineData("null")]
    [InlineData("""{"agentId":"a1","label":"x"}""")]                 // ohne type
    [InlineData("""{"type":5,"agentId":"a1"}""")]                    // type kein Text
    [InlineData("""{"type":"","agentId":"a1"}""")]
    [InlineData("""{"type":"\ud800","agentId":"a1"}""")]             // type ungültig
    public void Kaputte_Journalzeile_ist_null(string line)
    {
        Assert.Null(WorkflowFiles.ParseJournalLine(line));
    }

    [Fact]
    public void Journalzeilen_tolerant()
    {
        static JournalEntry? P(string line) => WorkflowFiles.ParseJournalLine(line);

        // Zahl als Phase → PhaseIndex (roh), keine Phase; Bruch oder Text aus Leerraum → beides null
        var number = P("""{"type":"started","agentId":"a1","phase":2}""")!;
        Assert.Equal(((string?)null, (int?)2), (number.Phase, number.PhaseIndex));
        var half = P("""{"type":"started","agentId":"a1","phase":1.5}""")!;
        Assert.Equal(((string?)null, (int?)null), (half.Phase, half.PhaseIndex));
        Assert.Null(P("""{"type":"started","agentId":"a1","phase":"  "}""")!.Phase);
        // Kennungen streng (Zahl, ungültiger Text → null), Anzeigetexte ersetzend (einsames Ersatzzeichen → U+FFFD)
        var strict = P("""{"type":"started","agentId":7,"key":"k\ud800","label":"a\ud800b","phase":"P\udc00"}""")!;
        Assert.Equal(((string?)null, (string?)null, "a\uFFFDb", "P\uFFFD"), (strict.AgentId, strict.Key, strict.Label, strict.Phase));
        Assert.Null(P("""{"type":"started","agentId":"a\ud800"}""")!.AgentId);
        // result: Zahl/Wahrheitswert als Rohtext, null → null, fehlend → null; unbekannte Felder und Typen bleiben folgenlos
        Assert.Equal("42", P("""{"type":"result","agentId":"a1","result":42}""")!.Result);
        Assert.Equal("true", P("""{"type":"result","agentId":"a1","result":true}""")!.Result);
        Assert.Null(P("""{"type":"result","agentId":"a1","result":null}""")!.Result);
        Assert.Equal(new JournalEntry("paused", null, null, null, null, null, null), P("""{"type":"paused","extra":{"a":1}}"""));
        // BOM am Anfang der ersten Zeile
        Assert.Equal("launched", P("\uFEFF{\"type\":\"launched\"}")!.Type);
    }

    [Fact]
    public void Journal_result_wird_gekürzt()
    {
        // wie TranscriptLine.MaxResultChars (20 000 Zeichen + „\n… (gekürzt)“), nie mitten in einem Ersatzpaar
        static string? ResultOf(string resultJson) =>
            WorkflowFiles.ParseJournalLine("""{"type":"result","agentId":"a1","result":""" + resultJson + "}")!.Result;
        const string Marker = "\n… (gekürzt)";

        var x = new string('x', TranscriptLine.MaxResultChars + 5);
        Assert.Equal(new string('x', TranscriptLine.MaxResultChars) + Marker, ResultOf("\"" + x + "\""));

        var obj = ResultOf("""{"t":""" + "\"" + x + "\"}")!;
        Assert.StartsWith("{\"t\":\"xxx", obj);
        Assert.EndsWith(Marker, obj);
        Assert.Equal(TranscriptLine.MaxResultChars + Marker.Length, obj.Length);

        var pair = new string('x', TranscriptLine.MaxResultChars - 1) + "😀" + "yyy";   // Ersatzpaar über der Grenze
        Assert.Equal(new string('x', TranscriptLine.MaxResultChars - 1) + Marker, ResultOf("\"" + pair + "\""));

        var exact = new string('x', TranscriptLine.MaxResultChars);
        Assert.Equal(exact, ResultOf("\"" + exact + "\""));
    }

    // ---------- Workflow-Datei ----------

    [Fact]
    public void Statusdatei()
    {
        var t = WorkflowFiles.ParseStatus(File.ReadAllText(FixturePath("wf-status-sample.json")));
        Assert.NotNull(t);
        Assert.Equal(("completed", (long?)1828763, (int?)205, (long?)819611), (t.Status, t.TotalTokens, t.TotalToolCalls, t.DurationMs));
        Assert.Equal(new WorkflowPhase[]
        {
            new("Umfang", "Dateien auflisten"),
            new("Review", "ein Prüfer je Bereich"),
            new("Gegenprüfung", "jeden Befund zu widerlegen versuchen"),
        }, t.Phases);
    }

    [Theory]
    [InlineData("""{"status":"completed","totalTokens":12""")]   // halb geschrieben
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("\"completed\"")]
    [InlineData("null")]
    public void Kaputte_Statusdatei_ist_null(string json)
    {
        Assert.Null(WorkflowFiles.ParseStatus(json));
    }

    [Fact]
    public void Statusdatei_tolerant()
    {
        var empty = WorkflowFiles.ParseStatus("{}")!;
        Assert.Equal(((string?)null, (long?)null, (int?)null, (long?)null), (empty.Status, empty.TotalTokens, empty.TotalToolCalls, empty.DurationMs));
        Assert.Empty(empty.Phases);

        // falsche Typen und negative Zahlen gelten als fehlend; phases kein Array → leer
        var wrong = WorkflowFiles.ParseStatus("""{"status":5,"totalTokens":"12","totalToolCalls":1.5,"durationMs":-3,"phases":{"title":"x"}}""")!;
        Assert.Equal(((string?)null, (long?)null, (int?)null, (long?)null), (wrong.Status, wrong.TotalTokens, wrong.TotalToolCalls, wrong.DurationMs));
        Assert.Empty(wrong.Phases);

        // Phasen: Objekte mit Text-title (detail optional), Texte als Titel; anderes entfällt; BOM übergangen
        var phases = WorkflowFiles.ParseStatus("\uFEFF" + """{"status":"failed","phases":["A",{"title":"B","detail":"d"},{"detail":"ohne Titel"},5,{"title":7},{"title":"C","detail":4}]}""")!;
        Assert.Equal("failed", phases.Status);
        Assert.Equal(new WorkflowPhase[] { new("A", null), new("B", "d"), new("C", null) }, phases.Phases);
    }

    // ---------- Pfad der Workflow-Datei ----------

    [Theory]
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", "wf_1", @"C:\p\s\workflows\wf_1.json")]
    [InlineData(@"C:\p\s\subagents\workflows\wf_1\", "wf_1", @"C:\p\s\workflows\wf_1.json")]
    [InlineData(@"C:/p/s/subagents/workflows/wf_1", "wf_1", @"C:\p\s\workflows\wf_1.json")]
    [InlineData(@"C:\p\s\subagents\workflows\x\..\wf_1", "wf_1", @"C:\p\s\workflows\wf_1.json")]
    [InlineData(@"F:\Meine Projekte\demo\sess-1\subagents\workflows\wf_219c071f-298", "wf_219c071f-298", @"F:\Meine Projekte\demo\sess-1\workflows\wf_219c071f-298.json")]
    public void StatusFilePath(string transcriptDir, string runId, string expected)
    {
        Assert.Equal(expected, WorkflowFiles.StatusFilePath(transcriptDir, runId));
    }

    [Theory]
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", "wf x/1")]      // Zeichenregel des runKey verletzt
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", @"..\..\x")]
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", "wf:1")]        // runKey-Zeichen, aber ':' nicht im Dateinamen
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", "")]
    [InlineData(@"C:\p\s\subagents\workflows\wf_1", "wf_1.json\u0000")]
    [InlineData(@"C:\a\b", "wf_1")]                                  // keine drei Ebenen über dem Ordner
    [InlineData(@"p\s\subagents\workflows\wf_1", "wf_1")]           // relativ
    [InlineData(@"C:p\s\subagents\workflows\wf_1", "wf_1")]         // laufwerksrelativ
    [InlineData("", "wf_1")]
    public void StatusFilePath_null(string transcriptDir, string runId)
    {
        Assert.Null(WorkflowFiles.StatusFilePath(transcriptDir, runId));
    }
}
