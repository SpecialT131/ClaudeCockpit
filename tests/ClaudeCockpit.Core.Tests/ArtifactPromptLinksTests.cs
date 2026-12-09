// ArtifactPromptLinksTests.cs
// Stand: 2026-11-19
using System.Text;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactPromptLinksTests
{
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";

    private static RawLine L(string json) => new(1, 0, Encoding.UTF8.GetByteCount(json), json);

    [Fact]
    public void Find_normalisiert_und_entdoppelt()
    {
        var links = ArtifactPromptLinks.Find("siehe https://claude.ai/artifact/AbC-1?x=1#y und https://claude.ai/artifact/AbC-1");
        Assert.Equal(["https://claude.ai/artifact/AbC-1"], links);
    }

    [Fact]
    public void Find_haelt_die_Reihenfolge_und_nimmt_nur_die_Linkform_der_Stufe_A()
    {
        const string text = "erst https://claude.ai/artifact/Zwei, dann (https://Claude.AI/artifact/Eins/) und "
            + "http://claude.ai/artifact/Http https://claude.ai.evil.com/artifact/Fremd https://claude.ai/artifacts/Mehrzahl "
            + "https://claude.ai/artifact/Unter_strich https://claude.ai:8443/artifact/Port https://claude.ai/artifact/";
        Assert.Equal(["https://claude.ai/artifact/Zwei", "https://claude.ai/artifact/Eins"], ArtifactPromptLinks.Find(text));
        Assert.Empty(ArtifactPromptLinks.Find(null));
        Assert.Empty(ArtifactPromptLinks.Find(""));
        Assert.Empty(ArtifactPromptLinks.Find("kein Link, nur claude.ai/artifact ohne Schema"));
    }

    [Fact]
    public void Find_liefert_hoechstens_50()
    {
        var text = string.Join(" ", Enumerable.Range(0, 80).Select(i => $"https://claude.ai/artifact/A{i}"));
        var links = ArtifactPromptLinks.Find(text);
        Assert.Equal(50, links.Count);
        Assert.Equal("https://claude.ai/artifact/A0", links[0]);
        Assert.Equal("https://claude.ai/artifact/A49", links[49]);
    }

    [Fact]
    public void Linkformen_und_Abfrage_fuehren_zusammen()
    {
        var link = Assert.Single(ArtifactPromptLinks.Find($"https://claude.ai/code/artifact/{Uuid}?a=1#b"));
        Assert.Equal("https://claude.ai/code/artifact/" + Uuid, link);
        var call = ArtifactPromptLinks.Call(link, "linked:0123456789abcdef");
        Assert.Equal(Uuid, call.Key);
        Assert.Equal(link, call.AliasKey);
        Assert.Equal(link, call.Url);
        Assert.Equal(ArtifactChange.Linked, call.Change);
        Assert.Equal("linked:0123456789abcdef", call.ToolUseId);
        Assert.Null(call.Title);
        Assert.Null(call.Kind);
        Assert.Null(call.Version);

        var plain = ArtifactPromptLinks.Call("https://claude.ai/artifact/AbC-1", "linked:1");
        Assert.Equal("https://claude.ai/artifact/AbC-1", plain.Key);
        Assert.Null(plain.AliasKey);
    }

    [Fact]
    public void Prompt_des_Owners_zaehlt()
    {
        const string json = """{"type":"user","sessionId":"s1","message":{"role":"user","content":"Schau dir https://claude.ai/artifact/X1 an"}}""";
        var (text, link) = Assert.Single(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
        Assert.Equal("https://claude.ai/artifact/X1", link);
        Assert.Equal("Schau dir https://claude.ai/artifact/X1 an", text);
    }

    [Fact]
    public void Queued_command_zaehlt()
    {
        const string json = """{"type":"attachment","sessionId":"s1","attachment":{"type":"queued_command","prompt":"und noch https://claude.ai/artifact/X2"}}""";
        var (_, link) = Assert.Single(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
        Assert.Equal("https://claude.ai/artifact/X2", link);
    }

    [Fact]
    public void Queue_operation_zaehlt_nicht()
    {
        const string json = """{"type":"queue-operation","operation":"enqueue","timestamp":"2026-11-19T10:00:00.000Z","sessionId":"s1","content":"und noch https://claude.ai/artifact/X2"}""";
        Assert.Empty(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
        Assert.Empty(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: true));
    }

    [Fact]
    public void Auftrag_an_Agenten_zaehlt_nicht()
    {
        const string json = """{"type":"user","isSidechain":true,"sessionId":"s1","message":{"role":"user","content":"Lies https://claude.ai/artifact/X1"}}""";
        Assert.Empty(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: true));
        const string queued = """{"type":"attachment","isSidechain":true,"attachment":{"type":"queued_command","prompt":"Lies https://claude.ai/artifact/X1"}}""";
        Assert.Empty(ArtifactPromptLinks.FromLine(L(queued), isAgentTranscript: true));
    }

    [Fact]
    public void Agenten_Panel_zaehlt()
    {
        const string json = """{"type":"user","isSidechain":true,"origin":{"kind":"human"},"sessionId":"s1","message":{"role":"user","content":"Nimm https://claude.ai/artifact/X3"}}""";
        var (_, link) = Assert.Single(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: true));
        Assert.Equal("https://claude.ai/artifact/X3", link);
        const string queued = """{"type":"attachment","isSidechain":true,"attachment":{"type":"queued_command","origin":{"kind":"human"},"prompt":"Nimm https://claude.ai/artifact/X4"}}""";
        Assert.Equal("https://claude.ai/artifact/X4", Assert.Single(ArtifactPromptLinks.FromLine(L(queued), isAgentTranscript: true)).Link);
    }

    [Fact]
    public void Andere_Herkunft_im_Agentenprotokoll_zaehlt_nicht()
    {
        const string json = """{"type":"user","isSidechain":true,"isMeta":true,"origin":{"kind":"coordinator"},"message":{"role":"user","content":"Siehe https://claude.ai/artifact/X5"}}""";
        Assert.Empty(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: true));
    }

    [Theory]
    [InlineData("""{"type":"user","isMeta":true,"message":{"role":"user","content":"Hinweis https://claude.ai/artifact/M1"}}""")]
    [InlineData("""{"type":"user","message":{"role":"user","content":"<command-name>/review</command-name>\n<command-args>https://claude.ai/artifact/M2</command-args>"}}""")]
    [InlineData("""{"type":"user","message":{"role":"user","content":"<system-reminder>\nsiehe https://claude.ai/artifact/M3\n</system-reminder>"}}""")]
    [InlineData("""{"type":"user","origin":{"kind":"task-notification"},"message":{"role":"user","content":"<task-notification>\n<summary>fertig https://claude.ai/artifact/M4</summary>\n</task-notification>"}}""")]
    [InlineData("""{"type":"assistant","message":{"role":"assistant","content":[{"type":"text","text":"Hier: https://claude.ai/artifact/M5"}]}}""")]
    public void Meta_und_Befehle_zaehlen_nicht(string json)
    {
        Assert.Empty(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
    }

    [Fact]
    public void Inhaltsliste_mit_Bild_zaehlt()
    {
        const string json = """{"type":"user","message":{"role":"user","content":[{"type":"image","source":{"type":"base64","media_type":"image/png","data":"iVBORw0KGgo="}},{"type":"text","text":"Was steht in https://claude.ai/artifact/B1?"}]}}""";
        var (text, link) = Assert.Single(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
        Assert.Equal("https://claude.ai/artifact/B1", link);
        Assert.Equal("Was steht in https://claude.ai/artifact/B1?", text);
    }

    [Fact]
    public void Derselbe_Link_zweimal_in_einer_Nachricht_zaehlt_einmal()
    {
        const string json = """{"type":"user","message":{"role":"user","content":[{"type":"text","text":"https://claude.ai/artifact/D1"},{"type":"text","text":"nochmal https://claude.ai/artifact/D1?x"}]}}""";
        Assert.Single(ArtifactPromptLinks.FromLine(L(json), isAgentTranscript: false));
    }

    [Fact]
    public void Kaputte_Zeile_ergibt_nichts()
    {
        Assert.Empty(ArtifactPromptLinks.FromLine(L("""{"type":"user","message":"https://claude.ai/artifact/K1"""), isAgentTranscript: false));
    }

    [Fact]
    public void RefId_ist_stabil()
    {
        var a = ArtifactPromptLinks.RefId("s1", "Text", "https://claude.ai/artifact/X1");
        Assert.Equal(a, ArtifactPromptLinks.RefId("s1", "Text", "https://claude.ai/artifact/X1"));
        Assert.StartsWith("linked:", a);
        Assert.Matches("^linked:[0-9a-f]{16}$", a);
        Assert.NotEqual(a, ArtifactPromptLinks.RefId("s1", "Text", "https://claude.ai/artifact/X2"));
        Assert.NotEqual(a, ArtifactPromptLinks.RefId("s2", "Text", "https://claude.ai/artifact/X1"));
        Assert.NotEqual(a, ArtifactPromptLinks.RefId("s1", "Text2", "https://claude.ai/artifact/X1"));
        // Trennzeichen: „s1“ + „Tex“ + … ergibt nicht dasselbe wie „s1T“ + „ex“ + …
        Assert.NotEqual(ArtifactPromptLinks.RefId("s1", "Tex", "t"), ArtifactPromptLinks.RefId("s1T", "ex", "t"));
        Assert.Equal(ArtifactPromptLinks.RefId(null, "Text", "l"), ArtifactPromptLinks.RefId("", "Text", "l"));
    }
}
