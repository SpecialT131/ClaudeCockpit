// CentralFrameBookTests.cs – Stand des Rahmens der Zentrale: Abgleich mit den Statusdateien, Folgen, Startrechtecke, Marken
// Zweck: unbekannte gerahmte
//        Cockpits (Neustart der Zentrale) aufnehmen, gelöste und tote herausnehmen und die Spalten ohne Aktivieren
//        neu verteilen; die Frist nach einem eigenen Frame; Rechtecke für Starts im Rahmen; Marken front und column je Zeile.
//        heben (Frame) nur, wo eine Handlung etwas nach vorn holt, sonst legen ohne Heben; ein Cockpit, das in einer Lesung fehlt, fällt nur heraus, wenn es nicht mehr lebt;
//        nach einem übergangenen „nicht gerahmt“ innerhalb der Frist ein Neulesen; bei minimierter Zentrale ändert der
//        Abgleich nur den Plan, das Folgen beim Wiederherstellen legt nach.
//        SideWith legt beide ohne Heben (KeepMinimized), Start als Spalte 1 mit
//        der gewählten als Partner, auch vor Expect (Wettlauf 3) und ohne die gewählte.
//        Zeilen beendeter Cockpits behalten Spalte und „vorn“ über die
//        Kennung; nach dem Weggang des vorderen wird das zuletzt aktive vorn; Observe behält fehlende Fenster.
// Stand: 2026-11-22
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

