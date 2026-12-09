// ArchiveRequestsTests.cs – Antworten des Archivfensters (ArchiveRequests, HostMessages der Archivseite), Abbruch der Suche
//                           im Index, Pfadregeln der Ordner- und Zip-Wahl, Werte für config.json
// Stand: 2026-12-08
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveRequestsTests
{
    private const string S = ArchiveTree.Session;
    private static readonly string MainKey = $"{S}/main";

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static ArchiveSearchRequest Find(string query, string? cursor = null, bool standard = false, string? project = null) =>
        new(query, project, null, null, cursor, standard);

    [Fact]
    public void Suche_liefert_results_mit_Fehler_bei_kurzem_Begriff()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var tooShort = Json(requests.Search(Find("ab")));
        Assert.Equal("archive-results", tooShort.GetProperty("type").GetString());
        Assert.Equal("ab", tooShort.GetProperty("query").GetString());
        Assert.Equal(ArchiveQuery.TooShort, tooShort.GetProperty("error").GetString());
        Assert.Equal(0, tooShort.GetProperty("hits").GetArrayLength());

        var found = Json(requests.Search(Find("Placement")));
        Assert.Equal(JsonValueKind.Null, found.GetProperty("error").ValueKind);
        Assert.Equal(JsonValueKind.Null, found.GetProperty("cursor").ValueKind);
        Assert.False(found.GetProperty("standard").GetBoolean());
        var hit = Assert.Single(found.GetProperty("hits").EnumerateArray());
        Assert.Equal(MainKey, hit.GetProperty("key").GetString());
        Assert.Equal(["message"], hit.GetProperty("kinds").EnumerateArray().Select(k => k.GetString()));
        Assert.Equal(1, hit.GetProperty("events").GetInt32());
        Assert.Equal(@"C:\Projekte\Demo", hit.GetProperty("project").GetString());
        Assert.Equal(JsonValueKind.Null, found.GetProperty("next").ValueKind);
    }

    [Fact]
    public async Task Neue_Suche_bricht_die_vorige_ab()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var calls = 0;
        var requests = new ArchiveRequests(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }
            return [bed.Index];
        });

        var first = Task.Run(() => requests.Search(Find("Placement")));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var second = requests.Search(Find("prüfen"));
        release.Set();

        Assert.Null(await first);   // abgelöst: nichts zu senden
        var answer = Json(second);
        Assert.Equal("prüfen", answer.GetProperty("query").GetString());
        Assert.Single(answer.GetProperty("hits").EnumerateArray());
    }

    [Fact]
    public void Agent_liefert_Strang_Dateien_und_Fundstellen()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Bitte den Lader ändern.", "2026-11-01T09:00:00Z"),
            ToolUse("toolu_e1", "Edit", new { file_path = @"C:\Projekte\Demo\Lader.cs", old_string = "alt", new_string = "neu" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_e1", "ok", null, "2026-11-01T09:00:02Z"),
            ArchiveTree.Text("Fertig: Zielwort steht drin, noch einmal zielwort.", "2026-11-01T09:00:03Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var view = Json(requests.Agent(new ArchiveAgentRequest(MainKey, "zielwort")));
        Assert.Equal("archive-agent-view", view.GetProperty("type").GetString());
        Assert.Equal(MainKey, view.GetProperty("key").GetString());
        Assert.Equal("zielwort", view.GetProperty("query").GetString());
        Assert.Equal(JsonValueKind.Null, view.GetProperty("error").ValueKind);
        Assert.Equal("main", view.GetProperty("agent").GetProperty("role").GetString());
        var items = view.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, i => i.GetProperty("kind").GetString() == "fileChange");
        var file = Assert.Single(view.GetProperty("files").EnumerateArray());
        Assert.Equal(@"C:\Projekte\Demo\Lader.cs", file.GetProperty("path").GetString());
        Assert.False(file.GetProperty("onlyRead").GetBoolean());

        var occurrences = view.GetProperty("occurrences").EnumerateArray().ToList();
        Assert.Equal(2, occurrences.Count);
        foreach (var o in occurrences)
        {
            var item = items[o.GetProperty("item").GetInt32()];
            Assert.Equal("text", o.GetProperty("field").GetString());
            var text = item.GetProperty("text").GetString()!;
            Assert.Equal("zielwort", text.Substring(o.GetProperty("at").GetInt32(), o.GetProperty("length").GetInt32()), ignoreCase: true);
        }
        Assert.True(occurrences[0].GetProperty("at").GetInt32() < occurrences[1].GetProperty("at").GetInt32());

        var unknown = Json(requests.Agent(new ArchiveAgentRequest($"{S}/fehlt", null)));
        Assert.Equal(ArchiveRequests.UnknownAgentText, unknown.GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, unknown.GetProperty("agent").ValueKind);
    }

    /// <summary>Das Feld <c>ownTitle</c> von <see cref="StrandItem.OwnTitle"/> kommt bei der Seite an
    /// (Schlüssel <c>ownTitle</c> je Eintrag von <c>archive-agent-view</c>): true bei fester Unterbrechung, false, wenn ein Aufruf die Art übernahm.</summary>
    [Fact]
    public void Agent_liefert_ownTitle_je_Eintrag()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Bitte aufräumen.", "2026-11-01T09:00:00Z"),
            User("[Request interrupted by user]", "2026-11-01T09:00:01Z"),
            ToolUse("toolu_o1", "Bash", new { command = "ls" }, "2026-11-01T09:00:02Z"),
            ToolError("toolu_o1", "[Request interrupted by user for tool use]", "2026-11-01T09:00:03Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var view = Json(requests.Agent(new ArchiveAgentRequest(MainKey, null)));
        var interrupted = view.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("kind").GetString() == "interrupted").ToList();
        Assert.Equal(2, interrupted.Count);
        Assert.True(interrupted.Single(i => i.GetProperty("title").GetString() == "unterbrochen").GetProperty("ownTitle").GetBoolean());
        Assert.False(interrupted.Single(i => i.GetProperty("title").GetString() == "Bash").GetProperty("ownTitle").GetBoolean());
        Assert.All(view.GetProperty("items").EnumerateArray(), i => Assert.True(i.TryGetProperty("ownTitle", out _)));
    }

    [Fact]
    public void Counts_liefert_Fundstellen_je_Schluessel()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("zielwort und noch einmal zielwort", "2026-11-01T09:00:00Z"));
        bed.Tree.Agent("a1", null, User("einmal zielwort hier", "2026-11-01T09:01:00Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var result = Json(requests.Counts(new ArchiveCountsRequest([MainKey, $"{S}/a1", $"{S}/fehlt"], "zielwort")));
        Assert.Equal("archive-counts-result", result.GetProperty("type").GetString());
        Assert.Equal("zielwort", result.GetProperty("query").GetString());
        var items = result.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([MainKey, $"{S}/a1", $"{S}/fehlt"], items.Select(i => i.GetProperty("key").GetString()));
        Assert.Equal([2, 1, 0], items.Select(i => i.GetProperty("count").GetInt32()));
        Assert.Contains("zielwort", items[0].GetProperty("snippet").GetString(), StringComparison.Ordinal);
        Assert.Contains("zielwort", items[1].GetProperty("snippet").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("snippet").ValueKind);

        var tooShort = Json(requests.Counts(new ArchiveCountsRequest([MainKey], "zi")));
        Assert.Equal(ArchiveQuery.TooShort, tooShort.GetProperty("error").GetString());
    }

    [Fact]
    public void Gepacktes_Archiv_ersetzt_die_Quelle_bis_zum_Schliessen()
    {
        using var live = new IndexBed();
        live.Tree.Main(User("Im laufenden Archiv: Livefisch.", "2026-11-01T09:00:00Z"));
        live.UpdateAll();
        using var zipTree = new ArchiveTree();
        zipTree.Main(User("Im gepackten Archiv: Packfisch.", "2026-10-05T09:00:00Z"));
        using var dir = new TempDir();
        var zip = dir.Combine("archiv-2026-10-01_2026-10-31.zip");
        ZipFile.CreateFromDirectory(zipTree.Root, zip);
        using var packed = PackedArchive.Open(zip, dir.Combine("claude"));
        packed.Index.Rebuild(CancellationToken.None);
        var requests = new ArchiveRequests(() => [live.Index]);

        Assert.Single(Json(requests.Search(Find("Livefisch"))).GetProperty("hits").EnumerateArray());
        requests.UsePacked(packed);
        Assert.Same(packed, requests.Packed);
        Assert.Empty(Json(requests.Search(Find("Livefisch"))).GetProperty("hits").EnumerateArray());
        Assert.Single(Json(requests.Search(Find("Packfisch"))).GetProperty("hits").EnumerateArray());
        var list = Json(requests.PackedList([]));
        Assert.Equal("archiv-2026-10-01_2026-10-31.zip", list.GetProperty("current").GetProperty("name").GetString());
        Assert.Equal("2026-10-01", list.GetProperty("current").GetProperty("from").GetString());

        requests.UsePacked(null);
        Assert.Null(requests.Packed);
        Assert.Single(Json(requests.Search(Find("Livefisch"))).GetProperty("hits").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, Json(requests.PackedList([])).GetProperty("current").ValueKind);
    }

    [Fact]
    public void Sitzung_an_zwei_Orten_erscheint_einmal_mit_der_juengsten_Kopie()
    {
        using var old = new IndexBed();
        old.Tree.Main(User("Doppelfisch am alten Ort.", "2026-11-01T09:00:00Z"));
        old.UpdateAll();
        using var fresh = new IndexBed();
        fresh.Tree.Main(User("Doppelfisch am alten Ort.", "2026-11-01T09:00:00Z"), ArchiveTree.Text("Doppelfisch kam später dazu.", "2026-11-02T09:00:00Z"));
        fresh.UpdateAll();
        var requests = new ArchiveRequests(() => [old.Index, fresh.Index]);

        var sessions = Json(requests.Sessions(new ArchiveSessionsRequest(null, null, null, null)));
        var row = Assert.Single(sessions.GetProperty("rows").EnumerateArray());
        Assert.Equal(MainKey, row.GetProperty("key").GetString());
        Assert.StartsWith("2026-11-02", row.GetProperty("last").GetDateTimeOffset().ToUniversalTime().ToString("yyyy-MM-dd"), StringComparison.Ordinal);
        var project = Assert.Single(sessions.GetProperty("projects").EnumerateArray());
        Assert.Equal(ArchiveTree.Project, project.GetProperty("name").GetString());

        var hit = Assert.Single(Json(requests.Search(Find("Doppelfisch"))).GetProperty("hits").EnumerateArray());
        Assert.Equal(2, hit.GetProperty("events").GetInt32());
        var view = Json(requests.Agent(new ArchiveAgentRequest(MainKey, "Doppelfisch")));
        Assert.Equal(2, view.GetProperty("occurrences").GetArrayLength());
    }

    [Fact]
    public void Folgeseite_mit_zwei_Orten_setzt_je_Ort_fort()
    {
        using var a = new IndexBed();
        a.Tree.Main(User("Seitenfisch eins", "2026-11-01T09:00:00Z"));
        a.Tree.Agent("a1", null, User("Seitenfisch zwei", "2026-11-01T09:01:00Z"));
        a.UpdateAll();
        using var b = new IndexBed(new ArchiveTree());
        b.Tree.Main(User("Seitenfisch drei", "2026-11-03T09:00:00Z"));
        b.Tree.Agent("b1", null, User("Seitenfisch vier", "2026-11-04T09:01:00Z"));
        b.UpdateAll();
        var requests = new ArchiveRequests(() => [a.Index, b.Index]);
        // Beide Orte haben dieselbe Sitzung: die Hauptsitzung einmal (jüngste passende Zeile, Ort b), dazu a1 und b1.
        var page = Json(requests.Search(Find("Seitenfisch")));
        Assert.Equal(3, page.GetProperty("hits").GetArrayLength());
        Assert.Equal($"{S}/b1", page.GetProperty("hits")[0].GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("next").ValueKind);

        // Ein fremder oder alter Cursor gilt als erste Seite; ein Cursor ohne Eintrag eines Orts lässt diesen aus.
        var invalid = Json(requests.Search(Find("Seitenfisch", cursor: "unsinn")));
        Assert.Equal(3, invalid.GetProperty("hits").GetArrayLength());
        var none = Json(requests.Search(Find("Seitenfisch", cursor: "00000000=1;1;;")));
        Assert.Equal(0, none.GetProperty("hits").GetArrayLength());
    }

    [Fact]
    public void Geschlossener_Index_liefert_Hinweis_statt_Wurf()
    {
        var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);
        bed.Index.Dispose();
        try
        {
            Assert.Equal(ArchiveRequests.ChangedText, Json(requests.Search(Find("Placement"))).GetProperty("error").GetString());
            Assert.Equal(ArchiveRequests.ChangedText, Json(requests.Sessions(new ArchiveSessionsRequest(null, null, null, null))).GetProperty("error").GetString());
            Assert.Equal(ArchiveRequests.ChangedText, Json(requests.Agent(new ArchiveAgentRequest(MainKey, null))).GetProperty("error").GetString());
            Assert.Equal(ArchiveRequests.ChangedText, Json(requests.Raw(new ArchiveRawRequest(MainKey, 0))).GetProperty("error").GetString());
        }
        finally
        {
            bed.Dispose();
        }
    }

    [Fact]
    public void Projektfilter_ueber_Claudes_Projektordner_und_Standard_Anhaenge_auf_Anfrage()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Filterfisch im Projekt.", "2026-11-01T09:00:00Z"),
            Line(new { type = "attachment", attachment = new { type = "instructions", content = "Standardfisch steht in CLAUDE.md" }, timestamp = "2026-11-01T09:00:01Z" }));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        Assert.Single(Json(requests.Search(Find("Filterfisch", project: ArchiveTree.Project))).GetProperty("hits").EnumerateArray());
        Assert.Empty(Json(requests.Search(Find("Filterfisch", project: "C--Anderes"))).GetProperty("hits").EnumerateArray());
        Assert.Single(Json(requests.Sessions(new ArchiveSessionsRequest(ArchiveTree.Project, null, null, null))).GetProperty("rows").EnumerateArray());
        Assert.Empty(Json(requests.Sessions(new ArchiveSessionsRequest("C--Anderes", null, null, null))).GetProperty("rows").EnumerateArray());

        var main = Json(requests.Search(Find("Standardfisch")));
        Assert.Empty(main.GetProperty("hits").EnumerateArray());
        Assert.Equal(1, main.GetProperty("standardOnlyAgents").GetInt32());
        var standard = Json(requests.Search(Find("Standardfisch", standard: true)));
        Assert.True(standard.GetProperty("standard").GetBoolean());
        Assert.Equal(MainKey, Assert.Single(standard.GetProperty("hits").EnumerateArray()).GetProperty("key").GetString());
    }

    [Fact]
    public void Rohdaten_und_Vorschau_des_Packens()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Rohfisch", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var raw = Json(requests.Raw(new ArchiveRawRequest(MainKey, 0)));
        Assert.Equal("archive-raw-result", raw.GetProperty("type").GetString());
        Assert.Equal(0, raw.GetProperty("item").GetInt32());
        Assert.Contains("Rohfisch", Assert.Single(raw.GetProperty("lines").EnumerateArray()).GetString(), StringComparison.Ordinal);

        var preview = Json(ArchiveRequests.PackPreview(new PackPreview(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), ["s1", "s2"], 1000, 320, null)));
        Assert.Equal("archive-pack-preview-result", preview.GetProperty("type").GetString());
        Assert.Equal("2026-10-01", preview.GetProperty("from").GetString());
        Assert.Equal(2, preview.GetProperty("sessions").GetInt32());
        Assert.Equal(320, preview.GetProperty("estimatedZipBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("refusal").ValueKind);
    }

    [Fact]
    public void Fundstelle_ohne_ganzen_Teil_im_Feld_ueber_das_k_te_Vorkommen()
    {
        var item = new StrandItem(0, ArchiveEventKind.Tool, null, "Bash", "Befehl", "{\"command\":\"echo Wort; echo Wort\"}", "Wort\nWort",
            false, null, null, null, null, null, [], 0, 0);
        Assert.Equal(("output", 5), ArchiveRequests.Locate(item, "Ausgabe: Wort / Wort", 16, 4, fromResult: true));
        Assert.Equal(("detail", 28), ArchiveRequests.Locate(item, "Ausgabe: Wort / Wort", 16, 4, fromResult: false));
        Assert.Equal(("output", 0), ArchiveRequests.Locate(item, "Wort\nWort", 0, 4));
        Assert.Equal((null, null), ArchiveRequests.Locate(item, "nichts davon", 0, 6));
        Assert.Equal((null, null), ArchiveRequests.Locate(item, null, 0, 4));
    }

    [Fact]
    public void Ablageorte_mit_Platz_Laufwerk_und_frueheren_Orten()
    {
        var c = new CockpitConfig
        {
            ArchiveFolder = @"D:\Archiv\",
            ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\DemoArchiv")],
            ArchiveFormerFolders = [@"F:\Alt", @"D:\Archiv"],
        };
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, null, f => f.StartsWith('D') ? 50 * Gib : null,
            f => !f.StartsWith('C'), _ => new ArchivePlaceFacts(42, 3)));
        Assert.Equal("archive-locations-list", json.GetProperty("type").GetString());
        Assert.True(json.GetProperty("enabled").GetBoolean());
        var folder = json.GetProperty("folder");
        Assert.Equal(@"D:\Archiv", folder.GetProperty("folder").GetString());
        Assert.Equal("D:", folder.GetProperty("drive").GetString());
        Assert.Equal(50 * Gib, folder.GetProperty("freeBytes").GetInt64());
        Assert.Equal(42, folder.GetProperty("bytes").GetInt64());
        var project = Assert.Single(json.GetProperty("projects").EnumerateArray());
        Assert.Equal(@"C:\Projekte\Demo", project.GetProperty("project").GetString());
        Assert.Equal(@"F:\Alt", Assert.Single(json.GetProperty("former").EnumerateArray()).GetProperty("folder").GetString());
    }

    // ── Ablageorte mit Zustand ─────────────────────────────────────────

    private const long Gib = 1L << 30;
    private const string DefaultFolder = @"C:\Users\x\AppData\Local\ClaudeCockpit\archiv";

    /// <summary>Größe und Sitzungen dürfen nur an Orten mit Archiv gefragt werden.</summary>
    private static ArchivePlaceFacts NoFacts(string folder) => throw new InvalidOperationException("facts ohne Archiv gefragt: " + folder);

    private static string State(JsonElement row) => row.GetProperty("state").GetString()!;

    [Fact]
    public void Locations_Standardort_immer_mit_Ordner()
    {
        var json = Json(ArchiveRequests.Locations(new CockpitConfig(), DefaultFolder, null, _ => 61 * Gib, _ => false, NoFacts));
        Assert.False(json.TryGetProperty("suggested", out _));   // „(Vorschlag)“ entfällt
        Assert.True(json.GetProperty("auto").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("room").ValueKind);
        var folder = json.GetProperty("folder");
        Assert.Equal(DefaultFolder, folder.GetProperty("folder").GetString());
        Assert.Equal(JsonValueKind.Null, folder.GetProperty("project").ValueKind);
        Assert.False(folder.GetProperty("hasArchive").GetBoolean());
        Assert.Equal(0, folder.GetProperty("bytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, folder.GetProperty("sessions").ValueKind);
        Assert.Equal(61 * Gib, folder.GetProperty("freeBytes").GetInt64());
        Assert.Equal("C:", folder.GetProperty("drive").GetString());
        Assert.Equal("pending", State(folder));   // Standardort ohne archive.db, Platz noch nicht geprüft (Frage 5)
        Assert.Empty(json.GetProperty("projects").EnumerateArray());
        Assert.Empty(json.GetProperty("former").EnumerateArray());
    }

    [Fact]
    public void Locations_nicht_eingerichtet_ohne_Einrichten()
    {
        // Dieser Archivdienst richtet den Standardort nicht ein (Prüf-Option ohne --cockpit-archive-default, freier Platz unbekannt,
        // keine Quelle): nicht „wird eingerichtet“ (pending), sondern „nicht eingerichtet“ (notSetUp).
        var json = Json(ArchiveRequests.Locations(new CockpitConfig(), DefaultFolder, null, _ => 61 * Gib, _ => false, NoFacts, setsUp: false));
        var folder = json.GetProperty("folder");
        Assert.Equal("notSetUp", ArchiveLocationStates.NotSetUp);
        Assert.Equal(ArchiveLocationStates.NotSetUp, State(folder));
        Assert.True(json.GetProperty("auto").GetBoolean());
        Assert.Equal(DefaultFolder, folder.GetProperty("folder").GetString());
        Assert.False(folder.GetProperty("hasArchive").GetBoolean());
        Assert.Equal(61 * Gib, folder.GetProperty("freeBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("room").ValueKind);
        // Was sonst gilt, bleibt: mit archive.db oder archive.folder „läuft“, ausgeschaltet „off“, ein gemeldeter Raum „noRoom“
        // (den meldet nur ein Lauf, der einrichten wollte); ohne Angabe richtet der Dienst ein („pending“, wie bisher).
        string StateOf(CockpitConfig c, ArchiveRoom? room, bool has, bool setsUp = false) =>
            State(Json(ArchiveRequests.Locations(c, DefaultFolder, room, _ => 61 * Gib, _ => has, _ => new ArchivePlaceFacts(5, 1), setsUp)).GetProperty("folder"));
        Assert.Equal("running", StateOf(new CockpitConfig(), null, has: true));
        Assert.Equal("running", StateOf(new CockpitConfig { ArchiveFolder = @"X:\A" }, null, has: false));
        Assert.Equal("off", StateOf(new CockpitConfig { ArchiveEnabled = false }, null, has: false));
        Assert.Equal("noRoom", StateOf(new CockpitConfig(), new ArchiveRoom("C:", 6 * Gib, 7 * Gib), has: false));
        Assert.Equal("pending", StateOf(new CockpitConfig(), null, has: false, setsUp: true));
        Assert.Equal("pending", State(Json(ArchiveRequests.Locations(new CockpitConfig(), DefaultFolder, null, _ => 61 * Gib, _ => false, NoFacts)).GetProperty("folder")));
    }

    [Fact]
    public void Locations_ungueltiger_Ordner_invalid_ohne_Plattenzugriff()
    {
        const string raw = @"\\server\freigabe\archiv";
        var calls = new List<string>();
        var json = Json(ArchiveRequests.Locations(new CockpitConfig { ArchiveFolder = raw }, DefaultFolder, null,
            f => { calls.Add("free " + f); return Gib; }, f => { calls.Add("has " + f); return true; },
            f => { calls.Add("facts " + f); return new ArchivePlaceFacts(5, 1); }));
        Assert.DoesNotContain(calls, x => x.Contains("server"));
        Assert.False(json.GetProperty("auto").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("room").ValueKind);
        var folder = json.GetProperty("folder");
        Assert.Equal("invalid", State(folder));
        Assert.Equal(raw, folder.GetProperty("folder").GetString());
        Assert.False(folder.GetProperty("hasArchive").GetBoolean());
        foreach (var name in new[] { "bytes", "freeBytes", "drive", "sessions" })
            Assert.Equal(JsonValueKind.Null, folder.GetProperty(name).ValueKind);
    }

    [Fact]
    public void Locations_ungueltiger_Ordner_ausgeschaltet_off()
    {
        const string raw = @"relativ\archiv";
        var calls = new List<string>();
        var json = Json(ArchiveRequests.Locations(new CockpitConfig { ArchiveEnabled = false, ArchiveFolder = raw }, DefaultFolder, null,
            f => { calls.Add("free " + f); return Gib; }, f => { calls.Add("has " + f); return true; },
            f => { calls.Add("facts " + f); return new ArchivePlaceFacts(5, 1); }));
        Assert.DoesNotContain(calls, x => x.Contains("relativ"));
        var folder = json.GetProperty("folder");
        Assert.Equal("off", State(folder));
        Assert.Equal(raw, folder.GetProperty("folder").GetString());
        Assert.Equal(JsonValueKind.Null, folder.GetProperty("freeBytes").ValueKind);
    }

    [Fact]
    public void Locations_zu_wenig_Platz()
    {
        var room = new ArchiveRoom("C:", 6 * Gib, 7 * Gib);
        var json = Json(ArchiveRequests.Locations(new CockpitConfig(), DefaultFolder, room, _ => 6 * Gib, _ => false, NoFacts));
        Assert.Equal("noRoom", State(json.GetProperty("folder")));
        Assert.True(json.GetProperty("auto").GetBoolean());
        var r = json.GetProperty("room");
        Assert.Equal("C:", r.GetProperty("drive").GetString());
        Assert.Equal(6 * Gib, r.GetProperty("freeBytes").GetInt64());
        Assert.Equal(7 * Gib + ArchiveSpace.LowBytes, r.GetProperty("neededBytes").GetInt64());   // Schätzung + 10 GiB
        Assert.Equal(17 * Gib, r.GetProperty("neededBytes").GetInt64());
    }

    [Fact]
    public void Locations_ausdruecklicher_Ordner()
    {
        var c = new CockpitConfig { ArchiveFolder = @"X:\Archiv\" };
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, new ArchiveRoom("C:", Gib, Gib), _ => 400 * Gib, _ => false, NoFacts));
        Assert.False(json.GetProperty("auto").GetBoolean());
        var folder = json.GetProperty("folder");
        Assert.Equal(@"X:\Archiv", folder.GetProperty("folder").GetString());
        Assert.False(folder.GetProperty("hasArchive").GetBoolean());
        Assert.Equal("running", State(folder));
        Assert.Equal("X:", folder.GetProperty("drive").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("room").ValueKind);   // room nur zum Zustand „noRoom“
        // Der Standardort selbst als ausdrücklicher Ordner: kein Unterschied zu null außer auto.
        var same = Json(ArchiveRequests.Locations(new CockpitConfig { ArchiveFolder = DefaultFolder }, DefaultFolder, null, _ => 400 * Gib, _ => false, NoFacts));
        Assert.False(same.GetProperty("auto").GetBoolean());
        Assert.Equal("running", State(same.GetProperty("folder")));
    }

    [Fact]
    public void Locations_angehalten()
    {
        var c = new CockpitConfig { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\Demo")] };
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => Gib, _ => true, _ => new ArchivePlaceFacts(5, 1)));
        Assert.Equal("paused", State(json.GetProperty("folder")));   // unter 2 GiB frei: Kopieren angehalten
        Assert.Equal("paused", State(Assert.Single(json.GetProperty("projects").EnumerateArray())));
        // Wenig Platz (unter 10 GiB) hält nicht an; unbekannter Platz auch nicht.
        Assert.Equal("running", State(Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => 5 * Gib, _ => true, _ => new ArchivePlaceFacts(5, 1))).GetProperty("folder")));
        Assert.Equal("running", State(Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => null, _ => true, _ => new ArchivePlaceFacts(5, 1))).GetProperty("folder")));
        // Ausdrücklicher Ordner ohne Archiv, aber zu wenig Platz: ebenso angehalten.
        Assert.Equal("paused", State(Json(ArchiveRequests.Locations(new CockpitConfig { ArchiveFolder = @"X:\A" }, DefaultFolder, null, _ => Gib, _ => false, NoFacts)).GetProperty("folder")));
    }

    [Fact]
    public void Locations_ausgeschaltet()
    {
        var c = new CockpitConfig
        {
            ArchiveEnabled = false,
            ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\Demo")],
            ArchiveFormerFolders = [@"F:\Alt"],
        };
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => Gib, f => f != DefaultFolder, _ => new ArchivePlaceFacts(5, 1)));
        Assert.False(json.GetProperty("enabled").GetBoolean());
        var folder = json.GetProperty("folder");
        Assert.Equal(DefaultFolder, folder.GetProperty("folder").GetString());   // auch ausgeschaltet die Zeile mit dem Ordner
        Assert.Equal("off", State(folder));
        Assert.Equal("off", State(Assert.Single(json.GetProperty("projects").EnumerateArray())));
        Assert.Equal("former", State(Assert.Single(json.GetProperty("former").EnumerateArray())));
        var explicitOff = Json(ArchiveRequests.Locations(c with { ArchiveFolder = @"X:\A" }, DefaultFolder, null, _ => 50 * Gib, _ => true, _ => new ArchivePlaceFacts(5, 1)));
        Assert.Equal("off", State(explicitOff.GetProperty("folder")));
    }

    [Fact]
    public void Locations_Sitzungen_und_Groesse()
    {
        var c = new CockpitConfig { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\Demo")] };
        var asked = new List<string>();
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => 61 * Gib, f => f == DefaultFolder, f =>
        {
            asked.Add(f);
            return new ArchivePlaceFacts(3_400_000_000, 412);
        }));
        var folder = json.GetProperty("folder");
        Assert.True(folder.GetProperty("hasArchive").GetBoolean());
        Assert.Equal("running", State(folder));   // Standardort mit archive.db: läuft
        Assert.Equal(412, folder.GetProperty("sessions").GetInt32());
        Assert.Equal(3_400_000_000, folder.GetProperty("bytes").GetInt64());
        var project = Assert.Single(json.GetProperty("projects").EnumerateArray());
        Assert.Equal(0, project.GetProperty("bytes").GetInt64());   // ohne Archiv: 0 und keine Zahl der Sitzungen
        Assert.Equal(JsonValueKind.Null, project.GetProperty("sessions").ValueKind);
        Assert.Equal([DefaultFolder], asked);   // gefragt nur am Ort mit Archiv
        // Nicht lesbar: Größe und Sitzungen unbekannt (null), der Ort bleibt in der Liste.
        var unreadable = Json(ArchiveRequests.Locations(c, DefaultFolder, null, _ => 61 * Gib, _ => true, _ => new ArchivePlaceFacts(null, null)));
        Assert.Equal(JsonValueKind.Null, unreadable.GetProperty("folder").GetProperty("bytes").ValueKind);
        Assert.Equal(JsonValueKind.Null, unreadable.GetProperty("folder").GetProperty("sessions").ValueKind);
    }

    [Fact]
    public void Locations_frueher_Ort_former()
    {
        var c = new CockpitConfig { ArchiveFolder = @"D:\Neu", ArchiveFormerFolders = [@"F:\Alt\", @"d:\neu", DefaultFolder] };
        var json = Json(ArchiveRequests.Locations(c, DefaultFolder, null, f => f.StartsWith('F') ? 9 * Gib : 61 * Gib,
            f => f.StartsWith('F') || f == DefaultFolder, f => new ArchivePlaceFacts(f.StartsWith('F') ? 9 * Gib : 1, f.StartsWith('F') ? 80 : 1)));
        var former = json.GetProperty("former").EnumerateArray().ToList();
        // Der jetzige Ort zählt nur als aktiver Ort; der Standardort mit Archiv ist bei gesetztem archive.folder früherer Ort.
        Assert.Equal([@"F:\Alt", DefaultFolder], former.Select(f => f.GetProperty("folder").GetString()));
        Assert.All(former, f => Assert.Equal("former", State(f)));
        Assert.Equal(9 * Gib, former[0].GetProperty("bytes").GetInt64());
        Assert.Equal(80, former[0].GetProperty("sessions").GetInt32());
        Assert.Equal("F:", former[0].GetProperty("drive").GetString());
        // Ohne archive.folder ist der Standardort die erste Zeile und kein früherer Ort, auch wenn er in formerFolders steht.
        var auto = Json(ArchiveRequests.Locations(c with { ArchiveFolder = null }, DefaultFolder, null, _ => 61 * Gib,
            f => f.StartsWith('F'), _ => new ArchivePlaceFacts(1, 1)));
        Assert.Equal("pending", State(auto.GetProperty("folder")));
        Assert.Equal([@"F:\Alt", @"d:\neu"], auto.GetProperty("former").EnumerateArray().Select(f => f.GetProperty("folder").GetString()));
    }

    [Fact]
    public void LocationsFailed_ohne_folder_mit_error()
    {
        var json = Json(ArchiveRequests.LocationsFailed());
        Assert.Equal("archive-locations-list", json.GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("folder").ValueKind);
        Assert.Equal(ArchiveRequests.FailedText, json.GetProperty("error").GetString());
        Assert.False(json.GetProperty("auto").GetBoolean());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("room").ValueKind);
        Assert.False(json.TryGetProperty("suggested", out _));
    }

    [Fact]
    public void ArchiveLocationsList_neue_Form()
    {
        var folder = new ArchiveLocationRow("default", null, DefaultFolder, false, 0, 6 * Gib, "C:", ArchiveLocationStates.NoRoom);
        var project = new ArchiveLocationRow("project", @"C:\P", @"E:\P", true, 5, 9, "E:", ArchiveLocationStates.Running, 12);
        var former = new ArchiveLocationRow("former", null, @"F:\Alt", true, 7, null, "F:", ArchiveLocationStates.Former, 3);
        var json = Json(HostMessages.ArchiveLocationsList(true, folder, true, new ArchiveRoom("C:", 6 * Gib, 7 * Gib), [project], [former]));
        Assert.Equal(["type", "enabled", "folder", "auto", "room", "projects", "former", "error"], json.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["project", "folder", "hasArchive", "bytes", "sessions", "freeBytes", "drive", "state"],
            json.GetProperty("folder").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["drive", "freeBytes", "neededBytes"], json.GetProperty("room").EnumerateObject().Select(p => p.Name));
        Assert.Equal("noRoom", State(json.GetProperty("folder")));
        var p = Assert.Single(json.GetProperty("projects").EnumerateArray());
        Assert.Equal((@"C:\P", 12, "running"), (p.GetProperty("project").GetString(), p.GetProperty("sessions").GetInt32(), State(p)));
        var f = Assert.Single(json.GetProperty("former").EnumerateArray());
        Assert.Equal((JsonValueKind.Null, 3, "former"), (f.GetProperty("project").ValueKind, f.GetProperty("sessions").GetInt32(), State(f)));
        Assert.Equal(JsonValueKind.Null, f.GetProperty("freeBytes").ValueKind);
        // Standardwerte der Zeile: läuft, Sitzungen unbekannt.
        Assert.Equal((ArchiveLocationStates.Running, (int?)null), (new ArchiveLocationRow("x", null, "C:\\x", false, 0, null, null).State, new ArchiveLocationRow("x", null, "C:\\x", false, 0, null, null).Sessions));
        Assert.Equal(["running", "paused", "noRoom", "pending", "off", "former"],
            new[] { ArchiveLocationStates.Running, ArchiveLocationStates.Paused, ArchiveLocationStates.NoRoom, ArchiveLocationStates.Pending, ArchiveLocationStates.Off, ArchiveLocationStates.Former });
    }

    [Fact]
    public void PlaceFacts_liest_Sitzungen_und_Groesse()
    {
        using var dir = new TempDir();
        var folder = dir.Combine("ort");
        using (var store = ArchiveStore.Open(folder))
        {
            using var cmd = store.Connection.CreateCommand();
            cmd.CommandText = "INSERT INTO sessions(id) VALUES ('s1'), ('s2'); INSERT INTO files(rel, size) VALUES ('sessions/a.jsonl', 1000);";
            cmd.ExecuteNonQuery();
        }
        var facts = ArchiveRequests.PlaceFacts(folder);
        Assert.Equal(2, facts.Sessions);
        Assert.True(facts.Bytes > 1000, $"Bytes {facts.Bytes}");   // Rohkopien plus Datenbank
        Assert.Equal(facts.Bytes, ArchiveRequests.ArchiveBytes(folder));
        // Nur gelesen: kein Fehler beim erneuten Lesen, nichts angelegt außer dem, was SQLite beim Lesen braucht.
        Assert.Equal(facts, ArchiveRequests.PlaceFacts(folder));
    }

    [Fact]
    public void PlaceFacts_ohne_Archiv_null_Sitzungen()
    {
        using var dir = new TempDir();
        Assert.Equal(new ArchivePlaceFacts(0, 0), ArchiveRequests.PlaceFacts(dir.Root));
        Assert.Equal(new ArchivePlaceFacts(0, 0), ArchiveRequests.PlaceFacts(dir.Combine("fehlt")));
        Assert.False(Directory.Exists(dir.Combine("fehlt")));   // nichts angelegt
        // Keine Datenbank, sondern Müll unter dem Namen: nicht lesbar → unbekannt.
        File.WriteAllText(Path.Combine(dir.Root, ArchiveStore.DatabaseFileName), "kein SQLite");
        Assert.Equal(new ArchivePlaceFacts(null, null), ArchiveRequests.PlaceFacts(dir.Root));
        Assert.Null(ArchiveRequests.ArchiveBytes(dir.Root));
    }

    // ── Abbruch im Index ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Index_Suche_und_Sitzungsliste_brechen_mit_dem_Token_ab()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Abbruchfisch", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var all = new ArchiveFilter(null, null, null);

        Assert.Throws<OperationCanceledException>(() => bed.Index.Search(ArchiveQuery.Parse("Abbruchfisch"), all, null, 200, cts.Token));
        Assert.Throws<OperationCanceledException>(() => bed.Index.StandardOnly(ArchiveQuery.Parse("Abbruchfisch"), all, null, 200, cts.Token));
        Assert.Throws<OperationCanceledException>(() => bed.Index.Sessions(all, null, 200, cts.Token));
        // Danach liest dieselbe Verbindung normal weiter (kein hängender Abbruch).
        Assert.Single(bed.Index.Search(ArchiveQuery.Parse("Abbruchfisch"), all, null, 200, new CancellationTokenSource().Token).Hits);
        Assert.Single(bed.Index.Sessions(all, null).Rows);
        var project = Assert.Single(bed.Index.Projects());
        Assert.Equal((ArchiveTree.Project, @"C:\Projekte\Demo"), (project.Dir, project.Project));
    }

    // ── Pfadregeln der Ordner- und Zip-Wahl ────────────────────────────────────────────

    [Fact]
    public void Ordnerwahl_prueft_Netzlaufwerk_und_Endpfad_gegen_Claudes_Ordner()
    {
        string[] roots = [@"C:\Users\x\.claude", @"D:\echt\.claude"];
        Assert.Null(ArchivePathRules.CheckFolder(@"F:\Archiv", @"\\?\F:\Archiv", false, roots));
        Assert.Equal(ArchivePathRules.NotLocalText, ArchivePathRules.CheckFolder(@"\\server\share\Archiv", null, false, roots));
        Assert.Equal(ArchivePathRules.NetworkFolderText, ArchivePathRules.CheckFolder(@"Z:\Archiv", null, true, roots));
        Assert.Equal(ArchivePathRules.NetworkFolderText, ArchivePathRules.CheckFolder(@"Z:\Archiv", @"\\?\UNC\server\share\Archiv", false, roots));
        Assert.Equal(ArchiveMover.UnderClaudeError, ArchivePathRules.CheckFolder(@"C:\Users\x\.claude\archiv", null, false, roots));
        // Junction bzw. 8.3-Name: erst der Endpfad zeigt in Claudes Ordner.
        Assert.Equal(ArchiveMover.UnderClaudeError, ArchivePathRules.CheckFolder(@"F:\Verweis", @"\\?\D:\echt\.claude\x", false, roots));
        Assert.Equal(ArchiveMover.UnderClaudeError, ArchivePathRules.CheckFolder(@"C:\Users\x\CLAUDE~1\a", @"\\?\C:\Users\x\.claude\a", false, roots));

        Assert.Null(ArchivePathRules.CheckZip(@"F:\gepackt\archiv.zip", @"\\?\F:\gepackt\archiv.zip", false, roots));
        Assert.Equal(PackedArchive.UnderClaudeError, ArchivePathRules.CheckZip(@"F:\v\a.zip", @"\\?\C:\Users\x\.claude\a.zip", false, roots));
        Assert.Equal(ArchivePathRules.NetworkZipText, ArchivePathRules.CheckZip(@"Z:\a.zip", null, true, roots));
    }

    // ── Werte für config.json ─────────────────────────────────────────────────────────────────────────

    private static Dictionary<string, string> Values(IReadOnlyList<KeyValuePair<string, JsonNode?>> values) =>
        values.ToDictionary(v => v.Key, v => v.Value?.ToJsonString() ?? "null");

    [Fact]
    public void Ortswechsel_ohne_Verschieben_traegt_den_alten_Ort_ein_mit_Verschieben_nicht()
    {
        var c = new CockpitConfig { ArchiveFolder = @"D:\Alt", ArchiveFormerFolders = [@"F:\Neu"] };
        static bool Has(string _) => true;

        var keep = Values(ArchiveConfigEdit.SetDefault(c, @"D:\Alt", @"F:\Neu\", moved: false, Has));
        Assert.Equal("\"F:\\\\Neu\"", keep[ArchiveConfigEdit.FolderKey]);
        Assert.Equal("[\"D:\\\\Alt\"]", keep[ArchiveConfigEdit.FormerKey]);   // neuer Ort fällt heraus, alter kommt dazu

        var moved = Values(ArchiveConfigEdit.SetDefault(c, @"D:\Alt", @"F:\Neu", moved: true, Has));
        Assert.Equal("[]", moved[ArchiveConfigEdit.FormerKey]);

        var empty = Values(ArchiveConfigEdit.SetDefault(new CockpitConfig { ArchiveFolder = @"D:\Alt" }, @"D:\Alt", @"F:\Neu", false, _ => false));
        Assert.Equal("[]", empty[ArchiveConfigEdit.FormerKey]);   // ohne Archiv am alten Ort kein früherer Ort

        var project = Values(ArchiveConfigEdit.SetProject(c, @"D:\Alt", @"C:\Projekte\Demo", @"E:\Demo", false, Has));
        Assert.Equal("[{\"path\":\"C:\\\\Projekte\\\\Demo\",\"folder\":\"E:\\\\Demo\"}]", project[ArchiveConfigEdit.ProjectsKey]);

        var withProject = c with { ArchiveProjects = [new ArchiveProject(@"C:\Projekte\Demo", @"E:\Demo")] };
        var removed = Values(ArchiveConfigEdit.RemoveProject(withProject, @"D:\Alt", @"c:\projekte\demo\", Has));
        Assert.Equal("[]", removed[ArchiveConfigEdit.ProjectsKey]);
        Assert.Equal("[\"F:\\\\Neu\",\"E:\\\\Demo\"]", removed[ArchiveConfigEdit.FormerKey]);

        var after = Values(ArchiveConfigEdit.AfterMove(withProject with { ArchiveFormerFolders = [@"E:\Demo", @"G:\x"] }, @"D:\Alt", @"E:\Demo", @"H:\Ziel"));
        Assert.Equal("[{\"path\":\"C:\\\\Projekte\\\\Demo\",\"folder\":\"H:\\\\Ziel\"}]", after[ArchiveConfigEdit.ProjectsKey]);
        Assert.Equal("[\"G:\\\\x\"]", after[ArchiveConfigEdit.FormerKey]);
        Assert.False(after.ContainsKey(ArchiveConfigEdit.FolderKey));
    }

    // ── Parser: neue Schalter ────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("""{"type":"archive-search","query":"abc"}""", false, true)]
    [InlineData("""{"type":"archive-search","query":"abc","standard":null}""", false, true)]
    [InlineData("""{"type":"archive-search","query":"abc","standard":true}""", true, true)]
    [InlineData("""{"type":"archive-search","query":"abc","standard":"true"}""", false, false)]
    [InlineData("""{"type":"archive-search","query":"abc","standard":1}""", false, false)]
    public void Suche_liest_standard_streng(string json, bool standard, bool valid)
    {
        var message = WebMessageParser.Parse(json);
        if (!valid)
        {
            Assert.Null(message);
            return;
        }
        Assert.Equal(standard, Assert.IsType<ArchiveSearchRequest>(message).Standard);
    }

    // „move“ fällt weg – die Frage beim Wechsel stellt der Host; das Feld wird überlesen,
    // gleich in welcher Form (eine Seite einer älteren Fassung gibt es nicht, Seiten und Host kommen aus derselben exe).
    [Theory]
    [InlineData("""{"type":"archive-choose-folder","target":"default","move":true}""", "default", null)]
    [InlineData("""{"type":"archive-choose-folder","target":"default","move":false}""", "default", null)]
    [InlineData("""{"type":"archive-choose-folder","target":"default","move":"ja"}""", "default", null)]
    [InlineData("""{"type":"archive-choose-folder","target":"project","project":"C:\\p","move":true}""", "project", @"C:\p")]
    public void ArchiveChooseFolder_move_wird_ueberlesen(string json, string target, string? project)
    {
        Assert.Equal(new ArchiveChooseFolderMessage(target, project), WebMessageParser.Parse(json));
        Assert.Null(typeof(ArchiveChooseFolderMessage).GetProperty("Move"));
    }
}
