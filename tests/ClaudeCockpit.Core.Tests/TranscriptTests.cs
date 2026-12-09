// TranscriptTests.cs
// Stand: 2026-11-10
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Transcripts;

namespace ClaudeCockpit.Core.Tests;

public sealed class TranscriptLineTests
{
    [Fact]
    public void Fixture_wird_vollständig_gelesen()
    {
        var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "subagent-sample.jsonl"))
            .Select(TranscriptLine.Parse).ToList();
        Assert.Equal(5, lines.Count);
        Assert.Null(lines[4]); // Metadatenzeile ohne message

        var first = lines[0]!;
        Assert.True(first.IsUser);
        Assert.Equal("Untersuche, wie die Konfiguration geladen wird.\nNenne die Dateien.", Assert.IsType<TextBlock>(first.Blocks[0]).Text);

        var second = lines[1]!;
        Assert.Equal(1300, second.Usage!.ContextTokens);
        var tool = Assert.IsType<ToolUseBlock>(second.Blocks[1]);
        Assert.Equal("Grep", tool.Name);

        var result = Assert.IsType<ToolResultBlock>(lines[2]!.Blocks[0]);
        Assert.Equal("src/config.ts\n[Bild]", result.Text);
        Assert.True(result.IsError);
    }

    [Fact]
    public void Kaputte_Zeilen_werden_übersprungen()
    {
        Assert.Null(TranscriptLine.Parse("{nicht json"));
        Assert.Null(TranscriptLine.Parse("   "));
        // roh im Text (kein Escape): JsonDocument.Parse(string) wirft ArgumentException
        Assert.Null(TranscriptLine.Parse("{\"type\":\"user\",\"message\":{\"content\":\"" + '\uD800' + "\"}}"));
    }

    [Fact]
    public void Einsame_Ersatzzeichen_werden_ersetzt()
    {
        // Claude Code kürzt lange Texte; ein halbes Paar kommt als Escape an. Anzeigetext → U+FFFD.
        var line = TranscriptLine.Parse("""
            {"type":"assistant","message":{"content":[{"type":"text","text":"abc\ud83d"},{"type":"tool_result","tool_use_id":"t1","content":"x\udc00"}]}}
            """)!;
        Assert.Equal("abc�", Assert.IsType<TextBlock>(line.Blocks[0]).Text);
        Assert.Equal("x�", Assert.IsType<ToolResultBlock>(line.Blocks[1]).Text);

        var user = TranscriptLine.Parse("""{"type":"user","message":{"content":"\ud800"}}""")!;
        Assert.Equal("�", Assert.IsType<TextBlock>(Assert.Single(user.Blocks)).Text);
    }

    [Fact]
    public void toolUseResult_structuredPatch_wird_gelesen()
    {
        var line = TranscriptLine.Parse(T.ToolResultWith("t1", "ok", toolUseResult: new
        {
            filePath = @"C:\x\a.cs", oldString = "alt", newString = "neu", originalFile = "alt\nmehr", replaceAll = false, userModified = false,
            structuredPatch = new[] { new { oldStart = 3, oldLines = 1, newStart = 3, newLines = 1, lines = new[] { "-alt", "+neu" } } },
        }))!;
        var hunk = Assert.Single(line.Patch!);
        Assert.Equal((3, 1, 3, 1), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));
        Assert.Equal(["-alt", "+neu"], hunk.Lines);

        Assert.Null(TranscriptLine.Parse(T.ToolResult("t1", "ok"))!.Patch);   // ohne toolUseResult
        var created = TranscriptLine.Parse(T.ToolResultWith("t1", "ok", toolUseResult: new { type = "create", structuredPatch = Array.Empty<object>() }))!;
        Assert.Empty(created.Patch!);                                          // leeres Array → leere Liste
    }

    [Fact]
    public void toolUseResult_als_Text_ergibt_keinen_Patch()   // abgelehntes tool_result
    {
        var line = TranscriptLine.Parse(
            """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","content":"The user doesn't want to proceed with this tool use.","is_error":true,"tool_use_id":"toolu_1"}]},"toolUseResult":"User rejected tool use","toolDenialKind":"user-rejected"}""")!;
        Assert.Null(line.Patch);
        Assert.True(Assert.IsType<ToolResultBlock>(Assert.Single(line.Blocks)).IsError);
    }

    [Fact]
    public void structuredPatch_wird_tolerant_gelesen()   // falsche Typen überstehen
    {
        var line = TranscriptLine.Parse(
            """{"type":"user","message":{"content":[]},"toolUseResult":{"structuredPatch":[5,{"oldStart":"x","newStart":-2,"newLines":2,"lines":[1,"+a",null]},{"oldStart":1}]}}""")!;
        Assert.Equal(2, line.Patch!.Count);                     // die Zahl ist kein Abschnitt
        var first = line.Patch[0];
        Assert.Equal((0, 0, 0, 2), (first.OldStart, first.OldLines, first.NewStart, first.NewLines));
        Assert.Equal(["+a"], first.Lines);                      // nur Texte
        Assert.Empty(line.Patch[1].Lines);                      // ohne lines: Abschnitt ohne Zeilen

        Assert.Null(TranscriptLine.Parse("""{"type":"user","message":{"content":[]},"toolUseResult":{"structuredPatch":{}}}""")!.Patch);
    }

    [Theory]
    [InlineData(117, new[] { " zeile 117", " zeile 118", " zeile 119", "-zeile 120", "+zeile 120 geändert", " zeile 121", " zeile 122", " zeile 123" }, 120)]
    [InlineData(120, new[] { "-a", "+b" }, 120)]
    [InlineData(10, new[] { " x", " y", "-z", " w" }, 12)]
    [InlineData(1, new[] { "-a", "+b", " c" }, 1)]
    [InlineData(5, new[] { " a" }, 5)]
    [InlineData(0, new[] { "+a" }, 1)]
    [InlineData(7, new[] { " a", "\\ No newline at end of file", " b", "+c" }, 9)]
    public void PatchHunk_FirstChangedLine_zaehlt_fuehrende_Kontextzeilen(int newStart, string[] lines, int expected) =>
        Assert.Equal(expected, new PatchHunk(newStart, lines.Length, newStart, lines.Length, lines).FirstChangedLine);

    [Fact]
    public void PatchHunk_ListFrom_liest_nur_structuredPatch()   // dieselbe Regel für Hook und Protokoll
    {
        using var doc = JsonDocument.Parse("""
            {"filePath":"C:\\x\\a.cs","originalFile":"riesig","structuredPatch":[{"oldStart":12,"oldLines":1,"newStart":12,"newLines":2,"lines":["-alt","+neu","+neu2"]}]}
            """);
        var hunk = Assert.Single(PatchHunk.ListFrom(doc.RootElement)!);
        Assert.Equal((12, 1, 12, 2), (hunk.OldStart, hunk.OldLines, hunk.NewStart, hunk.NewLines));
        Assert.Equal(["-alt", "+neu", "+neu2"], hunk.Lines);

        using var rejected = JsonDocument.Parse("\"User rejected tool use\"");
        Assert.Null(PatchHunk.ListFrom(rejected.RootElement));                       // Text (Ablehnung)
        using var without = JsonDocument.Parse("""{"filePath":"C:\\x\\a.cs"}""");
        Assert.Null(PatchHunk.ListFrom(without.RootElement));                        // Objekt ohne Feld
        using var empty = JsonDocument.Parse("""{"type":"create","structuredPatch":[]}""");
        Assert.Empty(PatchHunk.ListFrom(empty.RootElement)!);                        // leeres Array → leere Liste
        Assert.Null(PatchHunk.ListFrom(default));                                    // kein Wert
    }
}

