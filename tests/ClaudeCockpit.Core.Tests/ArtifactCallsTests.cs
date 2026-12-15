// ArtifactCallsTests.cs
// Stand: 2026-12-15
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
    [InlineData("mcp__claude-artifacts__publish_version", true)]
    [InlineData("mcp__claude-artifacts__publish_files", true)]
    [InlineData("mcp__claude-artifacts__edit_version", true)]
    [InlineData("mcp__claude-artifacts__declare_capabilities", true)]
    [InlineData("mcp__claude-artifacts__create_from_type", true)]
    [InlineData("mcp__claude-artifacts__delete_artifact", true)]
    [InlineData("mcp__claude-artifacts__get_artifact", true)]
    [InlineData("mcp__claude-artifacts__read_artifact", true)]
    [InlineData("mcp__claude-artifacts__list_artifacts", false)]
    [InlineData("mcp__claude-artifacts__guide", false)]
    [InlineData("mcp__claude-artifacts__publish_files2", false)]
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

    // ---- Fix „Artefakte nur mit kryptischem Namen“: MCP-Server claude-artifacts (seit ≈ 2026-12-03 statt des Werkzeugs Artifact).
    //      Formen gemessen in Claudes Protokollen für publish_files, get_artifact, declare_capabilities und delete_artifact (Ergebnis =
    //      Liste von Textteilen, der erste ist JSON); publish_version und edit_version: Annahme (gleiche Felder); create_from_type und
    //      read_artifact nach der Werkzeugbeschreibung (create_from_type: slug der Eingabe = Typ; read_artifact: ohne url).
    //      Kennungen und Links sind erfunden.

    private const string Srv = "mcp__claude-artifacts__";
    private const string ShortLink = "https://claude.ai/artifact/KurzLinkKurzLinkKurz01";
    private const string SrvSlug = "5e7a1c00-1111-4222-8333-999988887777";

    private const string TypeSlug = "7f3e2d10-aaaa-4bbb-8ccc-ddddeeeeffff";

    private static string Summary(string title = "Beispielbericht", int seq = 1) =>
        $$"""{"contract":"0.0.0","history":["1-a"],"read":"owner","seq":{{seq}},"slug":"{{SrvSlug}}","title":"{{title}}","url":"{{ShortLink}}","version":"1-a"}""";

    /// <summary>Zusammenfassung von read_artifact nach der Werkzeugbeschreibung: ohne url.</summary>
    private static string ReadSummary(string title) =>
        $$"""{"slug":"{{SrvSlug}}","version":"1-a","title":"{{title}}","total_lines":3}""";

    /// <summary>Ergebnis als Liste von Textteilen, wie Claude es ins Protokoll schreibt.</summary>
    private static string Parts(string json) =>
        System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = json }, new { type = "text", text = "Once this session's watch on this artifact connects, …" } });

    [Fact]
    public void Server_publish_files_neu_mit_Titel_Version_Seite_und_Link()
    {
        var c = Run(Srv + "publish_files", """{"title":"Eingabetitel","files":[{"as":"index.html","path":"C:\\x\\a.html"}]}""", Parts(Summary()));
        Assert.NotNull(c);
        Assert.Equal(SrvSlug, c!.Key);
        Assert.Equal(ShortLink, c.AliasKey);
        Assert.Equal(ShortLink, c.Url);
        Assert.Equal("Beispielbericht", c.Title);   // Ergebnis vor Eingabe
        Assert.Equal(1, c.Version);
        Assert.Equal(ArtifactChange.Created, c.Change);
        Assert.Equal(ArtifactKind.Page, c.Kind);
    }

    [Fact]
    public void Server_publish_files_mit_slug_ist_Updated_und_Titel_aus_der_Eingabe_ohne_Ergebnistitel()
    {
        var c = Run(Srv + "publish_files", $$"""{"title":"Neuer Name","slug":"{{SrvSlug}}","base_version":"1-a","files":[{"as":"x.md","path":"p"}]}""",
            Parts($$"""{"seq":2,"slug":"{{SrvSlug}}","url":"{{ShortLink}}"}"""));
        Assert.Equal((ArtifactChange.Updated, "Neuer Name", 2, (ArtifactKind?)null), (c!.Change, c.Title, c.Version, c.Kind));
    }

    [Fact]
    public void Server_publish_version_neu_ist_Seite_mit_Titel_aus_der_Eingabe()
    {
        var c = Run(Srv + "publish_version", """{"title":"Mein Titel","content":"<p>x</p>"}""", Parts($$"""{"seq":1,"slug":"{{SrvSlug}}","url":"{{ShortLink}}"}"""));
        Assert.Equal((ArtifactChange.Created, ArtifactKind.Page, "Mein Titel"), (c!.Change, c.Kind, c.Title));
    }

    [Fact]
    public void Server_edit_version_ist_Updated_und_nimmt_Titel_nur_aus_dem_Ergebnis_oder_der_Umbenennung()
    {
        var plain = Run(Srv + "edit_version", $$"""{"slug":"{{SrvSlug}}","base_version":"1-a","edits":[]}""", Parts(Summary("Aus Ergebnis", 3)));
        Assert.Equal((ArtifactChange.Updated, "Aus Ergebnis", 3), (plain!.Change, plain.Title, plain.Version));
        var noTitle = Run(Srv + "edit_version", $$"""{"slug":"{{SrvSlug}}","base_version":"1-a","edits":[]}""", Parts($$"""{"seq":3,"slug":"{{SrvSlug}}","url":"{{ShortLink}}"}"""));
        Assert.Null(noTitle!.Title);
        var renamed = Run(Srv + "edit_version", $$"""{"slug":"{{SrvSlug}}","title":"Umbenannt","edits":[]}""", Parts($$"""{"seq":3,"slug":"{{SrvSlug}}","url":"{{ShortLink}}"}"""));
        Assert.Equal("Umbenannt", renamed!.Title);
    }

    [Fact]
    public void Server_create_from_type_ist_Created_Typed()
    {
        var c = Run(Srv + "create_from_type", $$"""{"slug":"{{TypeSlug}}","title":"Zahlen"}""", Parts(Summary("Zahlen")));
        Assert.Equal((ArtifactChange.Created, ArtifactKind.Typed, SrvSlug), (c!.Change, c.Kind, c.Key));
    }

    // Werkzeugbeschreibung: input.slug ist der Typ (UUID), title der Titel des neuen Artefakts; das Ergebnis nennt slug, URL und
    // Version, einen Titel nicht – der Typ wird nie zum Schlüssel oder Link, der Titel kommt aus der Eingabe
    [Fact]
    public void Server_create_from_type_nimmt_nie_den_Typ_als_Schluessel_und_den_Titel_aus_der_Eingabe()
    {
        var noSlug = Run(Srv + "create_from_type", $$"""{"slug":"{{TypeSlug}}","title":"Zahlen"}""", Parts($$"""{"url":"{{ShortLink}}","version":"1-a"}"""));
        Assert.Equal((ShortLink, (string?)null, "Zahlen"), (noSlug!.Key, noSlug.AliasKey, noSlug.Title));
        var linkAsType = Run(Srv + "create_from_type", $$"""{"slug":"{{TypeLink}}","title":"Zahlen"}""", Parts("""{"version":"1-a"}"""));
        Assert.Null(linkAsType);
        var noTitle = Run(Srv + "create_from_type", $$"""{"slug":"{{TypeSlug}}"}""", Parts($$"""{"slug":"{{SrvSlug}}","url":"{{ShortLink}}"}"""));
        Assert.Equal((SrvSlug, (string?)null), (noTitle!.Key, noTitle.Title));
    }

    [Fact]
    public void Server_get_artifact_ist_gelesen_ohne_Version_mit_Titel()
    {
        var c = Run(Srv + "get_artifact", $$"""{"slug":"{{SrvSlug}}"}""", Parts(Summary("Sprachen wechseln", 7)));
        Assert.Equal((ArtifactChange.Read, "Sprachen wechseln", (int?)null, SrvSlug), (c!.Change, c.Title, c.Version, c.Key));
    }

    [Fact]
    public void Server_read_artifact_mit_Link_als_slug_ohne_Ergebnislink_und_Titel_im_untrusted_Rahmen()
    {
        var summary = $$"""{"slug":"{{SrvSlug}}","title":"<untrusted-document-ab12>Rahmentitel</untrusted-document-ab12>","version":"1-a"}""";
        var c = Run(Srv + "read_artifact", $$"""{"slug":"{{ShortLink}}?x=1"}""", Parts(summary));
        Assert.Equal((ArtifactChange.Read, ShortLink, SrvSlug, "Rahmentitel"), (c!.Change, c.Url, c.Key, c.Title));
    }

    [Theory]
    [InlineData("davor <untrusted-document-ab12>X</untrusted-document-ab12>")]
    [InlineData("<untrusted-document-ab12>X</untrusted-document-ab12> danach")]
    [InlineData("<untrusted-document-ab12>X</untrusted-document-cd34>")]
    [InlineData("<untrusted-document-ab12>X</untrusted-document-ab12><untrusted-document-ab12>Y</untrusted-document-ab12>")]
    public void Server_Titel_nur_bei_ganz_umschliessendem_Rahmen_sonst_verworfen(string title)
    {
        var c = Run(Srv + "read_artifact", $$"""{"slug":"{{ShortLink}}"}""", Parts(ReadSummary(title)));
        Assert.NotNull(c);
        Assert.Null(c!.Title);
    }

    [Fact]
    public void Server_read_artifact_mit_Ergebnis_aus_JSON_und_angehaengtem_HTML_in_einem_Teil()
    {
        var one = System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = ReadSummary("Einteilig") + "\n<untrusted-document-1><p>Hallo</p></untrusted-document-1>" } });
        var c = Run(Srv + "read_artifact", $$"""{"slug":"{{ShortLink}}"}""", one);
        Assert.Equal("Einteilig", c!.Title);
    }

    // Werkzeugbeschreibung von read_artifact: die Zusammenfassung nennt slug, Version, Titel, … aber keine URL; mit einer UUID als
    // input.slug fehlt also der Link → kein Eintrag; nichts wird geraten
    [Fact]
    public void Server_read_artifact_mit_UUID_ohne_url_im_Ergebnis_ergibt_keinen_Eintrag()
    {
        Assert.Null(Run(Srv + "read_artifact", $$"""{"slug":"{{SrvSlug}}"}""", Parts(ReadSummary("Ohne Link"))));
    }

    [Fact]
    public void Server_delete_artifact_nur_mit_Link()
    {
        var withLink = Run(Srv + "delete_artifact", $$"""{"slug":"{{ShortLink}}"}""", Parts("""{"deleted":true}"""));
        Assert.Equal((ArtifactChange.Deleted, ShortLink), (withLink!.Change, withLink.Url));
        Assert.Null(Run(Srv + "delete_artifact", $$"""{"slug":"{{SrvSlug}}"}""", Parts("""{"deleted":true}""")));
        Assert.Null(Run(Srv + "delete_artifact", "{}", "\"Deleted.\""));
    }

    [Fact]
    public void Server_declare_capabilities_ist_Updated_mit_Titel_und_Version()
    {
        var c = Run(Srv + "declare_capabilities", $$"""{"slug":"{{SrvSlug}}","base_version":"1-a","capabilities":{"db":true} }""",
            System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = Summary("Fragen offen", 2) } }));
        Assert.Equal((ArtifactChange.Updated, "Fragen offen", 2, SrvSlug, ShortLink), (c!.Change, c.Title, c.Version, c.Key, c.Url));
    }

    [Fact]
    public void Server_get_artifact_mit_Link_als_slug_gemessene_Form()
    {
        var one = System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = $$"""{"slug":"{{SrvSlug}}","title":"Aufgabenstand","url":"{{ShortLink}}","version":"1-a","read":"owner"}""" } });
        var c = Run(Srv + "get_artifact", $$"""{"slug":"{{ShortLink}}"}""", one);
        Assert.Equal((ArtifactChange.Read, SrvSlug, ShortLink, "Aufgabenstand"), (c!.Change, c.Key, c.Url, c.Title));
    }

    [Fact]
    public void Server_delete_artifact_gemessene_Form_ohne_Link_ergibt_keinen_Eintrag()
    {
        var one = System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = $$"""{"slug":"{{SrvSlug}}"}""" } });
        Assert.Null(Run(Srv + "delete_artifact", $$"""{"slug":"{{SrvSlug}}","artifact_title":"Alter Name"}""", one));
    }

    [Theory]
    [InlineData("publish_files")]
    [InlineData("edit_version")]
    [InlineData("get_artifact")]
    public void Server_ohne_Link_im_Ergebnis_und_ohne_Link_in_der_Eingabe_kein_Eintrag(string tool)
    {
        Assert.Null(Run(Srv + tool, $$"""{"slug":"{{SrvSlug}}","title":"T"}""", Parts("""{"seq":1,"title":"T"}""")));
        Assert.Null(Run(Srv + tool, $$"""{"slug":"{{SrvSlug}}"}""", "\"Fehlertext ohne JSON\""));
    }

    [Fact]
    public void Server_Fehler_und_andere_Werkzeuge_ergeben_nichts()
    {
        Assert.Null(Run(Srv + "publish_files", """{"title":"T"}""", Parts(Summary()), isError: true));
        Assert.Null(Run(Srv + "publish_files", """{"title":"T"}""", "\"Error: kaputt\""));
        Assert.Null(Run(Srv + "list_artifacts", "{}", Parts(Summary())));
        Assert.Null(Run(Srv + "guide", "{}", Parts(Summary())));
        Assert.Null(Run(Srv + "db_query", "{}", Parts(Summary())));
    }

    [Fact]
    public void Server_Hook_Antwort_als_Zeichenkette_oder_Objekt()
    {
        var input = """{"title":"Hook-Titel","files":[{"as":"index.html","path":"p"}]}""";
        var asObject = Run(Srv + "publish_files", input, Summary());
        var asString = Run(Srv + "publish_files", input, System.Text.Json.JsonSerializer.Serialize(Summary()));
        Assert.Equal("Beispielbericht", asObject!.Title);
        Assert.Equal(asObject, asString);
    }

    [Fact]
    public void Docs_Liste_mit_mehreren_Teilen_bleibt_Zusammenfuegen()
    {
        var split = System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = "{\"url\":\"" + Link + "\"," }, new { type = "text", text = "\"title\":\"Teil\"}" } });
        var c = Run("mcp__claude_ai_Claude_Docs__create", null, split);
        Assert.Equal((Link, "Teil"), (c!.Url, c.Title));
    }

    // der Vorrang des ersten Teils gilt nur für den Server claude-artifacts: bei Claude Docs bleibt der Link im zweiten Teil sichtbar
    [Fact]
    public void Docs_Liste_mit_JSON_im_ersten_Teil_findet_den_Link_im_zweiten()
    {
        var parts = System.Text.Json.JsonSerializer.Serialize(new object[] { new { type = "text", text = "{\"ok\":true}" }, new { type = "text", text = "Created doc at " + Link } });
        var c = Run("mcp__claude_ai_Claude_Docs__create", null, parts);
        Assert.Equal((Link, ArtifactChange.Created), (c!.Url, c.Change));
    }
}
