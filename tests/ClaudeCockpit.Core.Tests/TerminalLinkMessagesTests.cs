// TerminalLinkMessagesTests.cs – Nachrichten link-check, terminal-link-open, link-check-result
// Zweck: Lesen und Grenzen der beiden JS → Host-Nachrichten (höchstens 20 Einträge zu 1024 Zeichen, genau ein Feld), Schreiben
//        von link-check-result, Schreiben von preview-show nur mit Pfad; nur die Hauptseite nimmt sie an (alle Nebenfenster
//        und die Zentrale verwerfen sie).
// Stand: 2026-11-25
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class TerminalLinkMessagesTests
{
    private static WebMessage? P(string json) => WebMessageParser.Parse(json);
    private static string Items(params string[] items) => "[" + string.Join(",", items.Select(i => JsonSerializer.Serialize(i))) + "]";

    [Fact]
    public void LinkCheck_liest_id_und_Eintraege()
    {
        var m = Assert.IsType<LinkCheckMessage>(P("""{"type":"link-check","id":7,"items":["a.md","C:\\x\\y.cs:12","file:///C:/a.md"]}"""));
        Assert.Equal(7, m.Id);
        Assert.Equal(["a.md", @"C:\x\y.cs:12", "file:///C:/a.md"], m.Items);
    }

    [Fact]
    public void LinkCheck_20_Eintraege_gehen_21_nicht()
    {
        Assert.NotNull(P("{\"type\":\"link-check\",\"id\":1,\"items\":" + Items(Enumerable.Repeat("a", 20).ToArray()) + "}"));
        Assert.Null(P("{\"type\":\"link-check\",\"id\":1,\"items\":" + Items(Enumerable.Repeat("a", 21).ToArray()) + "}"));
    }

    [Fact]
    public void LinkCheck_1024_Zeichen_gehen_1025_nicht()
    {
        Assert.NotNull(P("{\"type\":\"link-check\",\"id\":1,\"items\":" + Items(new string('a', 1024)) + "}"));
        Assert.Null(P("{\"type\":\"link-check\",\"id\":1,\"items\":" + Items("ok", new string('a', 1025)) + "}"));
    }

    [Theory]
    [InlineData("""{"type":"link-check","items":["a"]}""")]
    [InlineData("""{"type":"link-check","id":0,"items":["a"]}""")]
    [InlineData("""{"type":"link-check","id":"1","items":["a"]}""")]
    [InlineData("""{"type":"link-check","id":1}""")]
    [InlineData("""{"type":"link-check","id":1,"items":"a"}""")]
    [InlineData("""{"type":"link-check","id":1,"items":[1]}""")]
    [InlineData("""{"type":"link-check","id":1,"items":["a",null]}""")]
    public void LinkCheck_ungueltig_wird_verworfen(string json) => Assert.Null(P(json));

    [Fact]
    public void TerminalLinkOpen_genau_ein_Feld()
    {
        Assert.Equal("https://claude.ai/artifact/x", Assert.IsType<TerminalLinkOpenMessage>(P("""{"type":"terminal-link-open","uri":"https://claude.ai/artifact/x"}""")).Uri);
        var byPath = Assert.IsType<TerminalLinkOpenMessage>(P("""{"type":"terminal-link-open","path":"docs\\a.md:3"}"""));
        Assert.Equal(@"docs\a.md:3", byPath.Path);
        Assert.Null(byPath.Uri);
        Assert.Null(P("""{"type":"terminal-link-open"}"""));
        Assert.Null(P("""{"type":"terminal-link-open","uri":"https://a.de","path":"a"}"""));
        Assert.Null(P("""{"type":"terminal-link-open","uri":null,"path":null}"""));
        Assert.Null(P("""{"type":"terminal-link-open","uri":""}"""));
        Assert.Null(P("""{"type":"terminal-link-open","path":1}"""));
        Assert.NotNull(P("{\"type\":\"terminal-link-open\",\"path\":\"" + new string('a', 1024) + "\"}"));
        Assert.Null(P("{\"type\":\"terminal-link-open\",\"path\":\"" + new string('a', 1025) + "\"}"));
        // URLs gehen wie bei open-link auch über 1024 Zeichen (bis 32768); nur der Pfadtext bleibt bei 1024.
        var longUri = "https://example.com/?q=" + new string('a', 1500 - 23);
        Assert.Equal(longUri, Assert.IsType<TerminalLinkOpenMessage>(P("{\"type\":\"terminal-link-open\",\"uri\":\"" + longUri + "\"}")).Uri);
        Assert.NotNull(P("{\"type\":\"terminal-link-open\",\"uri\":\"" + new string('a', 32768) + "\"}"));
        Assert.Null(P("{\"type\":\"terminal-link-open\",\"uri\":\"" + new string('a', 32769) + "\"}"));
    }

    [Fact]
    public void Typnamen()
    {
        Assert.Equal("link-check", WebMessageParser.TypeName(new LinkCheckMessage(1, ["a"])));
        Assert.Equal("terminal-link-open", WebMessageParser.TypeName(new TerminalLinkOpenMessage("u", null)));
    }

    [Fact]
    public void Nur_die_Hauptseite_nimmt_sie_an()
    {
        WebMessage[] all = [new LinkCheckMessage(1, ["a"]), new TerminalLinkOpenMessage(null, "a")];
        foreach (var message in all)
        {
            Assert.False(WebMessageParser.IsTerminalMessage(message));
            Assert.False(AgentWindowMessages.Accepts(message, out var reason));
            Assert.Equal("nur im Hauptfenster", reason);
            Assert.False(TasksWindowMessages.Accepts(message, out _));
            Assert.False(ArtifactWindowMessages.Accepts(message));
            Assert.False(CentralMessages.Accepts(message, out _));
            Assert.False(ArchiveWindowMessages.Accepts(message, out _));
            Assert.False(PreviewWindowMessages.Accepts(message, "t1", out _));
            Assert.False(UsageWindowMessages.Accepts(message, out _));
        }
    }

    [Fact]
    public void LinkCheckResult_schreibt_id_und_Arten()
    {
        var json = HostMessages.LinkCheckResult(7, [new LinkCheckItem("a.md", "markdown"), new LinkCheckItem("b", null), new LinkCheckItem("c", "folder")]);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal("link-check-result", root.GetProperty("type").GetString());
        Assert.Equal(7, root.GetProperty("id").GetInt32());
        var items = root.GetProperty("items");
        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal("a.md", items[0].GetProperty("text").GetString());
        Assert.Equal("markdown", items[0].GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("kind").ValueKind);
        Assert.Equal("folder", items[2].GetProperty("kind").GetString());
    }

    [Fact]
    public void PreviewShow_nur_mit_Pfad()
    {
        using var doc = JsonDocument.Parse(HostMessages.PreviewShow(@"C:\a.md", null, null));
        Assert.Equal("preview-show", doc.RootElement.GetProperty("type").GetString());
        Assert.Equal(@"C:\a.md", doc.RootElement.GetProperty("path").GetString());
    }
}
