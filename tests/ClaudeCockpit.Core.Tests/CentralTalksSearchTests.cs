// CentralTalksSearchTests.cs – Suche in Gesprächen je Sitzung für die Zentrale
// Stand: 2026-11-24
using System.Text.Json;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralTalksSearchTests
{
    private const string S1 = ArchiveTree.Session;
    private const string S2 = "5e1d0c2b-aaaa-4bbb-8ccc-000000000002";

    private static ArchiveSearchRequest Find(string query, string? cursor = null, DateOnly? from = null, DateOnly? to = null) =>
        new(query, null, from, to, cursor);

    private static string Stamp(int minute, int day = 1) => $"2026-11-{day:00}T12:{minute:00}:00Z";

    /// <summary>Hauptprotokoll einer weiteren Sitzung im selben Projektordner.</summary>
    private static void WriteMain(IndexBed bed, string id, params string[] lines) =>
        bed.Tree.WriteBeside(id + ".jsonl", string.Join("\n", lines) + "\n");

    /// <summary>Agent einer weiteren Sitzung.</summary>
    private static void SubAgent(IndexBed bed, string session, string agent, params string[] lines) =>
        bed.Tree.WriteBeside($@"{session}\subagents\agent-{agent}.jsonl", string.Join("\n", lines) + "\n");

    [Fact]
    public void Search_fasst_Agenten_je_Sitzung_zusammen_juengste_zuerst()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Fischwort im Hauptprotokoll", Stamp(0)));
        bed.Tree.Agent("a1", null, User("Fischwort beim Agenten", Stamp(1)));
        WriteMain(bed, S2, User("Fischwort in der zweiten Sitzung", Stamp(0, 5)));
        bed.UpdateAll();

        var page = CentralTalks.Search([bed.Index], Find("Fischwort"), CancellationToken.None);

        Assert.Null(page.Error);
        Assert.Equal(2, page.Total);
        Assert.Equal([S2, S1], page.Hits.Select(h => h.SessionId));
        var first = page.Hits[1];
        Assert.Equal(2, first.Events);
        Assert.Equal(1, first.AgentEvents);
        Assert.Single(first.AgentNames);
        Assert.NotNull(first.Newest);
        Assert.True(page.Hits[0].Newest > first.Newest);
        Assert.Equal(0, page.Hits[0].AgentEvents);
        Assert.Empty(page.Hits[0].AgentNames);
    }

    [Fact]
    public void Search_Hauptsitzung_und_Agentennamen()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Zielwort beim Lead", Stamp(0)), ArchiveTree.Line(new { type = "ai-title", aiTitle = "Mein Gespräch", sessionId = S1 }));
        bed.Tree.Agent("a1", """{"agentType":"pruefer","description":"Lader prüfen"}""", User("Zielwort beim Agenten", Stamp(2)));
        bed.UpdateAll();

        var hit = Assert.Single(CentralTalks.Search([bed.Index], Find("Zielwort"), CancellationToken.None).Hits);

        Assert.Equal("Mein Gespräch", hit.Title);
        Assert.Equal(@"C:\Projekte\Demo", hit.Cwd);
        Assert.Equal(2, hit.Spots.Count);
        var agent = hit.Spots[0];   // jüngster Agent zuerst
        Assert.False(agent.Main);
        Assert.False(string.IsNullOrEmpty(agent.Name));
        Assert.Equal(hit.AgentNames[0], agent.Name);
        Assert.Contains("zielwort", agent.Text, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(agent.At);
        var lead = hit.Spots[1];
        Assert.True(lead.Main);
        Assert.Null(lead.Name);
        Assert.Contains("zielwort", lead.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Fundstelle_traegt_den_Schluessel_ihres_Agenten()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Schluesselwort beim Lead", Stamp(0)));
        bed.Tree.Agent("a1", null, User("Schluesselwort beim Agenten", Stamp(2)));
        bed.UpdateAll();

        var hit = Assert.Single(CentralTalks.Search([bed.Index], Find("Schluesselwort"), CancellationToken.None).Hits);

        Assert.Equal($"{S1}/a1", hit.Spots[0].AgentKey);
        // Derselbe Schlüssel öffnet den Agenten im Archivfenster (archive-agent).
        Assert.NotNull(bed.Index.OpenAgent(hit.Spots[0].AgentKey!, null));
    }

    [Fact]
    public void Fundstelle_des_Hauptagenten_mit_MainId()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Hauptschluesselwort", Stamp(0)));
        bed.UpdateAll();

        var spot = Assert.Single(Assert.Single(CentralTalks.Search([bed.Index], Find("Hauptschluesselwort"), CancellationToken.None).Hits).Spots);

        Assert.True(spot.Main);
        Assert.Equal($"{S1}/{ArchiveCatalog.MainId}", spot.AgentKey);
    }

    [Fact]
    public void Gepackte_Fundstelle_mit_Stempel()
    {
        using var bed = new IndexBed();
        var path = Path.Combine(bed.Tree.Root, bed.Tree.MainRel);
        bed.Tree.Main(User("Stempelwort alt", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var version = $@"{ArchiveTree.Project}\{S1}{ArchiveSync.VersionMarker}20261101-100000.jsonl";
        File.Move(path, Path.Combine(bed.Tree.Root, version));
        bed.Index.Update([version], CancellationToken.None);

        var spot = Assert.Single(Assert.Single(CentralTalks.Search([bed.Index], Find("Stempelwort"), CancellationToken.None).Hits).Spots);

        Assert.Equal($"{S1}/main#20261101-100000", spot.AgentKey);
        Assert.NotNull(bed.Index.OpenAgent(spot.AgentKey!, null));   // der Schlüssel der Version öffnet den Agenten
    }

    [Fact]
    public void CentralTalks_Nachricht_schickt_key()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Nachrichtwort beim Lead", Stamp(0)));
        bed.Tree.Agent("a1", null, User("Nachrichtwort beim Agenten", Stamp(1)));
        bed.UpdateAll();
        var request = Find("Nachrichtwort");
        var page = CentralTalks.Search([bed.Index], request, CancellationToken.None);

        using var doc = JsonDocument.Parse(HostMessages.CentralTalks(request, page));
        var spots = doc.RootElement.GetProperty("hits")[0].GetProperty("spots").EnumerateArray().ToList();

        Assert.Equal($"{S1}/a1", spots[0].GetProperty("key").GetString());
        Assert.Equal($"{S1}/main", spots[1].GetProperty("key").GetString());
    }

    [Fact]
    public void Search_zwei_Orte_eine_Sitzung_einmal_Titel_aus_der_juengsten_Kopie()
    {
        using var old = new IndexBed();
        old.Tree.Main(User("Doppelwort alt", Stamp(0)), ArchiveTree.Line(new { type = "ai-title", aiTitle = "Alter Titel", sessionId = S1 }));
        old.UpdateAll();
        using var fresh = new IndexBed(new ArchiveTree());
        fresh.Tree.Main(User("Doppelwort alt", Stamp(0)), ArchiveTree.Line(new { type = "ai-title", aiTitle = "Neuer Titel", sessionId = S1 }),
            ArchiveTree.Text("Doppelwort kam später dazu", Stamp(0, 2)));
        fresh.UpdateAll();

        var page = CentralTalks.Search([old.Index, fresh.Index], Find("Doppelwort"), CancellationToken.None);
        var hit = Assert.Single(page.Hits);
        Assert.Equal(1, page.Total);
        Assert.Equal("Neuer Titel", hit.Title);

        // Die Reihenfolge der Orte ändert nichts.
        var swapped = Assert.Single(CentralTalks.Search([fresh.Index, old.Index], Find("Doppelwort"), CancellationToken.None).Hits);
        Assert.Equal("Neuer Titel", swapped.Title);
    }

    [Fact]
    public void Search_Seite_und_Next_ueber_den_Offset()
    {
        using var bed = new IndexBed();
        for (var i = 0; i < 25; i++)
            WriteMain(bed, $"5e1d0c2b-aaaa-4bbb-8ccc-0000000001{i:00}", User("Seitenwort " + i, Stamp(i)));
        bed.UpdateAll();

        var one = CentralTalks.Search([bed.Index], Find("Seitenwort"), CancellationToken.None);
        Assert.Equal(25, one.Total);
        Assert.Equal(CentralTalks.PageSize, one.Hits.Count);
        Assert.Equal(20, one.Next);
        Assert.Equal("5e1d0c2b-aaaa-4bbb-8ccc-000000000124", one.Hits[0].SessionId);   // jüngste zuerst

        var two = CentralTalks.Search([bed.Index], Find("Seitenwort", cursor: "20"), CancellationToken.None);
        Assert.Equal(25, two.Total);
        Assert.Equal(5, two.Hits.Count);
        Assert.Null(two.Next);
        Assert.Equal("5e1d0c2b-aaaa-4bbb-8ccc-000000000104", two.Hits[0].SessionId);
        Assert.Empty(one.Hits.Select(h => h.SessionId).Intersect(two.Hits.Select(h => h.SessionId)));

        // Ein unlesbarer Cursor gilt als erste Seite.
        Assert.Equal(20, CentralTalks.Search([bed.Index], Find("Seitenwort", cursor: "unsinn"), CancellationToken.None).Hits.Count);
    }

    [Fact]
    public void Search_hoechstens_5_Ausschnitte_nur_fuer_die_Seite()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Vielwort beim Lead", Stamp(0)));
        for (var i = 1; i <= 7; i++) bed.Tree.Agent("a" + i, $"{{\"agentType\":\"helfer\",\"description\":\"Helfer {i}\"}}", User("Vielwort beim Agenten " + i, Stamp(i)));
        bed.UpdateAll();

        var hit = Assert.Single(CentralTalks.Search([bed.Index], Find("Vielwort"), CancellationToken.None).Hits);

        Assert.Equal(8, hit.Events);
        Assert.Equal(7, hit.AgentEvents);
        Assert.Equal(CentralTalks.SpotsPerSession, hit.Spots.Count);
        Assert.All(hit.Spots, s => Assert.False(s.Main));
        Assert.Equal([7, 6, 5, 4, 3], hit.Spots.Select(s => int.Parse(s.Text[(s.Text.LastIndexOf(' ') + 1)..].TrimEnd('…'), System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(7, hit.AgentNames.Count);
    }

    [Fact]
    public void Search_Zeitraum_from_to()
    {
        using var bed = new IndexBed();
        WriteMain(bed, S1, User("Tageswort eins", Stamp(0, 1)));
        WriteMain(bed, S2, User("Tageswort zwei", Stamp(0, 2)));
        WriteMain(bed, "5e1d0c2b-aaaa-4bbb-8ccc-000000000003", User("Tageswort drei", Stamp(0, 3)));
        bed.UpdateAll();

        var all = CentralTalks.Search([bed.Index], Find("Tageswort"), CancellationToken.None);
        Assert.Equal(3, all.Total);

        var day2 = new DateOnly(2026, 11, 2);
        var one = Assert.Single(CentralTalks.Search([bed.Index], Find("Tageswort", from: day2, to: day2), CancellationToken.None).Hits);
        Assert.Equal(S2, one.SessionId);

        var late = CentralTalks.Search([bed.Index], Find("Tageswort", from: day2), CancellationToken.None);
        Assert.Equal(2, late.Total);
        var early = CentralTalks.Search([bed.Index], Find("Tageswort", to: day2), CancellationToken.None);
        Assert.Equal(2, early.Total);
    }

    [Fact]
    public void Search_kurzer_Begriff_tooShort_ohne_Index_zu_lesen()
    {
        var bed = new IndexBed();
        var index = bed.Index;
        bed.Dispose();   // ein Lesen würde ObjectDisposedException werfen (→ busy)

        var page = CentralTalks.Search([index], Find("ab"), CancellationToken.None);

        Assert.Equal("tooShort", page.Error);
        Assert.Empty(page.Hits);
        Assert.Equal(0, page.Total);
        Assert.Null(page.Next);
    }

    [Fact]
    public void Search_geschlossener_Index_busy()
    {
        var bed = new IndexBed();
        bed.Tree.Main(User("Fernwort im Protokoll", Stamp(0)));
        bed.UpdateAll();
        var index = bed.Index;
        bed.Dispose();

        var page = CentralTalks.Search([index], Find("Fernwort"), CancellationToken.None);

        Assert.Equal("busy", page.Error);
        Assert.Empty(page.Hits);
    }

    [Fact]
    public void Search_Abbruch_wirft()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Abbruchwort im Protokoll", Stamp(0)));
        bed.UpdateAll();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => CentralTalks.Search([bed.Index], Find("Abbruchwort"), cts.Token));
    }

    [Fact]
    public void CentralTalks_Nachricht_echo_und_Form()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Formwort beim Lead", Stamp(0)), ArchiveTree.Line(new { type = "ai-title", aiTitle = "Titel", sessionId = S1 }));
        bed.Tree.Agent("a1", null, User("Formwort beim Agenten", Stamp(1)));
        bed.UpdateAll();
        var request = new ArchiveSearchRequest("Formwort", null, new DateOnly(2026, 11, 1), null, "0");
        var page = CentralTalks.Search([bed.Index], request, CancellationToken.None);

        using var doc = JsonDocument.Parse(HostMessages.CentralTalks(request, page));
        var root = doc.RootElement;

        Assert.Equal("central-talks", root.GetProperty("type").GetString());
        Assert.Equal("Formwort", root.GetProperty("query").GetString());
        Assert.Equal("2026-11-01", root.GetProperty("from").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("to").ValueKind);
        Assert.Equal("0", root.GetProperty("cursor").GetString());
        Assert.Equal(1, root.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("next").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("error").ValueKind);
        Assert.False(root.GetProperty("partial").GetBoolean());   // Vermerk „teilweise“ nur nach einem übersprungenen Ort
        var hit = Assert.Single(root.GetProperty("hits").EnumerateArray());
        Assert.Equal(S1, hit.GetProperty("sessionId").GetString());
        Assert.Equal("Titel", hit.GetProperty("title").GetString());
        Assert.Equal(@"C:\Projekte\Demo", hit.GetProperty("cwd").GetString());
        Assert.Equal(JsonValueKind.String, hit.GetProperty("newest").ValueKind);
        Assert.Equal(2, hit.GetProperty("events").GetInt32());
        Assert.Equal(1, hit.GetProperty("agentEvents").GetInt32());
        Assert.Equal(1, hit.GetProperty("agentNames").GetArrayLength());
        var spots = hit.GetProperty("spots").EnumerateArray().ToList();
        Assert.Equal(2, spots.Count);
        Assert.False(spots[0].GetProperty("main").GetBoolean());
        Assert.Equal(JsonValueKind.String, spots[0].GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.String, spots[0].GetProperty("at").ValueKind);
        Assert.Contains("ormwort", spots[0].GetProperty("text").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(spots[1].GetProperty("main").GetBoolean());
        Assert.Equal(JsonValueKind.Null, spots[1].GetProperty("name").ValueKind);

        // Fehlerseite: leere Treffer, Fehlercode, Echo bleibt.
        using var failed = JsonDocument.Parse(HostMessages.CentralTalks(Find("ab"), new TalkPage([], 0, null, "tooShort")));
        Assert.Equal("tooShort", failed.RootElement.GetProperty("error").GetString());
        Assert.Equal(0, failed.RootElement.GetProperty("hits").GetArrayLength());
        Assert.Equal("ab", failed.RootElement.GetProperty("query").GetString());
    }

    [Fact]
    public void Search_uebergrosser_Cursor_gilt_als_erste_Seite_und_Next_nie_negativ()
    {
        using var bed = new IndexBed();
        for (var i = 0; i < 3; i++)
            WriteMain(bed, $"5e1d0c2b-aaaa-4bbb-8ccc-0000000002{i:00}", User("Randwort " + i, Stamp(i)));
        bed.UpdateAll();

        foreach (var cursor in new[] { "2147483647", "2147483630", "99999", "-5", "99999999999999999999" })
        {
            var page = CentralTalks.Search([bed.Index], Find("Randwort", cursor: cursor), CancellationToken.None);
            Assert.Null(page.Error);
            Assert.Equal(3, page.Hits.Count);
            Assert.Null(page.Next);
        }
    }

    [Fact]
    public void Search_AgentNames_hoechstens_20_mit_Gesamtzahl()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Namenwort beim Lead", Stamp(0)));
        for (var i = 1; i <= 25; i++)
            bed.Tree.Agent("n" + i, $"{{\"agentType\":\"helfer\",\"description\":\"Helfer {i}\"}}", User("Namenwort " + i, Stamp(i % 60)));
        bed.UpdateAll();

        var hit = Assert.Single(CentralTalks.Search([bed.Index], Find("Namenwort"), CancellationToken.None).Hits);

        Assert.Equal(CentralTalks.MaxAgentNames, hit.AgentNames.Count);
        Assert.Equal(25, hit.AgentCount);
        Assert.Equal(25, hit.AgentEvents);
        Assert.Equal(CentralTalks.SpotsPerSession, hit.Spots.Count);

        using var doc = JsonDocument.Parse(HostMessages.CentralTalks(Find("Namenwort"), new TalkPage([hit], 1, null, null)));
        var json = doc.RootElement.GetProperty("hits")[0];
        Assert.Equal(20, json.GetProperty("agentNames").GetArrayLength());
        Assert.Equal(25, json.GetProperty("agentCount").GetInt32());
    }

    [Theory]
    [InlineData("foo\" OR \"bar")]
    [InlineData("NEAR(abc def")]
    [InlineData("abc* AND def*")]
    [InlineData("\"\"\"")]
    [InlineData("col:abc -def")]
    public void Search_Sonderzeichen_der_FTS5_Syntax_ohne_Fehler(string query)
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Sonderwort foo bar NEAR(abc def) abc* col:abc", Stamp(0)));
        bed.UpdateAll();

        var page = CentralTalks.Search([bed.Index], Find(query), CancellationToken.None);

        Assert.True(page.Error is null or "tooShort", $"Fehler: {page.Error}");
    }

    [Fact]
    public void Search_Abbruch_zu_jedem_Zeitpunkt_nur_OperationCanceled_oder_fertige_Seite()
    {
        using var bed = new IndexBed();
        for (var i = 0; i < 25; i++)
        {
            var id = $"5e1d0c2b-aaaa-4bbb-8ccc-0000000003{i:00}";
            WriteMain(bed, id, User("Zeitwort " + i, Stamp(i)));
            SubAgent(bed, id, "a1", User("Zeitwort beim Agenten " + i, Stamp(i)));
        }
        bed.UpdateAll();

        var cancelled = 0;
        for (var i = 0; i < 60; i++)
        {
            using var cts = new CancellationTokenSource();
            cts.CancelAfter(TimeSpan.FromMilliseconds(i % 6));
            try
            {
                var page = CentralTalks.Search([bed.Index], Find("Zeitwort"), cts.Token);
                Assert.Null(page.Error);   // nie „failed“ durch einen unterbrochenen Lauf
                Assert.Equal(20, page.Hits.Count);
            }
            catch (OperationCanceledException)
            {
                cancelled++;
            }
        }
        // Wie oft der Abbruch mitten im Lauf traf, hängt vom Rechner ab; der Lauf danach muss in jedem Fall heil sein.
        Assert.Equal(25, CentralTalks.Search([bed.Index], Find("Zeitwort"), CancellationToken.None).Total);
        // Mindestens der Abbruch vor dem Start (CancelAfter 0) muss als Abbruch enden, nie als Fehler oder Seite.
        Assert.True(cancelled > 0, "kein einziger Lauf endete als Abbruch");
    }

    // ── Suche über die Ablageorte ───────────────────────────────────────

    [Fact]
    public void SearchPlaces_nur_lesend_mit_fremder_Sperre_und_die_Orte_sind_danach_frei()
    {
        using var tmp = new TempDir();
        var archive = tmp.Combine("archiv");
        CreateArchive(archive, S1, User("Ortwort im Archiv", Stamp(0)));
        var db = Path.Combine(archive, ArchiveStore.DatabaseFileName);
        var before = File.GetLastWriteTimeUtc(db);
        var empty = tmp.Combine("leerer-ort");

        TalkSearch result;
        using (var other = ArchiveLock.TryAcquire(archive))   // ein Cockpit hält die Sperre des Orts
        {
            Assert.NotNull(other);
            result = CentralTalks.SearchPlaces([empty, archive], [], Find("Ortwort"), CancellationToken.None);
        }

        Assert.Null(result.Page.Error);
        Assert.Equal(S1, Assert.Single(result.Page.Hits).SessionId);
        Assert.Equal(1, result.Readable);
        Assert.Equal(2, result.Places);
        Assert.Equal(before, File.GetLastWriteTimeUtc(db));   // nichts geschrieben
        Assert.False(Directory.Exists(empty));                 // ein Ort ohne Datenbank bekommt nichts angelegt
        using (new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }   // freigegeben
    }

    [Fact]
    public void SearchPlaces_kein_lesbarer_Ort_leere_Seite_ohne_Fehler()
    {
        using var tmp = new TempDir();

        var result = CentralTalks.SearchPlaces([tmp.Combine("a"), tmp.Combine("b")], [], Find("Ortwort"), CancellationToken.None);

        Assert.Null(result.Page.Error);   // die Seite zeigt nach central-archive den Hinweis, kein Fehler
        Assert.Empty(result.Page.Hits);
        Assert.Equal(0, result.Page.Total);
        Assert.Null(result.Page.Next);
        Assert.Equal(0, result.Readable);
        Assert.Equal(2, result.Places);

        var none = CentralTalks.SearchPlaces([], [], Find("Ortwort"), CancellationToken.None);
        Assert.Null(none.Page.Error);
        Assert.Equal((0, 0), (none.Readable, none.Places));
    }

    [Fact]
    public void SearchPlaces_kurzer_oder_leerer_Begriff_oeffnet_keinen_Ort()
    {
        using var tmp = new TempDir();
        var archive = tmp.Combine("archiv");
        CreateArchive(archive, S1, User("Kurzwort im Archiv", Stamp(0)));

        var shortOne = CentralTalks.SearchPlaces([archive], [], Find("ab"), CancellationToken.None);
        Assert.Equal(CentralTalks.TooShortError, shortOne.Page.Error);
        Assert.Equal((0, 1), (shortOne.Readable, shortOne.Places));

        var phrase = CentralTalks.SearchPlaces([archive], [], Find("Kurzwort \"ab\""), CancellationToken.None);
        Assert.Equal(CentralTalks.TooShortError, phrase.Page.Error);   // jeder Begriff ≥ 3 Zeichen, auch in Phrasen
        Assert.Equal(0, phrase.Readable);

        var blank = CentralTalks.SearchPlaces([archive], [], Find("   "), CancellationToken.None);
        Assert.Null(blank.Page.Error);
        Assert.Empty(blank.Page.Hits);
        Assert.Equal(0, blank.Readable);
    }

    [Fact]
    public void SearchPlaces_Ort_in_Claudes_Ordner_nie_zwei_Orte_eine_Sitzung_einmal()
    {
        using var tmp = new TempDir();
        var one = tmp.Combine("archiv-1");
        var two = tmp.Combine("archiv-2");
        var claude = tmp.Combine("profil", ".claude");
        var inside = Path.Combine(claude, "archiv");
        CreateArchive(one, S1, User("Zweiwort alt", Stamp(0)));
        CreateArchive(two, S1, User("Zweiwort alt", Stamp(0)), ArchiveTree.Text("Zweiwort neu", Stamp(5)));
        CreateArchive(inside, S2, User("Zweiwort in Claudes Ordner", Stamp(9)));

        var result = CentralTalks.SearchPlaces([one, two, inside], [claude], Find("Zweiwort"), CancellationToken.None);

        Assert.Equal(S1, Assert.Single(result.Page.Hits).SessionId);   // Claudes Ordner ist nie ein Ort
        Assert.Equal(1, result.Page.Total);
        Assert.Equal((2, 3), (result.Readable, result.Places));
    }

    [Fact]
    public void SearchPlaces_kaputter_Ort_wird_uebersprungen_die_gesunden_liefern()
    {
        using var tmp = new TempDir();
        var healthy = tmp.Combine("archiv-gesund");
        var broken = tmp.Combine("archiv-kaputt");
        CreateArchive(healthy, S1, User("Teilwort im gesunden Ort", Stamp(0)));
        CreateArchive(broken, S2, User("Teilwort im kaputten Ort", Stamp(5)), breakFts: true);

        var result = CentralTalks.SearchPlaces([broken, healthy], [], Find("Teilwort"), CancellationToken.None);

        Assert.Null(result.Page.Error);
        Assert.Equal(S1, Assert.Single(result.Page.Hits).SessionId);
        Assert.True(result.Page.Partial);
        Assert.Equal((1, 2), (result.Readable, result.Places));   // der kaputte Ort lieferte nicht
        foreach (var folder in new[] { healthy, broken })
            using (new FileStream(Path.Combine(folder, ArchiveStore.DatabaseFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }

        var alone = CentralTalks.SearchPlaces([broken], [], Find("Teilwort"), CancellationToken.None);
        Assert.Equal(CentralTalks.FailedError, alone.Page.Error);
        Assert.Equal((0, 1), (alone.Readable, alone.Places));
    }

    [Fact]
    public void SearchPlaces_lesbar_zaehlt_Orte_mit_gelungener_Suche_auch_bei_gescheiterten_Titeln()
    {
        using var tmp = new TempDir();
        var a = tmp.Combine("archiv-a");
        var b = tmp.Combine("archiv-b");
        CreateArchive(a, S1, User("Lesbarwort im Ort a", Stamp(0)), breakSessions: true);   // Suche geht, nur der Titel scheitert
        CreateArchive(b, S2, User("Lesbarwort im Ort b", Stamp(5)), breakSessions: true);

        var result = CentralTalks.SearchPlaces([a, b], [], Find("Lesbarwort"), CancellationToken.None);

        Assert.Null(result.Page.Error);
        Assert.Equal(2, result.Page.Hits.Count);
        Assert.True(result.Page.Partial);
        Assert.Equal((2, 2), (result.Readable, result.Places));   // beide Suchen gelangen
    }

    // Die Ordnerliste löst den Abbruch selbst aus (kein Zeitgeber, last-unabhängig): beim Abruf des Elements Nr. „cancelAt“
    // (0 = vor dem ersten Ort) bzw. nach dem letzten (cancelAt = Count: Orte offen, Abbruch erst in der Suche).
    private sealed class CancellingFolders(string[] items, int cancelAt, CancellationTokenSource cts) : IReadOnlyList<string>
    {
        public int Count => items.Length;
        public string this[int index] => items[index];
        public IEnumerator<string> GetEnumerator()
        {
            for (var i = 0; i < items.Length; i++)
            {
                if (i == cancelAt) cts.Cancel();
                yield return items[i];
            }
            if (cancelAt == items.Length) cts.Cancel();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void SearchPlaces_Abbruch_zu_jedem_Zeitpunkt_gibt_die_Orte_frei()   // deterministisch statt CancelAfter (wackelte unter Last)
    {
        using var tmp = new TempDir();
        var a = tmp.Combine("archiv-a");
        var b = tmp.Combine("archiv-b");
        CreateArchive(a, S1, User("Freiwort im Archiv a", Stamp(0)));
        CreateArchive(b, S2, User("Freiwort im Archiv b", Stamp(5)));
        var places = new[] { a, b };

        // 0 = vor dem ersten Ort, 1 = nach dem ersten geöffneten, 2 = beide offen, Abbruch erst in der Suche
        for (var cancelAt = 0; cancelAt <= places.Length; cancelAt++)
        {
            using var cts = new CancellationTokenSource();
            var folders = new CancellingFolders(places, cancelAt, cts);
            Assert.Throws<OperationCanceledException>(() => CentralTalks.SearchPlaces(folders, [], Find("Freiwort"), cts.Token));
            foreach (var folder in places)   // nach jedem Ausgang frei
                using (new FileStream(Path.Combine(folder, ArchiveStore.DatabaseFileName), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        }

        using var vorher = new CancellationTokenSource();   // schon vor dem Aufruf abgebrochen
        vorher.Cancel();
        Assert.Throws<OperationCanceledException>(() => CentralTalks.SearchPlaces(places, [], Find("Freiwort"), vorher.Token));

        var ok = CentralTalks.SearchPlaces(places, [], Find("Freiwort"), CancellationToken.None);   // ohne Abbruch weiter heil
        Assert.Null(ok.Page.Error);
        Assert.Equal(2, ok.Page.Hits.Count);
    }

    // ── Gemerkte Sitzungen ──────────────────────────────────────────────────────────────────

    private static string Guid12(int n) => $"5e1d0c2b-aaaa-4bbb-8ccc-{n:000000000000}";

    private static TalkHit HitOf(string id, string? cwd) => new(id, null, cwd, null, 1, 0, [], [], 0);

    private static TalkPage PageOf(params TalkHit[] hits) => new(hits, hits.Length, null, null);

    [Fact]
    public void CentralTalkSessions_hoechstens_MaxRemembered_die_zuletzt_gesehenen_bleiben()
    {
        var size = CentralTalks.PageSize;
        var all = CentralTalks.MaxRemembered + size;   // eine Seite mehr, als der Merker hält
        var sessions = new CentralTalkSessions();
        for (var p = 0; p * size < all; p++)
            sessions.Remember(PageOf(Enumerable.Range(p * size, size).Select(i => HitOf(Guid12(i), $@"C:\Projekte\P{i}")).ToArray()));

        Assert.Equal(CentralTalks.MaxRemembered, sessions.Count);
        Assert.Null(sessions.CwdOf(Guid12(0)));          // die zuerst gesehene Seite ist weg
        Assert.Null(sessions.CwdOf(Guid12(size - 1)));
        Assert.Equal($@"C:\Projekte\P{size}", sessions.CwdOf(Guid12(size)));
        Assert.Equal($@"C:\Projekte\P{all - 1}", sessions.CwdOf(Guid12(all - 1)));

        // Ein wieder gesehener Treffer gilt als neu (mit seinem Ordner) und bleibt, wenn weitere dazukommen.
        sessions.Remember(PageOf(HitOf(Guid12(size), @"C:\Projekte\Neu")));
        sessions.Remember(PageOf(Enumerable.Range(10_000, size).Select(i => HitOf(Guid12(i), @"C:\Projekte\X")).ToArray()));
        Assert.Equal(CentralTalks.MaxRemembered, sessions.Count);
        Assert.Equal(@"C:\Projekte\Neu", sessions.CwdOf(Guid12(size)));
        Assert.Null(sessions.CwdOf(Guid12(size + 1)));
        Assert.Null(sessions.CwdOf(Guid12(2 * size)));
        Assert.Equal($@"C:\Projekte\P{2 * size + 1}", sessions.CwdOf(Guid12(2 * size + 1)));
    }

    [Fact]
    public void Seiten_hoechstens_MaxPages_und_der_Merker_haelt_alle_zeigbaren()
    {
        Assert.Equal(20, CentralTalks.MaxPages);
        Assert.Equal(CentralTalks.MaxPages * CentralTalks.PageSize, CentralTalks.MaxRemembered);
        var last = (CentralTalks.MaxPages - 1) * CentralTalks.PageSize;   // Offset der letzten zeigbaren Seite (380)

        Assert.Equal(20, CentralTalks.NextOffset(0, 25));
        Assert.Null(CentralTalks.NextOffset(20, 25));
        Assert.Equal(last, CentralTalks.NextOffset(last - CentralTalks.PageSize, 10_000));
        Assert.Null(CentralTalks.NextOffset(last, 10_000));   // an der Grenze keine weitere Seite, auch bei mehr Sitzungen

        Assert.Equal(last, CentralTalks.PageOffset(last.ToString(System.Globalization.CultureInfo.InvariantCulture), 10_000));
        Assert.Equal(0, CentralTalks.PageOffset(CentralTalks.MaxRemembered.ToString(System.Globalization.CultureInfo.InvariantCulture), 10_000));
        Assert.Equal(0, CentralTalks.PageOffset("30", 25));   // über der Zahl der Sitzungen: erste Seite (wie bisher)
        Assert.Equal(25, CentralTalks.PageOffset("25", 25));
        Assert.Equal(0, CentralTalks.PageOffset(null, 5));
        Assert.Equal(0, CentralTalks.PageOffset("x", 5));
    }

    [Fact]
    public void Search_kaputter_Ort_wird_uebersprungen_teilweise()
    {
        using var good = new IndexBed();
        good.Tree.Main(User("Heilwort im Hauptprotokoll", Stamp(0)));
        good.UpdateAll();
        using var broken = new IndexBed(new ArchiveTree());
        WriteMain(broken, S2, User("Heilwort im kaputten Ort", Stamp(5)));
        broken.UpdateAll();
        broken.Scalar("DROP TABLE fts;");   // wie eine beschädigte Datenbank: öffnet, scheitert erst in der Abfrage (SQLITE_ERROR)

        foreach (var order in new[] { new[] { good.Index, broken.Index }, new[] { broken.Index, good.Index } })
        {
            var page = CentralTalks.Search(order, Find("Heilwort"), CancellationToken.None);
            Assert.Null(page.Error);
            var hit = Assert.Single(page.Hits);
            Assert.Equal(S1, hit.SessionId);
            Assert.NotEmpty(hit.Spots);
            Assert.Equal(1, page.Skipped);
            Assert.True(page.Partial);

            using var doc = JsonDocument.Parse(HostMessages.CentralTalks(Find("Heilwort"), page));
            Assert.True(doc.RootElement.GetProperty("partial").GetBoolean());
        }

        // Scheitern alle Orte, kommt der Fehler (ohne Vermerk).
        var alone = CentralTalks.Search([broken.Index], Find("Heilwort"), CancellationToken.None);
        Assert.Equal(CentralTalks.FailedError, alone.Error);
        Assert.Empty(alone.Hits);
        Assert.False(alone.Partial);
    }

    [Fact]
    public void Search_alle_Orte_scheitern_busy_wenn_einer_belegt_war()
    {
        using var good = new IndexBed();
        good.Tree.Main(User("Lagewort im Hauptprotokoll", Stamp(0)));
        good.UpdateAll();
        using var broken = new IndexBed(new ArchiveTree());
        broken.Tree.Main(User("Lagewort im kaputten Ort", Stamp(1)));
        broken.UpdateAll();
        broken.Scalar("DROP TABLE fts;");
        var closed = new IndexBed(new ArchiveTree());
        closed.Tree.Main(User("Lagewort im geschlossenen Ort", Stamp(2)));
        closed.UpdateAll();
        var gone = closed.Index;
        closed.Dispose();   // ObjectDisposedException → „busy“

        var both = CentralTalks.Search([broken.Index, gone], Find("Lagewort"), CancellationToken.None);
        Assert.Equal(CentralTalks.BusyError, both.Error);   // „Erneut versuchen“ kann helfen

        var partial = CentralTalks.Search([gone, good.Index], Find("Lagewort"), CancellationToken.None);
        Assert.Null(partial.Error);
        Assert.Single(partial.Hits);
        Assert.Equal(1, partial.Skipped);
    }

    [Fact]
    public void CentralTalkSessions_nur_GUID_und_gueltiger_Ordner()
    {
        var sessions = new CentralTalkSessions();
        sessions.Remember(PageOf(
            HitOf(Guid12(1), @"C:\Projekte\Gut"),
            HitOf("keine-guid", @"C:\Projekte\A"),
            HitOf(Guid12(2) + "\n", @"C:\Projekte\B"),
            HitOf("constructor", @"C:\Projekte\C"),
            HitOf(Guid12(3), null),
            HitOf(Guid12(4), ""),
            HitOf(Guid12(5), @"\\server\freigabe\projekt"),
            HitOf(Guid12(6), @"relativ\ordner"),
            HitOf(Guid12(7), @"C:\x\NUL\."),
            HitOf(Guid12(8), "C:/Projekte/Schräg")));

        Assert.Equal(@"C:\Projekte\Gut", sessions.CwdOf(Guid12(1)));
        Assert.Null(sessions.CwdOf("keine-guid"));
        Assert.Null(sessions.CwdOf("constructor"));
        Assert.Null(sessions.CwdOf(Guid12(2)));
        for (var i = 3; i <= 7; i++) Assert.Null(sessions.CwdOf(Guid12(i)));
        Assert.Equal(@"C:\Projekte\Schräg", sessions.CwdOf(Guid12(8)));   // der Ordner nach der Pfadregel (normalisiert)
        Assert.Equal(2, sessions.Count);

        // Ein späterer Treffer mit gesperrtem Ordner nimmt den gemerkten nicht weg.
        sessions.Remember(PageOf(HitOf(Guid12(1), @"\\server\anders")));
        Assert.Equal(@"C:\Projekte\Gut", sessions.CwdOf(Guid12(1)));
    }

    [Fact]
    public void CentralTalkSessions_CwdOf_unbekannt_null()
    {
        var sessions = new CentralTalkSessions();
        Assert.Null(sessions.CwdOf(Guid12(1)));
        Assert.Null(sessions.CwdOf(""));

        sessions.Remember(PageOf(HitOf(Guid12(1), @"C:\Projekte\A")));
        Assert.Null(sessions.CwdOf(Guid12(2)));
        Assert.Equal(@"C:\Projekte\A", sessions.CwdOf(Guid12(1).ToUpperInvariant()));   // Kennungen ohne Groß/Klein wie die Liste

        // Eine Fehlerseite ohne Treffer ändert nichts.
        sessions.Remember(new TalkPage([], 0, null, CentralTalks.BusyError));
        Assert.Equal(@"C:\Projekte\A", sessions.CwdOf(Guid12(1)));
        Assert.Equal(1, sessions.Count);
    }

    // ── Hilfen ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ablageort mit einer übernommenen und indizierten Sitzung (wie nach ArchiveSync und ArchiveIndex.Update); mit
    /// <paramref name="breakFts"/> fehlt danach die Volltexttabelle (der Ort öffnet nur lesend, scheitert erst in der Abfrage).</summary>
    private static void CreateArchive(string folder, string sessionId, string line, string? second = null, bool breakFts = false, bool breakSessions = false)
    {
        using var site = ArchiveSite.Open(folder, [], _ => null);
        Assert.Equal(ArchiveAccess.Write, site.Access);
        var rel = $@"C--Projekte-Demo\{sessionId}.jsonl";
        var path = Path.Combine(site.Store!.SessionsRoot, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, line + "\n" + (second is null ? "" : second + "\n"));
        site.Index!.Update([rel], CancellationToken.None);
        Assert.NotNull(site.Index.Session(sessionId));
        if (breakSessions) { using var drop = site.Store.Connection.CreateCommand(); drop.CommandText = "DROP TABLE sessions;"; drop.ExecuteNonQuery(); }
        if (!breakFts) return;
        using var cmd = site.Store.Connection.CreateCommand();
        cmd.CommandText = "DROP TABLE fts;";
        cmd.ExecuteNonQuery();
    }
}
