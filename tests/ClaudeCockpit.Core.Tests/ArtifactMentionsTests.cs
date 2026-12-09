// ArtifactMentionsTests.cs – Artefakt-Links in Claudes Antworten
// Zweck: Find (Links wie ArtifactPromptLinks.Find, Titel aus dem ersten Markdown-Link mit demselben Ziel, bereinigt; Code-Blöcke
//        zählen; andere Formen nicht; höchstens 50), RefId („mentioned:“, derselbe Hash wie „linked:“, dessen Werte gleich
//        bleiben), Call (Bezug Mentioned mit Titel, Schlüssel wie „verlinkt“) und AnswerTexts.
// Stand: 2026-12-03
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactMentionsTests
{
    private const string U = "26ab2924-1111-4222-8333-444455556666";

    private static string L(string id) => "https://claude.ai/artifact/" + id;

    private static (string Link, string? Title)[] Pairs(IReadOnlyList<ArtifactMention> list) =>
        [.. list.Select(m => (m.Link, m.Title))];

    [Fact]
    public void Markdown_Link_traegt_den_Titel()
    {
        Assert.Equal([(L("abc-1"), "Dashboard Q3")], Pairs(ArtifactMentions.Find("Fertig: [Dashboard Q3](" + L("abc-1") + ").")));
    }

    [Fact]
    public void Nackter_Link_ohne_Titel()
    {
        Assert.Equal([(L("abc-1"), (string?)null)], Pairs(ArtifactMentions.Find("Siehe " + L("abc-1"))));
        Assert.Empty(ArtifactMentions.Find(null));
        Assert.Empty(ArtifactMentions.Find(""));
    }

    [Fact]
    public void Mehrere_Links_in_Reihenfolge_ohne_Doppelte()
    {
        var text = L("a") + " und [B](" + L("b") + ") und [A neu](" + L("a") + "?x=1)";
        Assert.Equal([(L("a"), "A neu"), (L("b"), "B")], Pairs(ArtifactMentions.Find(text)));
    }

    [Fact]
    public void Code_Link_normalisiert()
    {
        var m = Assert.Single(ArtifactMentions.Find("[X](https://claude.ai/code/artifact/" + U + "/?v=2#k)"));
        Assert.Equal("https://claude.ai/code/artifact/" + U, m.Link);
        Assert.Equal("X", m.Title);
    }

    [Theory]
    [InlineData("**Setup  M365**", "Setup M365")]
    [InlineData("`x`", "x")]
    [InlineData(" ", null)]
    [InlineData("https://claude.ai/artifact/abc", null)]          // der Link selbst als Text
    [InlineData("http-Seite", null)]                              // beginnt mit „http“
    [InlineData("A\u0007B", "AB")]                                // Steuerzeichen fallen weg
    [InlineData("_Hilfsartikel zu Klickwegen_", "Hilfsartikel zu Klickwegen")]
    public void Titel_bereinigt(string linkText, string? expected)
    {
        var m = Assert.Single(ArtifactMentions.Find("[" + linkText + "](" + L("abc") + ")"));
        Assert.Equal(L("abc"), m.Link);
        Assert.Equal(expected, m.Title);
    }

    [Fact]
    public void Titel_hoechstens_MaxTitleChars()
    {
        Assert.Equal(300, ArtifactMentions.MaxTitleChars);
        var ok = new string('T', ArtifactMentions.MaxTitleChars);
        Assert.Equal(ok, Assert.Single(ArtifactMentions.Find("[" + ok + "](" + L("lang") + ")")).Title);
        // länger: kein Markdown-Link im Sinne der Regel, der Link zählt ohne Titel
        Assert.Null(Assert.Single(ArtifactMentions.Find("[" + ok + "T](" + L("lang") + ")")).Title);
    }

    [Fact]
    public void Erster_Markdown_Link_gilt_auch_nach_nacktem_Link()
    {
        var text = "Erst " + L("n1") + ", dann [Name eins](" + L("n1") + ") und [Name zwei](" + L("n1") + ")";
        Assert.Equal([(L("n1"), "Name eins")], Pairs(ArtifactMentions.Find(text)));
    }

    [Fact]
    public void Markdown_Link_mit_spitzen_Klammern_und_Titelattribut()
    {
        Assert.Equal("Seite", Assert.Single(ArtifactMentions.Find("[Seite](<" + L("p1") + ">)")).Title);
        Assert.Equal("Seite", Assert.Single(ArtifactMentions.Find("[Seite](" + L("p1") + " \"Tooltip\")")).Title);
    }

    [Fact]
    public void Link_im_Codeblock_zaehlt()
    {
        var m = Assert.Single(ArtifactMentions.Find("```\n" + L("c") + "\n```"));
        Assert.Equal(L("c"), m.Link);
        Assert.Null(m.Title);
    }

    [Theory]
    [InlineData("http://claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifacts/x")]
    [InlineData("https://evil.example/claude.ai/artifact/x")]
    [InlineData("https://claude.ai/artifact/x_y")]
    [InlineData("[Böse](https://evil.example/claude.ai/artifact/x)")]
    public void Andere_Formen_zaehlen_nicht(string text)
    {
        Assert.Empty(ArtifactMentions.Find(text));
    }

    [Fact]
    public void Hoechstens_MaxLinks()
    {
        var text = string.Join(" ", Enumerable.Range(0, 60).Select(i => $"[T{i}]({L("A" + i)})"));
        var list = ArtifactMentions.Find(text);
        Assert.Equal(ArtifactPromptLinks.MaxLinks, list.Count);
        Assert.Equal(50, list.Count);
        for (var i = 0; i < 50; i++) Assert.Equal((L("A" + i), "T" + i), (list[i].Link, list[i].Title));
    }

    [Fact]
    public void Sehr_langer_Text_haengt_nicht()
    {
        // viele offene Klammern ohne Abschluss und ein Link am Ende: die Suche bleibt begrenzt
        var text = string.Concat(Enumerable.Repeat("[" + new string('x', 299), 2000)) + " [Ende](" + L("end") + ")";
        var m = Assert.Single(ArtifactMentions.Find(text));
        Assert.Equal(L("end"), m.Link);
        Assert.Equal("Ende", m.Title);
    }

    [Fact]
    public void RefId_Form()
    {
        var a = ArtifactMentions.RefId("s1", "Text", L("X1"));
        Assert.StartsWith(ArtifactMentions.RefIdPrefix, a);
        Assert.Equal("mentioned:", ArtifactMentions.RefIdPrefix);
        Assert.Equal(26, a.Length);
        Assert.Matches("^mentioned:[0-9a-f]{16}$", a);
        Assert.Equal(a, ArtifactMentions.RefId("s1", "Text", L("X1")));
        Assert.NotEqual(a, ArtifactMentions.RefId("s2", "Text", L("X1")));
        Assert.NotEqual(a, ArtifactMentions.RefId("s1", "Text2", L("X1")));
        Assert.Equal(ArtifactMentions.RefId(null, "Text", "l"), ArtifactMentions.RefId("", "Text", "l"));
        // derselbe Hash wie „verlinkt“, aber eine andere Kennung
        var linked = ArtifactPromptLinks.RefId("s1", "Text", L("X1"));
        Assert.NotEqual(a, linked);
        Assert.Equal(a["mentioned:".Length..], linked["linked:".Length..]);
        // „verlinkt“ bleibt unverändert (vor der Änderung ausgerechnet: SHA-256 über „s\0t\0l“)
        Assert.Equal("linked:b90453a7993c3cc1", ArtifactPromptLinks.RefId("s", "t", "l"));
        Assert.Throws<ArgumentNullException>(() => ArtifactMentions.RefId("s", null!, "l"));
        Assert.Throws<ArgumentNullException>(() => ArtifactMentions.RefId("s", "t", null!));
    }

    [Fact]
    public void Call_traegt_Mentioned_und_Titel()
    {
        var link = "https://claude.ai/code/artifact/" + U;
        var call = ArtifactMentions.Call(link, "T", "mentioned:0123456789abcdef");
        var linked = ArtifactPromptLinks.Call(link, "linked:0123456789abcdef");
        Assert.Equal(ArtifactChange.Mentioned, call.Change);
        Assert.Equal("T", call.Title);
        Assert.Equal("mentioned:0123456789abcdef", call.ToolUseId);
        Assert.Equal((linked.Key, linked.Url, linked.AliasKey), (call.Key, call.Url, call.AliasKey));
        Assert.Equal(U, call.Key);
        Assert.Null(call.Kind);
        Assert.Null(call.TypeUrl);
        Assert.Null(call.Version);

        var plain = ArtifactMentions.Call(L("AbC-1"), null, "mentioned:1");
        Assert.Equal(L("AbC-1"), plain.Key);
        Assert.Null(plain.AliasKey);
        Assert.Null(plain.Title);
    }

    [Theory]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"end_turn","content":[{"type":"text","text":"Fertig"}]}}""", "Fertig")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"tool_use","content":[{"type":"text","text":"Ich prüfe"}]}}""", null)]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":null,"content":[{"type":"text","text":"Alt"}]}}""", "Alt")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"Ohne"}]}}""", "Ohne")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"stop_sequence","content":[{"type":"text","text":"Halt"}]}}""", "Halt")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"max_tokens","content":[{"type":"text","text":"Lang"}]}}""", "Lang")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"end_turn","content":"Als Zeichenkette"}}""", "Als Zeichenkette")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"end_turn","content":[{"type":"thinking","thinking":"siehe https://claude.ai/artifact/x"}]}}""", null)]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","stop_reason":"end_turn","content":[{"type":"tool_use","id":"t1","name":"Artifact","input":{"action":"read","url":"https://claude.ai/artifact/x"}}]}}""", null)]
    [InlineData("""{"type":"user","message":{"role":"user","content":[{"type":"text","text":"Nutzer https://claude.ai/artifact/x"}]}}""", null)]
    [InlineData("""{"type":"assistant","message":"kaputt"}""", null)]
    [InlineData("""{"type":"assistant","message":{"stop_reason":"end_turn","content":[{"type":1,"text":"x"},{"type":"text","text":2}]}}""", null)]
    public void AnswerTexts_nach_stop_reason(string json, string? expected)
    {
        using var doc = JsonDocument.Parse(json);
        var texts = ArtifactMentions.AnswerTexts(doc.RootElement);
        if (expected is null) Assert.Empty(texts);
        else Assert.Equal([expected], texts);
    }
}
