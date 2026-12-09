// WebMessagesTests.cs – Nachrichten der Gruppe „Ganzes Projekt“ im Reiter „Artefakte“
// Zweck: JS → Host artifacts-project-visible { visible } und artifacts-project-prefs { sort, open } streng gelesen (Pflicht,
//        Wahrheitswert bzw. genau „recent“, „name“, „created“; sonst verworfen), ohne term, nur Hauptseite; Host → JS
//        artifacts-project { entries, reading, progress } (Einträge des Verzeichnisses in camelCase, Titel auf 200 Zeichen
//        gekürzt, progress 0–100 nur beim Lesen) und der Text der Hinweisleiste, wenn das Speichern scheitert. Die
//        Typname-Tabelle (96 Typen) und die Pflichtfelder für den Typname-Test stehen in BridgeTests.
// Stand: 2026-11-19
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class WebMessagesTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    private static WebMessage? P(string json) => WebMessageParser.Parse(json);

    [Fact]
    public void Artifacts_project_visible_streng()
    {
        Assert.Equal(new ArtifactsProjectVisibleMessage(true), P("""{"type":"artifacts-project-visible","visible":true}"""));
        Assert.Equal(new ArtifactsProjectVisibleMessage(false), P("""{"type":"artifacts-project-visible","visible":false,"term":"x y"}"""));
        // Fehlt, null, Text statt Wahrheitswert, Zahl, Liste: verworfen.
        foreach (var bad in new[] { "", ",\"visible\":null", ",\"visible\":\"true\"", ",\"visible\":1", ",\"visible\":0", ",\"visible\":[true]" })
            Assert.Null(P("{\"type\":\"artifacts-project-visible\"" + bad + "}"));
        var message = new ArtifactsProjectVisibleMessage(true);
        Assert.Equal("artifacts-project-visible", WebMessageParser.TypeName(message));
        Assert.False(WebMessageParser.IsTerminalMessage(message));
        AssertOnlyMainPage(message);
    }

    [Fact]
    public void Artifacts_project_prefs_streng()
    {
        Assert.Equal(new ArtifactsProjectPrefsMessage("recent", false), P("""{"type":"artifacts-project-prefs","sort":"recent","open":false}"""));
        Assert.Equal(new ArtifactsProjectPrefsMessage("name", true), P("""{"type":"artifacts-project-prefs","sort":"name","open":true,"x":1}"""));
        Assert.Equal(new ArtifactsProjectPrefsMessage("created", true), P("""{"type":"artifacts-project-prefs","open":true,"sort":"created"}"""));
        Assert.Equal(["recent", "name", "created"], CockpitConfig.ArtifactsProjectSortValues);
        // Unbekannte oder falsch geschriebene Sortierung, fehlende Felder, falsche Typen: verworfen.
        foreach (var sort in new[] { null, "null", "\"x\"", "\"\"", "\"Recent\"", "\"name \"", "1", "true", "[\"name\"]", "\"\\ud800\"" })
            Assert.Null(P(Prefs(sort, "true")));
        foreach (var open in new[] { null, "null", "\"true\"", "1", "0", "{}" })
            Assert.Null(P(Prefs("\"name\"", open)));
        var message = new ArtifactsProjectPrefsMessage("name", true);
        Assert.Equal("artifacts-project-prefs", WebMessageParser.TypeName(message));
        Assert.False(WebMessageParser.IsTerminalMessage(message));
        AssertOnlyMainPage(message);
        Assert.Equal("Die Einstellung „Artefakte: Ganzes Projekt“ wurde nicht gespeichert (Datei gesperrt).",
            HostTexts.ArtifactsProjectNotSaved("Datei gesperrt"));
    }

    private static string Prefs(string? sort, string? open)
    {
        var json = "{\"type\":\"artifacts-project-prefs\"";
        if (sort is not null) json += ",\"sort\":" + sort;
        if (open is not null) json += ",\"open\":" + open;
        return json + "}";
    }

    /// <summary>Nebenfenster nehmen die Nachrichten nicht an: Den Reiter „Artefakte“ hat nur die Hauptseite.</summary>
    private static void AssertOnlyMainPage(WebMessage message)
    {
        Assert.False(AgentWindowMessages.Accepts(message, out var reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(TasksWindowMessages.Accepts(message, out reason));
        Assert.Equal("nur im Hauptfenster", reason);
        Assert.False(ArtifactWindowMessages.Accepts(message));
    }

    private static CatalogArtifact Entry(string key, string? title, IReadOnlyList<string>? aliases = null) =>
        new(key, "https://claude.ai/artifact/" + key, title, ArtifactKind.Markdown, "Quiz", 3, false, ArtifactChange.Read, T0.AddMinutes(5), T0,
            "s1", "Stufe 6 umsetzen", T0.AddMinutes(-10), aliases ?? ["https://claude.ai/artifact/" + key]);

    [Fact]
    public void ArtifactsProject_Form()
    {
        using var doc = JsonDocument.Parse(HostMessages.ArtifactsProject([Entry("art_01", "Bericht")], reading: false, progress: 40));
        var root = doc.RootElement;
        Assert.Equal("artifacts-project", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("reading").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("progress").ValueKind);   // außerhalb des Lesens kein Anteil
        var e = Assert.Single(root.GetProperty("entries").EnumerateArray());
        Assert.Equal("art_01", e.GetProperty("key").GetString());
        Assert.Equal("https://claude.ai/artifact/art_01", e.GetProperty("url").GetString());
        Assert.Equal("Bericht", e.GetProperty("title").GetString());
        Assert.Equal("markdown", e.GetProperty("kind").GetString());
        Assert.Equal("Quiz", e.GetProperty("typeTitle").GetString());
        Assert.Equal(3, e.GetProperty("version").GetInt32());
        Assert.False(e.GetProperty("deleted").GetBoolean());
        Assert.Equal("read", e.GetProperty("lastChange").GetString());
        Assert.Equal(T0.AddMinutes(5), e.GetProperty("lastAt").GetDateTimeOffset());
        Assert.Equal(T0, e.GetProperty("firstAt").GetDateTimeOffset());
        Assert.Equal("s1", e.GetProperty("sessionId").GetString());
        Assert.Equal("Stufe 6 umsetzen", e.GetProperty("sessionTitle").GetString());
        Assert.Equal(T0.AddMinutes(-10), e.GetProperty("sessionStarted").GetDateTimeOffset());
        Assert.Equal(["https://claude.ai/artifact/art_01"], e.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()));

        // Beim Lesen: Anteil 0–100 (geklemmt); ohne Anteil null.
        Assert.Equal(37, Progress(HostMessages.ArtifactsProject([], reading: true, progress: 37)));
        Assert.Equal(100, Progress(HostMessages.ArtifactsProject([], reading: true, progress: 250)));
        Assert.Equal(0, Progress(HostMessages.ArtifactsProject([], reading: true, progress: -3)));
        Assert.Null(Progress(HostMessages.ArtifactsProject([], reading: true, progress: null)));
        using (var empty = JsonDocument.Parse(HostMessages.ArtifactsProject([], reading: true, progress: 5)))
        {
            Assert.True(empty.RootElement.GetProperty("reading").GetBoolean());
            Assert.Empty(empty.RootElement.GetProperty("entries").EnumerateArray());
        }

        // Titel aus Claudes Daten gekürzt auf 200 Zeichen (Titel, Typname und Titel des Gesprächs); kürzere bleiben wörtlich.
        var longTitle = new string('a', 150) + "  " + new string('b', 150);
        var clipped = Entry("art_02", longTitle) with { TypeTitle = new string('t', 300), SessionTitle = new string('g', 201) };
        using var cut = JsonDocument.Parse(HostMessages.ArtifactsProject([clipped, Entry("art_03", "Zwei  Leer", [])], reading: false, progress: null));
        var entries = cut.RootElement.GetProperty("entries").EnumerateArray().ToList();
        foreach (var field in new[] { "title", "typeTitle", "sessionTitle" })
        {
            var text = entries[0].GetProperty(field).GetString()!;
            Assert.Equal(200, text.Length);
            Assert.EndsWith("…", text, StringComparison.Ordinal);
        }
        Assert.Equal("Zwei  Leer", entries[1].GetProperty("title").GetString());
        Assert.Empty(entries[1].GetProperty("aliases").EnumerateArray());
        // Ohne Titel bleibt null (die Seite zeigt dann die Kennung).
        using var untitled = JsonDocument.Parse(HostMessages.ArtifactsProject([Entry("art_04", null) with { SessionTitle = null }], false, null));
        var u = untitled.RootElement.GetProperty("entries")[0];
        Assert.Equal(JsonValueKind.Null, u.GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, u.GetProperty("sessionTitle").ValueKind);
    }

    private static int? Progress(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var p = doc.RootElement.GetProperty("progress");
        return p.ValueKind == JsonValueKind.Null ? null : p.GetInt32();
    }
}