public sealed class JsonlTailerTests : IDisposable
{
    private readonly TempDir _tmp = new();
    public void Dispose() => _tmp.Dispose();

    [Fact]
    public void Unvollständige_Zeile_wartet_auf_Zeilenende()
    {
        var path = _tmp.Combine("a.jsonl");
        using var tailer = new JsonlTailer(path);
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now)); // Datei fehlt noch

        File.WriteAllText(path, "{\"a\":1}\n{\"b\":", new UTF8Encoding(false));
        Assert.Equal(new[] { "{\"a\":1}" }, tailer.ReadNewLines(DateTimeOffset.Now));

        File.AppendAllText(path, "2}\n");
        Assert.Equal(new[] { "{\"b\":2}" }, tailer.ReadNewLines(DateTimeOffset.Now));
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now));
    }

    [Fact]
    public void Umlaute_über_Puffergrenzen_bleiben_heil()
    {
        var path = _tmp.Combine("u.jsonl");
        var bytes = Encoding.UTF8.GetBytes("{\"t\":\"Größe\"}\n");
        using var tailer = new JsonlTailer(path);
        File.WriteAllBytes(path, bytes[..10]); // mitten im „ö“ abgeschnitten
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now));
        using (var fs = new FileStream(path, FileMode.Append)) fs.Write(bytes, 10, bytes.Length - 10);
        Assert.Equal(new[] { "{\"t\":\"Größe\"}" }, tailer.ReadNewLines(DateTimeOffset.Now));
    }

    [Fact]
    public void Grenze_liest_in_Stuecken_und_meldet_den_Rest()
    {
        // Nachlesen sehr großer Protokolle ohne die ganze Datei im
        // Speicher. 10 Zeilen à 20 Bytes, je Aufruf höchstens 50 Bytes.
        var path = _tmp.Combine("g.jsonl");
        var lines = Enumerable.Range(0, 10).Select(i => $"{{\"n\":{i},\"p\":\"{new string('x', 5)}\"}}").ToList();
        Assert.All(lines, l => Assert.Equal(19, l.Length));
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        using var tailer = new JsonlTailer(path);
        var read = new List<string>();
        var calls = 0;
        do
        {
            var batch = tailer.ReadNewLines(DateTimeOffset.Now, maxBytes: 50);
            Assert.InRange(batch.Count, 0, 3);
            read.AddRange(batch);
            calls++;
        } while (tailer.HasMore);
        Assert.Equal(lines, read);
        Assert.Equal(4, calls);   // 50 + 50 + 50 + 50 Bytes
        Assert.False(tailer.HasMore);
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now, maxBytes: 50));

        // Eine Zeile länger als die Grenze: erst leer mit HasMore, dann ganz.
        var longLine = $"{{\"t\":\"{new string('y', 200)}\"}}";
        File.AppendAllText(path, longLine + "\n");
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now, maxBytes: 50));
        Assert.True(tailer.HasMore);
        var rest = new List<string>();
        while (tailer.HasMore) rest.AddRange(tailer.ReadNewLines(DateTimeOffset.Now, maxBytes: 50));
        Assert.Equal([longLine], rest);

        // Ohne Grenze wie bisher: alles auf einmal, HasMore false.
        using var all = new JsonlTailer(path);
        Assert.Equal(11, all.ReadNewLines(DateTimeOffset.Now).Count);
        Assert.False(all.HasMore);
        Assert.Throws<ArgumentOutOfRangeException>(() => all.ReadNewLines(DateTimeOffset.Now, maxBytes: 0));
    }

    [Fact]
    public void Lange_Zeile_wird_nicht_je_Stueck_kopiert()
    {
        // 3 MiB in einer Zeile, je Aufruf 64 KiB. Bisher kopierte jeder Aufruf den ganzen
        // Puffer (≈ 48 · 49 / 2 · 64 KiB ≈ 77 Mio. Zeichen); jetzt höchstens die fertigen Zeilen und der Rest.
        var path = _tmp.Combine("lang.jsonl");
        var line = $"{{\"t\":\"{new string('z', 3 * 1024 * 1024)}\"}}";
        File.WriteAllText(path, line + "\n{\"n\":1}\n", new UTF8Encoding(false));
        using var tailer = new JsonlTailer(path);
        var got = new List<string>();
        do got.AddRange(tailer.ReadNewLines(DateTimeOffset.Now, maxBytes: 64 * 1024)); while (tailer.HasMore);
        Assert.Equal([line, "{\"n\":1}"], got);
        Assert.InRange(tailer.CharsMaterialized, line.Length, 2L * line.Length);

        // Ohne Grenze: dieselben Zeilen wie bisher, auch über mehrere Aufrufe mit halben Zeilen.
        var path2 = _tmp.Combine("halb.jsonl");
        File.WriteAllText(path2, "{\"a\":1}\n{\"b\":", new UTF8Encoding(false));
        using var plain = new JsonlTailer(path2);
        Assert.Equal(["{\"a\":1}"], plain.ReadNewLines(DateTimeOffset.Now));
        Assert.Empty(plain.ReadNewLines(DateTimeOffset.Now));
        File.AppendAllText(path2, "2}\n\n{\"c\":3}\r\n");
        Assert.Equal(["{\"b\":2}", "{\"c\":3}"], plain.ReadNewLines(DateTimeOffset.Now));
    }

    [Fact]
    public void Startposition_überspringt_den_Anfang()
    {
        var path = _tmp.Combine("s.jsonl");
        File.WriteAllText(path, "{\"x\":1}\n", new UTF8Encoding(false));
        using var tailer = new JsonlTailer(path, new FileInfo(path).Length);
        Assert.Empty(tailer.ReadNewLines(DateTimeOffset.Now));
        File.AppendAllText(path, "{\"x\":2}\n");
        Assert.Equal(new[] { "{\"x\":2}" }, tailer.ReadNewLines(DateTimeOffset.Now));

        // Startposition hinter dem Ende (Datei inzwischen kürzer oder ersetzt) → von vorn
        using var late = new JsonlTailer(path, 1000);
        Assert.Equal(2, late.ReadNewLines(DateTimeOffset.Now).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new JsonlTailer(path, -1));
    }

    [Fact]
    [SupportedOSPlatform("windows")]   // Bereichssperre (LockFile) ist unter Windows bindend; das Cockpit läuft nur dort
    public void Lesefehler_wirft_nicht_und_liest_danach_weiter()
    {
        // Mehr als ein Lesepuffer (64 KiB); ab Byte 70 000 sperrt ein zweites Handle den Rest (LockFile): Der erste Block
        // liest sich, der zweite scheitert mit IOException (Sperrverletzung).
        var path = _tmp.Combine("l.jsonl");
        var lines = Enumerable.Range(0, 2000).Select(i => $"{{\"n\":{i},\"pad\":\"{new string('x', 40)}\"}}").ToList();
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Assert.True(new FileInfo(path).Length > 100_000);
        using var tailer = new JsonlTailer(path);

        IReadOnlyList<string> first;
        using (var locker = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            const long lockFrom = 70_000;
            locker.Lock(lockFrom, locker.Length - lockFrom);
            first = tailer.ReadNewLines(DateTimeOffset.Now);   // wirft nicht
            Assert.InRange(first.Count, 1, lines.Count - 1);    // die Zeilen bis zum Fehler
            Assert.Equal(lines.Take(first.Count), first);
            locker.Unlock(lockFrom, locker.Length - lockFrom);
        }

        var rest = tailer.ReadNewLines(DateTimeOffset.Now);    // liest an derselben Stelle weiter
        Assert.Equal(lines, first.Concat(rest));
    }

    [Fact]
    public void Gekürzte_Datei_wird_neu_gelesen()
    {
        var path = _tmp.Combine("b.jsonl");
        using var tailer = new JsonlTailer(path);
        File.WriteAllText(path, "{\"x\":1}\n{\"x\":2}\n");
        Assert.Equal(2, tailer.ReadNewLines(DateTimeOffset.Now).Count);
        File.WriteAllText(path, "{\"y\":1}\n");
        Assert.Equal(new[] { "{\"y\":1}" }, tailer.ReadNewLines(DateTimeOffset.Now));
    }
}

