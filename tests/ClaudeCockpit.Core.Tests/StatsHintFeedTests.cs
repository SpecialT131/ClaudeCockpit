// StatsHintFeedTests.cs – Stand der Hinweise im Ausgang des Dienstes „Statistik“
// Zweck: Eintritt (checkedAt null, veraltete Berichte fallen weg), Fehler mit dem letzten Stand, erster Durchgang, gone nur ohne Projekt in stats.db und ohne Ordner auf der Platte, „gesehen“ nur zu
//        Schlüsseln des letzten Berichts mit der gezeigten Stufe, „wieder zeigen“ nur zu vorhandenen Einträgen, Zustand der Liste,
//        ack, Vergleich mit der zuletzt gesendeten Zeile, nur gesperrte Liste, überlange Schlüssel. Nur Temp-Ordner.
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsHintFeedTests : IDisposable
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly DateOnly Recent = new(2026, 10, 22);
    private static readonly DateTimeOffset At = new(2026, 12, 1, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly HintProject A = new("F--A", @"F:\A");
    private static readonly HintProject B = new("F--B", null);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cockpit-feed-" + Guid.NewGuid().ToString("N"));

    private string SeenFile => Path.Combine(_dir, "hints-seen.json");

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }
        catch (IOException) { }
    }

    private static HintItem Item(string key, string dir = "F--A", string rule = "H9", string level = "info") =>
        new(key, dir, rule, level, "read", @"F:\A\x.md", "x.md", null, Today, [new HintDay(Today, 1)], null, null, null, null, null, null,
            false, null, 0, null);

    private static HintReport Report(params HintItem[] items) => new(Recent, [A, B], items);

    private static CentralStatsHintMessage Seen(long n, params (string Key, string Level)[] items) => new(n, "seen", items);

    private static CentralStatsHintMessage Restore(long n, params string[] keys) => new(n, "restore", [.. keys.Select(k => (k, "info"))]);

    private StatsHintFeed Feed(bool checkedOnce = true, params HintItem[] items)
    {
        var feed = new StatsHintFeed(StatsHintSeen.Load(SeenFile));
        feed.Entered(1, Recent);
        if (checkedOnce) Assert.True(feed.Checked(1, Report(items), ["F--A", "F--B"], firstPass: false, At));
        return feed;
    }

    // ---- Eintritt, Bericht, Fehler

    [Fact]
    public void Nach_dem_Eintritt_wird_geprueft_und_gesehene_bleiben()
    {
        var feed = Feed(items: Item("k1"));
        feed.Act(Seen(5, ("k1", "info")), Today);
        feed.Entered(2, Recent.AddDays(1));
        var o = feed.State();
        Assert.Null(o.CheckedAt);
        Assert.False(o.Failed);
        Assert.Empty(o.Items);
        Assert.Empty(o.Projects);
        Assert.Equal(Recent.AddDays(1), o.RecentFrom);
        var seen = Assert.Single(o.Seen);
        Assert.Equal((-1, false), (seen.P, seen.Gone));   // ohne Gegenprobe nie „nicht mehr vorhanden“
        Assert.Equal(5, o.Ack);
    }

    [Fact]
    public void Ein_Bericht_setzt_Zeit_Projekte_und_Meldungen()
    {
        var o = Feed(items: [Item("k1"), Item("k2", "", "H8")]).State();
        Assert.Equal(At, o.CheckedAt);
        Assert.Equal([A, B], o.Projects);
        Assert.Equal(["k1", "k2"], o.Items.Select(i => i.Key));
        Assert.False(o.FirstPass);
        Assert.Equal("ok", o.List);
        Assert.Equal(Recent, o.RecentFrom);
    }

    [Fact]
    public void Ein_Bericht_von_vor_dem_Eintritt_faellt_weg()
    {
        var feed = Feed(items: Item("k1"));
        feed.Entered(2, Recent);
        Assert.False(feed.Checked(1, Report(Item("k1")), null, false, At));
        Assert.False(feed.Failed(1));
        Assert.Null(feed.State().CheckedAt);
        Assert.False(feed.State().Failed);
        Assert.True(feed.Checked(2, Report(Item("k1")), null, false, At.AddMinutes(1)));
        Assert.Equal(At.AddMinutes(1), feed.State().CheckedAt);
    }

    [Fact]
    public void Fehler_zeigt_den_letzten_Stand_und_der_naechste_Bericht_nimmt_ihn_zurueck()
    {
        var feed = Feed(items: Item("k1"));
        Assert.True(feed.Failed(1));
        var o = feed.State();
        Assert.True(o.Failed);
        Assert.Equal(At, o.CheckedAt);
        Assert.Single(o.Items);
        Assert.True(feed.Checked(1, Report(), null, false, At));
        Assert.False(feed.State().Failed);
    }

    [Fact]
    public void Fehler_vor_der_ersten_Gegenprobe_bleibt_ohne_Zeit_und_der_Eintritt_hebt_ihn_auf()
    {
        var feed = Feed(checkedOnce: false);
        Assert.True(feed.Failed(1));
        Assert.True(feed.State().Failed);
        Assert.Null(feed.State().CheckedAt);
        feed.Entered(2, Recent);
        Assert.False(feed.State().Failed);
    }

    // ---- erster Durchgang

    [Fact]
    public void Bis_zum_ersten_fertigen_Durchgang_fehlen_die_Staende()
    {
        var feed = Feed(checkedOnce: false);
        Assert.True(feed.State().FirstPass);   // noch kein Durchgang fertig
        HintItem[] items = [Item("h1", rule: "H1"), Item("h2", rule: "H2"), Item("h4", rule: "H4"), Item("h5", rule: "H5"),
                            Item("h6", rule: "H6"), Item("h7", rule: "H7"), Item("h8", "", "H8"), Item("h9", rule: "H9"), Item("h15", rule: "H15")];
        feed.Checked(1, Report(items), null, firstPass: true, At);
        Assert.True(feed.State().FirstPass);
        Assert.Equal(["h2", "h8", "h9", "h15"], feed.State().Items.Select(i => i.Key));
        feed.Checked(1, Report(items), null, firstPass: false, At);
        Assert.False(feed.State().FirstPass);
        Assert.Equal(9, feed.State().Items.Count);
    }

    [Fact]
    public void Zahlen_zaehlen_nur_was_hinausgeht()
    {
        var feed = Feed(checkedOnce: false);
        HintItem[] items = [Item("a", rule: "H1", level: "warn"), Item("b", rule: "H2", level: "warn"), Item("c"), Item("d", "", "H8")];
        feed.Checked(1, Report(items), null, firstPass: true, At);
        Assert.Equal((1, 2), (feed.Warnings, feed.Infos));
        feed.Checked(1, Report(items), null, firstPass: false, At);
        Assert.Equal((2, 2), (feed.Warnings, feed.Infos));
    }

    // ---- gone

    private StatsHintFeed WithSeen(params (string Key, string Dir)[] entries)
    {
        var seen = StatsHintSeen.Load(SeenFile);
        Assert.True(seen.Mark([.. entries.Select(e => (Item(e.Key, e.Dir), "info"))], i => i.Dir.Length == 0 ? null : @"F:\" + i.Dir, Today));
        var feed = new StatsHintFeed(StatsHintSeen.Load(SeenFile));
        feed.Entered(1, Recent);
        return feed;
    }

    private static (string Key, int P, bool Gone)[] Rows(StatsHintFeed feed) => [.. feed.State().Seen.Select(s => (s.Entry.Key, s.P, s.Gone))];

    [Fact]
    public void Gone_nur_ohne_Projekt_und_ohne_Ordner_auf_der_Platte()
    {
        var feed = WithSeen(("a", "F--A"), ("b", "F--B"), ("disk", "F--Platte"), ("weg", "F--Weg"), ("all", ""));
        feed.Checked(1, Report(), ["F--A", "F--Platte"], firstPass: false, At);
        Assert.Equal([("a", 0, false), ("b", 1, false), ("disk", -1, false), ("weg", -1, true), ("all", -1, false)], Rows(feed));
    }

    [Fact]
    public void Gone_vergleicht_Ordner_ohne_Gross_und_Klein()
    {
        var feed = WithSeen(("a", "f--a"), ("disk", "f--platte"));
        feed.Checked(1, Report(), ["F--Platte"], firstPass: false, At);
        Assert.Equal([("a", 0, false), ("disk", -1, false)], Rows(feed));
    }

    [Fact]
    public void Gone_nie_im_ersten_Durchgang_und_nie_ohne_gelesene_Platte()
    {
        var feed = WithSeen(("weg", "F--Weg"));
        feed.Checked(1, Report(), [], firstPass: true, At);
        Assert.Equal([("weg", -1, false)], Rows(feed));
        feed.Checked(1, Report(), null, firstPass: false, At);   // Claudes Ordner ließ sich nicht lesen
        Assert.Equal([("weg", -1, false)], Rows(feed));
        feed.Checked(1, Report(), [], firstPass: false, At);
        Assert.Equal([("weg", -1, true)], Rows(feed));
    }

    // ---- Handlungen

    [Fact]
    public void Gesehen_merkt_die_gezeigte_Stufe_und_den_Ordner_des_letzten_Berichts()
    {
        var feed = Feed(items: [Item("k1", level: "warn"), Item("k2", ""), Item("k3", "F--B")]);
        Assert.Equal(HintActed.Saved, feed.Act(Seen(7, ("k1", "info"), ("k2", "info"), ("k3", "info")), Today));
        Assert.Equal(7, feed.State().Ack);
        Assert.Equal(3, feed.Entries);
        var e = StatsHintSeen.Load(SeenFile).Entries;
        Assert.Equal([("k1", "info", @"F:\A"), ("k2", "info", null), ("k3", "info", null)], e.Select(x => (x.Key, x.Level, x.Cwd)));
        Assert.All(e, x => Assert.Equal(Today, x.At));
        Assert.Equal(0, feed.State().Seen[0].P);
    }

    [Fact]
    public void Gesehen_nimmt_nur_Schluessel_des_letzten_Berichts()
    {
        var feed = Feed(items: Item("k1"));
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(1, ("fremd", "info")), Today));
        Assert.False(File.Exists(SeenFile));
        Assert.Equal(1, feed.State().Ack);   // verarbeitet ist sie trotzdem
        feed.Checked(1, Report(Item("k2")), null, false, At);
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(2, ("k1", "info")), Today));   // der vorige Bericht zählt nicht mehr
        Assert.Equal(HintActed.Saved, feed.Act(Seen(3, ("k1", "info"), ("k2", "info")), Today));
        Assert.Equal("k2", Assert.Single(feed.State().Seen).Entry.Key);
    }

    [Fact]
    public void Im_ersten_Durchgang_weggelassene_Meldungen_lassen_sich_nicht_abhaken()
    {
        var feed = Feed(checkedOnce: false);
        feed.Checked(1, Report(Item("h7", rule: "H7")), null, firstPass: true, At);
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(1, ("h7", "info")), Today));
    }

    [Fact]
    public void Ohne_Bericht_nimmt_gesehen_nichts_an()
    {
        var feed = Feed(checkedOnce: false);
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(9, ("k1", "info")), Today));
        Assert.Equal(9, feed.State().Ack);
    }

    [Fact]
    public void Schon_gesehen_aendert_nichts()
    {
        var feed = Feed(items: Item("k1"));
        Assert.Equal(HintActed.Saved, feed.Act(Seen(1, ("k1", "info")), Today));
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(2, ("k1", "info")), Today.AddDays(1)));
        Assert.Equal(2, feed.State().Ack);
    }

    [Fact]
    public void Wieder_zeigen_loescht_nur_vorhandene_Eintraege()
    {
        var feed = Feed(items: [Item("k1"), Item("k2")]);
        feed.Act(Seen(1, ("k1", "info"), ("k2", "info")), Today);
        Assert.Equal(HintActed.Nothing, feed.Act(Restore(2, "fremd"), Today));
        Assert.Equal(HintActed.Saved, feed.Act(Restore(3, "fremd", "k1"), Today));
        Assert.Equal("k2", Assert.Single(feed.State().Seen).Entry.Key);
        Assert.Equal("k2", Assert.Single(StatsHintSeen.Load(SeenFile).Entries).Key);
        Assert.Equal(3, feed.State().Ack);
    }

    [Fact]
    public void Wieder_zeigen_geht_auch_ohne_Bericht_und_fuer_Verwaiste()
    {
        var feed = WithSeen(("weg", "F--Weg"));
        Assert.Equal(HintActed.Saved, feed.Act(Restore(1, "weg"), Today));
        Assert.Empty(feed.State().Seen);
    }

    [Fact]
    public void Gesperrte_Datei_meldet_saveFailed_bis_zum_naechsten_gelungenen_Speichern()
    {
        var feed = Feed(items: [Item("k1"), Item("k2")]);
        feed.Act(Seen(1, ("k1", "info")), Today);
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(HintActed.Failed, feed.Act(Seen(2, ("k2", "info")), Today));
            Assert.Equal("saveFailed", feed.State().List);
            Assert.Single(feed.State().Seen);
            Assert.Equal(2, feed.State().Ack);
        }
        Assert.Equal(HintActed.Saved, feed.Act(Seen(3, ("k2", "info")), Today));
        Assert.Equal("ok", feed.State().List);
    }

    [Fact]
    public void Neuere_Fassung_und_unlesbare_Liste()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, """{"version":2,"entries":[{"key":"k1","dir":"F--A","level":"info","at":"2026-11-30"}]}""");
        var feed = Feed(items: [Item("k1"), Item("k2")]);
        Assert.Equal("newer", feed.State().List);
        Assert.Single(feed.State().Seen);   // verstandene Einträge gelten weiter
        var before = File.ReadAllBytes(SeenFile);
        Assert.Equal(HintActed.Failed, feed.Act(Seen(1, ("k2", "info")), Today));
        Assert.Equal(HintActed.Failed, feed.Act(Restore(2, "k1"), Today));
        Assert.Equal("newer", feed.State().List);
        Assert.Equal(before, File.ReadAllBytes(SeenFile));
        // nichts Bekanntes dabei: es gibt nichts zu speichern, also auch keinen Fehlschlag
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(3, ("fremd", "info")), Today));
        Assert.Equal(HintActed.Nothing, feed.Act(Restore(4, "fremd"), Today));

        File.WriteAllText(SeenFile, "kein JSON");
        var broken = new StatsHintFeed(StatsHintSeen.Load(SeenFile));
        Assert.Equal("unreadable", broken.State().List);
        Assert.Empty(broken.State().Seen);
    }

    [Fact]
    public void Nur_gesperrte_Liste_gilt_nicht_als_unlesbar_und_die_naechste_Gegenprobe_liest_sie()
    {
        StatsHintSeen.Load(SeenFile).Mark([(Item("k1"), "info")], _ => null, Today);
        StatsHintFeed feed;
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            feed = new StatsHintFeed(StatsHintSeen.Load(SeenFile, _ => { }));
            feed.Entered(1, Recent);
            Assert.True(feed.Checked(1, Report(Item("k1")), [], firstPass: false, At));
            Assert.Equal("ok", feed.State().List);   // die Leiste „liegt als .defekt daneben“ wäre falsch
            Assert.Empty(feed.State().Seen);
            Assert.Equal(HintActed.Failed, feed.Act(Seen(1, ("k1", "info")), Today));
            Assert.Equal("saveFailed", feed.State().List);
        }
        Assert.False(feed.Checked(9, Report(Item("k1")), [], firstPass: false, At));   // veraltet: liest nicht
        Assert.Empty(feed.State().Seen);
        Assert.True(feed.Checked(1, Report(Item("k1")), [], firstPass: false, At));
        Assert.Equal("ok", feed.State().List);
        Assert.Equal("k1", Assert.Single(feed.State().Seen).Entry.Key);
        Assert.Equal(HintSeenState.Ok, feed.ListState);
    }

    [Fact]
    public void Nur_gesperrte_Liste_ist_fuer_das_Protokoll_nicht_unlesbar()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SeenFile, "kein JSON");
        StatsHintFeed feed;
        using (new FileStream(SeenFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            feed = new StatsHintFeed(StatsHintSeen.Load(SeenFile, _ => { }));
        Assert.False(feed.ListUnreadable);
        feed.Entered(1, Recent);
        feed.Checked(1, Report(), [], firstPass: false, At);
        Assert.True(feed.ListUnreadable);   // jetzt gelesen: wirklich defekt
        Assert.Equal("unreadable", feed.State().List);
    }

    [Fact]
    public void Meldungen_mit_ueberlangem_Schluessel_gehen_nicht_hinaus()
    {
        var longKey = new string('k', 4097);
        var limit = new string('k', 4096);
        var feed = Feed(items: [Item(longKey), Item(limit), Item("k1", level: "warn")]);
        Assert.Equal([limit, "k1"], feed.State().Items.Select(i => i.Key));
        Assert.Equal((1, 1), (feed.Warnings, feed.Infos));
        Assert.Equal(HintActed.Nothing, feed.Act(Seen(1, (longKey, "info")), Today));
        Assert.Equal(HintActed.Saved, feed.Act(Seen(2, (limit, "info")), Today));
    }

    // ---- Zeile

    [Fact]
    public void Zeile_nur_bei_Aenderung_und_nach_Handlung_oder_Eintritt_immer()
    {
        var feed = Feed(items: Item("k1"));
        var first = feed.Line(always: false);
        Assert.NotNull(first);
        Assert.Equal("central-stats-hints", JsonDocument.Parse(first).RootElement.GetProperty("type").GetString());
        Assert.Null(feed.Line(always: false));
        Assert.Equal(first, feed.Line(always: true));
        Assert.Null(feed.Line(always: false));
        feed.Checked(1, Report(Item("k1")), ["F--A", "F--B"], firstPass: false, At.AddSeconds(60));
        Assert.NotNull(feed.Line(always: false));   // neue Uhrzeit
    }
}
