// ArtifactCatalogStoreOverviewTests.cs – Übersicht aller Artefakte mit Bezügen
// Zweck: ArtifactCatalogStore.Overview (alle Projekte, nach jüngstem Bezug, Bezüge begrenzt, RefCount/FirstAt über alle,
//        Ordner aus Bezug oder Sitzung, ByAgent, Sitzungen der Bezüge, Truncated, Aliase, Zusammenlegen, gelöscht/Typname) und
//        DataVersion (ändert sich nach dem Commit einer zweiten Verbindung, nicht nach eigenem).
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogStoreOverviewTests
{
    private const string LinkA = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string LinkB = "https://claude.ai/artifact/ZyXwVuTsRqPoNmLkJiHgFe";
    private const string LinkC = "https://claude.ai/artifact/QqQqQqQqQqQqQqQqQqQqQq";
    private const string TypeUrl = "https://claude.ai/artifact-types/quiz";
    private static readonly DateTimeOffset T0 = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double minutes) => T0.AddMinutes(minutes);

    private static ArtifactRef Ref(string id, string key, ArtifactChange change, double minutes, string? title = null,
        string? url = null, string? alias = null, ArtifactKind? kind = null, string? typeUrl = null, int? version = null,
        string? session = "s1", string? agent = null, string? cwd = @"C:\proj") =>
        new(new ArtifactCall(id, key, url ?? key, title, kind, typeUrl, version, change, alias), At(minutes), session, agent, cwd);

    private static CatalogBatch Batch(string project, IReadOnlyList<ArtifactRef>? refs = null, IReadOnlyList<ArtifactTypeInfo>? types = null,
        IReadOnlyList<ArtifactSessionFacts>? sessions = null) =>
        new(project, refs ?? [], types ?? [], sessions ?? [], []);

    private static ArtifactSessionFacts Facts(string id, string? custom = null, string? ai = null, string? prompt = null,
        string? cwd = @"C:\proj") =>
        new(id, cwd, custom, ai, prompt, At(0), At(1));

    private static string DbPath(TempDir tmp) => ArtifactCatalogPaths.ForTesting(tmp.Combine("artifacts"));

    private static ArtifactCatalogStore Open(TempDir tmp) => ArtifactCatalogStore.Open(DbPath(tmp), out _);

    [Fact]
    public void Overview_alle_Projekte_nach_juengstem_Bezug()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 5, title: "Alt")]));
        store.Commit(Batch("B", [Ref("t2", LinkB, ArtifactChange.Created, 20, title: "Neu")]));
        store.Commit(Batch("C", [Ref("t3", LinkC, ArtifactChange.Created, 10, title: "Mitte")]));
        // jüngster Bezug über alle Projekte: A rückt nach vorn
        store.Commit(Batch("B", [Ref("t4", LinkA, ArtifactChange.Read, 30)]));

        var o = store.Overview();
        Assert.False(o.Truncated);
        Assert.Equal([LinkA, LinkB, LinkC], o.Entries.Select(e => e.Key));
        Assert.Equal(At(30), o.Entries[0].LastAt);
        Assert.Equal("Alt", o.Entries[0].Title);
    }

    [Fact]
    public void Overview_gleiche_Zeit_der_zuletzt_uebernommene_zuerst()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 5)]));
        store.Commit(Batch("A", [Ref("t2", LinkB, ArtifactChange.Created, 5)]));
        Assert.Equal([LinkB, LinkA], store.Overview().Entries.Select(e => e.Key));
    }

    [Fact]
    public void Overview_Bezuege_neueste_zuerst_hoechstens_maxRefs_und_RefCount_alle()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
        [
            Ref("t1", LinkA, ArtifactChange.Created, 0, version: 1),
            Ref("t2", LinkA, ArtifactChange.Updated, 10, version: 2),
            Ref("t3", LinkA, ArtifactChange.Read, 20),
            Ref("t4", LinkA, ArtifactChange.Opened, 30),
        ]));

        var e = Assert.Single(store.Overview(maxRefs: 3).Entries);
        Assert.Equal(4, e.RefCount);
        Assert.Equal([At(30), At(20), At(10)], e.Refs.Select(r => r.At));
        Assert.Equal([ArtifactChange.Opened, ArtifactChange.Read, ArtifactChange.Updated], e.Refs.Select(r => r.Change));
        Assert.Equal(2, e.Refs[2].Version);
        Assert.Equal(At(30), e.LastAt);
        Assert.Equal(At(0), e.FirstAt);   // der früheste, auch wenn er nicht unter den Bezügen steht
    }

    [Fact]
    public void Overview_FirstAt_ueber_alle_Bezuege()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 7)]));
        store.Commit(Batch("B", [Ref("t2", LinkA, ArtifactChange.Read, 3)]));
        store.Commit(Batch("C", [Ref("t3", LinkA, ArtifactChange.Read, 15)]));

        var e = Assert.Single(store.Overview().Entries);
        Assert.Equal(At(3), e.FirstAt);
        Assert.Equal(At(15), e.LastAt);
        Assert.Equal(3, e.RefCount);
    }

    [Fact]
    public void Overview_Cwd_aus_der_Sitzung_wenn_der_Bezug_keinen_hat()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
            [
                Ref("t1", LinkA, ArtifactChange.Created, 0, session: "s1", cwd: @"C:\vom-bezug"),
                Ref("t2", LinkA, ArtifactChange.Read, 5, session: "s2", cwd: null),
                Ref("t3", LinkA, ArtifactChange.Read, 10, session: "s3", cwd: null),
            ],
            sessions: [Facts("s1", cwd: @"C:\ignoriert"), Facts("s2", cwd: @"C:\aus-der-sitzung")]));

        var refs = Assert.Single(store.Overview().Entries).Refs;
        Assert.Null(refs[0].Cwd);   // s3: weder Bezug noch Sitzung kennen einen Ordner
        Assert.Equal(@"C:\aus-der-sitzung", refs[1].Cwd);
        Assert.Equal(@"C:\vom-bezug", refs[2].Cwd);   // der Ordner des Bezugs geht vor
    }

    [Fact]
    public void Overview_ByAgent_nur_mit_agent()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
        [
            Ref("t1", LinkA, ArtifactChange.Created, 0, agent: null),
            Ref("t2", LinkA, ArtifactChange.Updated, 1, agent: "agent-1"),
            Ref("t3", LinkA, ArtifactChange.Read, 2, agent: ""),
        ]));

        var refs = Assert.Single(store.Overview().Entries).Refs;
        Assert.Equal([false, true, false], refs.Select(r => r.ByAgent));   // neueste zuerst: t3 (leer), t2, t1
    }

    [Fact]
    public void Overview_Sitzungen_nur_die_der_Bezuege_mit_Titel()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
            [
                Ref("t1", LinkA, ArtifactChange.Created, 0, session: "s1"),
                Ref("t2", LinkA, ArtifactChange.Read, 1, session: "s2"),
                Ref("t3", LinkA, ArtifactChange.Read, 2, session: "s9"),   // unbekannte Sitzung: nicht aufgeführt
            ],
            sessions:
            [
                Facts("s1", custom: "Eigener", ai: "KI", prompt: "Eingabe", cwd: @"C:\a"),
                Facts("s2", ai: "KI-Titel", prompt: "Eingabe", cwd: @"C:\b"),
                Facts("s5", custom: "Fremde Sitzung"),   // ohne Bezug in der Übersicht
            ]));

        var sessions = store.Overview().Sessions.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(new OverviewSession("s1", "Eigener", @"C:\a"), sessions[0]);
        Assert.Equal(new OverviewSession("s2", "KI-Titel", @"C:\b"), sessions[1]);
    }

    [Fact]
    public void Overview_Truncated_ueber_maxEntries()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
        [
            Ref("t1", LinkA, ArtifactChange.Created, 1),
            Ref("t2", LinkB, ArtifactChange.Created, 2),
            Ref("t3", LinkC, ArtifactChange.Created, 3),
        ]));

        var two = store.Overview(maxEntries: 2);
        Assert.True(two.Truncated);
        Assert.Equal([LinkC, LinkB], two.Entries.Select(e => e.Key));   // die mit dem jüngsten Bezug bleiben

        var three = store.Overview(maxEntries: 3);
        Assert.False(three.Truncated);
        Assert.Equal(3, three.Entries.Count);

        Assert.Empty(store.Overview(maxEntries: 0).Entries);
        Assert.Empty(store.Overview(maxRefs: 0).Entries);
        Assert.Empty(store.Overview(maxEntries: -1).Sessions);
    }

    [Fact]
    public void Overview_Aliase_ohne_Schluessel_sortiert()
    {
        const string CodeLink = "https://claude.ai/code/artifact/0c6f2f4e-8a4b-4c1e-9d55-3c2b1a0f9e7d";
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", "art_01", ArtifactChange.Created, 0, url: LinkA, alias: LinkA, title: "Bericht")]));
        store.Commit(Batch("B", [Ref("t2", "art_01", ArtifactChange.Read, 1, url: CodeLink)]));
        store.Commit(Batch("A", [Ref("t3", LinkB, ArtifactChange.Created, 2)]));

        var o = store.Overview();
        var report = Assert.Single(o.Entries, e => e.Key == "art_01");
        Assert.Equal([LinkA, CodeLink], report.Aliases);   // ordinal: „…/artifact/…“ vor „…/code/…“, ohne den Schlüssel
        Assert.Empty(Assert.Single(o.Entries, e => e.Key == LinkB).Aliases);
    }

    [Fact]
    public void Overview_nach_Zusammenlegen_ein_Eintrag_mit_altem_Schluessel_als_Alias()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("linked:1", LinkA, ArtifactChange.Linked, 10, session: "s2")]));
        store.Commit(Batch("B", [Ref("t1", "art_01", ArtifactChange.Created, 0, title: "Bericht", url: LinkA, alias: LinkA, version: 1)]));

        var e = Assert.Single(store.Overview().Entries);
        Assert.Equal("art_01", e.Key);
        Assert.Contains(LinkA, e.Aliases);
        Assert.DoesNotContain("art_01", e.Aliases);
        Assert.Equal(2, e.RefCount);
        Assert.Equal(At(10), e.LastAt);
        Assert.Equal(At(0), e.FirstAt);
        Assert.Equal("Bericht", e.Title);
    }

    [Fact]
    public void Overview_geloescht_und_Typname_aus_dem_Artefakt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
            [
                Ref("t1", LinkA, ArtifactChange.Created, 0, title: "Quiz", kind: ArtifactKind.Typed, typeUrl: TypeUrl, version: 1),
                Ref("t2", LinkA, ArtifactChange.Deleted, 5),
            ],
            types: [new ArtifactTypeInfo(TypeUrl, "Quizkarten")]));
        store.Commit(Batch("B", [Ref("t3", LinkA, ArtifactChange.Read, 8)]));   // ein Lesen macht es nicht wieder heil

        var e = Assert.Single(store.Overview().Entries);
        Assert.True(e.Deleted);
        Assert.Equal("Quizkarten", e.TypeTitle);
        Assert.Equal(ArtifactKind.Typed, e.Kind);
        Assert.Equal("Quiz", e.Title);
        Assert.Equal(LinkA, e.Url);
        Assert.Equal(1, e.Version);
    }

    [Fact]
    public void Overview_leere_Datei_leer()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var o = store.Overview();
        Assert.Empty(o.Entries);
        Assert.Empty(o.Sessions);
        Assert.False(o.Truncated);
    }

    // Zeilen, die Commit nie schreibt, direkt in die Datei.
    private static void RawInsertRef(string dbPath, string id, string key, string? cwd, string? session, double minutes)
    {
        using var c = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO refs(id, key, project, cwd, session, agent, change, at, version) " +
                          "VALUES($id, $key, 'A', $cwd, $session, NULL, 'read', $at, NULL);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$cwd", (object?)cwd ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$session", (object?)session ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$at", At(minutes).UtcTicks);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void Overview_Bezug_ohne_Artefaktzeile_verbraucht_keinen_Platz()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 1), Ref("t2", LinkB, ArtifactChange.Created, 2)]));
        RawInsertRef(DbPath(tmp), "waise", "ohne-artefakt", @"C:\x", null, 99);   // jüngster Bezug, aber kein Artefakt

        var two = store.Overview(maxEntries: 2);
        Assert.Equal([LinkB, LinkA], two.Entries.Select(e => e.Key));
        Assert.False(two.Truncated);
        var one = store.Overview(maxEntries: 1);
        Assert.Equal([LinkB], one.Entries.Select(e => e.Key));
        Assert.True(one.Truncated);
    }

    [Fact]
    public void Overview_leerer_Ordner_im_Bezug_faellt_auf_die_Sitzung_zurueck()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 0, session: "s1", cwd: @"C:\x")],
            sessions: [Facts("s1", cwd: @"C:\aus-der-sitzung")]));
        RawInsertRef(DbPath(tmp), "leer", LinkA, "  ", "s1", 5);

        var refs = Assert.Single(store.Overview().Entries).Refs;
        Assert.Equal(@"C:\aus-der-sitzung", refs[0].Cwd);
    }

    [Fact]
    public void Overview_gleiche_Zeit_innerhalb_der_Bezuege_der_zuletzt_uebernommene_zuerst()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
        [
            Ref("t1", LinkA, ArtifactChange.Created, 5),
            Ref("t2", LinkA, ArtifactChange.Updated, 5),
            Ref("t3", LinkA, ArtifactChange.Read, 5),
        ]));
        var e = Assert.Single(store.Overview(maxRefs: 2).Entries);
        Assert.Equal([ArtifactChange.Read, ArtifactChange.Updated], e.Refs.Select(r => r.Change));
        Assert.Equal(3, e.RefCount);
    }

    [Fact]
    public void Overview_Sitzung_nur_des_abgeschnittenen_Bezugs_fehlt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
            [
                Ref("t1", LinkA, ArtifactChange.Created, 0, session: "alt"),
                Ref("t2", LinkA, ArtifactChange.Read, 10, session: "neu"),
                Ref("t3", LinkB, ArtifactChange.Created, 1, session: "zweiter"),   // zweiter Eintrag, abgeschnitten
            ],
            sessions: [Facts("alt", custom: "Alt"), Facts("neu", custom: "Neu"), Facts("zweiter", custom: "Zweiter")]));

        var o = store.Overview(maxEntries: 1, maxRefs: 1);
        Assert.True(o.Truncated);
        Assert.Equal(["neu"], o.Sessions.Select(s => s.Id));
    }

    [Fact]
    public void Overview_mehrere_Eintraege_mit_mehreren_Bezuegen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A",
        [
            Ref("a1", LinkA, ArtifactChange.Created, 0), Ref("a2", LinkA, ArtifactChange.Read, 10),
            Ref("b1", LinkB, ArtifactChange.Created, 5), Ref("b2", LinkB, ArtifactChange.Read, 20),
            Ref("c1", LinkC, ArtifactChange.Created, 7), Ref("c2", LinkC, ArtifactChange.Read, 15), Ref("c3", LinkC, ArtifactChange.Opened, 3),
        ]));

        var o = store.Overview();
        Assert.Equal([LinkB, LinkC, LinkA], o.Entries.Select(e => e.Key));
        Assert.Equal([2, 3, 2], o.Entries.Select(e => e.RefCount));
        Assert.Equal([2, 3, 2], o.Entries.Select(e => e.Refs.Count));
        Assert.Equal([At(20), At(5)], o.Entries[0].Refs.Select(r => r.At));
        Assert.Equal([At(15), At(7), At(3)], o.Entries[1].Refs.Select(r => r.At));
    }

    [Fact]
    public void Overview_Sitzungen_ueber_mehrere_Stuecke_der_Abfrage()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var refs = Enumerable.Range(0, 1200).Select(i => Ref($"t{i}", LinkA, ArtifactChange.Read, i, session: $"s{i}")).ToList();
        store.Commit(Batch("A", refs, sessions: Enumerable.Range(0, 1200).Select(i => Facts($"s{i}", custom: $"T{i}")).ToList()));

        var o = store.Overview(maxRefs: 1200);
        Assert.Equal(1200, o.Sessions.Count);
    }

    [Fact]
    public void DataVersion_aendert_sich_nach_Commit_einer_zweiten_Verbindung_nicht_nach_eigenem()
    {
        using var tmp = new TempDir();
        using var first = Open(tmp);
        using var second = Open(tmp);

        var v0 = first.DataVersion();
        Assert.Equal(v0, first.DataVersion());   // nichts geschah

        first.Commit(Batch("A", [Ref("t1", LinkA, ArtifactChange.Created, 0)]));
        Assert.Equal(v0, first.DataVersion());   // eigener Commit zählt nicht

        second.Commit(Batch("A", [Ref("t2", LinkB, ArtifactChange.Created, 1)]));
        var v1 = first.DataVersion();
        Assert.NotEqual(v0, v1);
        Assert.Equal(v1, first.DataVersion());

        first.Commit(Batch("A", [Ref("t3", LinkC, ArtifactChange.Created, 2)]));
        Assert.Equal(v1, first.DataVersion());
    }
}
