// ArtifactCatalogStoreTests.cs – Artefakt-Verzeichnis catalog.db
// Stand: 2026-12-15
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactCatalogStoreTests
{
    private const string Link = "https://claude.ai/artifact/AbCdEfGhIjKlMnOpQrStUv";
    private const string ArtId = "art_01";
    private const string TypeUrl = "https://claude.ai/artifact-types/quiz";
    private static readonly DateTimeOffset T0 = new(2026, 11, 19, 10, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(double minutes) => T0.AddMinutes(minutes);

    private static ArtifactRef Ref(string id, string key, ArtifactChange change, double minutes, string? title = null,
        string? url = null, string? alias = null, ArtifactKind? kind = null, string? typeUrl = null, int? version = null,
        string? session = "s1", string? agent = null, string? cwd = @"C:\proj") =>
        new(new ArtifactCall(id, key, url ?? Link, title, kind, typeUrl, version, change, alias), At(minutes), session, agent, cwd);

    private static CatalogBatch Batch(string project, IReadOnlyList<ArtifactRef>? refs = null, IReadOnlyList<ArtifactTypeInfo>? types = null,
        IReadOnlyList<ArtifactSessionFacts>? sessions = null, IReadOnlyList<(string Source, CatalogFileState State)>? files = null) =>
        new(project, refs ?? [], types ?? [], sessions ?? [], files ?? []);

    private static ArtifactSessionFacts Facts(string id, string? custom = null, string? ai = null, string? prompt = null,
        double? first = null, double? last = null, string? cwd = @"C:\proj") =>
        new(id, cwd, custom, ai, prompt, first is null ? null : At(first.Value), last is null ? null : At(last.Value));

    private static ArtifactCatalogStore Open(TempDir tmp, out string? reason) =>
        ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(tmp.Combine("artifacts")), out reason);

    private static ArtifactCatalogStore Open(TempDir tmp) => Open(tmp, out _);

    private static object? Scalar(string dbPath, string sql)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false }.ToString());
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [Fact]
    public void Pfade_des_Verzeichnisses()
    {
        Assert.Equal(@"C:\Users\x\AppData\Local\ClaudeCockpit\artifacts\catalog.db",
            ArtifactCatalogPaths.Default(@"C:\Users\x\AppData\Local"));
        Assert.Equal(@"C:\Temp\Cockpit Prüfung\artifact-catalog\catalog.db",
            ArtifactCatalogPaths.ForTesting(@"C:\Temp\Cockpit Prüfung\artifact-catalog"));
        Assert.Throws<ArgumentException>(() => ArtifactCatalogPaths.Default(" "));
        Assert.Throws<ArgumentException>(() => ArtifactCatalogPaths.ForTesting(""));
    }

    [Fact]
    public void Legt_an_und_liest_leer()
    {
        using var tmp = new TempDir();
        var path = ArtifactCatalogPaths.ForTesting(tmp.Combine("neu", "artifacts"));
        using (var store = ArtifactCatalogStore.Open(path, out var reason))
        {
            Assert.Null(reason);   // eine fehlende Datei wird angelegt, nicht „neu angelegt“
            Assert.True(File.Exists(path));
            Assert.Empty(store.Project("F--proj"));
            Assert.Null(store.Lookup(ArtId));
            Assert.Null(store.Lookup(""));
            Assert.Null(store.FileState("claude:s1.jsonl"));
            Assert.Equal(0, store.Commit(Batch("F--proj")));
        }
        Assert.Equal("wal", Scalar(path, "PRAGMA journal_mode;"));
        Assert.Equal(4L, Scalar(path, "PRAGMA user_version;"));

        // zweites Öffnen derselben Datei: kein Grund, nichts verloren
        using var again = ArtifactCatalogStore.Open(path, out var second);
        Assert.Null(second);
        Assert.Empty(again.Project("F--proj"));
    }

    // ------------------------------------------------------------------ Fassung 2

    private const string Source = "claude:s1.jsonl";

    private static CatalogFileState State() => new(100, 638_000_000_000_000_000, 90, [1, 2, 3]);

    // Spalten eines Eintrags außer dem Titel (Vergleich „ändert sonst nichts“)
    private const string RowSql = "SELECT url || '|' || ifnull(url_at, '-') || '|' || ifnull(kind, '-') || '|' || ifnull(kind_at, '-') || '|' || " +
                                  "ifnull(type_url, '-') || '|' || ifnull(version, '-') || '|' || ifnull(version_at, '-') || '|' || deleted || '|' || " +
                                  "ifnull(state_at, '-') FROM artifacts;";

    private static string RefSql(string id) =>
        $"SELECT key || '|' || project || '|' || ifnull(session, '-') || '|' || change || '|' || at || '|' || ifnull(version, '-') FROM refs WHERE id = '{id}';";

    [Fact]
    public void Neue_Datei_hat_user_version_4()
    {
        Assert.Equal(4, ArtifactCatalogStore.SchemaVersion);
        using var tmp = new TempDir();
        string path;
        using (var store = Open(tmp)) path = store.DatabasePath;
        Assert.Equal(4L, Scalar(path, "PRAGMA user_version;"));
    }

    /// <summary>Hochstufen von <paramref name="older"/>: nur der Lesestand fällt weg; Einträge, Bezüge, Aliase, Sitzungen und
    /// Typen bleiben, danach Fassung 4.</summary>
    private static void UpgradeForgetsOnlyFileState(int older)
    {
        using var tmp = new TempDir();
        string path;
        using (var store = Open(tmp))
        {
            path = store.DatabasePath;
            Assert.Equal(1, store.Commit(Batch("A", [Ref("tu1", Link, ArtifactChange.Read, 0)], sessions: [Facts("s1", ai: "Gespräch")],
                types: [new ArtifactTypeInfo(TypeUrl, "Quiz")], files: [(Source, State())])));
            Assert.NotNull(store.FileState(Source));
        }
        Scalar(path, $"PRAGMA user_version={older};");   // eine Datei einer älteren Fassung (älteres Cockpit)
        Assert.Equal((long)older, Scalar(path, "PRAGMA user_version;"));

        using (var store = ArtifactCatalogStore.Open(path, out var reason, out var upgraded))
        {
            Assert.Null(reason);   // Hochstufen ist kein Neuanlegen
            Assert.True(upgraded);   // das Hochstufen wird gemeldet (der Dienst schreibt die feste Zeile)
            Assert.Null(store.FileState(Source));   // Lesestand vergessen: das Neulesen liest die Datei von vorn
            var e = Assert.Single(store.Project("A"));   // Eintrag, Bezug und Sitzung bleiben
            Assert.Equal((Link, ArtifactChange.Read, "s1", "Gespräch"), (e.Key, e.LastChange, e.SessionId, e.SessionTitle));
            Assert.Equal(Link, store.Lookup(Link)?.Key);
        }
        Assert.Equal(4L, Scalar(path, "PRAGMA user_version;"));
        Assert.Equal(1L, Scalar(path, "SELECT count(*) FROM artifacts;"));
        Assert.Equal(1L, Scalar(path, "SELECT count(*) FROM refs;"));
        Assert.Equal(1L, Scalar(path, "SELECT count(*) FROM sessions;"));
        Assert.Equal(1L, Scalar(path, "SELECT count(*) FROM types;"));
        Assert.True((long)Scalar(path, "SELECT count(*) FROM aliases;")! > 0);
        Assert.Equal(0L, Scalar(path, "SELECT count(*) FROM files;"));
    }

    [Fact]   // Fassung 1 (Stufe C)
    public void Hochstufen_von_1_vergisst_nur_den_Lesestand() => UpgradeForgetsOnlyFileState(1);

    [Fact]   // Fassung 2 („Name gelesener Artefakte“), kannte keine Nennungen
    public void Hochstufen_von_2_vergisst_nur_den_Lesestand() => UpgradeForgetsOnlyFileState(2);

    [Fact]   // Fassung 3 (Artefakte von Claude genannt), kannte die MCP-Werkzeuge von claude-artifacts nicht
    public void Hochstufen_von_3_vergisst_nur_den_Lesestand() => UpgradeForgetsOnlyFileState(3);

    [Fact]   // nur das Heben von Fassung 1 oder 2 meldet „upgraded“, nie eine neue Datei, nie ein zweites Öffnen
    public void Open_meldet_das_Hochstufen_nur_einmal()
    {
        using var tmp = new TempDir();
        var path = ArtifactCatalogPaths.ForTesting(tmp.Combine("artifacts"));
        using (var fresh = ArtifactCatalogStore.Open(path, out _, out var upgradedNew)) Assert.False(upgradedNew);   // neue Datei
        Scalar(path, "PRAGMA user_version=2;");
        using (var second = ArtifactCatalogStore.Open(path, out _, out var upgraded)) Assert.True(upgraded);
        using (var third = ArtifactCatalogStore.Open(path, out _, out var again)) Assert.False(again);                // Fassung 3
    }

    [Fact]
    public void Zweites_Oeffnen_in_Fassung_4_behaelt_den_Lesestand()
    {
        using var tmp = new TempDir();
        using (var store = Open(tmp)) store.Commit(Batch("A", files: [(Source, State())]));
        using (var store = Open(tmp))
        {
            var s = store.FileState(Source);
            Assert.NotNull(s);
            Assert.Equal((100L, 90L), (s!.Length, s.Offset));
        }

        // eine neuere Fassung (5) wird weder gesenkt noch geleert
        string path;
        using (var store = Open(tmp)) path = store.DatabasePath;
        Scalar(path, "PRAGMA user_version=5;");
        using (var store = Open(tmp)) Assert.NotNull(store.FileState(Source));
        Assert.Equal(5L, Scalar(path, "PRAGMA user_version;"));
    }

    [Fact]
    public void Bekannter_Bezug_traegt_fehlenden_Titel_nach()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        Assert.Equal(1, store.Commit(Batch("A", [Ref("tu1", Link, ArtifactChange.Read, 0)])));
        Assert.Null(Assert.Single(store.Project("A")).Title);

        // derselbe Bezug beim Neulesen, jetzt mit dem Titel aus file_read.title: zählt nicht, trägt nur den Titel nach
        Assert.Equal(0, store.Commit(Batch("A", [Ref("tu1", Link, ArtifactChange.Read, 0, title: "Quartalsbericht Q3")])));
        var e = Assert.Single(store.Project("A"));
        Assert.Equal("Quartalsbericht Q3", e.Title);
        Assert.Equal("Quartalsbericht Q3", store.Lookup(Link)?.Title);
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs WHERE id = 'tu1';"));
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(*) FROM artifacts;"));
    }

    [Fact]
    public void Bekannter_Bezug_ueberschreibt_juengeren_Titel_nicht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("tu1", ArtId, ArtifactChange.Read, 10, alias: Link)]));
        store.Commit(Batch("A", [Ref("tp", ArtId, ArtifactChange.Updated, 20, title: "Neu", alias: Link)]));

        // gelesen bei t = 10, Titel aus einem späteren publish (t = 20): bleibt
        Assert.Equal(0, store.Commit(Batch("A", [Ref("tu1", ArtId, ArtifactChange.Read, 10, title: "Alt", alias: Link)])));
        Assert.Equal("Neu", Assert.Single(store.Project("A")).Title);
        // es zählt die Zeit der gespeicherten Zeile, nicht die des neu gelesenen Bezugs
        Assert.Equal(0, store.Commit(Batch("A", [Ref("tu1", ArtId, ArtifactChange.Read, 30, title: "Alt", alias: Link)])));
        Assert.Equal("Neu", Assert.Single(store.Project("A")).Title);
    }

    [Fact]
    public void Bekannter_Bezug_ohne_Titel_loescht_keinen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("tp", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link)]));
        store.Commit(Batch("A", [Ref("tu1", ArtId, ArtifactChange.Read, 10, alias: Link)]));

        Assert.Equal(0, store.Commit(Batch("A", [
            Ref("tu1", ArtId, ArtifactChange.Read, 10, title: "   ", alias: Link),
            Ref("tu1", ArtId, ArtifactChange.Read, 10, title: "", alias: Link),
            Ref("tu1", ArtId, ArtifactChange.Read, 10, alias: Link),
        ])));
        Assert.Equal("Bericht", Assert.Single(store.Project("A")).Title);
    }

    [Fact]
    public void Bekannter_Bezug_nach_Zusammenlegen_trifft_den_Ueberlebenden()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // gelesen unter /artifact/X (Schlüssel = Link), geöffnet unter /code/artifact/‹uuid›: zwei Einträge
        store.Commit(Batch("A", [Read20()]));
        store.Commit(Batch("A", [Opened30()]));
        Assert.Equal(2, store.Project("A").Count);
        // das ältere publish verbindet beide; der Eintrag des Links fällt weg, der Bezug toolu_read zeigt auf die UUID
        store.Commit(Batch("A", [Created0()]));
        Assert.Equal($"{Uuid}|A|s2|read|{At(20).UtcTicks}|-", Scalar(store.DatabasePath, RefSql("toolu_read")));
        var aliases = Scalar(store.DatabasePath, "SELECT count(*) FROM aliases;");

        // toolu_read noch einmal, jetzt mit Titel und mit seinem alten Schlüssel (Link): landet beim Überlebenden
        Assert.Equal(0, store.Commit(Batch("A", [Ref("toolu_read", Link, ArtifactChange.Read, 20, title: "Gelesen", url: Link, session: "s2")])));
        var e = Assert.Single(store.Project("A"));
        Assert.Equal((Uuid, "Gelesen"), (e.Key, e.Title));   // t = 20 schlägt den Titel von t = 0
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(*) FROM artifacts;"));
        Assert.Equal(aliases, Scalar(store.DatabasePath, "SELECT count(*) FROM aliases;"));
        Assert.Equal(3L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs;"));
    }

    [Fact]
    public void Bekannter_Bezug_aendert_sonst_nichts()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [
            Ref("tp", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link, kind: ArtifactKind.Page, typeUrl: TypeUrl, version: 1),
            Ref("td", ArtId, ArtifactChange.Deleted, 5, alias: Link),
            Ref("tu1", ArtId, ArtifactChange.Read, 10, alias: Link),
        ]));
        var row = Scalar(store.DatabasePath, RowSql);
        var refRow = Scalar(store.DatabasePath, RefSql("tu1"));
        var aliases = Scalar(store.DatabasePath, "SELECT count(*) FROM aliases;");
        var before = Assert.Single(store.Project("A"));

        // derselbe Bezug mit Titel, aber (künstlich) anderer Art, Version, Zeit, Sitzung, anderem Typ und Link: nur der Titel zählt
        const string other = "https://claude.ai/artifact/AndererLinkAndererLink";
        Assert.Equal(0, store.Commit(Batch("B", [
            Ref("tu1", "anderer-key", ArtifactChange.Updated, 40, title: "Neu", url: other, alias: other, kind: ArtifactKind.Markdown,
                typeUrl: "https://claude.ai/artifact-types/karte", version: 7, session: "s9"),
        ])));

        var after = Assert.Single(store.Project("A"));
        Assert.Equal("Neu", after.Title);
        Assert.Equal(before with { Title = "Neu" }, after with { Aliases = before.Aliases });
        Assert.Equal(before.Aliases, after.Aliases);
        Assert.True(after.Deleted);
        Assert.Equal(row, Scalar(store.DatabasePath, RowSql));
        Assert.Equal(refRow, Scalar(store.DatabasePath, RefSql("tu1")));
        Assert.Equal(aliases, Scalar(store.DatabasePath, "SELECT count(*) FROM aliases;"));
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(*) FROM artifacts;"));
        Assert.Empty(store.Project("B"));
        Assert.Null(store.Lookup(other));
    }

    [Fact]
    public void Commit_entdoppelt_je_Kennung()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var first = Ref("toolu_1", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link, version: 1);

        Assert.Equal(1, store.Commit(Batch("A", [first, first])));
        // dieselbe Kennung später mit anderer Zeit und anderem Titel: zählt nicht und ändert nichts außer dem Titel – seit
        // Fassung 2 trägt ein bekannter Bezug ihn nach title_at nach, mit der Zeit seiner gespeicherten Zeile
        Assert.Equal(0, store.Commit(Batch("A", [Ref("toolu_1", ArtId, ArtifactChange.Updated, 30, title: "Anders", alias: Link, version: 2)])));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal(ArtId, e.Key);
        Assert.Equal("Anders", e.Title);
        Assert.Equal(1, e.Version);
        Assert.Equal(ArtifactChange.Created, e.LastChange);
        Assert.Equal(At(0), e.LastAt);
    }

    [Fact]
    public void Bezug_ohne_Kennung_zaehlt_einmal()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var r = Ref("", ArtId, ArtifactChange.Created, 0, title: "Bericht");

        Assert.Equal(1, store.Commit(Batch("A", [r])));
        Assert.Equal(0, store.Commit(Batch("A", [r])));
        Assert.Equal(1, store.Commit(Batch("A", [Ref("", ArtId, ArtifactChange.Updated, 5)])));
        Assert.Equal(ArtifactChange.Updated, Assert.Single(store.Project("A")).LastChange);
    }

    [Fact]
    public void Alias_fuehrt_zum_selben_Artefakt()
    {
        using var tmp = new TempDir();
        using (var store = ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(tmp.Combine("a")), out _))
        {
            // erst mit artifact_id und Link als Alias, dann nur unter dem Link (verlinkt)
            store.Commit(Batch("A", [Ref("toolu_1", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link)]));
            Assert.Equal(1, store.Commit(Batch("A", [Ref("linked:1", Link, ArtifactChange.Linked, 10)])));

            var e = Assert.Single(store.Project("A"));
            Assert.Equal(ArtId, e.Key);
            Assert.Equal("Bericht", e.Title);
            Assert.Equal(ArtifactChange.Linked, e.LastChange);
            Assert.Equal(At(10), e.LastAt);
            Assert.Equal(At(0), e.FirstAt);
        }

        using (var store = ArtifactCatalogStore.Open(ArtifactCatalogPaths.ForTesting(tmp.Combine("b")), out _))
        {
            // umgekehrt: erst nur der Link, dann artifact_id mit dem Link als Alias – derselbe Eintrag, Schlüssel = artifact_id
            store.Commit(Batch("A", [Ref("linked:1", Link, ArtifactChange.Linked, 0)]));
            store.Commit(Batch("A", [Ref("toolu_2", ArtId, ArtifactChange.Updated, 10, title: "Bericht", alias: Link, version: 4)]));
            // ein späterer Bezug nur unter artifact_id landet ebenfalls dort
            store.Commit(Batch("A", [Ref("toolu_3", ArtId, ArtifactChange.Opened, 20, url: Link)]));

            var e = Assert.Single(store.Project("A"));
            Assert.Equal(ArtId, e.Key);
            Assert.Equal("Bericht", e.Title);
            Assert.Equal(4, e.Version);
            Assert.Equal(ArtifactChange.Opened, e.LastChange);
            Assert.Equal(ArtId, store.Lookup(Link)?.Key);
        }
    }

    // ------------------------------------------------------------------ Zusammenlegen

    private const string Uuid = "26ab2924-1111-4222-8333-444455556666";
    private const string UuidLink = "https://claude.ai/code/artifact/" + Uuid;

    private static ArtifactRef Opened30() =>
        Ref("toolu_open", Uuid, ArtifactChange.Opened, 30, url: UuidLink, alias: UuidLink, session: "s3");

    private static ArtifactRef Read20() => Ref("toolu_read", Link, ArtifactChange.Read, 20, url: Link, session: "s2");

    private static ArtifactRef Created0() =>
        Ref("toolu_pub", Uuid, ArtifactChange.Created, 0, title: "Bericht", url: Link, alias: Link, kind: ArtifactKind.Page,
            version: 1, session: "s1");

    [Fact]
    public void Spaeter_Alias_legt_Eintraege_zusammen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // die jüngste Sitzung zuerst: verlinkt unter dem Link, danach das ältere publish mit artifact_id und dem Link als Alias
        store.Commit(Batch("A", [Ref("linked:1", Link, ArtifactChange.Linked, 10, session: "s2")]));
        store.Commit(Batch("A", [Ref("toolu_pub", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link, version: 1,
            session: "s1")]));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal(ArtId, e.Key);   // der Schlüssel aus artifact_id überlebt
        Assert.Equal("Bericht", e.Title);
        Assert.Equal(1, e.Version);
        Assert.Equal(ArtifactChange.Linked, e.LastChange);
        Assert.Equal(At(10), e.LastAt);
        Assert.Equal(At(0), e.FirstAt);
        Assert.Equal("s2", e.SessionId);
    }

    [Fact]
    public void Zusammenlegen_in_beiden_Reihenfolgen()
    {
        ArtifactRef[] all = [Opened30(), Read20(), Created0()];
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (var order in orders)
        {
            foreach (var oneBatch in new[] { false, true })
            {
                using var tmp = new TempDir();
                using var store = Open(tmp);
                var refs = order.Select(i => all[i]).ToList();
                if (oneBatch) store.Commit(Batch("A", refs));
                else
                    foreach (var r in refs) store.Commit(Batch("A", [r]));

                var what = $"Reihenfolge {string.Join(",", order)}, {(oneBatch ? "ein Stück" : "einzeln")}";
                var list = store.Project("A");
                Assert.True(list.Count == 1, $"{what}: {list.Count} Einträge");
                var e = list[0];
                Assert.True(e.Key == Uuid, $"{what}: Schlüssel {e.Key}");
                Assert.True(e.Title == "Bericht", $"{what}: Titel {e.Title}");
                Assert.True(e.Kind == ArtifactKind.Page && e.Version == 1, $"{what}: Art/Version");
                Assert.True(e.Url == UuidLink, $"{what}: Link {e.Url}");   // Link des jüngsten Bezugs
                Assert.True(e.LastChange == ArtifactChange.Opened && e.LastAt == At(30) && e.FirstAt == At(0), $"{what}: Zeiten");
                Assert.True(e.SessionId == "s3", $"{what}: Sitzung {e.SessionId}");
                Assert.False(e.Deleted, what);
            }
        }
    }

    [Fact]
    public void Zusammenlegen_nimmt_je_Feld_den_juengsten_Wert_und_alle_Projekte()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // Eintrag 1 (UUID) in Projekt A: alt, mit Art und Version
        store.Commit(Batch("A", [Ref("t1", Uuid, ArtifactChange.Created, 0, title: "Alt", url: UuidLink, alias: UuidLink,
            kind: ArtifactKind.Page, version: 1)]));
        // Eintrag 2 (Link) in Projekt B: jünger, mit neuerem Titel und gelöscht
        store.Commit(Batch("B", [
            Ref("t2", Link, ArtifactChange.Opened, 20, title: "Neu", url: Link, session: "sB"),
            Ref("t3", Link, ArtifactChange.Deleted, 25, url: Link, session: "sB"),
        ]));
        Assert.Equal(Link, Assert.Single(store.Project("B")).Key);

        // ein Bezug mit artifact_id = UUID und dem Link verbindet beide
        Assert.Equal(1, store.Commit(Batch("A", [Ref("t4", Uuid, ArtifactChange.Read, 10, url: Link, alias: Link)])));

        var a = Assert.Single(store.Project("A"));
        var b = Assert.Single(store.Project("B"));
        Assert.Equal(Uuid, a.Key);
        Assert.Equal(Uuid, b.Key);
        Assert.Equal("Neu", a.Title);   // Titel von t = 20 schlägt t = 0
        Assert.Equal(ArtifactKind.Page, a.Kind);
        Assert.Equal(1, a.Version);
        Assert.True(a.Deleted);   // gelöscht bei t = 25 aus Projekt B
        Assert.Equal(Link, a.Url);   // Link des jüngsten Bezugs (t = 25)
        // Zeitliches bleibt je Projekt
        Assert.Equal(ArtifactChange.Read, a.LastChange);
        Assert.Equal(At(10), a.LastAt);
        Assert.Equal(At(0), a.FirstAt);
        Assert.Equal(ArtifactChange.Deleted, b.LastChange);
        Assert.Equal(At(20), b.FirstAt);
        // ein erneut gelesener Bezug des Verlierers zählt nicht doppelt
        Assert.Equal(0, store.Commit(Batch("B", [Ref("t2", Link, ArtifactChange.Opened, 20, title: "Neu", url: Link, session: "sB")])));
        Assert.Single(store.Project("B"));
    }

    [Fact]
    public void Kette_legt_drei_Eintraege_zusammen()
    {
        // erst A (Link) mit B (artifact_id) zusammen, dann der zusammengelegte Eintrag mit C (UUID). Dafür
        // artifact_id ≠ UUID (die Recherche nimmt Gleichheit an; hier bewusst verschieden, damit drei Einträge entstehen).
        const string link2 = "https://claude.ai/artifact/ZweiteForm";
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("rA", Link, ArtifactChange.Read, 20, url: Link, session: "s2")]));
        store.Commit(Batch("A", [Ref("rB", ArtId, ArtifactChange.Updated, 10, title: "Bericht v2", url: link2, alias: link2, version: 2,
            session: "s2")]));
        store.Commit(Batch("A", [Ref("rC", Uuid, ArtifactChange.Opened, 30, url: UuidLink, alias: UuidLink, session: "s3")]));
        Assert.Equal(3, store.Project("A").Count);

        // A + B: ein Bezug mit artifact_id unter /artifact/X
        Assert.Equal(1, store.Commit(Batch("A", [Ref("rAB", ArtId, ArtifactChange.Read, 15, url: Link, alias: Link, session: "s2")])));
        Assert.Equal(2, store.Project("A").Count);
        // (A+B) + C: ein Bezug mit artifact_id unter /code/artifact/‹uuid›
        Assert.Equal(1, store.Commit(Batch("A", [Ref("rBC", ArtId, ArtifactChange.Created, 0, title: "Bericht", url: UuidLink,
            alias: UuidLink, kind: ArtifactKind.Page, version: 1, session: "s1")])));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal(ArtId, e.Key);   // ältester Eintrag mit artifact_id bzw. UUID (B vor C)
        Assert.Equal("Bericht v2", e.Title);   // t = 10 schlägt t = 0
        Assert.Equal(2, e.Version);
        Assert.Equal(ArtifactKind.Page, e.Kind);
        Assert.Equal(UuidLink, e.Url);   // Link des jüngsten Bezugs (t = 30)
        Assert.Equal((ArtifactChange.Opened, At(30), At(0), "s3"), (e.LastChange, e.LastAt, e.FirstAt, e.SessionId));
        foreach (var form in new[] { ArtId, Link, link2, Uuid, UuidLink })
            Assert.Equal(ArtId, store.Lookup(form)?.Key);

        // kein Bezug verloren, keine Zeile übrig, jeder Alias zeigt direkt auf den Überlebenden
        Assert.Equal(5L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs;"));
        Assert.Equal(5L, Scalar(store.DatabasePath, $"SELECT count(*) FROM refs WHERE key = '{ArtId}';"));
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(*) FROM artifacts;"));
        Assert.Equal(1L, Scalar(store.DatabasePath, "SELECT count(DISTINCT key) FROM aliases;"));
        Assert.Equal(5L, Scalar(store.DatabasePath, "SELECT count(*) FROM aliases;"));
        // alle Bezüge noch einmal: nichts Neues, nichts verschoben
        Assert.Equal(0, store.Commit(Batch("A", [
            Ref("rA", Link, ArtifactChange.Read, 20, url: Link, session: "s2"),
            Ref("rC", Uuid, ArtifactChange.Opened, 30, url: UuidLink, alias: UuidLink, session: "s3"),
        ])));
        Assert.Single(store.Project("A"));
    }

    [Fact]
    public void Zusammenlegen_mit_Bezuegen_in_mehreren_Projekten()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        ArtifactSessionFacts[] facts =
            [Facts("s1", ai: "G1", first: -1), Facts("s2", ai: "G2", first: 4), Facts("s3", ai: "G3", first: 29), Facts("s4", ai: "G4", first: 39)];
        store.Commit(Batch("P1", [Ref("u1", Uuid, ArtifactChange.Created, 0, title: "Alt", url: UuidLink, alias: UuidLink, session: "s1")],
            sessions: facts));
        store.Commit(Batch("P2", [Ref("u2", Uuid, ArtifactChange.Opened, 40, url: UuidLink, alias: UuidLink, session: "s4")]));
        store.Commit(Batch("P1", [Ref("l1", Link, ArtifactChange.Read, 30, url: Link, session: "s3")]));
        store.Commit(Batch("P2", [Ref("l2", Link, ArtifactChange.Read, 5, url: Link, session: "s2")]));
        Assert.Equal(2, store.Project("P1").Count);
        Assert.Equal(2, store.Project("P2").Count);

        // ein Bezug mit artifact_id = UUID unter /artifact/X verbindet beide
        store.Commit(Batch("P1", [Ref("join", Uuid, ArtifactChange.Read, 20, url: Link, alias: Link, session: "s2")]));

        var p1 = Assert.Single(store.Project("P1"));
        var p2 = Assert.Single(store.Project("P2"));
        Assert.Equal((Uuid, Uuid), (p1.Key, p2.Key));
        Assert.Equal(("Alt", "Alt"), (p1.Title, p2.Title));
        Assert.Equal((ArtifactChange.Read, At(30), At(0), "s3", "G3", At(29)),
            (p1.LastChange, p1.LastAt, p1.FirstAt, p1.SessionId, p1.SessionTitle, p1.SessionStarted));
        Assert.Equal((ArtifactChange.Opened, At(40), At(5), "s4", "G4", At(39)),
            (p2.LastChange, p2.LastAt, p2.FirstAt, p2.SessionId, p2.SessionTitle, p2.SessionStarted));
        Assert.Equal(3L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs WHERE project = 'P1';"));
        Assert.Equal(2L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs WHERE project = 'P2';"));
        Assert.Empty(store.Project("P3"));
    }

    [Fact]
    public void Lookup_nach_Zusammenlegen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        foreach (var r in new[] { Opened30(), Read20(), Created0() }) store.Commit(Batch("A", [r]));

        foreach (var form in new[] { Uuid, UuidLink, Link })
        {
            var l = store.Lookup(form);
            Assert.NotNull(l);
            Assert.Equal(Uuid, l.Key);
            Assert.Equal(UuidLink, l.Url);
            Assert.Equal("Bericht", l.Title);
            Assert.False(l.Deleted);
        }
    }

    [Fact]
    public void Gleiche_Zeit_der_zuletzt_uebernommene_gewinnt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // zwei Bezüge zur selben Zeit: der zuletzt übernommene liefert Titel, Art, Version, Link, letzten Bezug und Sitzung
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 5, title: "Erster", alias: Link, kind: ArtifactKind.Page,
            version: 1, session: "s1")]));
        store.Commit(Batch("A", [Ref("t2", ArtId, ArtifactChange.Updated, 5, title: "Zweiter", alias: Link,
            kind: ArtifactKind.Markdown, version: 2, session: "s2")]));
        var e = Assert.Single(store.Project("A"));
        Assert.Equal(("Zweiter", ArtifactKind.Markdown, 2), (e.Title, e.Kind, e.Version));
        Assert.Equal((ArtifactChange.Updated, "s2"), (e.LastChange, e.SessionId));

        // gelöscht und wieder neu zur selben Zeit: der zuletzt übernommene entscheidet, auch innerhalb eines Stücks
        store.Commit(Batch("A", [Ref("t3", ArtId, ArtifactChange.Deleted, 5, alias: Link)]));
        Assert.True(Assert.Single(store.Project("A")).Deleted);
        store.Commit(Batch("A", [Ref("t4", ArtId, ArtifactChange.Created, 5, alias: Link), Ref("t5", ArtId, ArtifactChange.Read, 5, alias: Link)]));
        e = Assert.Single(store.Project("A"));
        Assert.False(e.Deleted);
        Assert.Equal(ArtifactChange.Read, e.LastChange);

        // zwei Artefakte mit gleichem letztem Bezug: der zuletzt übernommene steht oben
        store.Commit(Batch("B", [Ref("k1", "k1", ArtifactChange.Created, 7, url: "https://claude.ai/artifact/k1")]));
        store.Commit(Batch("B", [Ref("k2", "k2", ArtifactChange.Created, 7, url: "https://claude.ai/artifact/k2")]));
        Assert.Equal(["k2", "k1"], store.Project("B").Select(x => x.Key));
    }

    [Fact]
    public void Gleiche_Zeit_beim_Zusammenlegen_behaelt_der_Ueberlebende()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", Uuid, ArtifactChange.Created, 5, title: "Ueberlebender", url: UuidLink, alias: UuidLink)]));
        store.Commit(Batch("A", [Ref("t2", Link, ArtifactChange.Opened, 5, title: "Verlierer", url: Link)]));
        store.Commit(Batch("A", [Ref("t3", Uuid, ArtifactChange.Read, 1, url: Link, alias: Link)]));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal(Uuid, e.Key);
        Assert.Equal("Ueberlebender", e.Title);
        Assert.Equal(UuidLink, e.Url);
    }

    [Fact]
    public void Titel_und_geloescht_gelten_ueber_Projekte()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, title: "Alt", alias: Link, kind: ArtifactKind.Page, version: 1)]));
        store.Commit(Batch("B", [
            Ref("t2", ArtId, ArtifactChange.Updated, 10, title: "Neu", alias: Link, version: 2, session: "s2"),
            Ref("t3", ArtId, ArtifactChange.Deleted, 20, alias: Link, session: "s2"),
        ]));

        var a = Assert.Single(store.Project("A"));
        Assert.Equal("Neu", a.Title);
        Assert.True(a.Deleted);
        Assert.Equal(2, a.Version);
        Assert.Equal(ArtifactKind.Page, a.Kind);
        // Zeitliches bleibt bei A
        Assert.Equal(ArtifactChange.Created, a.LastChange);
        Assert.Equal(At(0), a.LastAt);

        var b = Assert.Single(store.Project("B"));
        Assert.True(b.Deleted);
        Assert.Equal(ArtifactChange.Deleted, b.LastChange);
    }

    [Fact]
    public void Geloescht_nach_dem_juengsten_Bezug_aus_Claudes_Werkzeugen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link)]));
        store.Commit(Batch("A", [Ref("t2", ArtId, ArtifactChange.Deleted, 10, alias: Link)]));
        // gelesen, geöffnet und verlinkt danach ändern „gelöscht“ nicht
        store.Commit(Batch("A", [
            Ref("t3", ArtId, ArtifactChange.Read, 20, alias: Link),
            Ref("t4", ArtId, ArtifactChange.Opened, 21, alias: Link),
            Ref("linked:5", Link, ArtifactChange.Linked, 22),
        ]));
        var e = Assert.Single(store.Project("A"));
        Assert.True(e.Deleted);
        Assert.Equal(ArtifactChange.Linked, e.LastChange);
        Assert.True(store.Lookup(Link)!.Deleted);

        // ein älteres „geändert“, das später ankommt, hebt es nicht auf
        store.Commit(Batch("A", [Ref("t6", ArtId, ArtifactChange.Updated, 5, alias: Link)]));
        Assert.True(Assert.Single(store.Project("A")).Deleted);

        // ein neueres „neu“ hebt es auf
        store.Commit(Batch("A", [Ref("t7", ArtId, ArtifactChange.Created, 30, alias: Link)]));
        Assert.False(Assert.Single(store.Project("A")).Deleted);
    }

    [Fact]
    public void Titel_Art_Typ_und_Version_vom_juengsten_Bezug_der_sie_nennt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // der neuere Bezug kommt zuerst (jüngste Sitzung zuerst gelesen), ohne Art
        store.Commit(Batch("A", [Ref("t2", ArtId, ArtifactChange.Updated, 10, title: "Neu", alias: Link, version: 3)]));
        // der ältere ergänzt nur, was fehlt
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, title: "Alt", alias: Link, kind: ArtifactKind.Typed,
            typeUrl: TypeUrl, version: 1)]));
        // ein jüngster Bezug ohne Titel (gelesen) löscht keinen
        store.Commit(Batch("A", [Ref("t3", ArtId, ArtifactChange.Read, 20, alias: Link)]));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal("Neu", e.Title);
        Assert.Equal(3, e.Version);
        Assert.Equal(ArtifactKind.Typed, e.Kind);
        Assert.Equal(ArtifactChange.Read, e.LastChange);
        Assert.Equal(At(20), e.LastAt);
        Assert.Equal(At(0), e.FirstAt);
        Assert.Equal("Neu", store.Lookup(ArtId)!.Title);

        // ein neuerer Bezug mit Titel und Art ersetzt beide
        store.Commit(Batch("A", [Ref("t4", ArtId, ArtifactChange.Updated, 30, title: "Neuer", alias: Link, kind: ArtifactKind.Page, version: 4)]));
        e = Assert.Single(store.Project("A"));
        Assert.Equal("Neuer", e.Title);
        Assert.Equal(ArtifactKind.Page, e.Kind);
        Assert.Equal(4, e.Version);
    }

    [Fact]
    public void Zeiten_und_Gespraech_nur_aus_dem_Projekt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("B", [Ref("b1", ArtId, ArtifactChange.Created, -60, alias: Link, session: "sB")],
            sessions: [Facts("sB", custom: "Gespräch B", first: -70)]));
        store.Commit(Batch("A", [
            Ref("a1", ArtId, ArtifactChange.Read, 0, alias: Link, session: "sA1"),
            Ref("a2", ArtId, ArtifactChange.Opened, 10, alias: Link, session: "sA2"),
        ], sessions: [Facts("sA1", ai: "Gespräch A1", first: -5), Facts("sA2", ai: "Gespräch A2", first: 8, last: 12)]));
        store.Commit(Batch("B", [Ref("b2", ArtId, ArtifactChange.Updated, 90, title: "Bericht", alias: Link, session: "sB")]));

        var a = Assert.Single(store.Project("A"));
        Assert.Equal(At(10), a.LastAt);
        Assert.Equal(At(0), a.FirstAt);
        Assert.Equal(ArtifactChange.Opened, a.LastChange);
        Assert.Equal("sA2", a.SessionId);
        Assert.Equal("Gespräch A2", a.SessionTitle);
        Assert.Equal(At(8), a.SessionStarted);
        Assert.Equal("Bericht", a.Title);   // Titel aus B gilt

        var b = Assert.Single(store.Project("B"));
        Assert.Equal(At(90), b.LastAt);
        Assert.Equal(At(-60), b.FirstAt);
        Assert.Equal("Gespräch B", b.SessionTitle);
        Assert.Equal(At(-70), b.SessionStarted);

        Assert.Empty(store.Project("C"));
    }

    [Fact]
    public void Projekt_nach_letztem_Bezug_absteigend_und_begrenzt()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [
            Ref("t1", "k1", ArtifactChange.Created, 0, url: "https://claude.ai/artifact/k1"),
            Ref("t2", "k2", ArtifactChange.Created, 20, url: "https://claude.ai/artifact/k2"),
            Ref("t3", "k3", ArtifactChange.Created, 10, url: "https://claude.ai/artifact/k3"),
            Ref("t4", "k1", ArtifactChange.Read, 30, url: "https://claude.ai/artifact/k1"),
        ]));
        Assert.Equal(["k1", "k2", "k3"], store.Project("A").Select(e => e.Key));
        Assert.Equal(["k1", "k2"], store.Project("A", max: 2).Select(e => e.Key));
        Assert.Empty(store.Project("A", max: 0));
        Assert.Equal("https://claude.ai/artifact/k3", store.Project("A")[2].Url);
    }

    [Fact]
    public void Projekt_ohne_Ruecksicht_auf_Schreibweise()
    {
        // Windows: Claudes Projektordner unterscheiden sich nicht nach Groß-/Kleinschreibung
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("F--Meine-Projekte-Mein-Projekt", [Ref("t1", ArtId, ArtifactChange.Created, 0, alias: Link)]));
        store.Commit(Batch("f--meine-projekte-mein-projekt", [Ref("t2", ArtId, ArtifactChange.Read, 10, alias: Link)]));

        var e = Assert.Single(store.Project("F--MEINE-Projekte-Mein-Projekt"));
        Assert.Equal(At(10), e.LastAt);
        Assert.Equal(At(0), e.FirstAt);
    }

    [Fact]
    public void Titel_des_Gespraechs_nach_Regel()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var longPrompt = "\n   \n" + new string('x', 300) + " Ende\nzweite Zeile";
        store.Commit(Batch("A",
            [
                Ref("t1", "k1", ArtifactChange.Created, 0, url: "https://claude.ai/artifact/k1", session: "s1"),
                Ref("t2", "k2", ArtifactChange.Created, 1, url: "https://claude.ai/artifact/k2", session: "s2"),
                Ref("t3", "k3", ArtifactChange.Created, 2, url: "https://claude.ai/artifact/k3", session: "s3"),
                Ref("t4", "k4", ArtifactChange.Created, 3, url: "https://claude.ai/artifact/k4", session: "s4"),
            ],
            sessions:
            [
                Facts("s1", custom: "Eigener Titel", ai: "KI-Titel", prompt: "Erste Eingabe"),
                Facts("s2", ai: "KI-Titel", prompt: "Erste Eingabe"),
                Facts("s3", prompt: longPrompt),
            ]));

        var byKey = store.Project("A").ToDictionary(e => e.Key);
        Assert.Equal("Eigener Titel", byKey["k1"].SessionTitle);
        Assert.Equal("KI-Titel", byKey["k2"].SessionTitle);
        Assert.Equal(ArchiveCatalog.PromptTitle(longPrompt), byKey["k3"].SessionTitle);
        Assert.True(byKey["k3"].SessionTitle!.Length <= 200);
        Assert.Null(byKey["k4"].SessionTitle);   // Sitzung ohne Fakten
        Assert.Null(byKey["k4"].SessionStarted);
        Assert.Equal("s4", byKey["k4"].SessionId);

        // Zusammenführen: letzte Titel gewinnen, ein fehlender löscht keinen; die erste Eingabe bleibt die erste
        store.Commit(Batch("A", sessions: [Facts("s1", ai: "KI neu"), Facts("s2", prompt: "Andere Eingabe"), Facts("s3", prompt: "Später")]));
        byKey = store.Project("A").ToDictionary(e => e.Key);
        Assert.Equal("Eigener Titel", byKey["k1"].SessionTitle);
        Assert.Equal("KI-Titel", byKey["k2"].SessionTitle);
        Assert.Equal(ArchiveCatalog.PromptTitle(longPrompt), byKey["k3"].SessionTitle);

        store.Commit(Batch("A", sessions: [Facts("s1", custom: "Umbenannt"), Facts("s2", ai: "KI zwei")]));
        byKey = store.Project("A").ToDictionary(e => e.Key);
        Assert.Equal("Umbenannt", byKey["k1"].SessionTitle);
        Assert.Equal("KI zwei", byKey["k2"].SessionTitle);
    }

    [Fact]
    public void Sitzung_beginnt_mit_dem_fruehesten_Zeitstempel()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // erst ein Teil ab einem Versatz (später), dann die Datei ab 0 (früher), dann wieder ein späterer Teil
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 50, alias: Link, session: "s1")],
            sessions: [Facts("s1", first: 40, last: 50)]));
        store.Commit(Batch("A", sessions: [Facts("s1", ai: "Titel", first: 0, last: 20)]));
        store.Commit(Batch("A", sessions: [Facts("s1", first: 60, last: 70)]));

        var e = Assert.Single(store.Project("A"));
        Assert.Equal(At(0), e.SessionStarted);
        Assert.Equal("Titel", e.SessionTitle);
    }

    [Fact]
    public void Typname_aus_frueherem_Gespraech()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // quickstart in Sitzung 1, getyptes Artefakt in Sitzung 2
        store.Commit(Batch("A", types: [new ArtifactTypeInfo(TypeUrl, "Quiz")]));
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 10, title: "Mein Quiz", alias: Link,
            kind: ArtifactKind.Typed, typeUrl: TypeUrl, session: "s2")]));
        Assert.Equal("Quiz", Assert.Single(store.Project("A")).TypeTitle);

        // umgekehrt: der Typ kommt erst später (anderes Projekt) und gilt trotzdem
        const string other = "https://claude.ai/artifact-types/karte";
        store.Commit(Batch("A", [Ref("t2", "k2", ArtifactChange.Created, 20, url: "https://claude.ai/artifact/k2",
            kind: ArtifactKind.Typed, typeUrl: other)]));
        Assert.Null(store.Project("A").Single(e => e.Key == "k2").TypeTitle);
        store.Commit(Batch("B", types: [new ArtifactTypeInfo(other, "Karte")]));
        Assert.Equal("Karte", store.Project("A").Single(e => e.Key == "k2").TypeTitle);
    }

    [Fact]
    public void Dateistand_gespeichert()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        var head = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        store.Commit(Batch("A", files: [("claude:s1.jsonl", new CatalogFileState(100, 638_000_000_000_000_000, 90, head))]));

        var s = store.FileState("claude:s1.jsonl");
        Assert.NotNull(s);
        Assert.Equal(100, s.Length);
        Assert.Equal(638_000_000_000_000_000, s.MTimeTicks);
        Assert.Equal(90, s.Offset);
        Assert.Equal(head, s.Head);
        Assert.Null(store.FileState("claude:s2.jsonl"));

        // ein neuer Stand ersetzt den alten; ein längerer Kopf wird auf 64 Bytes begrenzt
        var longHead = Enumerable.Range(0, 100).Select(i => (byte)(255 - i)).ToArray();
        store.Commit(Batch("A", files: [("claude:s1.jsonl", new CatalogFileState(200, 638_000_000_000_000_001, 200, longHead))]));
        s = store.FileState("claude:s1.jsonl")!;
        Assert.Equal(200, s.Length);
        Assert.Equal(200, s.Offset);
        Assert.Equal(longHead.Take(64).ToArray(), s.Head);

        // ein leerer Kopf (leere Datei)
        store.Commit(Batch("A", files: [("zip:a.zip|x.jsonl", new CatalogFileState(0, 1, 0, []))]));
        Assert.Empty(store.FileState("zip:a.zip|x.jsonl")!.Head);
    }

    [Fact]
    public void Lookup_kennt_Alias_und_geloescht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link)]));

        Assert.Equal(new ArtifactLookup(ArtId, Link, "Bericht", false), store.Lookup(ArtId));
        Assert.Equal(new ArtifactLookup(ArtId, Link, "Bericht", false), store.Lookup(Link));
        Assert.Null(store.Lookup("unbekannt"));

        store.Commit(Batch("B", [Ref("t2", ArtId, ArtifactChange.Deleted, 10, alias: Link)]));
        Assert.Equal(new ArtifactLookup(ArtId, Link, "Bericht", true), store.Lookup(Link));
    }

    [Fact]
    public void Kaputte_Datei_wird_neu_angelegt()
    {
        using var tmp = new TempDir();
        var folder = tmp.Combine("artifacts");
        Directory.CreateDirectory(folder);
        var path = ArtifactCatalogPaths.ForTesting(folder);
        var garbage = System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("Das ist keine Datenbank. ", 400)));
        File.WriteAllBytes(path, garbage);
        File.WriteAllBytes(path + "-wal", [1, 2, 3, 4]);

        using (var store = ArtifactCatalogStore.Open(path, out var reason))
        {
            Assert.Equal("keine SQLite-Datei", reason);   // ohne Pfad und ohne Daten

            var names = Directory.GetFiles(folder).Select(Path.GetFileName).ToList();
            var aside = Assert.Single(names, n => Regex.IsMatch(n!, @"^catalog\.db\.kaputt-\d{8}-\d{6}$"));
            Assert.Equal(garbage, File.ReadAllBytes(Path.Combine(folder, aside!)));
            // Das unbrauchbare WAL löscht SQLite schon beim gescheiterten Öffnen (bleibt eins stehen, nimmt SetAside es mit:
            // Beiseitelegen_nimmt_wal_und_shm_mit); die neue Datei hält ihr eigenes WAL offen.

            // die neue Datei ist benutzbar
            Assert.Equal(1, store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, alias: Link)])));
            Assert.Single(store.Project("A"));
        }
        using var again = ArtifactCatalogStore.Open(path, out var second);
        Assert.Null(second);
        Assert.Single(again.Project("A"));
    }

    [Fact]
    public void Beschaedigte_Seite_wird_beim_Oeffnen_erkannt()
    {
        // Kopf und Schema heil, eine Seite mitten in der Datei kaputt → quick_check meldet sie, Open legt neu an
        using var tmp = new TempDir();
        var folder = tmp.Combine("artifacts");
        var path = ArtifactCatalogPaths.ForTesting(folder);
        using (var store = ArtifactCatalogStore.Open(path, out _))
        {
            var refs = Enumerable.Range(0, 400)
                .Select(i => Ref($"toolu_{i}", $"k{i}", ArtifactChange.Created, i, title: new string('t', 200) + i,
                    url: "https://claude.ai/artifact/k" + i))
                .ToList();
            store.Commit(Batch("A", refs));
        }
        Assert.False(File.Exists(path + "-wal"));   // die letzte Verbindung hat das WAL in die Datei übernommen
        var pageSize = Convert.ToInt32(Scalar(path, "PRAGMA page_size;"));
        var bytes = File.ReadAllBytes(path);
        var pages = bytes.Length / pageSize;
        Assert.True(pages >= 20, $"nur {pages} Seiten");
        for (var p = pages / 2; p < pages / 2 + 3; p++)
            Array.Fill(bytes, (byte)0xA5, p * pageSize, pageSize);
        File.WriteAllBytes(path, bytes);
        var damaged = File.ReadAllBytes(path);

        using (var store = ArtifactCatalogStore.Open(path, out var reason))
        {
            Assert.Equal("beschädigt", reason);
            var aside = Assert.Single(Directory.GetFiles(folder), f => Regex.IsMatch(Path.GetFileName(f), @"^catalog\.db\.kaputt-\d{8}-\d{6}$"));
            Assert.Equal(damaged, File.ReadAllBytes(aside));
            Assert.Empty(store.Project("A"));
            Assert.Equal(1, store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, alias: Link)])));
        }
        using var again = ArtifactCatalogStore.Open(path, out var second);
        Assert.Null(second);
    }

    [Fact]
    public void Erweiterte_Fehlercodes_zaehlen_wie_ihr_Hauptcode()
    {
        Assert.Equal("beschädigt", ArtifactCatalogStore.BrokenReason(new SqliteException("x", 11, 779)));   // SQLITE_CORRUPT_INDEX
        Assert.Equal("beschädigt", ArtifactCatalogStore.BrokenReason(new SqliteException("x", 779)));
        Assert.Equal("keine SQLite-Datei", ArtifactCatalogStore.BrokenReason(new SqliteException("x", 26)));
        Assert.Null(ArtifactCatalogStore.BrokenReason(new SqliteException("x", 5, 517)));   // SQLITE_BUSY_SNAPSHOT
        Assert.Null(ArtifactCatalogStore.BrokenReason(new SqliteException("x", 14)));   // SQLITE_CANTOPEN
    }

    [Fact]
    public void Beiseitelegen_nimmt_wal_und_shm_mit()
    {
        using var tmp = new TempDir();
        var path = tmp.Combine("catalog.db");
        var now = new DateTime(2026, 11, 19, 7, 8, 9);
        File.WriteAllBytes(path, [1]);
        File.WriteAllBytes(path + "-wal", [2]);
        File.WriteAllBytes(path + "-shm", [3]);

        ArtifactCatalogStore.SetAside(path, now);

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + "-wal"));
        Assert.False(File.Exists(path + "-shm"));
        var aside = path + ".kaputt-20261119-070809";
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(aside));
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(aside + "-wal"));
        Assert.Equal(new byte[] { 3 }, File.ReadAllBytes(aside + "-shm"));

        // zur selben Sekunde noch einmal: der Name ist belegt, der nächste bekommt „-2“
        File.WriteAllBytes(path, [4]);
        ArtifactCatalogStore.SetAside(path, now);
        Assert.Equal(new byte[] { 4 }, File.ReadAllBytes(aside + "-2"));
        Assert.Equal(new byte[] { 1 }, File.ReadAllBytes(aside));
    }

    [Fact]
    public void Zwei_Verbindungen_schreiben_nacheinander()
    {
        using var tmp = new TempDir();
        var path = ArtifactCatalogPaths.ForTesting(tmp.Combine("artifacts"));
        using var one = ArtifactCatalogStore.Open(path, out _);
        using var two = ArtifactCatalogStore.Open(path, out _);
        const int perThread = 25;
        using var start = new Barrier(2);
        var errors = new System.Collections.Concurrent.ConcurrentQueue<Exception>();

        void Write(ArtifactCatalogStore store, string prefix)
        {
            try
            {
                start.SignalAndWait();
                for (var i = 0; i < perThread; i++)
                {
                    var key = $"{prefix}{i}";
                    var added = store.Commit(Batch("A",
                        [Ref($"toolu_{key}", key, ArtifactChange.Created, i, url: "https://claude.ai/artifact/" + key, title: key)],
                        files: [($"claude:{key}.jsonl", new CatalogFileState(i, i, i, [1]))]));
                    if (added != 1) throw new InvalidOperationException($"Commit {key} lieferte {added}.");
                }
            }
            catch (Exception e)
            {
                errors.Enqueue(e);
            }
        }

        var t1 = new Thread(() => Write(one, "a"));
        var t2 = new Thread(() => Write(two, "b"));
        t1.Start();
        t2.Start();
        Assert.True(t1.Join(TimeSpan.FromSeconds(60)));
        Assert.True(t2.Join(TimeSpan.FromSeconds(60)));

        Assert.Empty(errors);
        Assert.Equal(2 * perThread, one.Project("A").Count);
        Assert.Equal(2 * perThread, two.Project("A").Count);
        Assert.NotNull(one.FileState("claude:b3.jsonl"));
        Assert.NotNull(two.FileState("claude:a7.jsonl"));
    }

    [Fact]
    public void Gesperrte_Datei_wartet_hoechstens_kurz()
    {
        using var tmp = new TempDir();
        var path = ArtifactCatalogPaths.ForTesting(tmp.Combine("artifacts"));
        using var store = ArtifactCatalogStore.Open(path, out _);
        using var other = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        other.Open();
        using (var hold = other.CreateCommand())
        {
            hold.CommandText = "BEGIN IMMEDIATE;";   // ein anderes Cockpit schreibt gerade
            hold.ExecuteNonQuery();
        }

        var watch = Stopwatch.StartNew();
        var e = Assert.Throws<SqliteException>(() => store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, alias: Link)])));
        watch.Stop();
        Assert.Equal(5, e.SqliteErrorCode);   // SQLITE_BUSY
        Assert.InRange(watch.Elapsed.TotalSeconds, 1.5, 10);   // busy_timeout 2000 ms, nicht 30 s (Standard von Microsoft.Data.Sqlite)

        // Lesen blockiert nicht (WAL)
        Assert.Empty(store.Project("A"));

        using (var release = other.CreateCommand())
        {
            release.CommandText = "ROLLBACK;";
            release.ExecuteNonQuery();
        }
        // der Schreiber kommt danach nach; vom gescheiterten Versuch blieb nichts halb stehen
        Assert.Equal(1, store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 0, alias: Link)])));
        Assert.Single(store.Project("A"));
    }

    [Fact]
    public void Eintrag_als_JSON_in_camelCase()
    {
        var e = new CatalogArtifact(ArtId, Link, "Bericht", ArtifactKind.Page, null, 2, false, ArtifactChange.Linked, At(1), At(0),
            "s1", "Gespräch", At(-1), [Link]);
        var json = JsonSerializer.Serialize(e, ClaudeCockpit.Core.Text.Json.Web);   // Optionen der Bridge
        Assert.Contains("\"aliases\":[\"" + Link + "\"]", json);
        Assert.Contains("\"key\":\"art_01\"", json);
        Assert.Contains("\"kind\":\"page\"", json);
        Assert.Contains("\"lastChange\":\"linked\"", json);
        Assert.Contains("\"lastAt\":", json);
        Assert.Contains("\"firstAt\":", json);
        Assert.Contains("\"sessionTitle\":", json);
        Assert.Contains("\"sessionStarted\":", json);
        Assert.Contains("\"typeTitle\":null", json);
        Assert.Contains("\"deleted\":false", json);
    }

    [Fact]   // Schlüssel ändern sich beim Zusammenlegen; die Seite und das Nachschlagen brauchen alle Aliase
    public void Project_liefert_Aliase()
    {
        const string CodeLink = "https://claude.ai/code/artifact/0c6f2f4e-8a4b-4c1e-9d55-3c2b1a0f9e7d";
        const string Other = "https://claude.ai/artifact/ZyXwVuTsRqPoNmLkJiHgFe";
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // Erst nur der Link (verlinkt), dann der publish mit artifact_id: ein Eintrag unter der artifact_id.
        store.Commit(Batch("A", [Ref("linked:1", Link, ArtifactChange.Linked, 0)]));
        store.Commit(Batch("A", [Ref("t1", ArtId, ArtifactChange.Created, 1, title: "Bericht", alias: Link)]));
        // Eine zweite Linkform aus einem anderen Projekt gilt für das Artefakt (Aliase gehören zum Artefakt, nicht zum Projekt).
        store.Commit(Batch("B", [Ref("t2", ArtId, ArtifactChange.Read, 2, url: CodeLink)]));
        store.Commit(Batch("A", [Ref("t3", Other, ArtifactChange.Created, 3, url: Other, title: "Anderes")]));

        var entries = store.Project("A");
        Assert.Equal(2, entries.Count);
        var report = Assert.Single(entries, x => x.Key == ArtId);
        Assert.Equal([Link, CodeLink], report.Aliases);   // ohne den Schlüssel selbst, ordinal sortiert
        var other = Assert.Single(entries, x => x.Key == Other);
        Assert.Empty(other.Aliases);   // der Link ist hier der Schlüssel
        // Jeder Alias führt im Verzeichnis zum selben Eintrag wie der Schlüssel.
        foreach (var alias in report.Aliases)
            Assert.Equal(ArtId, store.Lookup(alias)?.Key);
        Assert.Empty(store.Project("C"));
    }

    // frühere Sitzungen je Projekt oder aller Projekte, jede mit ihrem Projektordner,
    // nach last absteigend (ohne last zuletzt, bei gleicher Zeit die zuletzt aufgenommene zuerst), höchstens max.
    [Fact]
    public void Store_Sessions()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("F--proj-a", sessions:
        [
            Facts("s1", custom: "Eigener Titel", ai: "KI-Titel", prompt: "Erste Eingabe", first: 0, last: 10, cwd: @"F:\proj-a"),
            Facts("s2", ai: "KI-Titel", first: 20, last: 30),
            Facts("s3", prompt: "Nur die Eingabe\nzweite Zeile", first: 5, last: null),
        ]));
        store.Commit(Batch("F--proj-b", sessions: [Facts("s4", first: 15, last: 20, cwd: @"F:\proj-b"), Facts("s5", last: 10, cwd: null)]));

        IReadOnlyList<ArtifactCatalogSession> a = store.Sessions("F--proj-a", 10);
        Assert.Equal(["s2", "s1", "s3"], a.Select(s => s.Facts.SessionId));
        Assert.All(a, s => Assert.Equal("F--proj-a", s.ProjectDir));
        Assert.Equal(new ArtifactSessionFacts("s1", @"F:\proj-a", "Eigener Titel", "KI-Titel", "Erste Eingabe", At(0), At(10)), a[1].Facts);
        // Titel des Gesprächs wie in Project: custom_title, sonst ai_title, sonst die erste Zeile der ersten Eingabe.
        Assert.Equal(["KI-Titel", "Eigener Titel", "Nur die Eingabe"], a.Select(s => s.Title));
        Assert.Null(a[2].Facts.Last);

        // Groß/Klein egal (COLLATE NOCASE); null = alle Projekte, jede Zeile mit ihrem Projektordner.
        Assert.Equal(["s2", "s1", "s3"], store.Sessions("f--PROJ-A", 10).Select(s => s.Facts.SessionId));
        var all = store.Sessions(null, 10);
        Assert.Equal(["s2", "s4", "s5", "s1", "s3"], all.Select(s => s.Facts.SessionId));   // s5 nach s1 aufgenommen
        Assert.Equal(["F--proj-a", "F--proj-b", "F--proj-b", "F--proj-a", "F--proj-a"], all.Select(s => s.ProjectDir));
        Assert.Null(all[2].Facts.Cwd);
        Assert.Null(all[2].Title);

        // max, unbekanntes und leeres Projekt.
        Assert.Equal(["s2", "s4"], store.Sessions(null, 2).Select(s => s.Facts.SessionId));
        Assert.Equal(["s2"], store.Sessions("F--proj-a", 1).Select(s => s.Facts.SessionId));
        Assert.Empty(store.Sessions("F--proj-c", 10));
        Assert.Empty(store.Sessions(" ", 10));
        Assert.Empty(store.Sessions(null, 0));
        Assert.Empty(store.Sessions("F--proj-a", -1));

        store.Dispose();
        Assert.Throws<ObjectDisposedException>(() => store.Sessions(null, 10));
    }

    [Fact]
    public void Leeres_Projekt_im_Stapel_wirft()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        Assert.Throws<ArgumentException>(() => store.Commit(Batch(" ")));
        Assert.Throws<ArgumentNullException>(() => store.Commit(null!));
    }


    private static ArtifactRef Mention(string id, double minutes, string? title = null, string key = Link, string? url = null,
        string? alias = null, string? session = "s1") =>
        Ref(id, key, ArtifactChange.Mentioned, minutes, title: title, url: url, alias: alias, session: session);

    [Fact]
    public void Genannt_fuellt_nur_fehlenden_Titel()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("tp", Link, ArtifactChange.Created, 1, title: "Echt")]));
        Assert.Equal(1, store.Commit(Batch("A", [Mention("mentioned:1", 12, "Linktext")])));   // mehr als 10 Minuten später
        var e = Assert.Single(store.Project("A"));
        Assert.Equal("Echt", e.Title);
        Assert.Equal(ArtifactChange.Mentioned, e.LastChange);
        Assert.Equal(At(12), e.LastAt);
        Assert.Equal("Echt", store.Lookup(Link)?.Title);
    }

    [Fact]
    public void Werkzeugtitel_ersetzt_Nennungstitel_auch_aelter()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // die jüngere Sitzung zuerst (Reihenfolge des Scanners): Nennung mit Linktext bei t = 2
        store.Commit(Batch("A", [Mention("mentioned:1", 2, "Linktext")]));
        Assert.Equal("Linktext", Assert.Single(store.Project("A")).Title);   // ohne anderen Bezug gilt der Linktext
        // danach das ältere gelesen mit echtem Titel (t = 1): ersetzt ihn
        store.Commit(Batch("A", [Ref("tr", Link, ArtifactChange.Read, 1, title: "Echt")]));
        var e = Assert.Single(store.Project("A"));
        Assert.Equal("Echt", e.Title);
        Assert.Equal(ArtifactChange.Mentioned, e.LastChange);              // der jüngste Bezug bleibt
        // eine noch jüngere Nennung ersetzt den echten Titel nicht
        store.Commit(Batch("A", [Mention("mentioned:2", 9, "Anderer Linktext")]));
        Assert.Equal("Echt", Assert.Single(store.Project("A")).Title);
    }

    [Fact]
    public void Juengerer_Linktext_ersetzt_frueheren_schwachen_Titel()
    {
        // einen früheren schwachen Titel darf ein jüngerer Linktext ersetzen – nach der Zeit, nicht nach
        // der Reihenfolge des Lesens
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Mention("mentioned:5", 5, "Mitte")]));
        store.Commit(Batch("A", [Mention("mentioned:1", 1, "Älter")]));
        Assert.Equal("Mitte", Assert.Single(store.Project("A")).Title);
        store.Commit(Batch("A", [Mention("mentioned:9", 9, "Neu")]));
        Assert.Equal("Neu", Assert.Single(store.Project("A")).Title);
        // ein Bezug ohne Zeitstempel (t = 0) mit Werkzeugtitel ersetzt jeden schwachen
        store.Commit(Batch("A", [new ArtifactRef(new ArtifactCall("tr", Link, Link, "Echt", null, null, null, ArtifactChange.Read, null),
            DateTimeOffset.MinValue, "s1", null, null)]));
        Assert.Equal("Echt", Assert.Single(store.Project("A")).Title);
        store.Commit(Batch("A", [Mention("mentioned:20", 20, "Jünger")]));
        Assert.Equal("Echt", Assert.Single(store.Project("A")).Title);
    }

    [Fact]
    public void Bekannte_Nennung_ersetzt_keinen_Titel()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Mention("mentioned:m", 5)]));
        store.Commit(Batch("A", [Ref("tp", Link, ArtifactChange.Created, -20, title: "Echt")]));   // 25 Minuten vorher
        // dieselbe Nennung beim Neulesen, jetzt mit Linktext (etwa nach dem Hochstufen): zählt nicht, ersetzt den echten Titel nicht
        Assert.Equal(0, store.Commit(Batch("A", [Mention("mentioned:m", 5, "Linktext")])));
        Assert.Equal("Echt", Assert.Single(store.Project("A")).Title);
        Assert.Equal(2, Assert.Single(store.Overview().Entries).RefCount);

        // ohne echten Titel trägt sie den Linktext nach (schwach): ein späterer Werkzeugtitel ersetzt ihn, auch ein älterer
        store.Commit(Batch("B", [Mention("mentioned:n", 5, key: "https://claude.ai/artifact/Zwei", url: "https://claude.ai/artifact/Zwei")]));
        Assert.Equal(0, store.Commit(Batch("B", [Mention("mentioned:n", 5, "Linktext", key: "https://claude.ai/artifact/Zwei",
            url: "https://claude.ai/artifact/Zwei")])));
        Assert.Equal("Linktext", Assert.Single(store.Project("B")).Title);
        store.Commit(Batch("B", [Ref("tz", "https://claude.ai/artifact/Zwei", ArtifactChange.Read, 1, title: "Zwei echt",
            url: "https://claude.ai/artifact/Zwei")]));
        Assert.Equal("Zwei echt", Assert.Single(store.Project("B")).Title);
    }

    [Fact]
    public void Genannt_laesst_geloescht_stehen()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [
            Ref("tp", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link, kind: ArtifactKind.Page, typeUrl: TypeUrl, version: 2),
            Ref("td", ArtId, ArtifactChange.Deleted, 1, alias: Link),
        ]));
        Assert.Equal(1, store.Commit(Batch("A", [Mention("mentioned:1", 12, "Linktext")])));  // über den Link (Alias), nach 11 Minuten

        var e = Assert.Single(store.Project("A"));
        Assert.True(e.Deleted);
        Assert.Equal(ArtId, e.Key);
        Assert.Equal(("Bericht", ArtifactKind.Page, 2), (e.Title, e.Kind, e.Version));      // Art, Version, Typ unberührt
        Assert.Equal(ArtifactChange.Mentioned, e.LastChange);
        Assert.True(store.Lookup(Link)!.Deleted);
        var o = Assert.Single(store.Overview().Entries);
        Assert.True(o.Deleted);
        Assert.Equal(ArtifactChange.Mentioned, o.Refs[0].Change);
        Assert.Equal(At(12), o.Refs[0].At);
        Assert.Equal("mentioned", Scalar(store.DatabasePath, "SELECT change FROM refs WHERE id = 'mentioned:1';"));
    }

    [Fact]
    public void Zusammenlegen_mit_schwachen_Titeln()
    {
        // Überlebender (UUID) mit schwachem Titel, Verlierer (Link) mit echtem: der echte gewinnt, auch wenn er älter ist
        using (var tmp = new TempDir())
        {
            using var store = Open(tmp);
            store.Commit(Batch("A", [Mention("mentioned:u", 30, "Linktext", key: Uuid, url: UuidLink, alias: UuidLink)]));
            store.Commit(Batch("A", [Ref("tr", Link, ArtifactChange.Read, 20, title: "Echt", url: Link)]));
            Assert.Equal(2, store.Project("A").Count);
            store.Commit(Batch("A", [Ref("tp", Uuid, ArtifactChange.Created, 0, url: Link, alias: Link)]));   // verbindet beide
            var e = Assert.Single(store.Project("A"));
            Assert.Equal((Uuid, "Echt"), (e.Key, e.Title));
        }
        // beide schwach: der jüngere Linktext gewinnt, in beiden Rollen
        foreach (var (uuidAt, linkAt, expected) in new[] { (30.0, 20.0, "Uuid-Text"), (20.0, 30.0, "Link-Text") })
        {
            using var tmp = new TempDir();
            using var store = Open(tmp);
            store.Commit(Batch("A", [Mention("mentioned:u", uuidAt, "Uuid-Text", key: Uuid, url: UuidLink, alias: UuidLink)]));
            store.Commit(Batch("A", [Mention("mentioned:l", linkAt, "Link-Text")]));
            store.Commit(Batch("A", [Ref("tp", Uuid, ArtifactChange.Created, 0, url: Link, alias: Link)]));
            var e = Assert.Single(store.Project("A"));
            Assert.Equal((Uuid, expected), (e.Key, e.Title));
        }
    }


    [Fact]
    public void Nennung_kurz_nach_Werkzeugbezug_aendert_den_letzten_Bezug_nicht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("tp", ArtId, ArtifactChange.Created, 0, alias: Link)]));
        Assert.Equal(1, store.Commit(Batch("A", [Mention("mentioned:1", 1, "Linktext")])));    // gespeichert wird sie trotzdem
        var e = Assert.Single(store.Project("A"));
        Assert.Equal((ArtifactChange.Created, At(0), "Linktext"), (e.LastChange, e.LastAt, e.Title));   // fehlender Titel, schwach
        var o = Assert.Single(store.Overview().Entries);
        Assert.Equal((1, At(0), At(0)), (o.RefCount, o.LastAt, o.FirstAt));
        Assert.Equal([ArtifactChange.Created], o.Refs.Select(r => r.Change));

        store.Commit(Batch("A", [Mention("mentioned:2", 10)]));                                // genau 10 Minuten: ebenso
        Assert.Equal(ArtifactChange.Created, Assert.Single(store.Project("A")).LastChange);
        store.Commit(Batch("A", [Mention("mentioned:3", 11)]));                                // nach 11 Minuten: genannt
        e = Assert.Single(store.Project("A"));
        Assert.Equal((ArtifactChange.Mentioned, At(11), At(0)), (e.LastChange, e.LastAt, e.FirstAt));
        o = Assert.Single(store.Overview().Entries);
        Assert.Equal([ArtifactChange.Mentioned, ArtifactChange.Created], o.Refs.Select(r => r.Change));
        Assert.Equal(2, o.RefCount);
        Assert.Equal(3L, Scalar(store.DatabasePath, "SELECT count(*) FROM refs WHERE change = 'mentioned';"));
    }

    [Fact]
    public void Nennung_kurz_nach_geloescht_bleibt_geloescht_auch_in_anderer_Reihenfolge()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        // die jüngere Sitzung zuerst (Reihenfolge des Scanners): erst die Nennung, danach erstellt und gelöscht
        store.Commit(Batch("A", [Mention("mentioned:1", 21, "Linktext")]));
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(store.Project("A")).LastChange);
        store.Commit(Batch("A", [
            Ref("tp", ArtId, ArtifactChange.Created, 0, title: "Bericht", alias: Link),
            Ref("td", ArtId, ArtifactChange.Deleted, 20, alias: Link),
        ]));
        var e = Assert.Single(store.Project("A"));
        Assert.Equal((ArtId, ArtifactChange.Deleted, At(20), true, "Bericht"), (e.Key, e.LastChange, e.LastAt, e.Deleted, e.Title));
        var o = Assert.Single(store.Overview().Entries);
        Assert.Equal([ArtifactChange.Deleted, ArtifactChange.Created], o.Refs.Select(r => r.Change));
        Assert.Equal(2, o.RefCount);

        store.Commit(Batch("A", [Mention("mentioned:2", 31)]));                                // 11 Minuten nach dem Löschen
        e = Assert.Single(store.Project("A"));
        Assert.Equal((ArtifactChange.Mentioned, true), (e.LastChange, e.Deleted));
    }

    [Fact]
    public void Nennung_kurz_nach_Werkzeugbezug_nur_im_selben_Projekt_und_nur_nach_neu_geaendert_geloescht()
    {
        using var tmp = new TempDir();
        using var store = Open(tmp);
        store.Commit(Batch("A", [Ref("tp", ArtId, ArtifactChange.Updated, 0, alias: Link)]));
        store.Commit(Batch("B", [Mention("mentioned:b", 1)]));                                 // anderes Projekt: dort genannt
        Assert.Equal(ArtifactChange.Updated, Assert.Single(store.Project("A")).LastChange);
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(store.Project("B")).LastChange);
        Assert.Equal([ArtifactChange.Mentioned, ArtifactChange.Updated], Assert.Single(store.Overview().Entries).Refs.Select(r => r.Change));

        // gelesen, geöffnet und verlinkt schützen nicht: ohne Werkzeugbezug im Fenster ist die Nennung der letzte Bezug
        store.Commit(Batch("C", [Ref("tr", ArtId, ArtifactChange.Read, 30, alias: Link), Mention("mentioned:c", 31)]));
        Assert.Equal(ArtifactChange.Mentioned, Assert.Single(store.Project("C")).LastChange);
        // liegt ein Lesen zwischen dem Werkzeugbezug und der Nennung, bleibt das Lesen der letzte Bezug
        store.Commit(Batch("D", [Ref("td1", ArtId, ArtifactChange.Updated, 40, alias: Link), Ref("td2", ArtId, ArtifactChange.Read, 41, alias: Link),
            Mention("mentioned:d", 42)]));
        var d = Assert.Single(store.Project("D"));
        Assert.Equal((ArtifactChange.Read, At(41)), (d.LastChange, d.LastAt));
    }
}