public sealed class ToolFormatTests
{
    private static JsonElement J(object o) => JsonSerializer.SerializeToElement(o);

    [Fact]
    public void Bash_zeigt_Beschreibung_und_Befehl()
    {
        var input = J(new { command = "git status", description = "Status   prüfen" });
        Assert.Equal("Status prüfen", ToolFormat.Summary(input));
        Assert.Equal(("git status", DetailStyle.Command), ToolFormat.Detail("Bash", input));
    }

    [Fact]
    public void Edit_zeigt_alt_und_neu()
    {
        var (text, style) = ToolFormat.Detail("Edit", J(new { file_path = "a.cs", old_string = "x", new_string = "y" }));
        Assert.Equal("— alt —\nx\n— neu —\ny", text);
        Assert.Equal(DetailStyle.Content, style);
    }

    [Fact]
    public void Sonst_Parameterliste_ab_zwei_Feldern()
    {
        Assert.Equal((string.Empty, DetailStyle.None), ToolFormat.Detail("Read", J(new { file_path = "a.cs" })));
        var (text, _) = ToolFormat.Detail("Grep", J(new { pattern = "foo", path = "src", head_limit = 5 }));
        Assert.Equal("pattern: foo\npath: src\nhead_limit: 5", text);
    }

    [Fact]
    public void Einsame_Ersatzzeichen_in_Namen_und_Werten_werden_ersetzt()
    {
        // JsonProperty.Name und GetString() warfen InvalidOperationException.
        using var doc = JsonDocument.Parse("""{"pattern":"a\ud800","p\udc00th":"src"}""");
        Assert.Equal("a�", ToolFormat.Summary(doc.RootElement));
        Assert.Equal(("pattern: a�\np�th: src", DetailStyle.Content), ToolFormat.Detail("Grep", doc.RootElement));
    }
}
