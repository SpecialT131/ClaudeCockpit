// MessageLogTests.cs – Einträge, Doppelte, Zustellstand
//                     mit Frist, Grenzen je Eintrag und gesamt, Ergebnis eines Laufs, Zeitleiste und Runden (RoundsFor)
// Stand: 2026-11-26
using ClaudeCockpit.Core.Messages;

namespace ClaudeCockpit.Core.Tests;

public sealed class MessageLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);
    private static readonly MessagePartyDto Main = new("main", "Haupt", null);
    private static readonly MessagePartyDto A1 = new("a1", "schreiber", null);
    private static readonly MessagePartyDto A2 = new("a2", "leser", null);
    private static readonly MessagePartyDto Du = new("user", "Du", null);

    private readonly MessageLog _log = new();

    private string Add(string kind = "follow-up", double at = 0, string text = "Bitte auch hell pruefen", bool tracks = true,
        MessagePartyDto? from = null, MessagePartyDto? to = null, string? summary = null, string? roundAgent = "a1",
        int? round = 2, bool inTimeline = true, string? session = "s1", string? dedup = null, string? control = null,
        string? runKey = null, MessageLog? log = null) =>
        (log ?? _log).Add(new MessageInput(kind, from ?? Main, to ?? A1, summary, text, T0.AddSeconds(at), control, tracks,
            inTimeline, roundAgent, round, runKey, session, dedup));

    private MessageItemDto Item(string id, MessageLog? log = null) =>
        (log ?? _log).Timeline("s1").Items.Single(i => i.Id == id);

    [Fact]
    public void Kein_angekommen_ohne_MarkDelivered()
    {
        var id = Add();
        Assert.Equal(("sent", (string?)null), (Item(id).Delivery, Item(id).DeliveredAt));
        Assert.Empty(_log.Tick(T0.AddSeconds(59.9)));
        Assert.Equal("sent", Item(id).Delivery);
        Assert.Equal(["a1"], _log.Tick(T0.AddSeconds(60)));
        Assert.Equal("pending", Item(id).Delivery);
        Assert.Empty(_log.Tick(T0.AddSeconds(61)));
        _log.SetRoundState(id, "running");
        Assert.Empty(_log.Tick(T0.AddHours(1)));
        Assert.Equal(("pending", "running"), (Item(id).Delivery, Item(id).RoundState));   // nur MarkDelivered setzt „delivered“
    }

    [Fact]
    public void Tick_liefert_die_Empfänger_der_eben_gekippten_Einträge()
    {
        Add(at: 0);                                             // m1 an a1
        Add(at: 5, to: A2, roundAgent: "a2");                   // m2 an a2
        Add(at: 5);                                             // m3 an a1
        Add(at: 0, tracks: false, to: A2, roundAgent: "a2");   // ohne Zustellstand: nie
        Add(at: 30, to: A2, roundAgent: "a2");                  // m5 an a2
        var version = _log.Version;
        Assert.Equal(["a1", "a2"], _log.Tick(T0.AddSeconds(65)));   // je Empfänger einmal, in der Folge der Einträge
        Assert.Equal(version + 1, _log.Version);
        Assert.Empty(_log.Tick(T0.AddSeconds(70)));
        Assert.Equal(version + 1, _log.Version);
        Assert.Equal(["a2"], _log.Tick(T0.AddSeconds(90)));     // nur m5, nicht mehr m2
        Assert.Equal(("pending", "pending", "pending", "sent", "pending"),
            (Item("m1").Delivery, Item("m2").Delivery, Item("m3").Delivery, Item("m4").Delivery, Item("m5").Delivery));
    }

    [Fact]
    public void Beleg_nach_der_Frist_wechselt_zu_angekommen()
    {
        var id = Add();
        _log.Tick(T0.AddSeconds(60));
        var version = _log.Version;
        Assert.True(_log.MarkDelivered("a1", T0.AddSeconds(75)));
        Assert.Equal(("delivered", "2026-10-19T10:01:15.000Z"), (Item(id).Delivery, Item(id).DeliveredAt));
        Assert.True(_log.Version > version);
        Assert.Empty(_log.Tick(T0.AddSeconds(200)));
        Assert.False(_log.MarkDelivered("a1", T0.AddSeconds(80)));   // kein offener Zustellung mehr
    }

    [Fact]
    public void Grenzen_für_Text_und_Zusammenfassung()
    {
        var big = Item(Add(text: new string('x', 1_000_000)));
        Assert.Equal((16_384, true), (big.Text.Length, big.Truncated));
        Assert.Equal(200, big.Summary.Length);
        Assert.EndsWith("…", big.Summary);
        var pair = Item(Add(text: new string('x', 16_383) + "😀y"));          // Ersatzpaar an der Grenze
        Assert.Equal((16_383, true), (pair.Text.Length, pair.Truncated));
        Assert.False(Item(Add(text: new string('x', 16_384))).Truncated);
        Assert.Equal("Zeile1 Zeile2 mit Leerraum", Item(Add(text: "Zeile1\nZeile2  mit\t Leerraum")).Summary);
        var longSummary = Item(Add(summary: new string('s', 10_000))).Summary;
        Assert.Equal(200, longSummary.Length);
        Assert.DoesNotContain('\n', longSummary);
        Assert.Equal("Bitte auch hell pruefen", Item(Add(summary: "  ")).Summary);   // leer → aus dem Text
        Assert.Equal("Betreff mit Umbruch", Item(Add(summary: " Betreff\r\nmit  Umbruch ")).Summary);   // eigene einzeilig
    }

    [Fact]
    public void Add_vergibt_Kennungen_und_füllt_den_Eintrag()
    {
        Assert.Equal(0, _log.Version);
        Assert.Equal("m1", Add());
        Assert.Equal("m2", Add(at: 3));
        Assert.Equal(2, _log.Version);
        var m1 = Item("m1");
        Assert.Equal(("follow-up", "2026-10-19T10:00:00.000Z", Main, A1), (m1.Kind, m1.At, m1.From, m1.To));
        Assert.Equal(("Bitte auch hell pruefen", "Bitte auch hell pruefen", false), (m1.Summary, m1.Text, m1.Truncated));
        Assert.Equal(((int?)2, (string?)null, (string?)"s1", true), (m1.Round, m1.RoundState, m1.SessionId, m1.CurrentSession));
        Assert.Equal(((string?)null, (string?)null), (m1.Control, m1.RunKey));
        Assert.Equal(("sent", (string?)null), (m1.Delivery, m1.DeliveredAt));
        var timeline = _log.Timeline("s1");
        Assert.Equal((0, 2L), (timeline.Dropped, timeline.Version));
        var control = Item(Add(kind: "control", tracks: false, control: "shutdown-request", text: "fertig?"));
        Assert.Equal(("control", (string?)"shutdown-request", (string?)null), (control.Kind, control.Control, control.Delivery));
        var workflow = Item(Add(kind: "workflow", tracks: false, runKey: "wf_1", round: null, roundAgent: null));
        Assert.Equal(("wf_1", (int?)null), (workflow.RunKey, workflow.Round));
    }

    [Fact]
    public void Zustellstand_nur_für_Weitergabe()
    {
        var team = Add(kind: "team", tracks: false);
        Assert.Null(Item(team).Delivery);
        var untracked = Add(kind: "follow-up", tracks: false);   // kein messbarer Beleg (Abnahme 4)
        Assert.Equal("sent", Item(untracked).Delivery);
        Assert.Empty(_log.Tick(T0.AddHours(1)));
        Assert.Equal("sent", Item(untracked).Delivery);
        Assert.False(_log.MarkDelivered("a1", T0.AddHours(1)));
        Assert.Equal(("sent", (string?)null), (Item(untracked).Delivery, Item(untracked).DeliveredAt));
        foreach (var kind in new[] { "briefing", "result", "workflow" })
            Assert.Null(Item(Add(kind: kind, tracks: false)).Delivery);
    }

    [Fact]
    public void MarkDelivered_nimmt_den_ältesten_offenen_desselben_Empfängers()
    {
        Add(at: 0);                                             // m1 an a1
        Add(at: 10);                                            // m2 an a1
        Add(at: 5, to: A2, roundAgent: "a2");                   // m3 an a2
        Add(at: -5, tracks: false);                             // m4 an a1, ohne Zustellstand: übergangen
        var version = _log.Version;
        Assert.True(_log.MarkDelivered("a1", T0.AddSeconds(12)));
        Assert.Equal(("delivered", "sent"), (Item("m1").Delivery, Item("m2").Delivery));
        Assert.Equal(version + 1, _log.Version);
        Assert.True(_log.MarkDelivered("a1", T0.AddSeconds(12)));
        Assert.Equal(("delivered", "2026-10-19T10:00:12.000Z"), (Item("m2").Delivery, Item("m2").DeliveredAt));
        version = _log.Version;
        Assert.False(_log.MarkDelivered("a1", T0.AddSeconds(13)));
        Assert.Equal(version, _log.Version);
        Assert.Equal(("sent", "sent"), (Item("m3").Delivery, Item("m4").Delivery));
        Assert.False(_log.MarkDelivered("A2", T0.AddSeconds(13)));   // Kennung ordinal
        Assert.False(_log.MarkDelivered(null!, T0.AddSeconds(13)));
    }

    [Fact]
    public void MarkDelivered_nimmt_den_ältesten_nach_der_Zeit_nicht_nach_dem_Einfügen()
    {
        Add(at: 20);                                            // m1, später gesendet, früher eingetragen
        Add(at: 10);                                            // m2
        _log.Tick(T0.AddSeconds(75));                           // m2 „pending“, m1 noch „sent“
        Assert.True(_log.MarkDelivered("a1", T0.AddSeconds(80)));
        Assert.Equal(("sent", "delivered"), (Item("m1").Delivery, Item("m2").Delivery));
    }

    [Fact]
    public void Nachricht_des_Nutzers_ist_mit_dem_Eintrag_angekommen()
    {
        var main = Add(at: 0);
        var du = Add(at: 10, from: Du);
        var version = _log.Version;
        Assert.True(_log.MarkDeliveredEntry(du, T0.AddSeconds(10)));
        Assert.Equal(("delivered", "2026-10-19T10:00:10.000Z"), (Item(du).Delivery, Item(du).DeliveredAt));
        Assert.Equal("sent", Item(main).Delivery);
        Assert.Equal(version + 1, _log.Version);
        var team = Add(kind: "team", tracks: false);
        var untracked = Add(tracks: false);
        version = _log.Version;
        Assert.False(_log.MarkDeliveredEntry("m99", T0.AddSeconds(11)));
        Assert.False(_log.MarkDeliveredEntry(team, T0.AddSeconds(11)));
        Assert.False(_log.MarkDeliveredEntry(untracked, T0.AddSeconds(11)));
        Assert.False(_log.MarkDeliveredEntry(du, T0.AddSeconds(11)));      // schon „delivered“
        Assert.False(_log.MarkDeliveredEntry(null!, T0.AddSeconds(11)));
        Assert.Equal(version, _log.Version);
        Assert.Equal("2026-10-19T10:00:10.000Z", Item(du).DeliveredAt);
        _log.Tick(T0.AddSeconds(70));                                     // „pending“ ist auch offen
        Assert.Equal("pending", Item(main).Delivery);
        Assert.True(_log.MarkDeliveredEntry(main, T0.AddSeconds(71)));
        Assert.Equal("delivered", Item(main).Delivery);
    }

    [Fact]
    public void Kein_Beleg_vor_dem_Senden()
    {
        var id = Add(at: 30);
        Assert.False(_log.MarkDelivered("a1", T0.AddSeconds(29.9)));
        Assert.Equal("sent", Item(id).Delivery);
        Assert.True(_log.MarkDelivered("a1", T0.AddSeconds(30)));
        Assert.Equal("delivered", Item(id).Delivery);
    }

    [Fact]
    public void Doppelte_über_DedupKey()
    {
        Assert.Equal("m1", Add(dedup: "send:toolu_1", text: "Pre-Text", summary: "Betreff"));
        var version = _log.Version;
        Assert.Equal("m1", Add(dedup: "send:toolu_1", text: "anders", summary: "neu", round: 3));
        var m1 = Item("m1");
        Assert.Equal(("Pre-Text", "Betreff", (int?)2), (m1.Text, m1.Summary, m1.Round));
        Assert.Equal(version, _log.Version);
        Assert.Single(_log.Timeline("s1").Items);
        var brief = Add(dedup: "brief:a1", kind: "briefing", tracks: false);   // Hook …
        Assert.Equal(brief, Add(dedup: "brief:a1", kind: "briefing", tracks: false, text: "Auftrag aus dem Protokoll"));   // … und <teammate-message>
        Assert.Equal(2, _log.Timeline("s1").Items.Count);
        Assert.NotEqual(Add(), Add());                                   // ohne Schlüssel jedes Mal neu
        Assert.NotEqual(Add(dedup: ""), Add(dedup: ""));                 // leerer Schlüssel = kein Schlüssel
        Assert.Equal(6, _log.Timeline("s1").Items.Count);
    }

    [Fact]
    public void SetText_für_das_Ergebnis_eines_Laufs()
    {
        var id = Add(kind: "workflow", tracks: false, text: "", summary: "review-branch", runKey: "wf_1");
        var version = _log.Version;
        _log.SetText(id, "fertig: 3 Befunde");
        Assert.Equal(("fertig: 3 Befunde", "review-branch", false), (Item(id).Text, Item(id).Summary, Item(id).Truncated));
        Assert.Equal(version + 1, _log.Version);
        _log.SetText(id, "fertig: 3 Befunde");
        Assert.Equal(version + 1, _log.Version);
        _log.SetText(id, new string('x', 1_000_000));
        Assert.Equal((16_384, true), (Item(id).Text.Length, Item(id).Truncated));
        Assert.Equal("review-branch", Item(id).Summary);
        _log.SetText(id, "kurz");
        Assert.Equal(("kurz", false), (Item(id).Text, Item(id).Truncated));
        var empty = Add(kind: "workflow", tracks: false, text: "", runKey: "wf_2");
        Assert.Equal("", Item(empty).Summary);
        _log.SetText(empty, "Ergebnis\nmit zwei Zeilen");
        Assert.Equal(("Ergebnis\nmit zwei Zeilen", "Ergebnis mit zwei Zeilen"), (Item(empty).Text, Item(empty).Summary));
        version = _log.Version;
        _log.SetText("m99", "nichts");
        _log.SetText(null!, "nichts");
        Assert.Equal(version, _log.Version);
        _log.SetText(empty, null!);                                     // null wie leer; die Zusammenfassung folgt dem Text (4A2)
        Assert.Equal(("", ""), (Item(empty).Text, Item(empty).Summary));
    }

    [Fact]
    public void SetText_bildet_die_Zusammenfassung_aus_dem_Text_neu()
    {
        var result = Add(kind: "result", tracks: false, text: "vorläufig", summary: null);
        Assert.Equal("vorläufig", Item(result).Summary);
        _log.SetText(result, "endgültig\nmit Begründung");
        Assert.Equal(("endgültig\nmit Begründung", "endgültig mit Begründung"), (Item(result).Text, Item(result).Summary));
        _log.SetText(result, new string('x', 1_000));
        Assert.Equal(new string('x', 199) + "…", Item(result).Summary);   // einzeilig, höchstens 200 Zeichen

        var blank = Add(kind: "team", tracks: false, text: "Hallo", summary: "   ");   // leer zählt nicht als eigene
        _log.SetText(blank, "Hallo neu");
        Assert.Equal("Hallo neu", Item(blank).Summary);

        var own = Add(kind: "team", tracks: false, text: "Hallo", summary: "Gruß");
        var version = _log.Version;
        _log.SetText(own, "Hallo neu");
        Assert.Equal(("Hallo neu", "Gruß"), (Item(own).Text, Item(own).Summary));   // eigene Zusammenfassung bleibt
        Assert.Equal(version + 1, _log.Version);
    }

    [Fact]
    public void Höchstens_2000_Einträge_die_ältesten_fallen_weg()
    {
        for (var i = 0; i < 2005; i++)
            Add(kind: "team", tracks: false, at: i, dedup: "k" + i);
        var timeline = _log.Timeline("s1");
        Assert.Equal((2000, 5), (timeline.Items.Count, timeline.Dropped));
        Assert.Equal("m6", timeline.Items[0].Id);
        Assert.Equal("m6", Add(kind: "team", tracks: false, dedup: "k5"));   // lebt noch
        var fresh = Add(kind: "team", tracks: false, at: 3000, dedup: "k0");  // Schlüssel vergessen → neu
        Assert.Equal("m2006", fresh);
        timeline = _log.Timeline("s1");
        Assert.Equal((2000, 6, "m7"), (timeline.Items.Count, timeline.Dropped, timeline.Items[0].Id));
        Assert.Equal("m2007", Add(kind: "team", tracks: false, at: 3001, dedup: "k5"));   // „m6“ fiel weg, sein Schlüssel mit

        var small = new MessageLog(maxEntries: 3);
        for (var i = 0; i < 4; i++)
            Add(at: i, log: small);
        Assert.Equal((3, 1), (small.Timeline(null).Items.Count, small.Timeline(null).Dropped));
        Assert.False(small.MarkDeliveredEntry("m1", T0.AddSeconds(10)));   // weggefallen
    }

    [Fact]
    public void Dropped_zählt_nur_Einträge_der_Zeitleiste()
    {
        var log = new MessageLog(maxEntries: 3);
        Add(kind: "result", tracks: false, at: 0, inTimeline: false, log: log);   // nur in den Runden
        Add(at: 1, log: log);
        Add(at: 2, log: log);
        Add(at: 3, log: log);   // verdrängt den Eintrag ohne Zeitleiste
        Assert.Equal((3, 0), (log.Timeline(null).Items.Count, log.Timeline(null).Dropped));
        Add(at: 4, log: log);   // verdrängt einen Eintrag der Zeitleiste
        Assert.Equal((3, 1), (log.Timeline(null).Items.Count, log.Timeline(null).Dropped));
    }

    [Fact]
    public void Gesamtgrenze_kürzt_die_ältesten_auf_die_Zusammenfassung()
    {
        var full = new string('x', 16_384);
        for (var i = 0; i < 300; i++)
            Add(kind: "team", tracks: false, at: i, text: full);
        var items = _log.Timeline("s1").Items;
        Assert.Equal((300, 0), (items.Count, _log.Timeline("s1").Dropped));
        for (var i = 0; i < 45; i++)
        {
            Assert.Equal(items[i].Summary, items[i].Text);
            Assert.Equal((200, true), (items[i].Text.Length, items[i].Truncated));
        }
        Assert.Equal("m46", items[45].Id);
        Assert.All(items.Skip(45), i => Assert.Equal((16_384, false), (i.Text.Length, i.Truncated)));
        Assert.True(items.Sum(i => (long)i.Text.Length) <= MessageLog.MaxStoredTextChars);

        var greeting = new MessageLog();                                // eigene Zusammenfassung
        var gruss = Add(kind: "team", tracks: false, text: full, summary: "Gruss", log: greeting);
        for (var i = 1; i < 256; i++)                                    // 256 × 16 384 = MaxStoredTextChars
            Add(kind: "team", tracks: false, at: i, text: full, log: greeting);
        Assert.Equal((16_384, false), (Item(gruss, greeting).Text.Length, Item(gruss, greeting).Truncated));
        Add(kind: "team", tracks: false, at: 256, text: new string('x', 16_000), log: greeting);   // 16 000 zu viel
        Assert.Equal(("Gruss", true), (Item(gruss, greeting).Text, Item(gruss, greeting).Truncated));
        Assert.Equal((16_384, false), (Item("m2", greeting).Text.Length, Item("m2", greeting).Truncated));
    }

    [Fact]
    public void Gesamtgrenze_greift_auch_bei_SetText()
    {
        var full = new string('x', 16_384);
        for (var i = 0; i < 256; i++)                                    // genau MaxStoredTextChars
            Add(kind: "team", tracks: false, at: i, text: full);
        var run = Add(kind: "workflow", tracks: false, at: 300, text: "", summary: "review-branch", runKey: "wf_1");
        Assert.All(_log.Timeline("s1").Items, i => Assert.False(i.Truncated));
        var version = _log.Version;
        _log.SetText(run, new string('y', 1_000_000));
        Assert.Equal(version + 1, _log.Version);
        Assert.Equal((200, true), (Item("m1").Text.Length, Item("m1").Truncated));
        Assert.Equal((200, true), (Item("m2").Text.Length, Item("m2").Truncated));
        Assert.Equal((16_384, false), (Item("m3").Text.Length, Item("m3").Truncated));
        Assert.Equal((16_384, true), (Item(run).Text.Length, Item(run).Truncated));
        Assert.True(_log.Timeline("s1").Items.Sum(i => (long)i.Text.Length) <= MessageLog.MaxStoredTextChars);
        _log.SetText(run, "kurz");                                       // Platz wird frei, gekürzte bleiben gekürzt
        Assert.Equal((200, true), (Item("m1").Text.Length, Item("m1").Truncated));
        Add(kind: "team", tracks: false, at: 301, text: new string('z', 16_000));   // passt in den frei gewordenen Platz
        Assert.Equal((16_384, false), (Item("m3").Text.Length, Item("m3").Truncated));
    }

    [Fact]
    public void Gesamtgrenze_zählt_weggefallene_Einträge_nicht_mehr()
    {
        var log = new MessageLog(maxEntries: 256);
        var full = new string('x', 16_384);
        for (var i = 0; i < 300; i++)                                    // nie mehr als 256 × 16 384 = MaxStoredTextChars
            Add(kind: "team", tracks: false, at: i, text: full, log: log);
        var timeline = log.Timeline("s1");
        Assert.Equal((256, 44), (timeline.Items.Count, timeline.Dropped));
        Assert.All(timeline.Items, i => Assert.Equal((16_384, false), (i.Text.Length, i.Truncated)));
    }

    [Fact]
    public void Gesamtgrenze_lässt_kurze_Texte_mit_langer_Zusammenfassung()
    {
        var summary = "lange Zusammenfassung " + new string('s', 150);
        var x = Add(kind: "team", tracks: false, text: "x", summary: summary);
        for (var i = 1; i <= 300; i++)
            Add(kind: "team", tracks: false, at: i, text: new string('x', 16_384));
        Assert.Equal(("x", false, summary), (Item(x).Text, Item(x).Truncated, Item(x).Summary));
        Assert.Equal((200, true), (Item("m2").Text.Length, Item("m2").Truncated));
        Assert.True(_log.Timeline("s1").Items.Sum(i => (long)i.Text.Length) <= MessageLog.MaxStoredTextChars);
    }

    [Fact]
    public void Gesamtgrenze_bei_2000_langen_Einträgen()
    {
        var full = new string('x', 16_384);
        for (var i = 0; i < 2000; i++)
            Add(kind: "team", tracks: false, at: i, text: full);
        var items = _log.Timeline("s1").Items;
        Assert.Equal(2000, items.Count);
        Assert.True(items.Sum(i => (long)i.Text.Length) <= MessageLog.MaxStoredTextChars);
        Assert.All(items.Take(1766), i => Assert.Equal((200, true), (i.Text.Length, i.Truncated)));
        Assert.All(items.Skip(1766), i => Assert.Equal((16_384, false), (i.Text.Length, i.Truncated)));   // die neuesten 234
    }

    [Fact]
    public void Zeitleiste_zeitlich_und_ohne_Rundenenden()
    {
        var later = Add(at: 5);
        var sub = Add(at: 2.0004);                                       // unter 1 ms nach „earlier“: gleicher Text, früher eingefügt
        var earlier = Add(at: 2);                                        // Beleg aus dem Protokoll kommt später
        var tie = Add(at: 2);                                            // gleiche Zeit → nach Einfügen
        var idle = Add(kind: "result", tracks: false, at: 3, from: A1, to: Main, inTimeline: false);   // Rundenende eines Teammates
        Assert.Equal(new[] { earlier, tie, sub, later }, _log.Timeline("s1").Items.Select(i => i.Id));   // nach DateTimeOffset, nicht nach Text
        Assert.DoesNotContain(idle, _log.Timeline("s1").Items.Select(i => i.Id));
        var timeline = _log.Timeline("s1");
        Assert.Equal(timeline.Items[1].At, timeline.Items[2].At);
        var round = Assert.Single(_log.RoundsFor("a1", [], "s1"));       // das Rundenende steht in den Runden
        Assert.Equal(2, round.Number);
        Assert.Equal(new[] { earlier, tie, sub, idle, later }, round.Items.Select(i => i.Id));
    }

    [Fact]
    public void Frühere_Sitzung()
    {
        var old = Add(session: "alt");
        var none = Add(session: null);
        var current = Add();
        var timeline = _log.Timeline("s1");
        Assert.Equal(new[] { false, true, true },
            new[] { old, none, current }.Select(id => timeline.Items.Single(i => i.Id == id).CurrentSession));
        Assert.Equal(("alt", (string?)null), (timeline.Items[0].SessionId, timeline.Items[1].SessionId));
        Assert.All(_log.Timeline(null).Items, i => Assert.True(i.CurrentSession));
        Assert.All(_log.Timeline("alt").Items.Where(i => i.Id != none), i => Assert.Equal(i.Id == old, i.CurrentSession));
    }

    [Fact]
    public void SetRoundState_und_ungültige_Eingaben()
    {
        var id = Add();
        var version = _log.Version;
        _log.SetRoundState(id, "running");
        Assert.Equal(("running", version + 1), (Item(id).RoundState, _log.Version));
        _log.SetRoundState(id, "running");
        Assert.Equal(version + 1, _log.Version);
        _log.SetRoundState(id, "done");
        Assert.Equal(("done", version + 2), (Item(id).RoundState, _log.Version));
        _log.SetRoundState("m99", "running");
        _log.SetRoundState(null!, "running");
        Assert.Equal(version + 2, _log.Version);
        Assert.Throws<ArgumentException>(() => _log.SetRoundState(id, "fertig"));
        Assert.Throws<ArgumentException>(() => _log.SetRoundState(id, null!));
        Assert.Equal("done", Item(id).RoundState);

        Assert.Throws<ArgumentNullException>(() => _log.Add(null!));
        Assert.Throws<ArgumentException>(() => Add(kind: "x"));
        Assert.Throws<ArgumentException>(() => Add(kind: null!));
        Assert.Throws<ArgumentException>(() => Add(kind: "control", tracks: false, control: "stop"));
        Assert.Throws<ArgumentException>(() => _log.Add(new MessageInput("team", null!, A1, null, "x", T0, null, false, true,
            null, null, null, null, null)));
        Assert.Throws<ArgumentException>(() => _log.Add(new MessageInput("team", Main, null!, null, "x", T0, null, false, true,
            null, null, null, null, null)));
        Assert.Equal(version + 2, _log.Version);
        Assert.Single(_log.Timeline("s1").Items);

        // Zustellstand und Rundenzustand nur bei „follow-up“
        foreach (var kind in new[] { "briefing", "result", "team", "control", "workflow" })
            Assert.Throws<ArgumentException>(() => Add(kind: kind, tracks: true));
        Assert.Single(_log.Timeline("s1").Items);
        var team = Add(kind: "team", tracks: false);
        var beforeTeam = _log.Version;
        _log.SetRoundState(team, "running");
        Assert.Equal(((string?)null, (string?)null, beforeTeam), (Item(team).RoundState, Item(team).Delivery, _log.Version));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MessageLog(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MessageLog(maxTextChars: 0));
        Assert.Equal((200, 4_194_304, TimeSpan.FromSeconds(60)),
            (MessageLog.MaxSummaryChars, MessageLog.MaxStoredTextChars, MessageLog.PendingAfter));
    }

    [Fact]
    public void Runden_eines_Subagenten_mit_Nachgereichtem()
    {
        var briefing = Add(kind: "briefing", at: -0.2, round: 1, tracks: false, text: "Schreibe s01.txt");
        var result = Add(kind: "result", at: 60, round: 1, tracks: false, from: A1, to: Main, text: "fertig");
        var followUp = Add(kind: "follow-up", at: 65, round: 2);
        var spans = new[] { new RoundSpan(1, T0, T0.AddSeconds(60)), new RoundSpan(2, T0.AddSeconds(70), null) };
        var rounds = _log.RoundsFor("a1", spans, "s1");
        Assert.Equal(new[] { 1, 2 }, rounds.Select(r => r.Number));
        Assert.Equal(("2026-10-19T09:59:59.800Z", (string?)"2026-10-19T10:01:00.000Z"), (rounds[0].Started, rounds[0].Ended));
        Assert.Equal(new[] { briefing, result }, rounds[0].Items.Select(i => i.Id));
        Assert.Equal(("2026-10-19T10:01:05.000Z", (string?)null), (rounds[1].Started, rounds[1].Ended));   // Kopf trägt die Zeit des Zustellung
        Assert.Equal(new[] { followUp }, rounds[1].Items.Select(i => i.Id));
    }

    [Fact]
    public void Runde_ohne_Spanne_nach_Nachgereichtem()   // fertiger Agent, SubagentStart noch nicht da
    {
        var briefing = Add(kind: "briefing", round: 1, tracks: false);
        var followUp = Add(at: 65, round: 2);
        var rounds = _log.RoundsFor("a1", [new RoundSpan(1, T0, T0.AddSeconds(60))], "s1");
        Assert.Equal(new[] { 1, 2 }, rounds.Select(r => r.Number));
        Assert.Equal(("2026-10-19T10:00:00.000Z", (string?)"2026-10-19T10:01:00.000Z"), (rounds[0].Started, rounds[0].Ended));
        Assert.Equal(new[] { briefing }, rounds[0].Items.Select(i => i.Id));
        Assert.Equal(("2026-10-19T10:01:05.000Z", (string?)null), (rounds[1].Started, rounds[1].Ended));
        Assert.Equal(new[] { followUp }, rounds[1].Items.Select(i => i.Id));
    }

    [Fact]
    public void Nachrichten_eines_Teammates_gehören_auch_dem_Empfänger()
    {
        var alpha = new MessagePartyDto("a1", "alpha", "blue");
        var beta = new MessagePartyDto("b1", "beta", "green");
        var mail = Add(kind: "team", tracks: false, at: 30, from: beta, to: alpha, roundAgent: "b1", round: 3);

        int RoundOf(string agentId, params RoundSpan[] spans) =>
            _log.RoundsFor(agentId, spans, "s1").Single(r => r.Items.Any(i => i.Id == mail)).Number;

        Assert.Equal(2, RoundOf("a1", new RoundSpan(1, T0, T0.AddSeconds(20)), new RoundSpan(2, T0.AddSeconds(25), null)));
        Assert.Equal(2, RoundOf("a1", new RoundSpan(1, T0, T0.AddSeconds(20)), new RoundSpan(2, T0.AddSeconds(35), null)));   // zwischen den Runden → die nächste
        Assert.Equal(1, RoundOf("a1", new RoundSpan(1, T0, T0.AddSeconds(20))));          // nach dem Ende der letzten → bleibt dort
        Assert.Single(_log.RoundsFor("a1", [new RoundSpan(1, T0, T0.AddSeconds(20))], "s1"));   // keine neue Runde
        Assert.Equal(1, RoundOf("a1", new RoundSpan(1, T0.AddSeconds(40), null)));         // vor der ersten → die erste
        Assert.Equal(2, RoundOf("a1", new RoundSpan(2, T0.AddSeconds(25), null), new RoundSpan(1, T0, T0.AddSeconds(20))));   // Folge der Spannen egal
        Assert.Equal(3, RoundOf("b1", new RoundSpan(3, T0.AddSeconds(28), null)));
        Assert.Equal("2026-10-19T10:00:28.000Z", _log.RoundsFor("b1", [new RoundSpan(3, T0.AddSeconds(28), null)], "s1")[0].Started);
    }

    [Fact]
    public void Gesendetes_und_Runde_ohne_Nummer_nach_Zeit()
    {
        var alpha = new MessagePartyDto("a1", "alpha", "blue");
        var helper = new MessagePartyDto("s9", "helfer", null);
        var toHelper = Add(kind: "briefing", tracks: false, at: 30, from: alpha, to: helper, roundAgent: "s9", round: 1);   // Auftrag an seinen Subagenten
        var zero = Add(kind: "result", tracks: false, at: 12, from: alpha, to: Main, round: 0, session: "alt");   // Runde 0 wie null
        Add(kind: "team", tracks: false, at: 15, from: A2, to: Main, roundAgent: "a2", round: 1);                 // gehört nicht zu a1
        var spans = new[] { new RoundSpan(1, T0.AddSeconds(10), T0.AddSeconds(20)), new RoundSpan(2, T0.AddSeconds(25), null) };
        var rounds = _log.RoundsFor("a1", spans, "s1");
        Assert.Equal(new[] { 1, 2 }, rounds.Select(r => r.Number));
        Assert.Equal(new[] { zero }, rounds[0].Items.Select(i => i.Id));
        Assert.False(rounds[0].Items[0].CurrentSession);                                  // Frühere Sitzung wie in der Zeitleiste
        Assert.Equal(new[] { toHelper }, rounds[1].Items.Select(i => i.Id));
        Assert.Equal(new[] { toHelper }, Assert.Single(_log.RoundsFor("s9", [], "s1")).Items.Select(i => i.Id));
        var noSpans = Assert.Single(_log.RoundsFor("a1", [], "s1"));                      // ohne Spannen: nach Zeit alles in Runde 1
        Assert.Equal((1, "2026-10-19T10:00:12.000Z", (string?)null), (noSpans.Number, noSpans.Started, noSpans.Ended));
        Assert.Equal(new[] { zero, toHelper }, noSpans.Items.Select(i => i.Id));
        Assert.Empty(_log.RoundsFor(null!, spans, "s1"));
        Assert.Throws<ArgumentNullException>(() => _log.RoundsFor("a1", null!, "s1"));
    }

    [Fact]
    public void Leere_Runden_bleiben()   // Leertext macht die Seite
    {
        Assert.Empty(_log.RoundsFor("a1", [], "s1"));
        var empty = _log.RoundsFor("a1", [new RoundSpan(1, T0, T0.AddSeconds(10)), new RoundSpan(2, T0.AddSeconds(20), null)], "s1");
        Assert.Equal(new[] { 1, 2 }, empty.Select(r => r.Number));
        Assert.All(empty, r => Assert.Empty(r.Items));
        Assert.Equal(("2026-10-19T10:00:00.000Z", (string?)"2026-10-19T10:00:10.000Z"), (empty[0].Started, empty[0].Ended));
        Assert.Equal(("2026-10-19T10:00:20.000Z", (string?)null), (empty[1].Started, empty[1].Ended));
        var later = Add(at: 7, round: null);
        var first = Add(at: 3, round: null);
        var round = Assert.Single(_log.RoundsFor("a1", [], "s1"));
        Assert.Equal((1, "2026-10-19T10:00:03.000Z", (string?)null), (round.Number, round.Started, round.Ended));   // ab dem ersten Eintrag
        Assert.Equal(new[] { first, later }, round.Items.Select(i => i.Id));
    }
}