/// <summary>Stand des Rahmens (CentralFrameBook): Abgleich mit den Statusdateien, Folgen, Marken für central-state.</summary>
public sealed class CentralFrameBookTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);
    private static readonly long Started = T0.AddHours(-1).ToUnixTimeMilliseconds();
    private static readonly CentralFrameArea Wide = new(new PixelRect(100, 100, 2200, 1300), FrameRectCheck.Ok, 3);
    private TimeSpan _now = TimeSpan.FromMinutes(1);

    /// <summary>Wer in einer Lesung fehlt, lebt nicht mehr (die Prozessabfrage der Zentrale, CockpitStatusStore.IsAlive).</summary>
    private static readonly Func<int, long, bool> Dead = (_, _) => false;

    private static Func<int, long, bool> Alive(params int[] pids) => (pid, started) => started == Started && pids.Contains(pid);

    private static CockpitKey Key(int pid) => new(pid, Started);

    private static CockpitStatus Cockpit(int pid, string? frame = null, string? sessionId = null) => new(
        Kind: CockpitStatusKinds.Session, Pid: pid, Started: Started, Hwnd: 1000 + pid, Cwd: @"C:\proj", ProjectDir: "C--proj",
        SessionId: sessionId, Title: null, State: CockpitStates.Working, WaitingFor: null, Since: T0, Seen: null, Model: null,
        Effort: null, Context: null, Agents: null, Background: 0, Quota: null, EndHint: null, Updated: T0, Frame: frame);

    private CentralFrameBook Book()
    {
        var book = new CentralFrameBook(() => _now);
        book.SetArea(Wide);
        return book;
    }

    private static void Apply(CentralFrameBook book, FrameDecision decision)
    {
        foreach (var send in decision.Sends) book.Sent(send);
    }

    /// <summary>„frame“ = legen und heben (Code 3), „stay“ = legen ohne Heben (FrameStay, Code 6).</summary>
    private static IEnumerable<string> Lines(FrameDecision decision) =>
        decision.Sends.Select(s => $"{(s.Raise ? "frame" : "stay")} {s.Key.Pid} {s.Rect.Left},{s.Rect.Top},{s.Rect.Right},{s.Rect.Bottom}");

    [Fact]
    public void Abgleich_nimmt_unbekannte_gerahmte_auf_vorn_ist_das_zuletzt_aktive_und_sendet_nichts_R10_2()
    {
        var book = Book();   // Neustart der Zentrale: der Plan ist leer
        var decision = book.Reconcile([Cockpit(4711, CockpitFrameStates.Framed), Cockpit(4712), Cockpit(4713, CockpitFrameStates.Detached)], Dead);

        Assert.Equal([Key(4711)], book.Plan.Framed);
        // auch nach einem Neustart liegt das zuletzt aktive gerahmte vorn – ohne Befehl.
        Assert.Equal(Key(4711), book.Plan.Front);
        Assert.Empty(decision.Sends);

        // Mehrere gerahmte: das mit dem jüngsten seen; der nächste Strg+Klick legt daneben.
        var other = Book();
        Assert.Empty(other.Reconcile([Cockpit(4721, CockpitFrameStates.Framed) with { Seen = T0.AddMinutes(-3) },
                                      Cockpit(4722, CockpitFrameStates.Framed) with { Seen = T0 },
                                      Cockpit(4723, CockpitFrameStates.Framed) with { Seen = T0.AddMinutes(-1) }], Dead).Sends);
        Assert.Equal(Key(4722), other.Plan.Front);
        Assert.Equal(FrameChangeKind.Added, other.Toggle(Key(4723), raise: true).Kind);
        Assert.Equal([Key(4722), Key(4723)], other.Plan.Columns);

        // Später folgt es der Zentrale wie jedes gerahmte, ohne Heben.
        var follow = book.SetArea(Wide with { Rect = new PixelRect(200, 100, 2300, 1300) });
        Assert.Equal(["stay 4711 200,100,2300,1300"], Lines(follow));
    }

    [Fact]
    public void Abgleich_loest_detached_erst_nach_der_Frist_eines_eigenen_Frame()
    {
        var book = Book();
        var a = Cockpit(4711);
        book.Observe([a]);
        Apply(book, book.Front(Key(4711)));   // Frame gesendet; die Statusdatei sagt noch „none“

        book.Reconcile([a], Dead);
        Assert.Contains(Key(4711), book.Plan.Framed);   // innerhalb der Frist: das Cockpit hat noch nicht geschrieben

        _now += CentralFrameBook.SentGrace + TimeSpan.FromMilliseconds(1);
        book.Reconcile([a with { Frame = CockpitFrameStates.Framed }], Dead);
        Assert.Contains(Key(4711), book.Plan.Framed);

        book.Reconcile([a with { Frame = CockpitFrameStates.Detached }], Dead);
        Assert.Empty(book.Plan.Framed);
    }

    [Fact]
    public void Abgleich_plant_nach_einem_uebergangenen_detached_ein_Neulesen_K2()
    {
        var book = Book();
        var a = Cockpit(4711);
        book.Observe([a]);
        Apply(book, book.Front(Key(4711)));

        _now += TimeSpan.FromSeconds(2);
        var decision = book.Reconcile([a with { Frame = CockpitFrameStates.Detached }], Dead);
        Assert.Contains(Key(4711), book.Plan.Framed);
        Assert.Equal(CentralFrameBook.SentGrace - TimeSpan.FromSeconds(2), decision.Recheck);   // dann neu lesen

        // Das Neulesen nach der Frist nimmt es heraus; kein weiteres Neulesen.
        _now += CentralFrameBook.SentGrace - TimeSpan.FromSeconds(2);
        decision = book.Reconcile([a with { Frame = CockpitFrameStates.Detached }], Dead);
        Assert.Empty(book.Plan.Framed);
        Assert.Null(decision.Recheck);
    }

    [Fact]
    public void Abgleich_zwischen_Entscheidung_und_Senden_und_nach_dem_Loesen_aendert_nichts()
    {
        var book = Book();
        var a = Cockpit(4711);
        book.Observe([a]);

        // (1) Der Ablauf hat entschieden, aber noch nicht gesendet: ein Abgleich (UI-Thread) nimmt es nicht wieder heraus.
        book.Front(Key(4711));
        book.Reconcile([a], Dead);
        Assert.Contains(Key(4711), book.Plan.Framed);

        // (2) Nach „Lösen“ sagt die Statusdatei noch kurz „framed“: nicht wieder aufnehmen, nach der Frist schon.
        book.Release(Key(4711));
        book.Reconcile([a with { Frame = CockpitFrameStates.Framed }], Dead);
        Assert.Empty(book.Plan.Framed);
        _now += CentralFrameBook.SentGrace + TimeSpan.FromMilliseconds(1);
        book.Reconcile([a with { Frame = CockpitFrameStates.Framed }], Dead);
        Assert.Equal([Key(4711)], book.Plan.Framed);
    }

    [Fact]
    public void Erwarteter_Start_der_schon_aufgenommen_ist_wird_gleich_Spalte()
    {
        var book = Book();
        var a = Cockpit(4711);
        book.Observe([a]);
        foreach (var s in book.Front(Key(4711)).Sends) book.Sent(s);

        // (3) Die Statusdatei des neuen Cockpits war vor Expect da (aufgenommen ohne „vorn“); Expect macht es gleich zur Spalte.
        book.Reconcile([a with { Frame = CockpitFrameStates.Framed }, Cockpit(4800, CockpitFrameStates.Framed)], Dead);
        Assert.Contains(Key(4800), book.Plan.Framed);
        Assert.Empty(book.Plan.Columns);
        var decision = book.Expect(4800, FrameStartRole.Column, new PixelRect(1150, 100, 2200, 1300), raise: false);
        Assert.Equal([Key(4711), Key(4800)], book.Plan.Columns);
        // Strg+Leertaste (raise false): Spalte 1 rückt ohne Heben zusammen, das neue Cockpit liegt schon in seiner Spalte.
        Assert.Equal(["stay 4711 100,100,1150,1300"], Lines(decision));
    }

    [Fact]
    public void Abgleich_entfernt_tote_und_verteilt_die_Spalten_neu()
    {
        var book = Book();
        var cockpits = new[] { Cockpit(4711), Cockpit(4712), Cockpit(4713) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));
        _now += TimeSpan.FromSeconds(10);

        var decision = book.Reconcile([cockpits[0] with { Frame = CockpitFrameStates.Framed }, cockpits[2] with { Frame = CockpitFrameStates.Framed }], Dead);

        Assert.Equal([Key(4711), Key(4713)], book.Plan.Columns);
        Assert.Equal(["stay 4711 100,100,1150,1300", "stay 4713 1150,100,2200,1300"], Lines(decision));
    }

    [Fact]
    public void Abgleich_entfernt_ein_fehlendes_Cockpit_nur_wenn_es_nicht_mehr_lebt_R5_4()
    {
        var book = Book();
        var cockpits = new[] { Cockpit(4711), Cockpit(4712) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        _now += TimeSpan.FromSeconds(10);
        var framed = cockpits.Select(c => c with { Frame = CockpitFrameStates.Framed }).ToArray();
        var before = book.Plan;

        // Die Datei von 4712 war gerade nicht lesbar (Virenscanner), das Cockpit lebt: nichts ändert sich, nichts wird gesendet.
        var decision = book.Reconcile([framed[0]], Alive(4711, 4712));
        Assert.Equal(before.Columns, book.Plan.Columns);
        Assert.Empty(decision.Sends);

        // Ordnerfehler: leere Lesung, beide leben – nichts fällt heraus.
        decision = book.Reconcile([], Alive(4711, 4712));
        Assert.Equal(before.Framed, book.Plan.Framed);
        Assert.Equal(before.Columns, book.Plan.Columns);
        Assert.Empty(decision.Sends);

        // Das Fenster von 4712 bleibt bekannt: eine Handlung danach erreicht es noch.
        Assert.Equal([Key(4711), Key(4712)], book.FramedWindows().Select(w => w.Key));

        // Erst wenn 4712 wirklich nicht mehr lebt, fällt es heraus, und 4711 liegt allein vorn (ohne Heben).
        decision = book.Reconcile([framed[0]], Alive(4711));
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4711), book.Plan.Front);
        Assert.Equal(["stay 4711 100,100,2200,1300"], Lines(decision));
    }

    [Fact]
    public void Abgleich_bei_minimierter_Zentrale_ohne_Befehle_das_Folgen_legt_nach_R5_5()
    {
        var book = Book();
        var cockpits = new[] { Cockpit(4711), Cockpit(4712), Cockpit(4713) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));
        _now += TimeSpan.FromSeconds(10);

        // Minimiert: Spalte 2 endet – der Plan folgt, aber kein Befehl geht hinaus.
        var decision = book.Reconcile([cockpits[0] with { Frame = CockpitFrameStates.Framed }, cockpits[2] with { Frame = CockpitFrameStates.Framed }],
                                      Dead, send: false);
        Assert.Equal([Key(4711), Key(4713)], book.Plan.Columns);
        Assert.Empty(decision.Sends);

        // Ein Folgen mit derselben Fläche ohne Wiederherstellen (etwa nach einem Aktivieren) legt nichts nach.
        Assert.Empty(book.SetArea(Wide).Sends);

        // Beim Wiederherstellen misst das Folgen dieselbe Fläche und legt beide neu (ohne Heben).
        var follow = book.SetArea(Wide, restored: true);
        Assert.Equal(["stay 4711 100,100,1150,1300", "stay 4713 1150,100,2200,1300"], Lines(follow));
        Apply(book, follow);
        Assert.Empty(book.SetArea(Wide, restored: true).Sends);   // danach liegt alles: nichts mehr
    }

    [Fact]
    public void Folgen_nur_nach_einer_Lage_oder_Groessenaenderung_der_Zentrale_N1()
    {
        // WM_WINDOWPOSCHANGED (WINDOWPOS.flags): SWP_NOSIZE 0x1, SWP_NOMOVE 0x2, SWP_NOZORDER 0x4, SWP_NOACTIVATE 0x10.
        Assert.False(CentralFrameBook.MovesOrSizes(0x1 | 0x2));                 // nur Z-Reihenfolge bzw. Aktivieren
        Assert.False(CentralFrameBook.MovesOrSizes(0x1 | 0x2 | 0x4 | 0x10));
        Assert.True(CentralFrameBook.MovesOrSizes(0x1));                        // verschoben
        Assert.True(CentralFrameBook.MovesOrSizes(0x2));                        // Größe geändert
        Assert.True(CentralFrameBook.MovesOrSizes(0));                          // beides (Maximieren, Wiederherstellen)
    }

    [Fact]
    public void Nur_Handlungen_mit_nach_vorn_heben_R5_1()
    {
        var book = Book();
        var cockpits = new[] { Cockpit(4711), Cockpit(4712), Cockpit(4713), Cockpit(4714) };
        book.Observe(cockpits);

        // Klick: das Ziel hebt.
        var d = book.Front(Key(4711));
        Assert.Equal(["frame 4711 100,100,2200,1300"], Lines(d));
        Apply(book, d);

        // Strg+Klick: alle Spalten heben, die Fokusspalte zuletzt.
        d = book.Toggle(Key(4712), raise: true);
        Assert.Equal(["frame 4711 100,100,1150,1300", "frame 4712 1150,100,2200,1300"], Lines(d));
        Apply(book, d);

        // Strg+Leertaste: legen ohne Heben.
        d = book.Toggle(Key(4713), raise: false);
        Assert.Equal(["stay 4711 100,100,800,1300", "stay 4712 800,100,1500,1300", "stay 4713 1500,100,2200,1300"], Lines(d));
        Apply(book, d);

        // „Alle nach vorn“: alle Spalten heben, auch wenn ihr Rechteck gleich bleibt; die Fokusspalte zuletzt.
        d = book.SideFront(Key(4712));
        Assert.Equal(["frame 4711 100,100,800,1300", "frame 4713 1500,100,2200,1300", "frame 4712 800,100,1500,1300"], Lines(d));
        Apply(book, d);

        // Klick auf eine andere laufende Sitzung: das Nebeneinander endet, die Spalten liegen ohne Heben dahinter, das Ziel hebt.
        d = book.Front(Key(4714));
        Assert.Equal(["stay 4711 100,100,2200,1300", "stay 4712 100,100,2200,1300", "stay 4713 100,100,2200,1300",
                      "frame 4714 100,100,2200,1300"], Lines(d));
        Apply(book, d);
        Assert.Empty(book.Plan.Columns);

        // „In den Rahmen“: das Ziel hebt (auch mit gleichem Rechteck), sonst nichts.
        d = book.Reframe(Key(4712));
        Assert.Equal(["frame 4712 100,100,2200,1300"], Lines(d));
        Apply(book, d);

        // Nebeneinander aus zwei, dann beenden: legen ohne Heben.
        Apply(book, book.Toggle(Key(4713), raise: true));
        d = book.EndSide();
        Assert.All(d.Sends, s => Assert.False(s.Raise));
        Assert.NotEmpty(d.Sends);
        Apply(book, d);

        // Lösen mit Neuverteilen und Folgen: ohne Heben.
        Apply(book, book.Toggle(Key(4711), raise: true));
        d = book.Release(Key(4711));
        Assert.All(d.Sends, s => Assert.False(s.Raise));
        Apply(book, d);
        d = book.SetArea(Wide with { Rect = new PixelRect(150, 100, 2250, 1300) });
        Assert.NotEmpty(d.Sends);
        Assert.All(d.Sends, s => Assert.False(s.Raise));
    }

    [Fact]
    public void Marken_und_Stand_fuer_central_state()
    {
        var book = Book();
        // Spalte 1 war zuletzt aktiv (seen): „Nebeneinander beenden“ lässt sie vorn.
        var cockpits = new[] { Cockpit(4711, sessionId: "s1") with { Seen = T0 }, Cockpit(4712) with { Seen = T0.AddMinutes(-1) },
                               Cockpit(4713, sessionId: "s3") };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));

        CentralRowView Row(string id, int? pid) => new(new CentralSessionRow(id, CentralSource.Cockpit, null, null, null,
            CockpitStates.Working, null, null, pid, null, null, null, null, null, null), OpenKind.InCockpit);
        var views = book.Decorate([Row("s1", 4711), Row("pid:4712", 4712), Row("s3", 4713), Row("s4", null)]);

        Assert.Equal([1, 2, null, null], views.Select(v => v.Column));
        Assert.All(views, v => Assert.False(v.Front));   // im Nebeneinander gibt es kein „vorn“
        Assert.Equal(new CentralFrameView(3, ["s1", "pid:4712"]).Columns, book.View(views)!.Columns);
        Assert.Equal(3, book.View(views)!.MaxColumns);

        Apply(book, book.EndSide());
        views = book.Decorate(views);
        Assert.Equal([true, false, false, false], views.Select(v => v.Front));
        Assert.All(views, v => Assert.Null(v.Column));
        Assert.Null(new CentralFrameBook(() => _now).View(views));   // ohne Rahmen kein Stand
    }

    [Fact]
    public void Startrechteck_je_Rolle_und_Grenze()
    {
        var book = Book();
        Assert.Equal(Wide.Rect, book.StartRect(FrameStartRole.Front));
        Assert.Equal(Wide.Rect, book.StartRect(FrameStartRole.Column));   // nichts vorn: allein vorn

        var cockpits = new[] { Cockpit(4711), Cockpit(4712), Cockpit(4713) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Assert.Equal(new PixelRect(1150, 100, 2200, 1300), book.StartRect(FrameStartRole.Column));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Assert.Equal(new PixelRect(1500, 100, 2200, 1300), book.StartRect(FrameStartRole.Column));
        Apply(book, book.Toggle(Key(4713), raise: true));
        Assert.Null(book.StartRect(FrameStartRole.Column));   // voll

        Assert.Null(new CentralFrameBook(() => _now).StartRect(FrameStartRole.Front));   // ohne Rahmen
        Assert.Equal([Key(4711), Key(4712), Key(4713)], book.FramedWindows().Select(w => w.Key));
    }

    // ---- „Nebeneinander mit“

    [Fact]
    public void SideWith_legt_beide_ohne_Heben_und_haelt_sie_auch_minimiert_R6_1()
    {
        var book = Book();
        book.Observe([Cockpit(4711), Cockpit(4712), Cockpit(4713)]);
        Apply(book, book.Front(Key(4713)));   // eine dritte liegt vorn im ganzen Rahmen

        var decision = book.SideWith(Key(4711), Key(4712));

        // Spalte 1 = diese, Spalte 2 = die gewählte; 4713 bleibt dahinter (Rechteck unverändert, kein Befehl); nichts hebt.
        Assert.Equal(FrameChangeKind.Added, decision.Kind);
        Assert.Equal(["stay 4711 100,100,1150,1300", "stay 4712 1150,100,2200,1300"], Lines(decision));
        Assert.Null(decision.Front);
        Assert.Equal([Key(4711), Key(4712)], book.Plan.Columns);
        Assert.Equal(Key(4712), book.Plan.Front);
        Assert.Contains(Key(4713), book.Plan.Framed);
        Assert.True(decision.KeepMinimized?.SetEquals([Key(4711), Key(4712)]));   // auch minimiert legen
        Apply(book, decision);

        // Besteht ein Nebeneinander: nichts.
        var before = book.Plan;
        var again = book.SideWith(Key(4713), Key(4711));
        Assert.Equal(FrameChangeKind.None, again.Kind);
        Assert.Empty(again.Sends);
        Assert.Same(before, book.Plan);

        // Passt keine zweite Spalte: abgelehnt mit der Höchstzahl, nichts geändert.
        var narrow = new CentralFrameBook(() => _now);
        narrow.SetArea(Wide with { MaxColumns = 1 });
        narrow.Observe([Cockpit(4711), Cockpit(4712)]);
        var refused = narrow.SideWith(Key(4711), Key(4712));
        Assert.Equal(FrameChangeKind.Refused, refused.Kind);
        Assert.Equal(1, refused.Column);
        Assert.Empty(refused.Sends);
        Assert.Empty(narrow.Plan.Framed);
    }

    [Fact]
    public void Start_in_Spalte_1_neben_der_gewaehlten_R6_1()
    {
        var book = Book();
        var chosen = Cockpit(4712);
        book.Observe([chosen]);
        Apply(book, book.Front(Key(4712)));   // die gewählte liegt vorn

        var slot = book.StartRect(FrameStartRole.FirstColumn);
        Assert.Equal(new PixelRect(100, 100, 1150, 1300), slot);
        Assert.Empty(book.Expect(4800, FrameStartRole.FirstColumn, slot!.Value, raise: false, partner: Key(4712)).Sends);
        Assert.Throws<ArgumentException>(() => book.Expect(4801, FrameStartRole.FirstColumn, slot.Value, raise: false));

        // Das neue Cockpit meldet sich gerahmt: Spalte 1; die gewählte rückt ohne Heben in Spalte 2, auch minimiert.
        var decision = book.Reconcile([chosen with { Frame = CockpitFrameStates.Framed }, Cockpit(4800, CockpitFrameStates.Framed)], Dead);
        Assert.Equal([Key(4800), Key(4712)], book.Plan.Columns);
        Assert.Equal(["stay 4712 1150,100,2200,1300"], Lines(decision));
        Assert.True(decision.KeepMinimized?.SetEquals([Key(4712)]));
        Apply(book, decision);

        // Mit Nebeneinander kein Startrechteck dafür; ebenso ohne zweite Spalte und ohne gültige Fläche.
        Assert.Null(book.StartRect(FrameStartRole.FirstColumn));
        var narrow = new CentralFrameBook(() => _now);
        narrow.SetArea(Wide with { MaxColumns = 1 });
        Assert.Null(narrow.StartRect(FrameStartRole.FirstColumn));
        Assert.Null(new CentralFrameBook(() => _now).StartRect(FrameStartRole.FirstColumn));
    }

    [Fact]
    public void Start_in_Spalte_1_vor_Expect_und_ohne_die_gewaehlte_R6_1()
    {
        // Wettlauf 3: Die Statusdatei des neuen Cockpits kam vor Expect (aufgenommen ohne „vorn“); Expect wendet die Rolle an.
        var book = Book();
        var chosen = Cockpit(4712);
        book.Observe([chosen]);
        Apply(book, book.Front(Key(4712)));
        var slot = book.StartRect(FrameStartRole.FirstColumn)!.Value;
        book.Reconcile([chosen with { Frame = CockpitFrameStates.Framed }, Cockpit(4800, CockpitFrameStates.Framed)], Dead);
        var decision = book.Expect(4800, FrameStartRole.FirstColumn, slot, raise: false, partner: Key(4712));
        Assert.Equal([Key(4800), Key(4712)], book.Plan.Columns);
        Assert.Equal(["stay 4712 1150,100,2200,1300"], Lines(decision));
        Assert.True(decision.KeepMinimized?.SetEquals([Key(4712)]));

        // Die gewählte lebt nicht mehr, als sich das neue Cockpit meldet: es wird nur aufgenommen und füllt den Rahmen.
        var other = Book();
        other.Observe([chosen]);
        Apply(other, other.Front(Key(4712)));
        other.Expect(4800, FrameStartRole.FirstColumn, slot, raise: false, partner: Key(4712));
        var alone = other.Reconcile([Cockpit(4800, CockpitFrameStates.Framed)], Dead);
        Assert.Empty(other.Plan.Columns);
        Assert.Equal([Key(4800)], other.Plan.Framed);
        Assert.Equal(["stay 4800 100,100,2200,1300"], Lines(alone));
    }


    private const string S1 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d61";
    private const string S2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d62";

    private static IReadOnlyList<CentralRowView> Views(IReadOnlyList<CockpitStatus> cockpits, IReadOnlyList<ClaudeAgentEntry>? agents = null) =>
        CentralSessions.Merge(cockpits, agents, []).Select(r => new CentralRowView(r, OpenKind.NotOpen)).ToList();

    [Fact]
    public void Beendetes_Cockpit_im_Rahmen_behaelt_Spalte_und_vorn_W_1()
    {
        // Die Zeile eines beendeten Cockpits mit Kennung hat keine Prozessnummer (Quelle Past). Sie gehört über die
        // Kennung seiner Statusdatei zu seinem Platz im Plan – Spalte, „vorn“ und frame.columns bleiben vollständig.
        var book = Book();
        var a = Cockpit(4711, sessionId: S1);
        var b = Cockpit(4712, sessionId: S2);
        book.Observe([a, b]);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        _now += TimeSpan.FromSeconds(10);

        // In B endet Claude (/exit): die Ende-Anzeige bleibt in Spalte 2, die Statusdatei sagt weiter „framed“.
        IReadOnlyList<CockpitStatus> cockpits = [a with { Frame = CockpitFrameStates.Framed },
                                                 b with { State = CockpitStates.Ended, Frame = CockpitFrameStates.Framed }];
        Assert.Empty(book.Reconcile(cockpits, Dead).Sends);
        var views = book.Decorate(Views(cockpits));
        var ended = views.Single(v => v.Row.SessionId == S2);
        Assert.Equal(CentralSource.Past, ended.Row.Source);
        Assert.Null(ended.Row.Pid);
        Assert.Equal(1, views.Single(v => v.Row.SessionId == S1).Column);
        Assert.Equal(2, ended.Column);
        Assert.Equal([S1, S2], book.View(views)!.Columns);

        // A wird gelöst: das beendete liegt allein vorn im Rahmen und trägt „vorn“.
        Apply(book, book.Release(Key(4711)));
        views = book.Decorate(views);
        Assert.True(views.Single(v => v.Row.SessionId == S2).Front);
        Assert.False(views.Single(v => v.Row.SessionId == S1).Front);
        Assert.Empty(book.View(views)!.Columns);

        // Läuft die Sitzung des beendeten Cockpits inzwischen in einem Terminal, trägt die Zeile „Terminal“ die Marke ebenso.
        var terminal = book.Decorate(Views(cockpits, [new ClaudeAgentEntry("ab12cd34", S2, "interactive", null, 9999)]));
        var row = terminal.Single(v => v.Row.SessionId == S2);
        Assert.Equal(CentralSource.Terminal, row.Row.Source);
        Assert.True(row.Front);
    }

    [Fact]
    public void Nach_dem_Weggang_des_vorderen_wird_das_zuletzt_aktive_vorn_W_2()
    {
        // Geht das vordere Cockpit (gelöst, geschlossen, herausgezogen) und bleibt kein
        // Nebeneinander, liegt das zuletzt aktive gerahmte (Feld seen) vorn – ein Plan-Übergang ohne Befehl, nichts hebt.
        var book = Book();
        var cockpits = new[] { Cockpit(4711) with { Seen = T0.AddMinutes(-2) }, Cockpit(4712) with { Seen = T0 },
                               Cockpit(4713) with { Seen = T0.AddMinutes(-1) }, Cockpit(4714) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Front(Key(4712)));
        Apply(book, book.Front(Key(4713)));   // 4713 vorn, 4711 und 4712 dahinter

        // Lösen des vorderen: 4712 war zuletzt aktiv.
        var released = book.Release(Key(4713));
        Assert.Empty(released.Sends);
        Assert.Equal(Key(4712), book.Plan.Front);

        // Der nächste Strg+Klick legt daneben statt allein.
        var side = book.Toggle(Key(4714), raise: true);
        Assert.Equal(FrameChangeKind.Added, side.Kind);
        Assert.Equal([Key(4712), Key(4714)], book.Plan.Columns);
        Apply(book, side);
        Apply(book, book.Front(Key(4711)));   // Klick auf 4711: das Nebeneinander endet, 4711 vorn

        // Das vordere schließt (fehlt in der Lesung und lebt nicht mehr): wieder das zuletzt aktive der übrigen.
        _now += TimeSpan.FromSeconds(10);
        var framed = cockpits.Select(c => c with { Frame = CockpitFrameStates.Framed }).ToArray();
        var closed = book.Reconcile([framed[1], framed[3]], Dead);
        Assert.Empty(closed.Sends);
        Assert.Equal(Key(4712), book.Plan.Front);

        // Ohne seen: das zuletzt aufgenommene.
        var plain = Book();
        plain.Observe([Cockpit(4721), Cockpit(4722), Cockpit(4723)]);
        Apply(plain, plain.Front(Key(4721)));
        Apply(plain, plain.Front(Key(4722)));
        Apply(plain, plain.Front(Key(4723)));
        plain.Release(Key(4723));
        Assert.Equal(Key(4722), plain.Plan.Front);
    }

    [Fact]
    public void Observe_behaelt_das_Fenster_eines_gerahmten_das_in_der_Lesung_fehlt_K_1()
    {
        // Fehlt die Datei eines gerahmten Cockpits in der Lesung eines Ablaufs kurz, bleibt sein Fenster bekannt;
        // ein Strg+Klick danach legt es weiter in seine Spalte.
        var book = Book();
        var cockpits = new[] { Cockpit(4711), Cockpit(4712), Cockpit(4713) };
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));

        book.Observe([cockpits[0], cockpits[2]]);   // die Datei von 4712 war gerade nicht lesbar
        Assert.Equal([Key(4711), Key(4712)], book.FramedWindows().Select(w => w.Key));
        var d = book.Toggle(Key(4713), raise: true);
        Assert.Equal(["frame 4711 100,100,800,1300", "frame 4712 800,100,1500,1300", "frame 4713 1500,100,2200,1300"], Lines(d));
    }
}
