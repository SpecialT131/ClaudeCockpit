// CentralArtifactsRulesTests.cs – Regeln des Bereichs „Artefakte“ der Zentrale (CentralArtifacts) und seine Nachrichten Host → Seite
// Zweck: Stufe des Lesens nach Bereich und
//        Lage der Zentrale, Takt je Stufe, Umfang des Durchgangs (alle Projekte, Projekt, Sitzung, Nebeneinander, angehängt),
//        Form und Kürzung von central-artifacts (sessions als Feld mit Einträgen, nie mit Kennungen als Schlüssel), central-archive,
//        central-reading mit paused und der Hosttext zu einem unbekannten Schlüssel. Der Dateiname ist mit Absicht nicht der der
//        Seitentests.
// Stand: 2026-12-03
using System.Text.Json;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralArtifactsRulesTests
{
    // ---- Stufen und Takt

    [Fact]
    public void StageFor_minimiert_Off_Bereich_aktiv_Live_sonst_Watch()
    {
        foreach (var area in new[] { CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Artifacts, CentralAreas.Tasks })
        {
            foreach (var active in new[] { true, false })
                Assert.Equal(ArtifactsStage.Off, CentralArtifacts.StageFor(area, true, active));   // minimiert: nichts
        }
        Assert.Equal(ArtifactsStage.Live, CentralArtifacts.StageFor(CentralAreas.Artifacts, false, true));
        Assert.Equal(ArtifactsStage.Watch, CentralArtifacts.StageFor(CentralAreas.Artifacts, false, false));   // nicht aktiv
        foreach (var area in new[] { CentralAreas.Sessions, CentralAreas.Files, CentralAreas.Tasks, "", "x" })
        {
            Assert.Equal(ArtifactsStage.Watch, CentralArtifacts.StageFor(area, false, true));   // Bereich nicht gezeigt
            Assert.Equal(ArtifactsStage.Watch, CentralArtifacts.StageFor(area, false, false));
        }
    }

    [Fact]
    public void PollFor_Live_1s_Watch_10s_Off_keiner()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), CentralArtifacts.PollFor(ArtifactsStage.Live));
        Assert.Equal(TimeSpan.FromSeconds(10), CentralArtifacts.PollFor(ArtifactsStage.Watch));
        Assert.Null(CentralArtifacts.PollFor(ArtifactsStage.Off));
    }

    [Fact]
    public void Grenzen_nach_Q_8()
    {
        Assert.Equal(1000, CentralArtifacts.MaxEntries);
        Assert.Equal(20, CentralArtifacts.MaxRefs);
        Assert.Equal(200, CentralArtifacts.TitleChars);
    }

    // ---- Umfang

    private const string DirA = "C--Projekte-A", DirB = "C--Projekte-B";
    private static readonly string[] Known = ["C--Projekte-A", "C--Projekte-B", "C--Projekte-C"];

    // (Art, Schlüssel) → Projektordner nach Claudes Namen; „pid:…“ = angehängt, ohne Ordner.
    private static string? DirOf(string scope, string? key) => (scope, key) switch
    {
        (CentralScopes.Project, @"C:\Projekte\A") => DirA,
        (CentralScopes.Session, "s-a1") or (CentralScopes.Session, "s-a2") => DirA,
        (CentralScopes.Session, "s-b") => DirB,
        _ => null,
    };

    [Fact]
    public void ScopeFor_Alle_im_Bereich_Artefakte_alle_Projekte()
    {
        var scope = CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.All, null, [], DirOf, Known);
        Assert.True(scope.AllProjects);
        Assert.Empty(scope.ProjectDirs);
        Assert.Equal(Known, scope.Known);
        Assert.False(scope.IsEmpty);
    }

    [Fact]
    public void ScopeFor_Projekt_im_Bereich_Artefakte_sein_Projektordner()
    {
        var scope = CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Project, @"C:\Projekte\A", [], DirOf, Known);
        Assert.False(scope.AllProjects);
        Assert.Equal([DirA], scope.ProjectDirs);
        // Projekt ohne bekannten Ordner → keins
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Project, @"C:\unbekannt", [], DirOf, Known).IsEmpty);
    }

    [Fact]
    public void ScopeFor_Sitzung_Projekt_ihres_Ordners()
    {
        var scope = CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Session, "s-b", [], DirOf, Known);
        Assert.False(scope.AllProjects);
        Assert.Equal([DirB], scope.ProjectDirs);
    }

    [Fact]
    public void ScopeFor_Nebeneinander_Projekte_der_Spalten_ohne_Doppel()
    {
        var scope = CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Side, null,
            ["s-a1", "s-b", "s-a2", "pid:7", "s-unbekannt"], DirOf, Known);
        Assert.False(scope.AllProjects);
        Assert.Equal([DirA, DirB], scope.ProjectDirs);   // Reihenfolge der Spalten, ein Projekt einmal, ohne Ordner übersprungen
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Side, null, [], DirOf, Known).IsEmpty);
    }

    [Fact]
    public void ScopeFor_Nebeneinander_Doppel_ohne_Gross_Klein()
    {
        static string? Dir(string scope, string? key) => key == "x" ? "C--Demo" : key == "y" ? "c--demo" : null;
        var scope = CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Side, null, ["x", "y"], Dir, []);
        Assert.Equal(["C--Demo"], scope.ProjectDirs);
    }

    [Theory]
    [InlineData(CentralAreas.Sessions)]
    [InlineData(CentralAreas.Files)]
    [InlineData(CentralAreas.Tasks)]
    public void ScopeFor_anderer_Bereich_nur_das_gewaehlte_Projekt(string area)
    {
        Assert.Equal([DirA], CentralArtifacts.ScopeFor(area, CentralScopes.Project, @"C:\Projekte\A", [], DirOf, Known).ProjectDirs);
        Assert.Equal([DirB], CentralArtifacts.ScopeFor(area, CentralScopes.Session, "s-b", [], DirOf, Known).ProjectDirs);
        foreach (var scope in new[]
                 {
                     CentralArtifacts.ScopeFor(area, CentralScopes.All, null, [], DirOf, Known),
                     CentralArtifacts.ScopeFor(area, CentralScopes.Side, null, ["s-a1", "s-b"], DirOf, Known),   // wie „alle“
                 })
        {
            Assert.False(scope.AllProjects);
            Assert.True(scope.IsEmpty);
        }
    }

    [Fact]
    public void ScopeFor_angehaengt_keins()
    {
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Session, "pid:4711", [], DirOf, Known).IsEmpty);
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, CentralScopes.Session, null, [], DirOf, Known).IsEmpty);
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, null, null, [], DirOf, Known).IsEmpty);
        Assert.True(CentralArtifacts.ScopeFor(CentralAreas.Artifacts, "unbekannt", "s-a1", [], DirOf, Known).IsEmpty);
    }

    [Fact]
    public void ScopeFor_wirft_bei_fehlenden_Argumenten()
    {
        Assert.Throws<ArgumentNullException>(() => CentralArtifacts.ScopeFor(null!, null, null, [], DirOf, Known));
        Assert.Throws<ArgumentNullException>(() => CentralArtifacts.ScopeFor("a", null, null, null!, DirOf, Known));
        Assert.Throws<ArgumentNullException>(() => CentralArtifacts.ScopeFor("a", null, null, [], null!, Known));
        Assert.Throws<ArgumentNullException>(() => CentralArtifacts.ScopeFor("a", null, null, [], DirOf, null!));
    }

    // ---- central-artifacts

    private static readonly DateTimeOffset T0 = new(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);

    private static OverviewArtifact Artifact(string key, string? title = "Plan", int refs = 1, bool deleted = false) =>
        new(key, "https://claude.ai/artifact/" + key, title, ArtifactKind.Page, "Seite", 2, deleted, T0.AddDays(-2), T0, refs,
            [new OverviewRef(T0, ArtifactChange.Updated, @"C:\proj", "s-1", ByAgent: true, Version: 2),
             new OverviewRef(T0.AddHours(-1), ArtifactChange.Linked, null, null, ByAgent: false, Version: null)],
            ["alias-1"]);

    [Fact]
    public void CentralArtifacts_Nachricht_Form_und_Kuerzung()
    {
        var longTitle = new string('x', 500);
        var overview = new CatalogOverview(
            [Artifact("k1", longTitle, refs: 31), Artifact("k2", null, deleted: true)],
            [new OverviewSession("s-1", longTitle, @"C:\proj"), new OverviewSession("constructor", null, null)],
            Truncated: true);

        using var doc = JsonDocument.Parse(HostMessages.CentralArtifacts(overview, failed: false));
        var root = doc.RootElement;
        Assert.Equal("central-artifacts", root.GetProperty("type").GetString());
        Assert.False(root.GetProperty("failed").GetBoolean());
        Assert.True(root.GetProperty("truncated").GetBoolean());

        var first = root.GetProperty("entries")[0];
        Assert.Equal(["key", "url", "title", "kind", "typeTitle", "version", "deleted", "first", "last", "refCount", "aliases", "refs"],
            first.EnumerateObject().Select(p => p.Name));
        Assert.Equal("k1", first.GetProperty("key").GetString());
        Assert.Equal("https://claude.ai/artifact/k1", first.GetProperty("url").GetString());
        Assert.Equal(CentralArtifacts.TitleChars, first.GetProperty("title").GetString()!.Length);   // gekürzt auf 200
        Assert.Equal("page", first.GetProperty("kind").GetString());
        Assert.Equal("Seite", first.GetProperty("typeTitle").GetString());
        Assert.Equal(2, first.GetProperty("version").GetInt32());
        Assert.False(first.GetProperty("deleted").GetBoolean());
        Assert.Equal(T0, first.GetProperty("last").GetDateTimeOffset());
        Assert.Equal(T0.AddDays(-2), first.GetProperty("first").GetDateTimeOffset());
        Assert.Equal(31, first.GetProperty("refCount").GetInt32());   // Zahl aller Bezüge, nicht der gelieferten
        Assert.Equal(["alias-1"], first.GetProperty("aliases").EnumerateArray().Select(a => a.GetString()));

        var refs = first.GetProperty("refs");
        Assert.Equal(2, refs.GetArrayLength());
        Assert.Equal(["at", "change", "cwd", "session", "agent", "version"], refs[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("updated", refs[0].GetProperty("change").GetString());   // klein wie CHANGE_TEXT
        Assert.Equal(@"C:\proj", refs[0].GetProperty("cwd").GetString());
        Assert.Equal("s-1", refs[0].GetProperty("session").GetString());
        Assert.True(refs[0].GetProperty("agent").GetBoolean());
        Assert.Equal(2, refs[0].GetProperty("version").GetInt32());
        Assert.Equal("linked", refs[1].GetProperty("change").GetString());
        Assert.Equal(JsonValueKind.Null, refs[1].GetProperty("cwd").ValueKind);
        Assert.Equal(JsonValueKind.Null, refs[1].GetProperty("session").ValueKind);
        Assert.False(refs[1].GetProperty("agent").GetBoolean());
        Assert.Equal(JsonValueKind.Null, refs[1].GetProperty("version").ValueKind);

        var second = root.GetProperty("entries")[1];
        Assert.Equal(JsonValueKind.Null, second.GetProperty("title").ValueKind);
        Assert.True(second.GetProperty("deleted").GetBoolean());

        // Sitzungen als Feld mit Einträgen; eine Kennung wie „constructor“ ist nur ein Wert, nie ein Schlüssel.
        var sessions = root.GetProperty("sessions");
        Assert.Equal(JsonValueKind.Array, sessions.ValueKind);
        Assert.Equal(["id", "title", "cwd"], sessions[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("s-1", sessions[0].GetProperty("id").GetString());
        Assert.Equal(CentralArtifacts.TitleChars, sessions[0].GetProperty("title").GetString()!.Length);
        Assert.Equal(@"C:\proj", sessions[0].GetProperty("cwd").GetString());
        Assert.Equal("constructor", sessions[1].GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, sessions[1].GetProperty("title").ValueKind);
    }

    [Fact]
    public void CentralArtifacts_Titel_bis_200_Zeichen_bleiben_wortlich()
    {
        var title = new string('ä', 200);
        using var doc = JsonDocument.Parse(HostMessages.CentralArtifacts(
            new CatalogOverview([Artifact("k1", title)], [], false), failed: false));
        Assert.Equal(title, doc.RootElement.GetProperty("entries")[0].GetProperty("title").GetString());
    }

    [Fact]
    public void CentralArtifacts_ohne_Uebersicht_und_gescheitert()
    {
        using var none = JsonDocument.Parse(HostMessages.CentralArtifacts(null, failed: true));
        Assert.True(none.RootElement.GetProperty("failed").GetBoolean());
        Assert.Equal(0, none.RootElement.GetProperty("entries").GetArrayLength());
        Assert.Equal(0, none.RootElement.GetProperty("sessions").GetArrayLength());
        Assert.False(none.RootElement.GetProperty("truncated").GetBoolean());
        Assert.Equal("""{"type":"central-artifacts","entries":[],"sessions":[],"failed":false,"truncated":false}""",
            HostMessages.CentralArtifacts(new CatalogOverview([], [], false), failed: false));
    }

    [Fact]
    public void CentralArchive_Nachricht()
    {
        Assert.Equal("""{"type":"central-archive","enabled":true,"readable":2,"places":3,"room":null}""", HostMessages.CentralArchive(true, 2, 3));
        Assert.Equal("""{"type":"central-archive","enabled":false,"readable":0,"places":0,"room":null}""", HostMessages.CentralArchive(false, 0, 0));
        Assert.Equal("""{"type":"central-archive","enabled":false,"readable":0,"places":0,"room":null}""", HostMessages.CentralArchive(false, -4, -1));   // nie negativ
    }

    [Fact]
    public void central_reading_mit_paused()
    {
        Assert.Equal("""{"type":"central-reading","reading":{"done":2,"total":5,"percent":40,"paused":true}}""",
            HostMessages.CentralReadingUpdate(new CentralReading(2, 5, 40, Paused: true)));
        Assert.Equal("""{"type":"central-reading","reading":{"done":2,"total":5,"percent":40,"paused":false}}""",
            HostMessages.CentralReadingUpdate(new CentralReading(2, 5, 40)));
        Assert.Equal("""{"type":"central-reading","reading":null}""", HostMessages.CentralReadingUpdate(null));
    }

    // ---- Hosttexte

    [Fact]
    public void CentralArtifactUnknown_woertlich_aus_dem_Nachtrag()
    {
        Assert.Equal("Dieses Artefakt kennt das Verzeichnis nicht mehr – die Liste wird gleich neu gelesen.", HostTexts.CentralArtifactUnknown);
        foreach (var text in new[] { HostTexts.CentralArtifactUnknown })
            Assert.False(text.AsSpan().IndexOfAny("▶⧉⇢＋↻📁◈⏱⚙🔔") >= 0, text);   // Knöpfe ohne Zeichen; Zeichen: Abwesenheit
    }
}
