// ArchiveIndexTests.cs – FTS5-Index je Ablageort: Suche, Fundstellen im Strang, inkrementelles
//                        Nachführen, Neuaufbau, Entfernen, Lesen während des Schreibens, Vollständigkeit
// Stand: 2026-11-20
using System.Text;
using ClaudeCockpit.Core.Archive;
using Microsoft.Data.Sqlite;
using static ClaudeCockpit.Core.Tests.ArchiveTree;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArchiveIndexTests
{
    private const string S = ArchiveTree.Session;
    private static readonly string MainKey = $"{S}/main";
    private static readonly ArchiveFilter All = new(null, null, null);

    [Fact]
    public void Teilwort_mitten_im_Wort()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Bitte AgentWindowPlacement prüfen.", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        Assert.Equal([MainKey], bed.Keys("lacement"));
        Assert.Equal([MainKey], bed.Keys("Placement"));
        Assert.Empty(bed.Keys("lacementX"));
    }

    [Fact]
    public void Gross_klein_egal()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Die ÄPFEL und das AgentWindowPlacement", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        Assert.Equal([MainKey], bed.Keys("PLACEMENT"));
        Assert.Equal([MainKey], bed.Keys("äpfel"));
        Assert.Equal([MainKey], bed.Keys("Äpfel"));
    }

    [Fact]
    public void Schraegstrich_und_Backslash_gleich()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(ToolUse("toolu_r1", "Read", new { file_path = @"C:\src\Core\Lader.cs" }, "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        Assert.Equal([MainKey], bed.Keys("src/core/lader"));
        Assert.Equal([MainKey], bed.Keys(@"src\Core\Lader"));
        Assert.Equal([MainKey], bed.Keys(@"C:\src/core"));
    }

    [Fact]
    public void Zwei_Woerter_nur_im_selben_Ereignis()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Wort alphawort hier", "2026-11-01T09:00:00Z"), ArchiveTree.Text("und betawort dort", "2026-11-01T09:00:01Z"));
        bed.Tree.Agent("a1", null, User("alphawort und betawort zusammen", "2026-11-01T09:01:00Z"));
        bed.UpdateAll();

        Assert.Equal([$"{S}/a1"], bed.Keys("alphawort betawort"));
        Assert.Equal(2, bed.Keys("betawort").Count);
    }

    [Fact]
    public void Phrase_findet_genaue_Folge()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Lader und Übung", "2026-11-01T09:00:00Z"));
        bed.Tree.Agent("a1", null, User("Übung und Lader", "2026-11-01T09:01:00Z"));
        bed.UpdateAll();

        Assert.Equal([MainKey], bed.Keys("\"und Übung\""));
        Assert.Equal(2, bed.Keys("und Übung").Count);
    }

    [Fact]
    public void Umlaut_wird_nicht_umgeschrieben()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Äpfel und Straße", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        Assert.Empty(bed.Keys("aepfel"));
        Assert.Empty(bed.Keys("strasse"));
        Assert.Equal([MainKey], bed.Keys("äpf"));
        Assert.Equal([MainKey], bed.Keys("straße"));
    }

    [Fact]
    public void Kurzer_Begriff_ergibt_keine_Suche()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("ab abc", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        var page = bed.Index.Search(ArchiveQuery.Parse("ab"), All, null);
        Assert.Empty(page.Hits);
        Assert.Null(page.Next);
    }

    public static TheoryData<string> Sonderzeichen() =>
    [
        "foo-bar", "foo:bar", "foo*bar", "(foo)", "^foo", "AND", "NEAR", "NEAR(foo bar)", "\"OR NOT\"", "-foo", "foo\"bar",
        "😀😀😀", @"C:\x\y", "{a}", "'q'", "*", "\"", "a\"\"b", "x AND", "\"\"\"",
    ];

    [Theory, MemberData(nameof(Sonderzeichen))]
    public void Sonderzeichen_im_Begriff_ergeben_keinen_Syntaxfehler(string term)
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("x foo-bar foo:bar foo*bar (foo) ^foo AND NEAR NEAR(foo bar) OR NOT -foo 😀😀😀 C:\\x\\y {a} 'q' x AND",
            "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        var query = ArchiveQuery.Parse(term);
        var page = bed.Index.Search(query, All, null);
        if (query.Error is null && !query.IsEmpty) Assert.Equal([MainKey], page.Hits.Select(h => h.AgentKey));
        else Assert.Empty(page.Hits);
    }

    [Fact]
    public void Api_request_wird_nicht_gefunden()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(
            Line(new { type = "api-request", body = "Systemprompt mit apiwortnurhier und viel Text darum herum" }),
            Line(new { type = "api-request-blob", data = "apiwortnurhier apiwortnurhier apiwortnurhier" }),
            User("normaler Text", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        Assert.Empty(bed.Keys("apiwortnurhier"));
        Assert.Equal([MainKey], bed.Keys("normaler"));
    }

    [Fact]
    public void Nur_Standard_Anhang_zaehlt_getrennt()
    {
        using var bed = new IndexBed();
        var instructions = Line(new { type = "attachment", attachment = new { type = "instructions", content = "Aus CLAUDE.md: regelwort gilt." }, timestamp = "2026-11-01T09:00:00Z" });
        bed.Tree.Main(instructions, User("Hallo", "2026-11-01T09:00:01Z"));
        bed.Tree.Agent("a1", null, instructions, User("Auch im Text: regelwort", "2026-11-01T09:01:00Z"));
        bed.Tree.Agent("a2", null, Line(new { type = "attachment", attachment = new { type = "hook_success", content = "Hook meldet regelwort" }, timestamp = "2026-11-01T09:02:00Z" }));
        bed.UpdateAll();

        var page = bed.Search("regelwort");
        Assert.Equal([$"{S}/a2", $"{S}/a1"], page.Hits.Select(h => h.AgentKey));
        Assert.Equal(1, page.StandardOnlyAgents);
        Assert.Empty(page.StandardOnly);   // Liste erst auf Anfrage
        Assert.Equal([MainKey], bed.Index.StandardOnly(ArchiveQuery.Parse("regelwort"), All, null).Select(h => h.AgentKey));
        Assert.True(page.Hits.Single(h => h.AgentKey == $"{S}/a2").Kinds.HasFlag(ArchiveHitKinds.Attachment));
    }

    [Fact]
    public void Neueste_zuerst_und_200_Agenten_je_Seite()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Start", "2026-11-01T08:00:00Z"));
        var start = DateTimeOffset.Parse("2026-11-01T09:00:00Z");
        for (var i = 0; i < 250; i++)
        {
            var ts = start.AddMinutes(i).ToString("o");
            // zwei passende Zeilen je Agent, damit Blöcke mitten in einem Agenten enden
            bed.Tree.Agent($"p{i:D3}", null, User($"seitenwort {i}", ts), ArchiveTree.Text($"seitenwort nochmal {i}", ts));
        }
        bed.UpdateAll();
        bed.Index.BlockSize = 7;   // viele Blöcke

        var first = bed.Search("seitenwort");
        Assert.Equal(200, first.Hits.Count);
        Assert.Equal($"{S}/p249", first.Hits[0].AgentKey);
        Assert.Equal(start.AddMinutes(249), first.Hits[0].Newest);
        Assert.Equal(first.Hits.OrderByDescending(h => h.Newest).Select(h => h.AgentKey), first.Hits.Select(h => h.AgentKey));
        Assert.NotNull(first.Next);

        var second = bed.Index.Search(ArchiveQuery.Parse("seitenwort"), All, first.Next);
        Assert.Equal(50, second.Hits.Count);
        Assert.Null(second.Next);
        var all = first.Hits.Concat(second.Hits).Select(h => h.AgentKey).ToList();
        Assert.Equal(250, all.Distinct().Count());
        Assert.Equal(2, second.Hits[^1].Events);
        Assert.Equal($"{S}/p000", second.Hits[^1].AgentKey);

        // Gleiches Ergebnis mit großen Blöcken
        bed.Index.BlockSize = 5000;
        var big = bed.Search("seitenwort");
        Assert.Equal(first.Hits.Select(h => h.AgentKey), big.Hits.Select(h => h.AgentKey));
    }

    [Fact]
    public void Filter_Projekt_und_Zeitraum()
    {
        using var bed = new IndexBed();
        var oct = Local(2026, 10, 5, 12);
        var nov = Local(2026, 11, 3, 12);
        bed.Tree.Main(User("filterwort im Demo-Projekt", oct.ToString("o")), ArchiveTree.Text("filterwort später", nov.ToString("o")));
        WriteSession(bed.Tree, "C--Projekte-Andere", "6e1d0c2b-aaaa-4bbb-8ccc-000000000002",
            Line(new { type = "user", message = new { role = "user", content = "filterwort anderswo" }, timestamp = nov.ToString("o"), cwd = @"C:\Projekte\Andere" }));
        bed.UpdateAll();

        Assert.Equal(2, bed.Search("filterwort").Hits.Count);
        var demo = bed.Index.Search(ArchiveQuery.Parse("filterwort"), new ArchiveFilter(@"C:\Projekte\Demo", null, null), null);
        Assert.Equal([MainKey], demo.Hits.Select(h => h.AgentKey));
        Assert.Equal(@"C:\Projekte\Demo", demo.Hits[0].Project);

        var october = bed.Index.Search(ArchiveQuery.Parse("filterwort"), new ArchiveFilter(null, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), null);
        var hit = Assert.Single(october.Hits);
        Assert.Equal(MainKey, hit.AgentKey);
        Assert.Equal(1, hit.Events);
        Assert.Equal(oct, hit.Newest);

        Assert.Single(bed.Index.Search(ArchiveQuery.Parse("filterwort"), new ArchiveFilter(null, new DateOnly(2026, 11, 3), new DateOnly(2026, 11, 3)), null).Hits,
            h => h.AgentKey.StartsWith("6e1d", StringComparison.Ordinal));

        // Sitzungsliste ohne Suchbegriff: neueste oben, mit Filter
        var sessions = bed.Index.Sessions(All, null);
        Assert.Equal(2, sessions.Rows.Count);
        Assert.Equal([S, "6e1d0c2b-aaaa-4bbb-8ccc-000000000002"], sessions.Rows.Select(r => r.SessionId).OrderBy(x => x));
        // Zentrale: Claudes Projektordner aus stem je Zeile.
        Assert.Equal([(S, ArchiveTree.Project), ("6e1d0c2b-aaaa-4bbb-8ccc-000000000002", "C--Projekte-Andere")],
                     sessions.Rows.Select(r => (r.SessionId, r.ProjectDir)).OrderBy(x => x.SessionId));
        Assert.Equal([S], bed.Index.Sessions(new ArchiveFilter(@"C:\Projekte\Demo", null, null), null).Rows.Select(r => r.SessionId));
        Assert.Empty(bed.Index.Sessions(new ArchiveFilter(null, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)), null).Rows);
    }

    [Fact]
    public void Inkrementell_nur_neue_Zeilen()
    {
        using var bed = new IndexBed();
        var path = Path.Combine(bed.Tree.Root, bed.Tree.MainRel);
        bed.Tree.Main(User("erstewort", "2026-11-01T09:00:00Z"), ArchiveTree.Text("zweitewort", "2026-11-01T09:00:01Z"));
        var first = bed.UpdateAll();
        Assert.Equal(2, first.Events);

        File.AppendAllText(path, ArchiveTree.Text("drittewort", "2026-11-01T09:00:02Z") + "\n");
        var second = bed.Index.Update([bed.Tree.MainRel], CancellationToken.None);
        Assert.Equal(1, second.Events);
        Assert.Equal(3L, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal(1, Assert.Single(bed.Search("erstewort").Hits).Events);
        Assert.Equal([MainKey], bed.Keys("drittewort"));

        // Nichts Neues: nichts gelesen
        Assert.Equal(0, bed.Index.Update([bed.Tree.MainRel], CancellationToken.None).Events);
    }

    [Fact]
    public void Halbe_letzte_Zeile_wird_beim_Wachsen_neu_gelesen()
    {
        using var bed = new IndexBed();
        var path = Path.Combine(bed.Tree.Root, bed.Tree.MainRel);
        var whole = ArchiveTree.Text("ganzezeile vollstaendigwort", "2026-11-01T09:00:01Z");
        var cut = whole.IndexOf("vollstaendigwort", StringComparison.Ordinal) + 5;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, User("vorher", "2026-11-01T09:00:00Z") + "\n" + whole[..cut]);
        bed.UpdateAll();
        // Die halbe Zeile steht als Rohtext im Index, das ganze Wort noch nicht.
        Assert.Empty(bed.Keys("vollstaendigwort"));
        Assert.Equal([MainKey], bed.Keys("ganzezeile"));

        File.AppendAllText(path, whole[cut..] + "\n" + ArchiveTree.Text("danach", "2026-11-01T09:00:02Z") + "\n");
        bed.Index.Update([bed.Tree.MainRel], CancellationToken.None);

        Assert.Equal(1, Assert.Single(bed.Search("vollstaendigwort").Hits).Events);
        Assert.Equal(3L, bed.Scalar("SELECT count(*) FROM ev;"));
        Assert.Equal([1L, 2L, 3L], bed.Column("SELECT line FROM ev ORDER BY id;"));
        // Kein halber Rest im Index: Die Zeilen der halben Zeile sind ersetzt, nicht ergänzt.
        Assert.Equal(1, Assert.Single(bed.Search("ganzezeile").Hits).Events);
        Assert.Equal(1, Assert.Single(bed.Search("\"ganzezeile vollstaendigwort\"").Hits).Events);
    }

    [Fact]
    public void Neue_Fassung_indiziert_die_Datei_neu()
    {
        using var bed = new IndexBed();
        var path = Path.Combine(bed.Tree.Root, bed.Tree.MainRel);
        bed.Tree.Main(User("altwort eins", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        // Die Übernahme benennt die alte Kopie zur Fassung um und legt die neue an ihren Platz (ArchiveCopy).
        var version = $@"{Project}\{S}{ArchiveSync.VersionMarker}20261101-100000.jsonl";
        File.Move(path, Path.Combine(bed.Tree.Root, version));
        bed.Tree.Main(User("neuwort eins", "2026-11-01T10:00:00Z"));
        bed.Index.Update([version, bed.Tree.MainRel], CancellationToken.None);

        Assert.Equal([$"{S}/main#20261101-100000"], bed.Keys("altwort"));
        Assert.Equal([MainKey], bed.Keys("neuwort"));
        Assert.True(bed.Search("altwort").Hits[0].OlderVersion);
        Assert.Equal(2, bed.Search("eins").Hits.Count);
    }

    [Fact]
    public void Neuaufbau_ergibt_gleiche_Treffer()
    {
        using var bed = new IndexBed(Family());
        bed.Tree.Write(@"tool-results\q8w2e4r6t.txt", "ausgabewort in der Datei");
        // Journal eines Laufs ohne Workflow-Agenten: wird nie gelesen, muss aber als gesehen zählen.
        bed.Tree.Write(@"subagents\workflows\wf_r2\journal.jsonl", "{\"type\":\"launched\"}\n");
        bed.FillFiles();
        bed.UpdateAll();
        string[] terms = ["Auftrag", "Lader", "Erledigt", "ZWEI", "ausgabewort", "Prüfe", "toolu_c4"];
        var before = terms.Select(t => Describe(bed.Index, t)).ToList();
        Assert.Equal(1.0, bed.Index.Completeness);

        bed.Index.Rebuild(CancellationToken.None);

        Assert.Equal(before, terms.Select(t => Describe(bed.Index, t)).ToList());
        Assert.Equal(1.0, bed.Index.Completeness);
    }

    [Fact]
    public void Vorkommen_in_Werkzeugausgabe_einzeln_gezaehlt()
    {
        using var bed = new IndexBed();
        var saved = $@"C:\Users\demo\.claude\projects\{Project}\{S}\tool-results\b77k1x.txt";
        bed.Tree.Main(
            User("Bitte nadel suchen", "2026-11-01T09:00:00Z"),
            ToolUse("toolu_b1", "Bash", new { command = "grep -r nadel ." }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_b1", $"<persisted-output>\nOutput too large (52.3KB). Full output saved to: {saved}\n\nPreview (first 2KB):\nnadel\n</persisted-output>", null, "2026-11-01T09:00:02Z"),
            ArchiveTree.Text("Fertig.", "2026-11-01T09:00:03Z"));
        var output = new StringBuilder();
        for (var i = 0; i < 40; i++) output.Append("Zeile ").Append(i).Append(": NADEL gefunden\n");
        bed.Tree.Write(@"tool-results\b77k1x.txt", output.ToString());
        bed.UpdateAll();

        var view = bed.Index.OpenAgent(MainKey, ArchiveQuery.Parse("nadel"))!;
        var bash = Assert.Single(view.Items, i => i.Title == "Bash");
        Assert.Equal(40 + 1 + 1, view.Occurrences.Count(o => o.Item == bash.Id));   // Datei, Vorschau, Befehl
        Assert.Equal(1, view.Occurrences.Count(o => o.Item == 0));                   // Auftrag
        Assert.Equal(43, bed.Index.CountOccurrences(MainKey, ArchiveQuery.Parse("nadel")));
        Assert.Equal(view.Occurrences.OrderBy(o => o.Item).ThenBy(o => o.Part).ThenBy(o => o.Start), view.Occurrences);

        // Jede Fundstelle zeigt in ihrem Teil auf den Begriff.
        foreach (var group in view.Occurrences.GroupBy(o => o.Item))
        {
            var parts = bed.Index.ItemParts(MainKey, group.Key);
            foreach (var o in group) Assert.Equal("nadel", parts[o.Part].Substring(o.Start, o.Length), ignoreCase: true);
        }
        Assert.Contains(bed.Index.RawLines(MainKey, bash.Id), l => l.Contains("\"toolu_b1\"") && l.Contains("grep -r"));
        Assert.Contains(bed.Index.RawLines(MainKey, bash.Id), l => l.Contains("Zeile 39: NADEL"));
    }

    [Fact]
    public void Fundstellen_geteilter_Bloecke_fallen_dem_richtigen_Eintrag_zu()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Another Claude session sent a message: <teammate-message teammate_id=\"alpha\" summary=\"A\">postwort eins</teammate-message>\n<teammate-message teammate_id=\"beta\" summary=\"B\">postwort zwei postwort</teammate-message>", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();

        var q = ArchiveQuery.Parse("postwort");
        var view = bed.Index.OpenAgent(MainKey, q)!;
        Assert.Equal(2, view.Items.Count);
        Assert.Equal([1, 2], view.Items.Select(i => view.Occurrences.Count(o => o.Item == i.Id)));
        // Stelle im Teiltext: jede Fundstelle zeigt auf den Begriff, und sie liegt im Text ihres Eintrags.
        foreach (var o in view.Occurrences)
        {
            var part = bed.Index.ItemParts(MainKey, o.Item)[o.Part];
            Assert.Equal("postwort", part.Substring(o.Start, o.Length));
            var body = view.Items[o.Item].Text;
            var at = part.IndexOf(body, StringComparison.Ordinal);
            Assert.InRange(o.Start, at, at + body.Length - o.Length);
        }
        Assert.Equal(3, bed.Index.CountOccurrences(MainKey, q));
    }

    [Fact]
    public void Fundstelle_tief_in_riesiger_Zeile_wird_gefunden()
    {
        using var bed = new IndexBed();
        var big = new StringBuilder();
        while (big.Length < 3_000_000) big.Append("Zeile mit Füllwörtern ohne den Begriff\n");
        var deep = big.Length;
        big.Append("hier tiefwort am Ende\n");
        bed.Tree.Main(
            ToolUse("toolu_g1", "Bash", new { command = "cat gross.log" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_g1", big.ToString(), null, "2026-11-01T09:00:02Z"));
        bed.UpdateAll();

        var q = ArchiveQuery.Parse("tiefwort");
        Assert.Equal([MainKey], bed.Keys("tiefwort"));
        var view = bed.Index.OpenAgent(MainKey, q)!;
        var o = Assert.Single(view.Occurrences);
        Assert.Equal(deep + "hier ".Length, o.Start);   // weit hinter Detail (6000 Zeichen) und jeder Kürzung der Anzeige
        Assert.Equal("tiefwort", bed.Index.ItemParts(MainKey, o.Item)[o.Part].Substring(o.Start, o.Length));
        Assert.Equal(1, bed.Index.CountOccurrences(MainKey, q));
    }

    [Fact]
    public void Besitzer_der_Ausgabe_folgt_den_Verweisen_und_Zaehlung_stimmt()
    {
        using var bed = new IndexBed();
        var saved = $@"C:\Users\demo\.claude\projects\{Project}\{S}\tool-results\t1.txt";
        bed.Tree.Main(
            ToolUse("toolu_t1", "Bash", new { command = "ls" }, "2026-11-01T09:00:01Z"),
            ToolResult("toolu_t1", $"<persisted-output>\nOutput too large. Full output saved to: {saved}\n</persisted-output>", null, "2026-11-01T09:00:02Z"));
        bed.Tree.Write(@"tool-results\t1.txt", "ausgabewort eins ausgabewort");
        bed.Tree.Write(@"tool-results\ohne.txt", "verwaistwort");   // ohne Verweis
        bed.UpdateAll();
        var q = ArchiveQuery.Parse("ausgabewort");
        Assert.Equal([MainKey], bed.Keys("ausgabewort"));
        Assert.Equal(2, bed.Index.CountOccurrences(MainKey, q));
        Assert.Equal(2, bed.Index.OpenAgent(MainKey, q)!.Occurrences.Count);

        // Neue Fassung: Die neue Datei verweist nicht mehr auf t1, die Fassung schon → t1 gehört der Fassung.
        var version = $@"{Project}\{S}{ArchiveSync.VersionMarker}20261101-100000.jsonl";
        File.Move(Path.Combine(bed.Tree.Root, bed.Tree.MainRel), Path.Combine(bed.Tree.Root, version));
        bed.Tree.Main(User("neu begonnen", "2026-11-01T10:00:00Z"));
        bed.Index.Update([version, bed.Tree.MainRel], CancellationToken.None);

        var older = $"{S}/main#20261101-100000";
        Assert.Equal([older], bed.Keys("ausgabewort"));
        Assert.Equal(2, bed.Index.CountOccurrences(older, q));
        Assert.Equal(2, bed.Index.OpenAgent(older, q)!.Occurrences.Count);
        Assert.Equal(0, bed.Index.CountOccurrences(MainKey, q));

        // Ohne Verweis: Treffer bei der Hauptsitzung, aber kein Strang zeigt die Datei – beide Zählungen 0.
        var orphan = ArchiveQuery.Parse("verwaistwort");
        Assert.Equal([MainKey], bed.Keys("verwaistwort"));
        Assert.Equal(bed.Index.OpenAgent(MainKey, orphan)!.Occurrences.Count, bed.Index.CountOccurrences(MainKey, orphan));
    }

    [Fact]
    public void Cursor_bleibt_ueber_ein_Nachfuehren_gueltig()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Start", "2026-11-01T08:00:00Z"));
        var start = DateTimeOffset.Parse("2026-11-01T09:00:00Z");
        for (var i = 0; i < 6; i++)
            bed.Tree.Agent($"c{i}", null, User($"cursorwort {i}", start.AddMinutes(i).ToString("o")));
        bed.UpdateAll();
        bed.Index.BlockSize = 2;
        var q = ArchiveQuery.Parse("cursorwort");
        var first = bed.Index.Search(q, All, null, maxAgents: 3);
        Assert.Equal([$"{S}/c5", $"{S}/c4", $"{S}/c3"], first.Hits.Select(h => h.AgentKey));

        // Nachführen: gezeigter Agent wächst, ein nicht gezeigter wird neu geschrieben (neue Fassung, neue rowids),
        // ein neuer Agent kommt dazu. agents wird dabei neu geschrieben.
        var c4 = Path.Combine(bed.Tree.Root, Project, S, "subagents", "agent-c4.jsonl");
        File.AppendAllText(c4, ArchiveTree.Text("cursorwort mehr", start.AddMinutes(30).ToString("o")) + "\n");
        var c1 = Path.Combine(bed.Tree.Root, Project, S, "subagents", "agent-c1.jsonl");
        var c1Version = $@"{Project}\{S}\subagents\agent-c1{ArchiveSync.VersionMarker}20261101-100000.jsonl";
        File.Move(c1, Path.Combine(bed.Tree.Root, c1Version));
        File.WriteAllText(c1, User("cursorwort neu geschrieben", start.AddMinutes(31).ToString("o")) + "\n");
        bed.Tree.Agent("c6", null, User("cursorwort ganz neu", start.AddMinutes(32).ToString("o")));
        bed.Index.Update(bed.Tree.Source.Files("").ToList(), CancellationToken.None);

        var seen = first.Hits.Select(h => h.AgentKey).ToList();
        var next = first.Next;
        while (next is not null)
        {
            var page = bed.Index.Search(q, All, next, maxAgents: 3);
            seen.AddRange(page.Hits.Select(h => h.AgentKey));
            next = page.Next;
        }
        Assert.Equal(seen.Count, seen.Distinct().Count());   // keine Doppel
        foreach (var i in new[] { 0, 1, 2 }) Assert.Contains($"{S}/c{i}", seen);   // keine Lücke
        Assert.Contains($"{S}/c6", seen);
        Assert.Contains($"{S}/c1#20261101-100000", seen);
    }

    [Fact]
    public void Nur_Standard_Anhang_begrenzt_und_seitenweise()
    {
        using var bed = new IndexBed();
        var instructions = Line(new { type = "attachment", attachment = new { type = "instructions", content = "CLAUDE.md mit claudewort" }, timestamp = "2026-11-01T09:00:00Z" });
        bed.Tree.Main(instructions);
        for (var i = 0; i < 7; i++) bed.Tree.Agent($"s{i}", null, instructions, User($"Auftrag {i}", "2026-11-01T09:01:00Z"));
        bed.UpdateAll();
        bed.Index.BlockSize = 2;
        var q = ArchiveQuery.Parse("claudewort");

        var all = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = bed.Index.Search(q, All, cursor, maxAgents: 3);
            Assert.Empty(page.Hits);
            Assert.InRange(page.StandardOnlyAgents, 1, 3);
            var list = bed.Index.StandardOnly(q, All, cursor, maxAgents: 3);
            Assert.Equal(page.StandardOnlyAgents, list.Count);
            Assert.All(list, h => Assert.Null(h.Snippet));
            all.AddRange(list.Select(h => h.AgentKey));
            cursor = page.Next;
            pages++;
        }
        while (cursor is not null);
        Assert.Equal(3, pages);
        Assert.Equal(8, all.Distinct().Count());
        Assert.Equal(8, all.Count);
    }

    [Fact]
    public void Standard_Agent_von_Seite_1_kommt_mit_echtem_Treffer_auf_Folgeseite()
    {
        // rowid-Folge (neueste zuerst): x-Standard, b, a, c, x-echt. Seite 1 (2 Agenten) zeigt b, a und zählt x nur mit
        // Standard-Treffer; der echte Treffer von x liegt hinter dem Rand und muss auf Seite 2 in die Hauptliste.
        using var bed = new IndexBed();
        bed.Tree.Main(User("Start", "2026-11-01T08:00:00Z"));
        bed.Tree.Agent("x", null, User("folgewort echt", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        foreach (var (id, minute) in new[] { ("c", 1), ("a", 2), ("b", 3) })
        {
            bed.Tree.Agent(id, null, User($"folgewort {id}", $"2026-11-01T09:0{minute}:00Z"));
            bed.UpdateAll();
        }
        var x = Path.Combine(bed.Tree.Root, Project, S, "subagents", "agent-x.jsonl");
        File.AppendAllText(x, Line(new { type = "attachment", attachment = new { type = "instructions", content = "CLAUDE.md: folgewort" }, timestamp = "2026-11-01T09:10:00Z" }) + "\n");
        bed.UpdateAll();

        var q = ArchiveQuery.Parse("folgewort");
        var first = bed.Index.Search(q, All, null, maxAgents: 2);
        Assert.Equal([$"{S}/b", $"{S}/a"], first.Hits.Select(h => h.AgentKey));
        Assert.Equal(1, first.StandardOnlyAgents);
        Assert.Equal([$"{S}/x"], bed.Index.StandardOnly(q, All, null, maxAgents: 2).Select(h => h.AgentKey));

        var second = bed.Index.Search(q, All, first.Next, maxAgents: 2);
        Assert.Equal([$"{S}/c", $"{S}/x"], second.Hits.Select(h => h.AgentKey).Order());
        Assert.Equal(1, second.Hits.Single(h => h.AgentKey == $"{S}/x").Events);   // nur der echte Treffer, der Standard-Treffer zählte schon
        Assert.Equal(0, second.StandardOnlyAgents);
        Assert.Null(second.Next);
    }

    [Fact]
    public void Suche_liest_keine_Rohzeilen_und_Ausschnitte_kommen_nach()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("Vorne viel Text und dann der Begriff ausschnittwort und hinten noch mehr Text dazu", "2026-11-01T09:00:00Z"));
        bed.Tree.Agent("a1", null, User("ausschnittwort", "2026-11-01T09:01:00Z"));
        bed.UpdateAll();
        var q = ArchiveQuery.Parse("ausschnittwort");

        var snippets = bed.Index.Snippets([MainKey, $"{S}/a1", $"{S}/fehlt"], q);
        Assert.Equal(2, snippets.Count);
        Assert.Contains("ausschnittwort", snippets[MainKey], StringComparison.Ordinal);
        Assert.Equal("ausschnittwort", snippets[$"{S}/a1"]);

        // Ohne Rohkopien bleibt die Trefferliste gleich: Search liest nur den Index.
        Directory.Delete(Path.Combine(bed.Tree.Root, Project), recursive: true);
        var page = bed.Search("ausschnittwort");
        Assert.Equal([$"{S}/a1", MainKey], page.Hits.Select(h => h.AgentKey));
        Assert.All(page.Hits, h => Assert.Null(h.Snippet));
        Assert.Empty(bed.Index.Snippets([MainKey], q));
    }

    [Fact]
    public void Zwischengespeicherter_Strang_gilt_nur_bis_zum_naechsten_Schreiben()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("alter Auftrag", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        bed.Index.OpenAgent(MainKey, null);
        Assert.Equal(["alter Auftrag"], bed.Index.ItemParts(MainKey, 0));

        var version = $@"{Project}\{S}{ArchiveSync.VersionMarker}20261101-100000.jsonl";
        File.Move(Path.Combine(bed.Tree.Root, bed.Tree.MainRel), Path.Combine(bed.Tree.Root, version));
        bed.Tree.Main(User("neuer Auftrag", "2026-11-01T10:00:00Z"), ArchiveTree.Text("neue Antwort", "2026-11-01T10:00:01Z"));
        bed.Index.Update([version, bed.Tree.MainRel], CancellationToken.None);

        // Ohne Erzeugungsnummer käme hier der Strang vor dem Nachführen mit nur einem Eintrag.
        Assert.Equal(["neue Antwort"], bed.Index.ItemParts(MainKey, 1));
        Assert.Contains(bed.Index.RawLines(MainKey, 1), l => l.Contains("neue Antwort", StringComparison.Ordinal));
    }

    [Fact]
    public void Entfernen_einer_Sitzung_entfernt_alle_Treffer()
    {
        using var bed = new IndexBed(Family());
        const string other = "6e1d0c2b-aaaa-4bbb-8ccc-000000000002";
        WriteSession(bed.Tree, Project, other, User("Auftrag in der zweiten Sitzung", "2026-11-02T09:00:00Z"));
        bed.UpdateAll();
        Assert.Contains(bed.Search("Auftrag").Hits, h => h.AgentKey.StartsWith(S, StringComparison.Ordinal));

        bed.Index.RemoveSessions([S]);

        Assert.Equal([$"{other}/main"], bed.Keys("Auftrag"));
        Assert.Null(bed.Index.Session(S));
        Assert.NotNull(bed.Index.Session(other));
        Assert.Equal([other], bed.Index.Sessions(All, null).Rows.Select(r => r.SessionId));
        Assert.Null(bed.Index.OpenAgent($"{S}/a1", null));
        Assert.Equal(0L, bed.Scalar($"SELECT count(*) FROM ev WHERE agent LIKE '{S}%';"));
        Assert.Equal(1L, bed.Scalar("SELECT count(*) FROM ev;"));
    }

    [Fact]
    public async Task Lesen_waehrend_geschrieben_wird()
    {
        using var bed = new IndexBed();
        bed.Tree.Main(User("altwort", "2026-11-01T09:00:00Z"));
        bed.UpdateAll();
        const string other = "6e1d0c2b-aaaa-4bbb-8ccc-000000000002";
        var rel = WriteSession(bed.Tree, Project, other, User("altwort und neuwort", "2026-11-02T09:00:00Z"));

        using var inside = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var progress = new SyncProgress(_ =>
        {
            inside.Set();
            release.Wait(TimeSpan.FromSeconds(20));
        });
        var writer = Task.Run(() => bed.Index.Update([rel], CancellationToken.None, progress));
        try
        {
            Assert.True(inside.Wait(TimeSpan.FromSeconds(20)));
            // Der Schreiber hält seine Transaktion offen; die Suche liest den alten Stand und wartet nicht.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.Empty(bed.Keys("neuwort"));
            Assert.Equal([MainKey], bed.Keys("altwort"));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
        }
        finally
        {
            release.Set();
        }
        await writer.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(writer.IsCompletedSuccessfully);
        Assert.Equal([$"{other}/main"], bed.Keys("neuwort"));
    }

    [Fact]
    public void Alte_Datenbank_bekommt_fehlende_Spalten_und_Tabellen()
    {
        using var tmp = new TempDir();
        var path = tmp.Combine("alt.db");
        using (var old = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            old.Open();
            using var cmd = old.CreateCommand();
            // Stand vor dem Index plus eine Tabelle indexed ohne die Spalten seen und lines
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                CREATE TABLE files(rel TEXT PRIMARY KEY, size INTEGER, mtime INTEGER, head BLOB, tail BLOB, versions INTEGER, srclen INTEGER);
                INSERT INTO files(rel, size, mtime, versions, srclen) VALUES('p\\x.jsonl', 10, 1, 0, 10);
                CREATE TABLE indexed(file TEXT PRIMARY KEY, bytes INTEGER);
                INSERT INTO indexed(file, bytes) VALUES('p\\x.jsonl', 5);
                """;
            cmd.ExecuteNonQuery();
        }

        using var store = ArchiveStore.OpenFile(path);
        Assert.Equal((long)ArchiveStore.SchemaVersion, Scalar(store.Connection, "PRAGMA user_version;"));
        Assert.Equal(1L, Scalar(store.Connection, "SELECT count(*) FROM pragma_table_info('indexed') WHERE name = 'seen';"));
        Assert.Equal(1L, Scalar(store.Connection, "SELECT count(*) FROM pragma_table_info('indexed') WHERE name = 'lines';"));
        Assert.Equal(5L, Scalar(store.Connection, "SELECT bytes FROM indexed;"));
        Assert.Equal(1L, Scalar(store.Connection, "SELECT count(*) FROM files;"));
        foreach (var table in new[] { "sessions", "agents", "ev", "outputs", "fts" })
            Assert.Equal(1L, Scalar(store.Connection, $"SELECT count(*) FROM sqlite_master WHERE name = '{table}';"));

        // Zweites Öffnen schreibt nichts mehr (user_version stimmt): geht auch, während ein anderer schreibt.
        using var writer = new SqliteConnection($"Data Source={path};Pooling=False");
        writer.Open();
        using var tx = writer.BeginTransaction();
        using (var w = writer.CreateCommand())
        {
            w.Transaction = tx;
            w.CommandText = "INSERT INTO files(rel, size) VALUES('p\\y.jsonl', 1);";
            w.ExecuteNonQuery();
        }
        using var second = ArchiveStore.OpenFile(path);
        Assert.Equal((long)ArchiveStore.SchemaVersion, Scalar(second.Connection, "PRAGMA user_version;"));
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [Fact]
    public void Vollstaendigkeit_waechst_bis_eins()
    {
        using var bed = new IndexBed(Family());
        bed.Tree.Write(@"subagents\agent-a9.jsonl", User("halbe Zeile ohne Ende", "2026-11-01T09:30:00Z") + "\n{\"type\":\"user\",\"mess");
        var other = WriteSession(bed.Tree, Project, "6e1d0c2b-aaaa-4bbb-8ccc-000000000002", User("zweite Sitzung", "2026-11-02T09:00:00Z"));
        var files = bed.Tree.Source.Files("").ToList();
        // Dateistand wie nach der Übernahme (ArchiveSync schreibt files)
        foreach (var rel in files)
            bed.Exec("INSERT INTO files(rel, size, mtime, versions, srclen) VALUES($a, $b, 0, 0, $b);",
                ("$a", rel), ("$b", new FileInfo(Path.Combine(bed.Tree.Root, rel)).Length));
        Assert.Equal(0.0, bed.Index.Completeness);

        // Ein Pfad nennt die Sitzung; nachgeführt werden alle ihre Protokolle.
        bed.Index.Update([other], CancellationToken.None);
        var part = bed.Index.Completeness;
        Assert.InRange(part, 0.01, 0.99);

        bed.Index.Update(files, CancellationToken.None);
        Assert.Equal(1.0, bed.Index.Completeness);
    }

    [Fact]
    public void Agent_oeffnen_liefert_Familie_Strang_und_Dateien()
    {
        using var bed = new IndexBed(Family());
        bed.UpdateAll();

        var view = bed.Index.OpenAgent($"{S}/a2", ArchiveQuery.Parse("Auftrag"))!;
        Assert.Equal([MainKey, $"{S}/a1", $"{S}/a2"], view.Path.Select(a => a.Key));
        Assert.Equal([$"{S}/a3"], view.Children.Select(a => a.Key));
        Assert.Equal("Auftrag toolu_c4", view.Items[0].Text);
        Assert.Equal(2, view.Occurrences.Count);   // „Auftrag toolu_c4“ und der Aufruf mit „Auftrag toolu_c5“
        Assert.Null(bed.Index.OpenAgent($"{S}/fehlt", null));
        Assert.Empty(bed.Index.OpenAgent($"{S}/a2", null)!.Occurrences);

        var session = bed.Index.Session(S)!;
        Assert.Equal("Lader prüfen und erklären", session.Title);
        Assert.Contains(session.Agents, a => a.Key == $"{S}/w1" && a.Role == AgentRole.WorkflowAgent);
        var row = Assert.Single(bed.Index.Sessions(All, null).Rows);
        Assert.Equal(@"C:\Projekte\Demo", row.Project);
        Assert.Equal("Lader prüfen und erklären", row.Title);
        Assert.Equal(7, row.Agents);
    }

    // --- Hilfen ---

    private static DateTimeOffset Local(int y, int m, int d, int h)
    {
        var local = new DateTime(y, m, d, h, 0, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static string WriteSession(ArchiveTree tree, string project, string session, params string[] lines)
    {
        var rel = $@"{project}\{session}.jsonl";
        var path = Path.Combine(tree.Root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
        return rel;
    }

    private static string Describe(ArchiveIndex index, string term)
    {
        var q = ArchiveQuery.Parse(term);
        var page = index.Search(q, All, null);
        return string.Join(";", page.Hits.Select(h => $"{h.AgentKey}:{h.Events}:{h.Kinds}")) + "|" +
               string.Join(";", index.StandardOnly(q, All, null).Select(h => h.AgentKey));
    }

    /// <summary>Meldet synchron im Thread des Schreibers (Progress&lt;T&gt; würde in den Threadpool posten).</summary>
    private sealed class SyncProgress(Action<ArchiveProgress> report) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => report(value);
    }
}

/// <summary>Index über einem ArchiveTree; die Datenbank in einem eigenen TempDir.</summary>
public sealed class ArchiveIndexPendingTests
{
    // Claude schreibt ein Protokoll neu (kürzer, anderer Anfang); die Übernahme legt die frühere Fassung
    // an und kopiert neu, dann bricht der Dienst ab, bevor er nachführt (report.Changed verloren). Unindexed muss die
    // Sitzung trotzdem nennen, sonst bliebe der alte Inhalt unter dem Namen der neuen Kopie im Index.
    [Fact]
    public void Neu_geschriebene_Quelle_nach_Abbruch_vor_dem_Index()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("claude", "projects");
        var folder = tmp.Combine("ort");
        var main = Path.Combine(projects, "C--P", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(main)!);
        File.WriteAllText(main, ArchiveTree.User("Altfisch in einer langen ersten Zeile", "2026-11-01T09:00:00Z") + "\n"
                                + ArchiveTree.User("Noch eine Zeile mit Altfisch", "2026-11-01T09:01:00Z") + "\n");
        File.SetLastWriteTimeUtc(main, new DateTime(2026, 11, 1, 9, 1, 0, DateTimeKind.Utc));
        var sync = new ArchiveSync(projects, new ArchiveLocations(folder, []), _ => 100L << 30, TimeProvider.System);
        var first = sync.Run(CancellationToken.None);
        using var store = ArchiveStore.Open(folder);
        using var index = new ArchiveIndex(store, new DirectorySource(store.SessionsRoot));
        index.Update(first.Changed.Values.Single(), CancellationToken.None);
        Assert.Single(Hits(index, "Altfisch"));

        File.WriteAllText(main, ArchiveTree.User("Neufisch", "2026-11-02T09:00:00Z") + "\n");
        File.SetLastWriteTimeUtc(main, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc));
        var second = sync.Run(CancellationToken.None);
        Assert.Equal(1, second.NewVersions);

        foreach (var session in index.SessionsInOrder(index.Unindexed())) index.Update(session, CancellationToken.None);

        Assert.Equal(@"s1/main", Assert.Single(Hits(index, "Neufisch")).AgentKey);
        var old = Assert.Single(Hits(index, "Altfisch"));
        Assert.True(old.OlderVersion);            // der alte Inhalt steht nur noch in der früheren Fassung
        Assert.Empty(index.Unindexed());
        Assert.Equal(1, index.Completeness);
    }

    // Nach einer Unterbrechung sucht Unindexed die Fassung nur neben Dateien mit Fassungen (kein voller Gang).
    [Fact]
    public void Nach_Unterbrechung_findet_Unindexed_die_Fassung_ohne_vollen_Gang()
    {
        using var tmp = new TempDir();
        var projects = tmp.Combine("claude", "projects");
        var folder = tmp.Combine("ort");
        var main = Path.Combine(projects, "C--P", "s1.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(main)!);
        File.WriteAllText(main, ArchiveTree.User("Altfisch in einer langen ersten Zeile", "2026-11-01T09:00:00Z") + "\n");
        File.SetLastWriteTimeUtc(main, new DateTime(2026, 11, 1, 9, 1, 0, DateTimeKind.Utc));
        var sync = new ArchiveSync(projects, new ArchiveLocations(folder, []), _ => 100L << 30, TimeProvider.System);
        var first = sync.Run(CancellationToken.None);
        using var store = ArchiveStore.Open(folder);
        var source = new CountingSource(new DirectorySource(store.SessionsRoot));
        using var index = new ArchiveIndex(store, source);
        index.Update(first.Changed.Values.Single(), CancellationToken.None);
        File.WriteAllText(main, ArchiveTree.User("Neufisch mit anderem Anfang und länger als vorher gelesen", "2026-11-02T09:00:00Z") + "\n");
        File.SetLastWriteTimeUtc(main, new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Utc));
        Assert.Equal(1, sync.Run(CancellationToken.None).NewVersions);
        source.FullScans = 0;

        var pending = index.Unindexed(fullScan: false);

        Assert.Equal(0, source.FullScans);
        Assert.Contains(pending, rel => rel.Contains(ArchiveSync.VersionMarker, StringComparison.Ordinal));
        foreach (var session in index.SessionsInOrder(pending)) index.Update(session, CancellationToken.None);
        Assert.Single(Hits(index, "Neufisch"));
        Assert.True(Assert.Single(Hits(index, "Altfisch")).OlderVersion);
    }

    private sealed class CountingSource(IArchiveSource inner) : IArchiveSource
    {
        public int FullScans { get; set; }
        public string Name => inner.Name;
        public IEnumerable<string> Files(string prefix)
        {
            if (prefix.Length == 0) FullScans++;
            return inner.Files(prefix);
        }
        public bool Exists(string rel) => inner.Exists(rel);
        public Stream Open(string rel) => inner.Open(rel);
        public long Length(string rel) => inner.Length(rel);
    }

    private static IReadOnlyList<AgentHit> Hits(ArchiveIndex index, string term) =>        index.Search(ArchiveQuery.Parse(term), new ArchiveFilter(null, null, null), null).Hits;

    // Archivdienst: nach einem Abbruch zwischen Übernahme und Nachführen findet Unindexed die Dateien, die der
    // Index noch nicht ganz gelesen hat; SessionsInOrder teilt sie je Sitzung in der Reihenfolge von Update.
    [Fact]
    public void Ungelesene_Dateien_und_Sitzungen_in_Zeitfolge()
    {
        using var bed = new IndexBed();
        const string p = ArchiveTree.Project;
        bed.Tree.WriteBeside("s1.jsonl", ArchiveTree.User("Erste Sitzung", "2026-11-02T09:00:00Z") + "\n");
        bed.Tree.WriteBeside("s2.jsonl", ArchiveTree.User("Zweite Sitzung", "2026-11-01T09:00:00Z") + "\n");
        bed.Tree.WriteBeside(@"s2\subagents\agent-a1.jsonl", ArchiveTree.User("Auftrag", "2026-11-01T09:01:00Z") + "\n");
        bed.Tree.WriteBeside(@"s2\subagents\agent-a1.meta.json", """{"agentType":"pruefer"}""");
        bed.FillFiles();
        bed.Exec("UPDATE files SET mtime = 200 WHERE rel = $a;", ("$a", $@"{p}\s1.jsonl"));
        bed.Exec("UPDATE files SET mtime = 100 WHERE rel = $a;", ("$a", $@"{p}\s2.jsonl"));

        var pending = bed.Index.Unindexed();

        Assert.Equal([$@"{p}\s1.jsonl", $@"{p}\s2.jsonl", $@"{p}\s2\subagents\agent-a1.jsonl"], pending);   // ohne .meta.json
        var sessions = bed.Index.SessionsInOrder([.. pending, $@"{p}\s2\subagents\agent-a1.meta.json", "ohne-projekt.jsonl",
            $@"{p}\s3.jsonl{ArchiveSync.PartSuffix}"]);
        Assert.Equal(2, sessions.Count);
        Assert.Equal([$@"{p}\s2.jsonl", $@"{p}\s2\subagents\agent-a1.jsonl", $@"{p}\s2\subagents\agent-a1.meta.json"], sessions[0]);
        Assert.Equal([$@"{p}\s1.jsonl"], sessions[1]);

        foreach (var session in sessions) bed.Index.Update(session, CancellationToken.None);

        Assert.Empty(bed.Index.Unindexed());
        Assert.Equal(1, bed.Index.Completeness);
        Assert.Single(bed.Keys("Erste"));
    }
}

internal sealed class IndexBed : IDisposable
{
    private readonly TempDir _db = new();

    public IndexBed(ArchiveTree? tree = null)
    {
        Tree = tree ?? new ArchiveTree();
        Store = ArchiveStore.Open(_db.Combine("ort"));
        Index = new ArchiveIndex(Store, Tree.Source);
    }

    public ArchiveTree Tree { get; }
    public ArchiveStore Store { get; }
    public ArchiveIndex Index { get; }

    public IndexReport UpdateAll() => Index.Update(Tree.Source.Files("").ToList(), CancellationToken.None);

    /// <summary>Dateistand wie nach der Übernahme (ArchiveSync schreibt files): jede Datei der Quelle mit ihrer Größe.</summary>
    public void FillFiles()
    {
        foreach (var rel in Tree.Source.Files(""))
            Exec("INSERT OR REPLACE INTO files(rel, size, mtime, versions, srclen) VALUES($a, $b, 0, 0, $b);",
                ("$a", rel), ("$b", new FileInfo(Path.Combine(Tree.Root, rel)).Length));
    }

    public SearchPage Search(string query) => Index.Search(ArchiveQuery.Parse(query), new ArchiveFilter(null, null, null), null);

    public IReadOnlyList<string> Keys(string query) => Search(query).Hits.Select(h => h.AgentKey).ToList();

    public object? Scalar(string sql)
    {
        using var cmd = Store.Connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public IReadOnlyList<long> Column(string sql)
    {
        using var cmd = Store.Connection.CreateCommand();
        cmd.CommandText = sql;
        using var reader = cmd.ExecuteReader();
        var list = new List<long>();
        while (reader.Read()) list.Add(reader.GetInt64(0));
        return list;
    }

    public void Exec(string sql, params (string Name, object Value)[] args)
    {
        using var cmd = Store.Connection.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        Index.Dispose();
        Store.Dispose();
        Tree.Dispose();
        _db.Dispose();
    }
}
