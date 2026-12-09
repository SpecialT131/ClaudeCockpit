// FrameRestoreTests.cs – Tests der Regeln für das Hauptfenster im Rahmen der Zentrale (FrameRestore) und der Erkennung
//                        „eigene Lage zählt nicht, fremde löst“ über OwnerPlacementWatch mit einer Probe-Attrappe
// Stand: 2026-11-22
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class FrameRestoreTests
{
    private static readonly ScreenInfo Left = new(new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true);
    private static readonly ScreenInfo Right = new(new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), false);
    private static readonly ScreenInfo[] Screens = [Left, Right];

    private static readonly WindowPlacement Current = new(100, 100, 1200, 800, false);
    private static readonly WindowPlacement BesideOriginal = new(0, 0, 2560, 1392, true);
    private static readonly WindowPlacement FrameBefore = new(50, 60, 1000, 700, false);

    // ── Schachtelung der Lage vor dem Rahmen ──────────────────────────────────────────────────────────────

    [Fact]
    public void BeforeFrame_im_Rahmen_bleibt_die_Lage_vor_dem_ersten_Einlegen()
    {
        Assert.Equal(FrameBefore, FrameRestore.BeforeFrame(framed: true, FrameBefore, BesideOriginal, Current));
        // Start mit --cockpit-frame: es gibt keine, auch beim erneuten Legen nicht.
        Assert.Null(FrameRestore.BeforeFrame(framed: true, frameBefore: null, BesideOriginal, Current));
    }

    [Fact]
    public void BeforeFrame_ausserhalb_umschliesst_der_Rahmen_ein_laufendes_neben()
    {
        Assert.Equal(BesideOriginal, FrameRestore.BeforeFrame(framed: false, FrameBefore, BesideOriginal, Current));
        Assert.Equal(Current, FrameRestore.BeforeFrame(framed: false, FrameBefore, besideOriginal: null, Current));
        Assert.Null(FrameRestore.BeforeFrame(framed: false, FrameBefore, besideOriginal: null, current: null));
    }

    // ── Schritt beim Lösen ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Decide_minimiert_bleibt_minimiert_auch_ohne_Lage_davor()
    {
        Assert.Equal(FrameReleaseStep.Minimized, FrameRestore.Decide(Current, minimized: true, active: false));
        Assert.Equal(FrameReleaseStep.Minimized, FrameRestore.Decide(BesideOriginal, minimized: true, active: true));
        Assert.Equal(FrameReleaseStep.Minimized, FrameRestore.Decide(before: null, minimized: true, active: false));
    }

    [Fact]
    public void Decide_ohne_Lage_davor_versetzt()
    {
        Assert.Equal(FrameReleaseStep.Offset, FrameRestore.Decide(before: null, minimized: false, active: true));
        Assert.Equal(FrameReleaseStep.Offset, FrameRestore.Decide(before: null, minimized: false, active: false));
    }

    [Fact]
    public void Decide_vorher_maximiert_nur_aktiv_sofort_sonst_normal_dann_maximiert()
    {
        Assert.Equal(FrameReleaseStep.Maximize, FrameRestore.Decide(BesideOriginal, minimized: false, active: true));
        Assert.Equal(FrameReleaseStep.NormalThenMaximize, FrameRestore.Decide(BesideOriginal, minimized: false, active: false));
        Assert.Equal(FrameReleaseStep.Normal, FrameRestore.Decide(Current, minimized: false, active: false));
        Assert.Equal(FrameReleaseStep.Normal, FrameRestore.Decide(Current, minimized: false, active: true));
    }

    // ── Versatz ohne Lage davor ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Offset_32_px_nach_rechts_unten_wenn_Platz_ist()
    {
        var visible = new PixelRect(3000, 100, 4000, 900);
        Assert.Equal(new PixelRect(3032, 132, 4032, 932), FrameRestore.Offset(visible, Right));
        Assert.Equal(32, FrameRestore.ReleaseOffset);
    }

    [Fact]
    public void Offset_bleibt_im_Arbeitsbereich_und_wird_dafuer_hoechstens_32_px_kleiner()
    {
        // Rahmen bis an den rechten und unteren Rand des Arbeitsbereichs: die Ecke links oben rückt, rechts und unten bleiben.
        var visible = new PixelRect(3200, 60, 4480, 1032);
        var moved = FrameRestore.Offset(visible, Right);
        Assert.Equal(new PixelRect(3232, 92, 4480, 1032), moved);
        Assert.Equal(1280 - 32, moved.Right - moved.Left);
    }

    [Fact]
    public void Offset_ohne_Bildschirm_nur_versetzt_und_weit_ausserhalb_nicht_zerdrueckt()
    {
        var visible = new PixelRect(10, 10, 810, 610);
        Assert.Equal(new PixelRect(42, 42, 842, 642), FrameRestore.Offset(visible, null));
        // Liegt das Rechteck größtenteils außerhalb des Arbeitsbereichs, nur versetzen (nie auf weniger als die Hälfte).
        var outside = new PixelRect(4300, 900, 5100, 1500);
        Assert.Equal(new PixelRect(4332, 932, 5132, 1532), FrameRestore.Offset(outside, Right));
    }

    // ── Nach einem Wechsel der Skalierung ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void SameScreen_nur_wenn_das_Fenster_auf_dem_Bildschirm_des_Rahmens_blieb()
    {
        var frame = new PixelRect(3000, 100, 4400, 1000);
        Assert.True(FrameRestore.SameScreen(Screens, frame, new PixelRect(2990, 90, 4300, 950)));   // nur neu skaliert
        Assert.False(FrameRestore.SameScreen(Screens, frame, new PixelRect(100, 100, 1500, 1000)));  // anderer Bildschirm
        Assert.False(FrameRestore.SameScreen(Screens, frame, null));                                 // nicht lesbar
        Assert.False(FrameRestore.SameScreen([], frame, frame));                                     // keine Bildschirme
    }

    // ── „Eigene Lage zählt nicht, fremde löst“ über OwnerPlacementWatch ──────────────────────────────────

    private static readonly PixelRect FrameOuter = new(2993, 100, 4407, 1007);    // Rahmen plus unsichtbarer Rand
    private static readonly PixelRect FrameFirst = new(3000, 100, 4400, 1000);    // erst ohne Randausgleich gesetzt
    private static readonly PixelRect Narrow = new(2993, 100, 3847, 1007);        // „neben“ im Rahmen: Cockpit links
    private static readonly PixelRect Foreign = new(500, 300, 1700, 1100);

    private sealed class FakeProbe : IWindowPlacementProbe
    {
        public bool Available { get; set; } = true;
        public PixelRect? WindowRect { get; set; } = new PixelRect(100, 100, 1300, 900);
        public bool IsMaximized { get; set; }
        public bool IsMinimized { get; set; }
        public bool IsArranged { get; set; }
    }

    /// <summary>Wie das Hauptfenster einlegt: neue Instanz, Platzierung beginnt, eigenes Legen und Randausgleich unter Own
    /// (SetWindowPos löst WM_WINDOWPOSCHANGED synchron aus, Check dazwischen), dann das Ende der Platzierung.</summary>
    private static OwnerPlacementWatch Framed(FakeProbe probe)
    {
        var watch = new OwnerPlacementWatch(probe, maximizeRequested: false);
        watch.BeginPlacing();
        Assert.True(watch.Own(() =>
        {
            probe.IsMaximized = false;                                   // aus „maximiert“ nach „normal“
            probe.WindowRect = FrameFirst;
            return watch.Check() == OwnerPlacementChange.None;
        }));
        Assert.True(watch.Own(() =>
        {
            probe.WindowRect = FrameOuter;                               // Randausgleich nach dem Zeigen
            return watch.Check() == OwnerPlacementChange.None;
        }));
        watch.EndPlacing();                                              // merkt FrameOuter
        return watch;
    }

    [Fact]
    public void Eigenes_Legen_Randausgleich_DPI_und_neben_im_Rahmen_loesen_nicht()
    {
        var probe = new FakeProbe { IsMaximized = true, WindowRect = new PixelRect(-8, -8, 2568, 1400) };
        var watch = Framed(probe);
        Assert.Equal(OwnerPlacementChange.None, watch.Check());          // Aktivieren, Z-Reihenfolge: Rechteck gleich

        Assert.True(watch.Own(() =>
        {
            probe.WindowRect = new PixelRect(2990, 95, 4300, 950);       // WPF übernimmt das Rechteck von WM_DPICHANGED
            var during = watch.Check();
            probe.WindowRect = FrameOuter;                               // DPI-Nachsetzen
            return during == OwnerPlacementChange.None;
        }));
        watch.RememberSetRect();

        Assert.True(watch.Own(() =>
        {
            probe.WindowRect = Narrow;                                   // BesideArrangement.Begin im Rahmen
            return watch.Check() == OwnerPlacementChange.None;
        }));
        watch.RememberSetRect();                                         // nach jeder eigenen Lage
        Assert.Equal(OwnerPlacementChange.None, watch.Check());

        Assert.True(watch.Own(() =>
        {
            probe.WindowRect = FrameOuter;                               // Agentenfenster zu: RestoreIfUnchanged
            return watch.Check() == OwnerPlacementChange.None;
        }));
        watch.RememberSetRect();

        probe.IsMinimized = true;                                        // Minimieren löst nicht
        probe.WindowRect = new PixelRect(-32000, -32000, -31840, -31972);
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        probe.IsMinimized = false;
        probe.WindowRect = FrameOuter;                                   // wiederhergestellt an derselben Stelle
        Assert.Equal(OwnerPlacementChange.None, watch.Check());
        Assert.False(watch.Changed);
    }

    [Fact]
    public void Fremdes_Rechteck_loest_genau_einmal()
    {
        var probe = new FakeProbe();
        var watch = Framed(probe);
        probe.WindowRect = Foreign;                                      // Win+Umschalt+Pfeil, SetWindowPos von außen
        Assert.Equal(OwnerPlacementChange.Moved, watch.Check());
        Assert.True(watch.Changed);
        probe.WindowRect = FrameOuter;
        Assert.Equal(OwnerPlacementChange.None, watch.Check());          // einmal je Instanz
    }

    [Fact]
    public void Ziehen_in_der_modalen_Schleife_loest_an_ihrem_Ende()
    {
        var probe = new FakeProbe();
        var watch = Framed(probe);
        watch.EnterSizeMove();
        probe.WindowRect = Foreign;
        Assert.Equal(OwnerPlacementChange.None, watch.Check());          // während des Ziehens nie
        Assert.Equal(OwnerPlacementChange.Moved, watch.ExitSizeMove());
    }

    [Fact]
    public void Maximiert_und_angedockt_loesen()
    {
        var maximized = new FakeProbe();
        var watch = Framed(maximized);
        maximized.IsMaximized = true;                                    // Doppelklick auf den Titel, Win+↑
        maximized.WindowRect = new PixelRect(2552, -8, 4488, 1040);
        Assert.Equal(OwnerPlacementChange.Maximized, watch.Check());

        var snapped = new FakeProbe();
        var other = Framed(snapped);
        snapped.IsArranged = true;                                       // Win+←, an den Rand gezogen
        Assert.Equal(OwnerPlacementChange.Snapped, other.Check());
    }

    // ── angedockt vor dem Einlegen (Grundlinie nach der eigenen Lage) ─────────────────────

    [Fact]
    public void Mit_Grundlinie_loest_ein_nach_dem_Legen_noch_angedocktes_Fenster_erst_mit_einer_Bewegung()
    {
        var probe = new FakeProbe { IsArranged = true };                 // vorher mit Win+← angedockt
        var watch = new OwnerPlacementWatch(probe, maximizeRequested: false, arrangedBaseline: true);
        watch.BeginPlacing();
        watch.Own(() => { probe.WindowRect = FrameOuter; return true; });   // Windows hebt „angedockt“ vielleicht nicht auf
        watch.EndPlacing();
        Assert.Equal(OwnerPlacementChange.None, watch.Check());          // Heben, Aktivieren durch front
        probe.WindowRect = Foreign;
        Assert.Equal(OwnerPlacementChange.Moved, watch.Check());
    }

    [Fact]
    public void Mit_Grundlinie_loest_neues_Andocken_und_ohne_Grundlinie_bleibt_alles_wie_bisher()
    {
        var probe = new FakeProbe();
        var watch = new OwnerPlacementWatch(probe, maximizeRequested: false, arrangedBaseline: true);
        watch.BeginPlacing();
        watch.Own(() => { probe.WindowRect = FrameOuter; return true; });
        watch.EndPlacing();                                              // nicht angedockt gemerkt
        probe.IsArranged = true;                                         // jetzt angedockt (gleiches Rechteck)
        Assert.Equal(OwnerPlacementChange.Snapped, watch.Check());

        var old = new FakeProbe { IsArranged = true };                   // Nebenfenster: ohne Grundlinie
        var side = new OwnerPlacementWatch(old, maximizeRequested: false);
        side.BeginPlacing();
        side.EndPlacing();
        Assert.Equal(OwnerPlacementChange.Snapped, side.Check());
    }

    // ── Lage nach dem Rahmen, nie ein Rahmenrechteck ─────────────────────────

    private static readonly WindowPlacement BeforeMax = new(0, 0, 2560, 1392, true);
    private static readonly PixelRect SetNormal = new(433, 100, 1847, 1007);      // rcNormalPosition der letzten eigenen Lage
    private static readonly WindowShape SetShape = new(FrameOuter, false, false, SetNormal);

    [Fact]
    public void Unmoved_normal_gleich_minimiert_mit_gleichem_Wiederherstellungsrechteck_sonst_bewegt()
    {
        Assert.True(FrameRestore.Unmoved(SetShape, SetShape));
        Assert.True(FrameRestore.Unmoved(SetShape, SetShape with { Rect = new PixelRect(2994, 101, 4408, 1008) }));   // ± 2 px
        Assert.False(FrameRestore.Unmoved(SetShape, SetShape with { Rect = Foreign }));
        Assert.False(FrameRestore.Unmoved(SetShape, SetShape with { Maximized = true }));
        Assert.True(FrameRestore.Unmoved(SetShape, new WindowShape(new PixelRect(-32000, -32000, -31840, -31972), false, true, SetNormal)));
        Assert.False(FrameRestore.Unmoved(SetShape, new WindowShape(new PixelRect(-32000, -32000, -31840, -31972), false, true, new PixelRect(0, 0, 900, 700))));
    }

    [Fact]
    public void AfterFrame_a_und_b_detach_unbewegt_gilt_die_Lage_vor_dem_Rahmen()
    {
        // (a) Zentrale geschlossen (detach), dann das Cockpit geschlossen; (b) danach erneut eingelegt: dieselbe Regel.
        var spalte = new WindowPlacement(SetNormal.Left, SetNormal.Top, SetNormal.Right - SetNormal.Left, SetNormal.Bottom - SetNormal.Top, false);
        Assert.Equal(BeforeMax, FrameRestore.AfterFrame(BeforeMax, SetNormal, unmoved: true, current: spalte));
        Assert.Null(FrameRestore.AfterFrame(before: null, SetNormal, unmoved: true, current: spalte));   // Start im Rahmen
    }

    [Fact]
    public void AfterFrame_c_detach_waehrend_neben_im_Rahmen_nie_der_Rahmen()
    {
        // „neben“ endet beim detach; die letzte eigene Lage ist das schmale Cockpit, unbewegt → Lage vor dem Rahmen.
        var narrowNormal = new PixelRect(433, 100, 1287, 1007);
        var narrowShape = new WindowShape(Narrow, false, false, narrowNormal);
        Assert.True(FrameRestore.Unmoved(narrowShape, narrowShape));
        Assert.Equal(BeforeMax, FrameRestore.AfterFrame(BeforeMax, narrowNormal, unmoved: true, current: null));
        // Begann danach ein neues „neben“ am unbewegten Cockpit, ist dessen Lage davor die schmale Lage: zählt als unbewegt.
        var besideOriginal = new WindowPlacement(433, 100, 854, 907, false);
        Assert.True(FrameRestore.SameNormal(besideOriginal, narrowNormal));
        Assert.False(FrameRestore.SameNormal(besideOriginal with { Left = 600 }, narrowNormal));
    }

    [Fact]
    public void AfterFrame_d_aus_dem_Rahmen_maximiert_oder_angedockt_ersetzt_die_Normallage()
    {
        var frameNormal = new WindowPlacement(SetNormal.Left, SetNormal.Top, SetNormal.Right - SetNormal.Left, SetNormal.Bottom - SetNormal.Top, true);
        var before = new WindowPlacement(50, 60, 1000, 700, false);
        // Maximiert aus dem Rahmen: Normallage = Lage vor dem Rahmen, „maximiert“ bleibt.
        Assert.Equal(new WindowPlacement(50, 60, 1000, 700, true), FrameRestore.AfterFrame(before, SetNormal, unmoved: false, frameNormal));
        // Angedockt aus dem Rahmen: rcNormalPosition ist der Rahmen, nicht maximiert.
        Assert.Equal(before, FrameRestore.AfterFrame(before, SetNormal, unmoved: false, frameNormal with { Maximized = false }));
        // Ohne Lage davor: nichts schreiben statt des Rahmens.
        Assert.Null(FrameRestore.AfterFrame(before: null, SetNormal, unmoved: false, frameNormal));
    }

    [Fact]
    public void AfterFrame_vom_Owner_weggezogen_gilt_die_Lage_von_jetzt()
    {
        var moved = new WindowPlacement(500, 300, 1200, 800, false);
        Assert.Equal(moved, FrameRestore.AfterFrame(BeforeMax, SetNormal, unmoved: false, moved));
        Assert.Equal(moved, FrameRestore.AfterFrame(before: null, SetNormal, unmoved: false, moved));
        Assert.Null(FrameRestore.AfterFrame(BeforeMax, SetNormal, unmoved: false, current: null));   // nicht lesbar
    }


    private static readonly PixelRect FrameNormal = new(433, 100, 1847, 1007);   // Normallage des vollen Rahmens
    private static readonly PixelRect NarrowNormal = new(433, 100, 1287, 1007);  // letzte eigene Lage: „neben“ im Rahmen

    [Fact]
    public void AfterFrame_N1_Normallage_gleich_dem_vollen_Rahmen_wird_ersetzt()
    {
        // „neben“ begann im Rahmen; seine Lage davor ist der volle Rahmen, die letzte eigene Lage die schmale.
        var rahmen = new WindowPlacement(FrameNormal.Left, FrameNormal.Top, FrameNormal.Right - FrameNormal.Left,
                                         FrameNormal.Bottom - FrameNormal.Top, false);
        var before = new WindowPlacement(50, 60, 1000, 700, true);
        Assert.Equal(before with { Maximized = false },
                     FrameRestore.AfterFrame(before, NarrowNormal, unmoved: false, rahmen, frameNormal: FrameNormal));
        Assert.Null(FrameRestore.AfterFrame(before: null, NarrowNormal, unmoved: false, rahmen, frameNormal: FrameNormal));
        // Ohne den Rahmen als Vergleich bliebe es beim alten Verhalten (die Lage von jetzt).
        Assert.Equal(rahmen, FrameRestore.AfterFrame(before, NarrowNormal, unmoved: false, rahmen));
        // Eine andere Lage bleibt die Lage von jetzt.
        var moved = new WindowPlacement(500, 300, 1200, 800, false);
        Assert.Equal(moved, FrameRestore.AfterFrame(before, NarrowNormal, unmoved: false, moved, frameNormal: FrameNormal));
    }

    [Fact]
    public void Unmoved_N2_minimiert_aus_maximiert_gilt_als_bewegt()
    {
        var minimized = new WindowShape(new PixelRect(-32000, -32000, -31840, -31972), false, true, SetNormal);
        Assert.True(FrameRestore.Unmoved(SetShape, minimized));
        Assert.False(FrameRestore.Unmoved(SetShape, minimized, restoresMaximized: true));
        // Dann übernimmt AfterFrame „maximiert“ von jetzt über die Normallage.
        var current = new WindowPlacement(SetNormal.Left, SetNormal.Top, SetNormal.Right - SetNormal.Left,
                                          SetNormal.Bottom - SetNormal.Top, true);
        var before = new WindowPlacement(50, 60, 1000, 700, false);
        Assert.Equal(before with { Maximized = true }, FrameRestore.AfterFrame(before, SetNormal, unmoved: false, current));
    }


    [Fact]
    public void KeepAfterRelease_ohne_Lage_davor_oder_gescheitert_gilt_die_Lage_nach_dem_Rahmen_weiter()
    {
        Assert.True(FrameRestore.KeepAfterRelease(before: null, FrameReleaseStep.Offset));      // 32 px versetzt
        Assert.True(FrameRestore.KeepAfterRelease(before: null, FrameReleaseStep.Minimized));
        Assert.True(FrameRestore.KeepAfterRelease(BeforeMax, step: null));                     // Lösen gescheitert
        Assert.False(FrameRestore.KeepAfterRelease(BeforeMax, FrameReleaseStep.Maximize));       // zurück an die Lage davor
        Assert.False(FrameRestore.KeepAfterRelease(Current, FrameReleaseStep.Normal));
        Assert.False(FrameRestore.KeepAfterRelease(Current, FrameReleaseStep.Minimized));
    }

    [Fact]
    public void Versatz_ohne_Lage_davor_unbewegt_oder_nur_maximiert_schreibt_nichts_weggezogen_die_Lage_von_jetzt()
    {
        var offsetNormal = new PixelRect(465, 132, 1847, 1007);    // letzte eigene Lage: versetzt gelöst
        var offsetShape = new WindowShape(new PixelRect(3025, 132, 4407, 1007), false, false, offsetNormal);
        Assert.Null(FrameRestore.AfterFrame(before: null, offsetNormal, FrameRestore.Unmoved(offsetShape, offsetShape), current: null));
        var maximizedFromOffset = new WindowPlacement(465, 132, 1382, 875, true);
        Assert.Null(FrameRestore.AfterFrame(before: null, offsetNormal, unmoved: false, maximizedFromOffset, frameNormal: FrameNormal));
        var moved = new WindowPlacement(500, 300, 1200, 800, false);
        Assert.Equal(moved, FrameRestore.AfterFrame(before: null, offsetNormal, unmoved: false, moved, frameNormal: FrameNormal));
    }

    // ── „neben“ im Rahmen nur, wenn das Agentenfenster folgen kann ───────────────

    [Fact]
    public void BesideTarget_nur_bei_neben_und_folgendem_Agentenfenster()
    {
        var mainTarget = new PixelRect(3000, 100, 3854, 1000);
        var beside = new AutoLayout(AutoLayoutKind.Beside, new PixelRect(3854, 100, 4400, 1000), false, mainTarget, "neben dem Cockpit");
        Assert.Equal(mainTarget, FrameRestore.BesideTarget(beside, agentCanFollow: true));
        Assert.Null(FrameRestore.BesideTarget(beside, agentCanFollow: false));           // von Hand gelegt, maximiert, minimiert
        var free = new AutoLayout(AutoLayoutKind.FreeScreen, new PixelRect(0, 0, 2560, 1392), true, null, "freier Bildschirm 1");
        Assert.Null(FrameRestore.BesideTarget(free, agentCanFollow: true));
        Assert.Null(FrameRestore.BesideTarget(beside with { MainRect = null }, agentCanFollow: true));
    }

    [Fact]
    public void Je_Einlegen_eine_neue_Instanz_erkennt_wieder()
    {
        var probe = new FakeProbe();
        var first = Framed(probe);
        probe.WindowRect = Foreign;
        Assert.Equal(OwnerPlacementChange.Moved, first.Check());          // gelöst

        var second = Framed(probe);                                      // „In den Rahmen“: neues Einlegen
        Assert.False(second.Changed);
        Assert.Equal(OwnerPlacementChange.None, second.Check());
        probe.WindowRect = Foreign;
        Assert.Equal(OwnerPlacementChange.Moved, second.Check());
        Assert.True(first.Changed);                                       // die alte bleibt, wie sie war
    }

    // ---- FrameStay holt ein minimiertes Cockpit nicht
    //      zurück – es bekommt nur seine Normallage (Rechteck des Rahmens) und erscheint beim Wiederherstellen in seiner Spalte.

    [Theory]
    [InlineData(true, true, false, true, FrameCommandStep.Raise)]      // liegt schon so: Frame hebt nur
    [InlineData(true, true, false, false, FrameCommandStep.Nothing)]   // FrameStay mit gleichem Rechteck: nichts
    [InlineData(true, true, true, false, FrameCommandStep.Nothing)]    // minimiert, gleiches Rechteck, FrameStay: bleibt liegen
    [InlineData(true, true, true, true, FrameCommandStep.Place)]       // minimiert, Frame (Klick): wiederherstellen und heben
    [InlineData(true, false, false, false, FrameCommandStep.Place)]    // Platzierung läuft noch: neu legen
    [InlineData(false, true, true, false, FrameCommandStep.Place)]     // anderes Rechteck: legen (minimiert bleibt es, KeepsMinimized)
    [InlineData(false, false, false, true, FrameCommandStep.Place)]
    public void CommandStep_je_Lage_K_1(bool sameRect, bool settled, bool minimized, bool raise, FrameCommandStep expected) =>
        Assert.Equal(expected, FrameRestore.CommandStep(sameRect, settled, minimized, raise));

    [Theory]
    [InlineData(false, true, true)]    // FrameStay an ein minimiertes: bleibt minimiert (SW_SHOWMINNOACTIVE)
    [InlineData(true, true, false)]    // Frame (Klick, Strg+Klick, alle nach vorn): wie bisher wiederherstellen
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public void KeepsMinimized_nur_FrameStay_an_ein_minimiertes_K_1(bool raise, bool minimized, bool expected) =>
        Assert.Equal(expected, FrameRestore.KeepsMinimized(raise, minimized));

    [Fact]
    public void Minimiert_gelegt_gilt_als_unbewegt_und_gibt_nie_ein_Rahmenrechteck_her_K_1_R4_2()
    {
        // Minimiert in eine Spalte gelegt: die letzte eigene Lage ist die minimierte mit dem Spaltenrechteck als Normallage.
        var before = new WindowPlacement(10, 10, 800, 600, false);
        var column = new PixelRect(1150, 100, 2200, 1300);
        var set = new WindowShape(new PixelRect(-32000, -32000, -31840, -31972), false, true, column);
        // detach, dann noch minimiert geschlossen: unbewegt → die Lage vor dem Rahmen.
        Assert.True(FrameRestore.Unmoved(set, set));
        Assert.Equal(before, FrameRestore.AfterFrame(before, set.NormalRect, unmoved: true, current: null));
        var now = new WindowShape(column, false, false, column);
        Assert.False(FrameRestore.Unmoved(set, now));
        var current = new WindowPlacement(column.Left, column.Top, column.Right - column.Left, column.Bottom - column.Top, false);
        Assert.Equal(before, FrameRestore.AfterFrame(before, set.NormalRect, unmoved: false, current, frameNormal: column));
    }
}
