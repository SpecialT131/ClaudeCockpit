// ArtifactCallsTests.cs
// Stand: 2026-12-03
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCallsTests
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";
    private const string UuidLink = "https://claude.ai/code/artifact/" + Uuid;
    private const string TypeLink = "https://claude.ai/artifact/TypIdTypIdTypIdTypIdTy";

    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ArtifactCall? Run(string tool, string? input, string? result, string? text = null, bool isError = false) =>
        ArtifactCalls.Interpret(tool, "toolu_1", input is null ? null : J(input), result is null ? null : J(result), text, isError);

    private static string PageResult(bool updated, int seq, string path = "C:\\\\x\\\\seite.html") =>
        $$"""{"url":"{{Link}}","path":"{{path}}","artifact_id":"{{Uuid}}","title":"Prüfung","updated":{{(updated ? "true" : "false")}},"owned":true,"audience":"owner","seq":{{seq}},"version":"1794405117-e051"}""";

    [Fact]
    public void Neue_Seite_ist_Created_mit_Titel_Version_und_Art()
    {
        var c = Run("Artifact", """{"file_path":"C:\\x\\seite.html","icon":"gauge"}""", PageResult(false, 1));
        Assert.NotNull(c);
        Assert.Equal("toolu_1", c!.ToolUseId);
        Assert.Equal(Uuid, c.Key);
        Assert.Equal(Link, c.AliasKey);
        Assert.Equal(Link, c.Url);
        Assert.Equal("Prüfung", c.Title);
        Assert.Equal(ArtifactKind.Page, c.Kind);
        Assert.Null(c.TypeUrl);
        Assert.Equal(1, c.Version);
        Assert.Equal(ArtifactChange.Created, c.Change);
    }

    [Fact]
    public void Aenderung_ist_Updated_mit_Version_2()
    {
        var c = Run("Artifact", $$"""{"url":"{{Link}}","file_path":"C:\\x\\seite.html","edits":[{"old_str":"a","new_str":"b"}]}""", PageResult(true, 2));
        Assert.Equal(ArtifactChange.Updated, c!.Change);
        Assert.Equal(2, c.Version);
    }

    [Fact]
    public void Markdown_Seite_hat_Art_Markdown()
    {
        var c = Run("Artifact", """{"file_path":"C:\\x\\notiz.md"}""", PageResult(false, 1, "C:\\\\x\\\\notiz.md"));
        Assert.Equal(ArtifactKind.Markdown, c!.Kind);
    }

    [Fact]
    public void Aus_Typ_erzeugt_ist_Created_mit_TypeUrl()
    {
        var c = Run("Artifact", $$"""{"action":"publish","type_url":"{{TypeLink}}","title":"Entwurf"}""",
            $$"""{"created_from_type":true,"url":"{{Link}}","version":"1792436631-b877","owned":true,"title":"Entwurf","type":{"url":"{{TypeLink}}","release":"r"},"own_files":[],"type_files":["a"],"instructions":"siehe https://claude.ai/artifact/Anderer"}""");
        Assert.Equal(ArtifactChange.Created, c!.Change);
        Assert.Equal(ArtifactKind.Typed, c.Kind);
        Assert.Equal(TypeLink, c.TypeUrl);
        Assert.Equal(Link, c.Url);
        Assert.Equal(Link, c.Key);
        Assert.Null(c.AliasKey);
        Assert.Null(c.Version);
    }

    [Fact]
    public void Loeschen_ist_Deleted_mit_Link_aus_input()
    {
        var c = Run("Artifact", $$"""{"action":"delete","url":"{{Link}}"}""", """{"deleted":true}""");
        Assert.Equal(ArtifactChange.Deleted, c!.Change);
        Assert.Equal(Link, c.Url);
        Assert.Equal(Link, c.Key);
    }

    [Fact]
    public void Fehler_ergibt_nichts()
    {
        Assert.Null(Run("Artifact", $$"""{"action":"delete","url":"{{Link}}"}""", "\"Error: Deleting an Artifact needs the user's confirmation\"", isError: true));
        Assert.Null(Run("Artifact", $$"""{"url":"{{Link}}"}""", "\"Error: nope\""));
    }

    [Theory]
    [InlineData("""{"action":"list","limit":15}""")]
    [InlineData("""{"action":"pin","url":"https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv"}""")]
    [InlineData("""{"action":"unpin","url":"https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv"}""")]
    [InlineData("""{"action":"quickstart","intent":"other"}""")]
    [InlineData("""{"asset":true,"file_paths":["a.png"],"url":"https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv"}""")]
    [InlineData("""{"action":"read","asset":true,"url":"https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv"}""")]
    public void Auflisten_Anheften_Quickstart_und_Asset_ergeben_nichts(string input)
    {
        var result = $$"""{"url":"{{Link}}","artifact_id":"{{Uuid}}","title":"T","opened":true}""";
        Assert.Null(Run("Artifact", input, result, $"Opened the Artifact at {Link} for the user."));
    }

    [Fact]
    public void Read_mit_url_ist_gelesen()
    {
        // Ergebnis von read: nur file_read (Recherche 4.2); der Typ-Link im Ergebnistext wird nie zum Artefakt
        var c = Run("Artifact", $$"""{"action":"read","url":"{{Link}}","path":"project/Main.dc.html"}""",
            """{"file_read":{"saved_to":"C:\\x\\Main.dc.html","size_bytes":51195,"content_type":"text/html","sha256":"ab"}}""",
            $"Read project/Main.dc.html; the page comes from its Artifact type at {TypeLink}");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Read, c!.Change);
        Assert.Equal(Link, c.Url);
        Assert.Equal(Link, c.Key);
        Assert.Null(c.AliasKey);
        Assert.Null(c.Title);
        Assert.Null(c.Kind);
        Assert.Null(c.TypeUrl);
        Assert.Null(c.Version);
    }

    [Fact]
    public void Read_mit_Uuid_Link_und_Abfrage_wird_normalisiert()
    {
        var c = Run("Artifact", $$"""{"action":"read","url":"{{UuidLink}}?tab=1#oben"}""", """{"file_read":{"size_bytes":1}}""");
        Assert.Equal(ArtifactChange.Read, c!.Change);
        Assert.Equal(UuidLink, c.Url);
        Assert.Equal(Uuid, c.Key);
        Assert.Equal(UuidLink, c.AliasKey);
    }

    [Fact]
    public void Open_ist_geoeffnet()
    {
        // Form aus der Recherche, Abschnitt 4.2 „3. Öffnen“ (2.1.304)
        var c = Run("Artifact", $$"""{"action":"open","url":"{{Link}}"}""",
            $$"""{"opened":true,"url":"{{Link}}","artifact_id":"{{Uuid}}","title":"Prüfung","owned":true}""",
            $"Opened the Artifact at {Link} for the user. Nothing was published or changed.");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Opened, c!.Change);
        Assert.Equal("Prüfung", c.Title);
        Assert.Equal(Uuid, c.Key);
        Assert.Equal(Link, c.AliasKey);
        Assert.Equal(Link, c.Url);
        Assert.Null(c.Version);
    }

    [Fact]
    public void Open_ohne_Titel_im_Ergebnis_nimmt_keinen_aus_der_Eingabe()
    {
        var c = Run("Artifact", $$"""{"action":"open","url":"{{Link}}","title":"Geraten"}""", """{"opened":true}""");
        Assert.Equal(ArtifactChange.Opened, c!.Change);
        Assert.Equal(Link, c.Url);
        Assert.Null(c.Title);
    }

    // Name gelesener Artefakte: Claudes Ergebnis von read trägt den Titel unter file_read.title; der Titel des Typs (type.title) nie.
    [Fact]
    public void Read_mit_file_read_title_traegt_den_Titel()
    {
        var c = Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""",
            $$$"""{"file_read":{"url":"{{{Link}}}","title":"Quartalsbericht Q3","size_bytes":1,"type":{"url":"{{{TypeLink}}}","title":"Bericht-Typ"},"foreign":true}}""");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Read, c!.Change);
        Assert.Equal("Quartalsbericht Q3", c.Title);
        Assert.Equal(Link, c.Url);
        Assert.Equal(Link, c.Key);
        Assert.Null(c.TypeUrl);
    }

    [Fact]
    public void Read_mit_nur_Typ_Titel_bleibt_ohne_Titel()
    {
        var c = Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""",
            $$$$"""{"file_read":{"size_bytes":1,"type":{"url":"{{{{TypeLink}}}}","title":"Bericht-Typ"}}}""");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Read, c!.Change);
        Assert.Null(c.Title);
    }

    [Fact]
    public void Read_mit_leerem_file_read_title_bleibt_ohne_Titel()
    {
        var c = Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""", """{"file_read":{"title":"   ","size_bytes":1}}""");
        Assert.NotNull(c);
        Assert.Null(c!.Title);
    }

    [Fact]
    public void Read_title_oben_geht_vor_file_read_title()
    {
        var c = Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""", """{"title":"Oben","file_read":{"title":"Innen"}}""");
        Assert.Equal("Oben", c!.Title);
    }

    [Fact]
    public void Open_liest_file_read_nicht()
    {
        var c = Run("Artifact", $$"""{"action":"open","url":"{{Link}}"}""", $$$"""{"url":"{{{Link}}}","file_read":{"title":"Innen"}}""");
        Assert.Equal(ArtifactChange.Opened, c!.Change);
        Assert.Null(c.Title);
    }

    [Fact]
    public void Read_nur_mit_type_url_zaehlt_nicht()
    {
        Assert.Null(Run("Artifact", $$"""{"action":"read","type_url":"{{TypeLink}}","path":"page.html"}""",
            """{"file_read":{"size_bytes":1}}""", $"Read page.html of the Artifact type at {TypeLink}"));
    }

    [Fact]
    public void List_bleibt_ohne_Eintrag()
    {
        Assert.Null(Run("Artifact", """{"action":"list","limit":15}""",
            $$"""{"artifacts":[{"title":"T","url":"{{Link}}","favicon":"x","updatedAt":"2026-11-19"}],"total":1,"pins_enabled":true}"""));
    }

    [Fact]
    public void Read_mit_Fehler_zaehlt_nicht()
    {
        Assert.Null(Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""", """{"file_read":{"size_bytes":1}}""", isError: true));
        Assert.Null(Run("Artifact", $$"""{"action":"read","url":"{{Link}}"}""", "\"Error: not found\""));
        Assert.Null(Run("Artifact", $$"""{"action":"open","url":"{{Link}}"}""", "\"Error: not found\""));
    }

    [Theory]
    [InlineData(ArtifactChange.Read, "read")]
    [InlineData(ArtifactChange.Opened, "opened")]
    [InlineData(ArtifactChange.Linked, "linked")]
    [InlineData(ArtifactChange.Mentioned, "mentioned")]
    [InlineData(ArtifactChange.Deleted, "deleted")]
    public void Neue_Arten_klein_im_JSON(ArtifactChange change, string json)
    {
        Assert.Equal($"\"{json}\"", JsonSerializer.Serialize(change));
        Assert.Equal(change, JsonSerializer.Deserialize<ArtifactChange>($"\"{json}\""));
    }

    [Fact]
    public void Unbekannte_Aktion_ergibt_keinen_Eintrag()
    {
        Assert.Null(Run("Artifact", $$"""{"action":"teleport","url":"{{Link}}"}""", PageResult(true, 2)));
    }

    [Fact]
    public void Ohne_url_Feld_Link_aus_dem_Ergebnistext()
    {
        var c = Run("Artifact", """{"file_path":"C:\\x\\seite.html"}""", """{"title":"T","path":"C:\\x\\seite.html"}""",
            $"Published C:\\x\\seite.html at {Link} (Version 3, version id 1-2) Icon: \"gauge\".");
        Assert.NotNull(c);
        Assert.Equal(Link, c!.Url);
        Assert.Equal(3, c.Version);
        Assert.Equal(ArtifactChange.Created, c.Change);
    }

    [Fact]
    public void Typ_Link_wird_nie_Schluessel()
    {
        Assert.Null(Run("Artifact", $$"""{"action":"publish","type_url":"{{TypeLink}}"}""",
            $$"""{"type":{"url":"{{TypeLink}}"},"type_files":["{{TypeLink}}"],"instructions":"siehe {{TypeLink}}"}""",
            "Created."));
    }

    [Fact]
    public void Antwort_als_Zeichenkette()
    {
        var json = JsonSerializer.Serialize(PageResult(false, 1));
        var c = Run("Artifact", """{"file_path":"C:\\x\\seite.html"}""", json);
        Assert.NotNull(c);
        Assert.Equal(Uuid, c!.Key);
        Assert.Equal(1, c.Version);
    }

    [Fact]
    public void Uuid_Link_ergibt_Uuid_als_Schluessel()
    {
        var c = Run("Artifact", $$"""{"url":"{{UuidLink}}","file_path":"C:\\x\\a.html"}""", """{"title":"T","updated":true,"seq":4}""");
        Assert.Equal(Uuid, c!.Key);
        Assert.Equal(UuidLink, c.Url);
        Assert.Equal(UuidLink, c.AliasKey);
        Assert.Equal(ArtifactChange.Updated, c.Change);
        Assert.Equal(4, c.Version);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("batch")]
    public void ArtifactData_schreibend_ist_Updated_ohne_Version(string action)
    {
        var c = Run("ArtifactData", $$"""{"action":"{{action}}","url":"{{Link}}"}""", """{"ok":true,"seq":9}""");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Updated, c!.Change);
        Assert.Null(c.Version);
        Assert.Equal(Link, c.Url);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("list")]
    [InlineData("query")]
    public void ArtifactData_lesend_ergibt_nichts(string action)
    {
        Assert.Null(Run("ArtifactData", $$"""{"action":"{{action}}","url":"{{Link}}"}""", """{"rows":[]}"""));
    }

    [Theory]
    [InlineData("ArtifactComments")]
    [InlineData("ArtifactCheck")]
    [InlineData("Edit")]
    public void ArtifactComments_und_andere_Namen_ergeben_nichts(string tool)
    {
        Assert.Null(Run(tool, $$"""{"action":"create","url":"{{Link}}"}""", PageResult(false, 1)));
    }

    [Fact]
    public void Docs_Ergebnis_als_Inhaltsliste_wird_gelesen()
    {
        var c = Run("mcp__claude_ai_Claude_Docs__create", """{"title":"Notizen"}""",
            $$"""[{"type":"text","text":"Created doc at {{Link}}"},{"type":"text","text":" (Version 3)"}]""");
        Assert.NotNull(c);
        Assert.Equal(Link, c!.Url);
        Assert.Equal(ArtifactChange.Created, c.Change);
    }

    [Fact]
    public void Docs_Inhaltsliste_mit_Fehlertext_ergibt_nichts()
    {
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__create", """{"title":"x"}""", """[{"type":"text","text":"Error: nope"}]"""));
    }

    [Fact]
    public void Link_mit_Zeilenumbruch_am_Ende_ist_kein_Treffer_der_Form()
    {
        Assert.Null(Run("Artifact", $$"""{"url":"{{Link}}\n"}""", """{"ok":true}"""));
    }

    [Fact]
    public void Docs_create_mit_Link_ist_Created_Doc()
    {
        var c = Run("mcp__claude_ai_Claude_Docs__create", """{"title":"Notizen"}""", $$"""{"url":"{{Link}}","title":"Notizen"}""");
        Assert.NotNull(c);
        Assert.Equal(ArtifactChange.Created, c!.Change);
        Assert.Equal(ArtifactKind.Doc, c.Kind);
        Assert.Equal(Link, c.Url);
        Assert.Equal("Notizen", c.Title);
    }

    [Fact]
    public void Docs_update_ist_Updated_wenn_das_Ergebnis_einen_Link_traegt()
    {
        // echte Eingabeform des Werkzeugs (ref/payload/container, kein url); der Link kommt aus dem Ergebnis
        const string input = """{"ref":{"object":"node","id":"n1"},"payload":"neu","container":{"kind":"project","id":"doc-1"}}""";
        var c = Run("mcp__claude_ai_Claude_Docs__update", input, $$"""{"url":"{{Link}}"}""");
        Assert.Equal(ArtifactChange.Updated, c!.Change);
        Assert.Equal(ArtifactKind.Doc, c.Kind);
    }

    [Fact]
    public void Docs_update_ohne_Link_im_Ergebnis_ergibt_nichts_auch_mit_url_in_der_Eingabe()
    {
        // Die Docs-Werkzeuge haben kein input.url; ohne Link im Ergebnis entsteht kein Eintrag.
        const string input = """{"ref":{"object":"node","id":"n1"},"payload":"neu","container":{"kind":"project","id":"doc-1"}}""";
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__update", input, """{"ok":true}"""));
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__update", $$"""{"url":"{{Link}}"}""", """{"ok":true}"""));
    }

    [Fact]
    public void Asset_loeschen_mit_path_ist_kein_Eintrag_Artefakt_loeschen_ohne_path_schon()
    {
        // delete mit url und path (Asset-Kennung) entfernt nur ein hochgeladenes Asset, nicht das Artefakt
        Assert.Null(Run("Artifact", $$"""{"action":"delete","url":"{{Link}}","path":"0123456789abcdef0123456789abcdef"}""", """{"ok":true}"""));
        var c = Run("Artifact", $$"""{"action":"delete","url":"{{Link}}"}""", """{"ok":true}""");
        Assert.Equal(ArtifactChange.Deleted, c!.Change);
    }

    [Fact]
    public void Docs_ohne_Link_ergibt_nichts()
    {
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__create", """{"title":"Notizen"}""", """{"ok":true}""", "Created."));
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__batch", "{}", """{"ok":true}"""));
    }

    [Fact]
    public void Docs_read_ergibt_nichts()
    {
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__read", $$"""{"url":"{{Link}}"}""", $$"""{"url":"{{Link}}"}"""));
        Assert.Null(Run("mcp__claude_ai_Claude_Docs__guide", "{}", $$"""{"url":"{{Link}}"}"""));
    }

    [Fact]
    public void Interne_Felder_im_tool_input_aendern_nichts()
    {
        var ohne = Run("Artifact", """{"file_path":"C:\\x\\seite.html","icon":"gauge"}""", PageResult(false, 1));
        var mit = Run("Artifact", """{"file_path":"C:\\x\\seite.html","icon":"gauge","__artifactPlanConsentAsk":true,"__artifactPublishTarget":"https://claude.ai/artifact/Anderer","__artifactRoomJoinDisclosed":{"a":1}}""", PageResult(false, 1));
        Assert.NotNull(ohne);
        Assert.Equal(ohne, mit);
    }

    [Fact]
    public void Quickstart_liefert_Typen()
    {
        var typen = ArtifactCalls.QuickstartTypes("Artifact", J("""{"action":"quickstart","intent":"other"}"""),
            J("""{"quickstart":{"intent":"other","types":[{"title":"Whiteboard","type_url":"https://claude.ai/artifact/PLsAbCdEfGhIjKlMnOpQrS","tier":"core"},{"title":"Data"}],"design_guidance":true}}"""));
        Assert.Single(typen);
        Assert.Equal(new ArtifactTypeInfo("https://claude.ai/artifact/PLsAbCdEfGhIjKlMnOpQrS", "Whiteboard"), typen[0]);
    }

    [Fact]
    public void Quickstart_ohne_types_liefert_leer()
    {
        Assert.Empty(ArtifactCalls.QuickstartTypes("Artifact", null, J("""{"quickstart":{"intent":"other"}}""")));
        Assert.Empty(ArtifactCalls.QuickstartTypes("Artifact", null, null));
        Assert.Empty(ArtifactCalls.QuickstartTypes("Edit", null, J("""{"quickstart":{"types":[{"title":"A","type_url":"u"}]}}""")));
    }

    [Theory]
    [InlineData("Artifact", true)]
    [InlineData("ArtifactData", true)]
    [InlineData("ArtifactComments", false)]
    [InlineData("ArtifactCheck", false)]
    [InlineData("mcp__claude_ai_Claude_Docs__create", true)]
    [InlineData("mcp__claude_ai_Claude_Docs__batch", true)]
    [InlineData("mcp__claude_ai_Claude_Docs__update", true)]
    [InlineData("Edit", false)]
    [InlineData("ArtifactX", false)]
    [InlineData(null, false)]
    public void IsCandidate_nach_Werkzeugname(string? name, bool expected)
    {
        Assert.Equal(expected, ArtifactCalls.IsCandidate(name));
    }
}
