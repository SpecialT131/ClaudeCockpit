// ArchiveRequestsReviewTests.cs – Reihenfolge der Suchen
//                                 über Tickets vom UI-Thread, Freigeben abseits des Aufrufers, früherer Ort nach dem
//                                 Verschieben, Endpfad eines noch nicht vorhandenen Ordners, gemeinsame Grenze der
//                                 Sitzungsliste über mehrere Orte, Fehlerantworten, bekannte Verweigerungstexte
// Stand: 2026-12-07
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveRequestsReviewTests
{
    private const string S = ArchiveTree.Session;
    private static readonly string MainKey = $"{S}/main";

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static ArchiveSearchRequest Find(string query) => new(query, null, null, null, null);

    // ── Tickets vom UI-Thread ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Neueste_Suche_gewinnt_auch_wenn_die_aeltere_zuletzt_auf_dem_Pool_startet()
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

        // UI-Thread: erst A, dann B (Reihenfolge der Nachrichten).
        var older = requests.BeginList();
        var newer = requests.BeginList();
        // Pool: B läuft zuerst an und hängt in der Quelle, A startet danach.
        var b = Task.Run(() => requests.Search(Find("prüfen"), newer));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var a = requests.Search(Find("Placement"), older);
        release.Set();

        Assert.Null(a);   // abgelöst
        var answer = Json(await b);
        Assert.Equal("prüfen", answer.GetProperty("query").GetString());
        Assert.Single(answer.GetProperty("hits").EnumerateArray());

        // Zählungen ebenso: das ältere Ticket liefert nichts, das neuere zählt.
        var countOld = requests.BeginCounts();
        var countNew = requests.BeginCounts();
        Assert.NotNull(requests.Counts(new ArchiveCountsRequest([MainKey], "Placement"), countNew));
        Assert.Null(requests.Counts(new ArchiveCountsRequest([MainKey], "Placement"), countOld));
    }

    // ── Freigeben abseits des Aufrufers ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Umschalten_gibt_das_vorige_gepackte_Archiv_nicht_auf_dem_Aufrufer_frei()
    {
        using var live = new IndexBed();
        live.Tree.Main(User("Livefisch", "2026-11-01T09:00:00Z"));
        live.UpdateAll();
        using var zipTree = new ArchiveTree();
        zipTree.Main(User("Packfisch", "2026-10-05T09:00:00Z"));
        using var dir = new TempDir();
        var zip = dir.Combine("archiv-2026-10-01_2026-10-31.zip");
        ZipFile.CreateFromDirectory(zipTree.Root, zip);
        var packed = PackedArchive.Open(zip, dir.Combine("claude"));
        packed.Index.Rebuild(CancellationToken.None);
        var released = new List<Action>();
        var requests = new ArchiveRequests(() => [live.Index])
        {
            Release = action =>
            {
                released.Add(action);
                return Task.CompletedTask;
            },
        };

        await requests.SwitchPacked(packed);
        Assert.Empty(released);
        Assert.Same(packed, requests.Packed);

        await requests.SwitchPacked(null);
        Assert.Null(requests.Packed);
        var release = Assert.Single(released);
        Assert.Single(packed.Index.Projects());   // noch nicht freigegeben: der Aufrufer wartet nie auf lock (_read)
        release();
        Assert.Throws<ObjectDisposedException>(() => packed.Index.Projects());

        var other = new MemoryStream();
        await requests.ReleaseAsync(other);
        Assert.Equal(2, released.Count);
        Assert.True(other.CanRead);
        released[1]();
        Assert.False(other.CanRead);
    }

    // ── früherer Ort nach dem Verschieben ────────────────────────────────────────────────────────────

    [Fact]
    public void Verschobener_frueherer_Ort_bleibt_als_frueherer_Ort_am_Ziel()
    {
        var c = new CockpitConfig { ArchiveFolder = @"D:\Ort", ArchiveFormerFolders = [@"F:\Alt", @"H:\Anderer"] };
        var values = ArchiveConfigEdit.AfterMove(c, @"D:\Ort", @"F:\Alt", @"G:\Neu").ToDictionary(v => v.Key, v => v.Value?.ToJsonString());
        Assert.Equal("[\"G:\\\\Neu\",\"H:\\\\Anderer\"]", values[ArchiveConfigEdit.FormerKey]);
        Assert.False(values.ContainsKey(ArchiveConfigEdit.FolderKey));

        // Ziel ist ein jetziger Ort: dann kein früherer Ort.
        var toCurrent = ArchiveConfigEdit.AfterMove(c, @"D:\Ort", @"F:\Alt", @"D:\Ort").ToDictionary(v => v.Key, v => v.Value?.ToJsonString());
        Assert.Equal("[\"H:\\\\Anderer\"]", toCurrent[ArchiveConfigEdit.FormerKey]);
    }

    // ── stillschweigender Standardort ────────────────────────────────────────────────────

    [Fact]
    public void Verschobener_stillschweigender_Standardort_wird_zum_Standardort_am_Ziel()
    {
        // archive.folder leer, der vorgeschlagene Ordner mit Archiv gilt als Standardort (ArchiveSchedule.Locations).
        const string suggested = @"C:\Users\x\AppData\Local\ClaudeCockpit\archiv";
        var c = new CockpitConfig { ArchiveFormerFolders = [@"H:\Anderer"] };
        var values = ArchiveConfigEdit.AfterMove(c, suggested, suggested, @"G:\Neu").ToDictionary(v => v.Key, v => v.Value?.ToJsonString());
        Assert.Equal("\"G:\\\\Neu\"", values[ArchiveConfigEdit.FolderKey]);
        Assert.False(values.ContainsKey(ArchiveConfigEdit.FormerKey));   // Ziel ist jetzt Ort, kein früherer
    }

    // ── abgelöste Anfrage über den Weg ObjectDisposedException ─────────────────────────────

    [Fact]
    public void Abgeloeste_Anfrage_sendet_auch_bei_geschlossenem_Index_nichts()
    {
        var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        bed.Index.Dispose();
        ArchiveRequests? requests = null;
        // Die Quelle wird gelesen, dann kommt ein neueres Ticket (z. B. „Zurück“ bzw. eine neue Liste), und der Index ist zu.
        requests = new ArchiveRequests(() =>
        {
            requests!.BeginList();
            requests.BeginCounts();
            return [bed.Index];
        });
        try
        {
            Assert.Null(requests.Sessions(new ArchiveSessionsRequest(null, null, null, null), requests.BeginList()));
            Assert.Null(requests.Counts(new ArchiveCountsRequest([MainKey], "Placement"), requests.BeginCounts()));
            // Mit gültigem Ticket bleibt es beim Hinweis.
            var fresh = new ArchiveRequests(() => [bed.Index]);
            Assert.Equal(ArchiveRequests.ChangedText,
                Json(fresh.Sessions(new ArchiveSessionsRequest(null, null, null, null), fresh.BeginList())).GetProperty("error").GetString());
        }
        finally
        {
            bed.Dispose();
        }
    }

    // ── Endpfad eines noch nicht vorhandenen Ordners, Netzlaufwerk zuerst ─────────────────────────

    [Fact]
    public void Endpfad_eines_neuen_Ordners_ueber_den_naechsten_vorhandenen_Elternordner()
    {
        // C:\Verweis ist eine Junction auf C:\Users\x\.claude; C:\Users\x\CLAUDE~1 der 8.3-Name von .claude.
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\", @"C:\Verweis", @"C:\Users", @"C:\Users\x", @"C:\Users\x\CLAUDE~1", @"F:\" };
        var finals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [@"C:\Verweis"] = @"\\?\C:\Users\x\.claude",
            [@"C:\Users\x\CLAUDE~1"] = @"\\?\C:\Users\x\.claude",
            [@"F:\"] = @"\\?\F:\",
            [@"C:\"] = @"\\?\C:\",
        };
        bool Exists(string p) => existing.Contains(p);
        string? Final(string p) => finals.GetValueOrDefault(p);
        string[] roots = [@"C:\Users\x\.claude"];

        Assert.Equal(@"\\?\C:\Users\x\.claude\neu\tief", ArchivePathRules.FinalPathOf(@"C:\Verweis\neu\tief", Exists, Final));
        Assert.Equal(@"\\?\C:\Users\x\.claude\neu", ArchivePathRules.FinalPathOf(@"C:\Users\x\CLAUDE~1\neu", Exists, Final));
        Assert.Equal(@"\\?\F:\Archiv\neu", ArchivePathRules.FinalPathOf(@"F:\Archiv\neu", Exists, Final));

        Assert.Equal(ArchiveMover.UnderClaudeError, ArchivePathRules.CheckFolderOnDisk(@"C:\Verweis\neu", _ => false, Exists, Final, roots));
        Assert.Equal(ArchiveMover.UnderClaudeError, ArchivePathRules.CheckFolderOnDisk(@"C:\Users\x\CLAUDE~1\neu", _ => false, Exists, Final, roots));
        Assert.Null(ArchivePathRules.CheckFolderOnDisk(@"F:\Archiv\neu", _ => false, Exists, Final, roots));

        // Netzlaufwerk zuerst, ohne jeden Zugriff auf den Pfad.
        var touched = 0;
        Assert.Equal(ArchivePathRules.NetworkFolderText, ArchivePathRules.CheckFolderOnDisk(@"Z:\Archiv", _ => true,
            _ => { touched++; return true; }, _ => { touched++; return null; }, roots));
        Assert.Equal(ArchivePathRules.NetworkZipText, ArchivePathRules.CheckZipOnDisk(@"Z:\a.zip", _ => true,
            _ => { touched++; return null; }, roots));
        Assert.Equal(0, touched);
        Assert.Equal(PackedArchive.UnderClaudeError, ArchivePathRules.CheckZipOnDisk(@"C:\Verweis\a.zip", _ => false,
            _ => @"\\?\C:\Users\x\.claude\a.zip", roots));
    }

    // ── gemeinsame Grenze der Sitzungsliste, Rundlauf des Cursors ─────────────────────────────────

    private static void AddSession(IndexBed bed, string id, string day, string word) =>
        bed.Tree.WriteBeside(id + ".jsonl", User($"{word} am {day}", $"2026-01-{day}T09:00:00Z") + "\n");

    [Fact]
    public void Sitzungsliste_ueber_zwei_Orte_bleibt_ueber_Seiten_nach_Zeit_geordnet()
    {
        using var a = new IndexBed();
        AddSession(a, "aaaaaaaa-0000-4000-8000-000000000003", "03", "Ortfisch");
        AddSession(a, "aaaaaaaa-0000-4000-8000-000000000004", "04", "Ortfisch");
        AddSession(a, "aaaaaaaa-0000-4000-8000-000000000005", "05", "Ortfisch");
        a.UpdateAll();
        using var b = new IndexBed(new ArchiveTree());
        AddSession(b, "bbbbbbbb-0000-4000-8000-000000000001", "01", "Ortfisch");
        AddSession(b, "bbbbbbbb-0000-4000-8000-000000000002", "02", "Ortfisch");
        AddSession(b, "bbbbbbbb-0000-4000-8000-000000000006", "06", "Ortfisch");
        b.UpdateAll();
        var requests = new ArchiveRequests(() => [a.Index, b.Index]) { PageSize = 2 };

        var days = new List<string>();
        string? cursor = null;
        for (var page = 0; page < 5; page++)
        {
            var json = Json(requests.Sessions(new ArchiveSessionsRequest(null, null, null, cursor)));
            days.AddRange(json.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("sessionId").GetString()![^2..]));
            if (json.GetProperty("next").ValueKind == JsonValueKind.Null) break;
            cursor = json.GetProperty("next").GetString()!;
            Assert.Contains('~', cursor);   // je Ort ein Teil
        }
        Assert.Equal(["06", "05", "04", "03", "02", "01"], days);
    }

    // ── Fehlerantworten, „archives“ im Handschlag ─────────────────────────────────────────────────

    [Fact]
    public void Fehlerantworten_und_Liste_ohne_Dateien()
    {
        var preview = Json(ArchiveRequests.PackPreviewFailed(new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));
        Assert.Equal("archive-pack-preview-result", preview.GetProperty("type").GetString());
        Assert.Equal(ArchiveRequests.FailedText, preview.GetProperty("refusal").GetString());

        var packed = Json(ArchiveRequests.PackedListFailed(null));
        Assert.Equal(ArchiveRequests.FailedText, packed.GetProperty("error").GetString());
        var locations = Json(ArchiveRequests.LocationsFailed());
        Assert.Equal("archive-locations-list", locations.GetProperty("type").GetString());
        Assert.Equal(ArchiveRequests.FailedText, locations.GetProperty("error").GetString());

        var requests = new ArchiveRequests(() => []);
        var handshake = Json(requests.PackedList(null));
        Assert.Equal(JsonValueKind.Null, handshake.GetProperty("archives").ValueKind);   // „noch nicht geholt“
        Assert.Equal(JsonValueKind.Null, handshake.GetProperty("error").ValueKind);
        Assert.Equal(0, Json(requests.PackedList([])).GetProperty("archives").GetArrayLength());
    }

    // ── geschlossener Index ins Protokoll, einmal je Typ ──────────────────────────────────────────────

    [Fact]
    public void Geschlossener_Index_kommt_einmal_je_Typ_ins_Protokoll()
    {
        var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var log = new List<string>();
        var requests = new ArchiveRequests(() => [bed.Index], log.Add);
        bed.Index.Dispose();
        try
        {
            requests.Search(Find("Placement"));
            requests.Search(Find("Placement"));
            requests.Raw(new ArchiveRawRequest(MainKey, 0));
            Assert.Equal(2, log.Count);
            Assert.Contains("archive-search", log[0], StringComparison.Ordinal);
            Assert.Contains("ObjectDisposedException", log[0], StringComparison.Ordinal);
            Assert.Contains("archive-raw", log[1], StringComparison.Ordinal);
        }
        finally
        {
            bed.Dispose();
        }
    }

    // ── nur bekannte Verweigerungstexte an die Seite ─────────────────────────────────────────────────

    [Fact]
    public void Nur_eigene_Verweigerungen_gehen_an_die_Seite()
    {
        Assert.Equal(ArchivePacker.EmptyRefusal, ArchiveRequests.RefusalText(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.Empty))));
        Assert.Equal(ArchivePacker.FutureRefusal, ArchiveRequests.RefusalText(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.Future))));
        Assert.Equal(ArchiveWorker.NotRunningText, ArchiveRequests.RefusalText(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.NotRunning))));
        Assert.Equal(PackedArchive.UnderClaudeError, ArchiveRequests.RefusalText(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.UnderClaudeZip))));
        const string space = "Zu wenig Platz: Für das Aufräumen des Index werden 3,5 GB gebraucht.";
        Assert.Equal(space, ArchiveRequests.RefusalText(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.IndexSpace, (3L << 30) + (500L << 20)))));
        Assert.Null(ArchiveRequests.RefusalText(new InvalidOperationException("Collection was modified; enumeration operation may not execute.")));
        Assert.Null(ArchiveRequests.RefusalText(new InvalidOperationException(space)));   // der Wortlaut allein zählt nicht
    }

    // ── Speichern nach dem Verschieben einmal wiederholen ────────────────────────────────────────────

    [Fact]
    public void Speichern_wird_einmal_wiederholt()
    {
        var calls = 0;
        Assert.Null(ArchiveConfigEdit.SaveWithRetry(() => ++calls == 1 ? "gesperrt" : null));
        Assert.Equal(2, calls);
        calls = 0;
        Assert.Equal("gesperrt", ArchiveConfigEdit.SaveWithRetry(() => { calls++; return "gesperrt"; }));
        Assert.Equal(2, calls);
        Assert.Contains(@"G:\Neu", HostTexts.ArchiveMovedNotSaved(@"G:\Neu", "gesperrt"), StringComparison.Ordinal);
    }

    // ── Rohdaten eines unbekannten Agenten ───────────────────────────────────────────────────────────

    [Fact]
    public void Rohdaten_eines_unbekannten_Agenten_wie_bei_der_Ansicht()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Rohfisch", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);
        var raw = Json(requests.Raw(new ArchiveRawRequest($"{S}/fehlt", 0)));
        Assert.Equal(ArchiveRequests.UnknownAgentText, raw.GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, Json(requests.Raw(new ArchiveRawRequest(MainKey, 0))).GetProperty("error").ValueKind);
    }

    // ── Workflow-Name in der Trefferzeile, Projekt und Branch im Kopf ────────────────

    [Fact]
    public void Treffer_nennen_den_Workflow_und_der_Kopf_Projekt_und_Branch()
    {
        using var bed = new IndexBed(ArchiveTree.Family());
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        var hits = Json(requests.Search(Find("Prüfe"))).GetProperty("hits").EnumerateArray().ToList();
        var w2 = Assert.Single(hits, h => h.GetProperty("key").GetString()!.EndsWith("/w2", StringComparison.Ordinal));
        Assert.Equal("review-branch", w2.GetProperty("workflowName").GetString());
        var main = Assert.Single(hits, h => h.GetProperty("key").GetString() == MainKey);
        Assert.Equal(JsonValueKind.Null, main.GetProperty("workflowName").ValueKind);

        var head = Json(requests.Agent(new ArchiveAgentRequest(MainKey, null))).GetProperty("agent");
        Assert.Equal(@"C:\Projekte\Demo", head.GetProperty("project").GetString());
        Assert.Equal("feature/lader", head.GetProperty("branch").GetString());   // letzter gitBranch der Zeilen
    }

    [Fact]
    public void Branch_des_Agenten_aus_seinen_Zeilen_sonst_aus_der_Hauptsitzung()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            User("Los geht's.", "2026-11-01T09:00:00Z"),
            Line(new { type = "assistant", message = new { model = "claude-test-model", role = "assistant", content = new object[] { new { type = "text", text = "Ok." } } }, timestamp = "2026-11-01T09:00:01Z", gitBranch = "feature/haupt" }));
        // a1 ohne gitBranch in seinen Zeilen (der Text nennt es nur im Inhalt); a2 mit eigenem, zuletzt gewechseltem Branch.
        bed.Tree.Agent("a1", null, ArchiveTree.Text("Im Text steht \"gitBranch\":\"falsch\" nur als Inhalt.", "2026-11-01T09:01:00Z"));
        bed.Tree.Agent("a2", null,
            User("Auftrag", "2026-11-01T09:02:00Z"),
            Line(new { type = "assistant", message = new { model = "claude-test-model", role = "assistant", content = new object[] { new { type = "text", text = "Fertig." } } }, timestamp = "2026-11-01T09:02:01Z", gitBranch = "feature/kind" }),
            ArchiveTree.Text("Nachtrag ohne Branch.", "2026-11-01T09:02:02Z"));
        bed.UpdateAll();
        var requests = new ArchiveRequests(() => [bed.Index]);

        string? BranchOf(string key) =>
            Json(requests.Agent(new ArchiveAgentRequest(key, null))).GetProperty("agent").GetProperty("branch").GetString();
        Assert.Equal("feature/haupt", BranchOf(MainKey));
        Assert.Equal("feature/haupt", BranchOf($"{S}/a1"));   // Rückgriff auf die Hauptsitzung
        Assert.Equal("feature/kind", BranchOf($"{S}/a2"));
    }
}
