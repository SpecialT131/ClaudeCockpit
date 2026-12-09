// AgentWindowLayoutTests.cs – Platz des automatisch geöffneten Agentenfensters (AgentWindowLayout.Choose, Column,
//                             ScreenOf, ColumnOn)
// Stand: 2026-11-03
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentWindowLayoutTests
{
    // Hauptbildschirm P, rechts S, links L (je 1920 × 1080, Taskleiste 40 px); H rechts mit 2560 × 1440 bei 150 %.
    private static readonly ScreenInfo P = new(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true);
    private static readonly ScreenInfo S = new(new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 0, 3840, 1040), false);
    private static readonly ScreenInfo L = new(new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1920, 0, 0, 1040), false);
    private static readonly ScreenInfo H = new(new PixelRect(1920, 0, 4480, 1440), new PixelRect(1920, 0, 4480, 1380), false, 1.5);

    private const int Own = 100;
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Hintergrund in Standardgröße (1200 × 800) mittig im Arbeitsbereich von P.</summary>
    private static readonly AutoLayout BackgroundOnP =
        new(AutoLayoutKind.Background, new PixelRect(360, 120, 1560, 920), false, null, "Hintergrund: zu schmal");

    /// <summary>Rechteck eines auf <paramref name="s"/> maximierten Fensters (8 Pixel über den Arbeitsbereich hinaus).</summary>
    private static PixelRect Max(ScreenInfo s) =>
        new(s.WorkArea.Left - 8, s.WorkArea.Top - 8, s.WorkArea.Right + 8, s.WorkArea.Bottom + 8);

    /// <summary>Eintrag der Registry: gestartet <paramref name="minutes"/> nach T0, Hauptfenster auf <paramref name="main"/>,
    /// automatisches Agentenfenster auf <paramref name="auto"/>.</summary>
    private static CockpitEntry Entry(int pid, int minutes, ScreenInfo main, ScreenInfo? auto = null) =>
        new(pid, T0.AddMinutes(minutes), main.Bounds, auto?.Bounds);

    private static AutoLayout Choose(
        IReadOnlyList<ScreenInfo> screens, PixelRect main, bool maximized = true, bool minimized = false,
        IReadOnlyList<CockpitEntry>? cockpits = null, int ownPid = Own, string singleScreen = "beside", string screen = "auto") =>
        AgentWindowLayout.Choose(new AutoLayoutInput(screens, main, maximized, minimized, cockpits ?? [], ownPid, singleScreen, screen));

    private static AutoLayout Free(ScreenInfo s, string rule) => new(AutoLayoutKind.FreeScreen, s.WorkArea, true, null, rule);

    private static AutoLayout Beside(PixelRect agent, PixelRect main, string rule = "neben dem Cockpit") =>
        new(AutoLayoutKind.Beside, agent, false, main, rule);

    [Fact]
    public void Ein_Bildschirm_maximiertes_Cockpit_neben()
    {
        // 1920 × 1040: Agent rechts 40 % = 768 (mehr als 720), Hauptfenster links 1152, beide volle Höhe.
        Assert.Equal(Beside(new PixelRect(1152, 0, 1920, 1040), new PixelRect(0, 0, 1152, 1040)),
                     Choose([P], Max(P), cockpits: [Entry(Own, 0, P)]));
        // Ohne Registry (Liste leer) gilt dasselbe.
        Assert.Equal(Beside(new PixelRect(1152, 0, 1920, 1040), new PixelRect(0, 0, 1152, 1040)), Choose([P], Max(P)));
    }

    [Fact]
    public void Neben_mit_teilweise_verdecktem_Cockpit_bleibt_im_Arbeitsbereich()
    {
        // Hauptfenster (200, 100, 2220, 1000) ragt rechts 300 px über den Bildschirm P: geteilt wird der sichtbare Teil.
        Assert.Equal(Beside(new PixelRect(1200, 100, 1920, 1000), new PixelRect(200, 100, 1200, 1000)),
                     Choose([P], new PixelRect(200, 100, 2220, 1000), maximized: false, cockpits: [Entry(Own, 0, P)]));
    }

    [Fact]
    public void Neben_auf_zweitem_Bildschirm_mit_Skalierung()
    {
        // Bildschirm 1 = Hauptbildschirm (nie frei), Cockpit maximiert auf H (150 %, Arbeitsbereich 2560 breit):
        // 40 % = 1024 < 720 × 1,5 = 1080 → Agent 1080, Hauptfenster 1480 ≥ 640 × 1,5 = 960.
        Assert.Equal(Beside(new PixelRect(3400, 0, 4480, 1380), new PixelRect(1920, 0, 3400, 1380)),
                     Choose([P, H], Max(H), cockpits: [Entry(Own, 0, H)]));
        // Derselbe Bildschirm bei 100 %: 40 % gelten (1024).
        var h1 = H with { Scale = 1.0 };
        Assert.Equal(Beside(new PixelRect(3456, 0, 4480, 1380), new PixelRect(1920, 0, 3456, 1380)),
                     Choose([P, h1], Max(h1), cockpits: [Entry(Own, 0, h1)]));
    }

    [Fact]
    public void Zweiter_Bildschirm_frei_maximiert()
    {
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"), Choose([P, S], Max(P), cockpits: [Entry(Own, 0, P)]));
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"), Choose([S, P], Max(P)));
        // Mehrere freie: der erste nach links, dann oben (Nummer = Stelle in dieser Reihenfolge).
        Assert.Equal(Free(L, "freier Bildschirm 1, Spalte 1/1"), Choose([S, P, L], Max(P), cockpits: [Entry(Own, 0, P)]));
    }

    [Fact]
    public void Hauptbildschirm_ist_nie_frei()
    {
        var beside = Beside(new PixelRect(3072, 0, 3840, 1040), new PixelRect(1920, 0, 3072, 1040));
        Assert.Equal(beside, Choose([P, S], Max(S), cockpits: [Entry(Own, 0, S)]));
        Assert.Equal(beside, Choose([P, S], Max(S)));
        // L trägt das Hauptfenster eines anderen Cockpits, P bleibt trotzdem tabu.
        Assert.Equal(beside, Choose([P, S, L], Max(S), cockpits: [Entry(Own, 0, S), Entry(200, 1, L)]));
    }

    [Fact]
    public void Zwei_Cockpits_teilen_den_freien_Bildschirm()
    {
        Assert.Equal(new PixelRect(1920, 0, 2880, 1040), AgentWindowLayout.Column(S.WorkArea, 0, 2));
        Assert.Equal(new PixelRect(2880, 0, 3840, 1040), AgentWindowLayout.Column(S.WorkArea, 1, 2));

        // Das andere Cockpit (früher gestartet) hat S schon: das eigene bekommt die rechte Spalte.
        Assert.Equal(new AutoLayout(AutoLayoutKind.FreeScreen, new PixelRect(2880, 0, 3840, 1040), false, null, "freier Bildschirm 2, Spalte 2/2"),
                     Choose([P, S], Max(P), cockpits: [Entry(200, 0, P, S), Entry(Own, 5, P)]));
        // Eigenes früher gestartet: linke Spalte.
        Assert.Equal(new AutoLayout(AutoLayoutKind.FreeScreen, new PixelRect(1920, 0, 2880, 1040), false, null, "freier Bildschirm 2, Spalte 1/2"),
                     Choose([P, S], Max(P), cockpits: [Entry(200, 0, P, S), Entry(Own, -5, P)]));
        // Gleiche Startzeit: kleinere Prozessnummer zuerst.
        Assert.Equal("freier Bildschirm 2, Spalte 1/2",
                     Choose([P, S], Max(P), cockpits: [Entry(200, 0, P, S), Entry(Own, 0, P)]).Rule);
        // Nachrücken: Der eigene Eintrag steht schon auf S und zählt nicht doppelt.
        Assert.Equal("freier Bildschirm 2, Spalte 2/2",
                     Choose([P, S], Max(P), cockpits: [Entry(200, 0, P, S), Entry(Own, 5, P, S)]).Rule);
        // Ein Cockpit ohne automatisches Fenster auf S zählt nicht mit: allein, maximiert.
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"), Choose([P, S], Max(P), cockpits: [Entry(200, 0, P), Entry(Own, 5, P)]));
    }

    [Fact]
    public void Jedes_Cockpit_auf_eigenem_Bildschirm_neben()
    {
        // Fall 1 der Skizze: A auf P, B auf S – kein Bildschirm frei, jedes kommt neben sich selbst.
        IReadOnlyList<CockpitEntry> both = [Entry(Own, 0, P), Entry(200, 1, S)];
        Assert.Equal(Beside(new PixelRect(1152, 0, 1920, 1040), new PixelRect(0, 0, 1152, 1040)),
                     Choose([P, S], Max(P), cockpits: both));
        Assert.Equal(Beside(new PixelRect(3072, 0, 3840, 1040), new PixelRect(1920, 0, 3072, 1040)),
                     Choose([P, S], Max(S), cockpits: both, ownPid: 200));
    }

    [Fact]
    public void Angedocktes_Cockpit_zu_schmal_Hintergrund()
    {
        // Linke Hälfte 960: Agent 720, Hauptfenster 240 < 640 → Hintergrund, Standardgröße mittig auf P.
        Assert.Equal(BackgroundOnP, Choose([P], new PixelRect(0, 0, 960, 1040), maximized: false, cockpits: [Entry(Own, 0, P)]));
        Assert.Equal(BackgroundOnP, Choose([P], new PixelRect(960, 0, 1920, 1040), maximized: false));
        // Grenze: 1360 breit → Hauptfenster genau 640 passt; 1359 → 639 nicht.
        Assert.Equal(Beside(new PixelRect(640, 0, 1360, 1040), new PixelRect(0, 0, 640, 1040)),
                     Choose([P], new PixelRect(0, 0, 1360, 1040), maximized: false));
        Assert.Equal(BackgroundOnP, Choose([P], new PixelRect(0, 0, 1359, 1040), maximized: false));
        // Nicht maximiert, breit genug: Grundlage ist das Rechteck des Hauptfensters, nicht der Arbeitsbereich.
        Assert.Equal(Beside(new PixelRect(980, 50, 1700, 950), new PixelRect(100, 50, 980, 950)),
                     Choose([P], new PixelRect(100, 50, 1700, 950), maximized: false));
    }

    [Fact]
    public void Minimiertes_Cockpit_öffnet_im_Hintergrund()
    {
        var minimized = BackgroundOnP with { Rule = "Hintergrund: minimiert" };
        Assert.Equal(minimized, Choose([P], new PixelRect(100, 100, 1500, 900), maximized: false, minimized: true, cockpits: [Entry(Own, 0, P)]));
        Assert.Equal(minimized, Choose([P], new PixelRect(100, 100, 1500, 900), maximized: true, minimized: true));
        // Rechteck außerhalb aller Bildschirme: Bildschirm aus dem eigenen Eintrag; H: 1800 × 1200 mittig.
        Assert.Equal(new AutoLayout(AutoLayoutKind.Background, new PixelRect(2300, 90, 4100, 1290), false, null, "Hintergrund: minimiert"),
                     Choose([P, H], new PixelRect(-32000, -32000, -31840, -31972), maximized: false, minimized: true,
                            cockpits: [Entry(Own, 0, H)]));
        // Ein freier Bildschirm geht vor.
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"),
                     Choose([P, S], new PixelRect(100, 100, 1500, 900), maximized: false, minimized: true, cockpits: [Entry(Own, 0, P)]));
    }

    [Fact]
    public void SingleScreen_never_und_background()
    {
        IReadOnlyList<CockpitEntry> own = [Entry(Own, 0, P)];
        Assert.Equal(BackgroundOnP with { Rule = "Hintergrund: monitor.singleScreen = background" },
                     Choose([P], Max(P), cockpits: own, singleScreen: "background"));
        var never = new AutoLayout(AutoLayoutKind.None, default, false, null, "nicht öffnen: monitor.singleScreen = never");
        Assert.Equal(never, Choose([P], Max(P), cockpits: own, singleScreen: "never"));
        Assert.Equal(never, Choose([P], Max(P), minimized: true, cockpits: own, singleScreen: "never"));
        // Gilt nur ohne freien Bildschirm.
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"), Choose([P, S], Max(P), cockpits: own, singleScreen: "never"));
        Assert.Equal(Free(S, "freier Bildschirm 2, Spalte 1/1"), Choose([P, S], Max(P), cockpits: own, singleScreen: "background"));
    }

    [Fact]
    public void Fester_Bildschirm_aus_monitor_screen()
    {
        // Nummern nach links, dann oben: L = 1, P = 2, S = 3 (Reihenfolge der Liste egal).
        IReadOnlyList<ScreenInfo> screens = [S, P, L];
        IReadOnlyList<CockpitEntry> cockpits = [Entry(Own, 5, P), Entry(200, 0, S)];

        // Fester Bildschirm gilt auch, wenn dort das Hauptfenster eines anderen Cockpits liegt.
        Assert.Equal(Free(S, "fester Bildschirm 3, Spalte 1/1"), Choose(screens, Max(P), cockpits: cockpits, screen: "3"));
        Assert.Equal(new AutoLayout(AutoLayoutKind.FreeScreen, new PixelRect(-960, 0, 0, 1040), false, null, "fester Bildschirm 1, Spalte 2/2"),
                     Choose(screens, Max(P), cockpits: [.. cockpits, Entry(300, 0, S, L)], screen: "1"));
        // primary: der Hauptbildschirm, ausdrücklich gewählt.
        Assert.Equal(Free(P, "fester Bildschirm 2, Spalte 1/1"),
                     Choose(screens, Max(S), cockpits: [Entry(Own, 5, S), Entry(200, 0, L)], screen: "primary"));
        // Fehlt der Bildschirm: wie auto (L ist frei).
        Assert.Equal(Free(L, "Bildschirm 5 fehlt; freier Bildschirm 1, Spalte 1/1"), Choose(screens, Max(P), cockpits: cockpits, screen: "5"));
        // Bildschirm des eigenen Hauptfensters: neben dem Cockpit statt maximiert darüber.
        var beside = Beside(new PixelRect(1152, 0, 1920, 1040), new PixelRect(0, 0, 1152, 1040),
                            "fester Bildschirm 2 ist der des Cockpits; neben dem Cockpit");
        Assert.Equal(beside, Choose(screens, Max(P), cockpits: cockpits, screen: "2"));
        Assert.Equal(beside, Choose(screens, Max(P), cockpits: cockpits, screen: "primary"));
        // „wie beside“: monitor.singleScreen gilt dabei nicht; minimiert → Hintergrund.
        Assert.Equal(beside, Choose(screens, Max(P), cockpits: cockpits, singleScreen: "background", screen: "2"));
        Assert.Equal(beside, Choose(screens, Max(P), cockpits: cockpits, singleScreen: "never", screen: "2"));
        Assert.Equal(BackgroundOnP with { Rule = "fester Bildschirm 2 ist der des Cockpits; Hintergrund: minimiert" },
                     Choose(screens, new PixelRect(100, 100, 1500, 900), maximized: false, minimized: true,
                            cockpits: cockpits, singleScreen: "never", screen: "2"));
    }

    [Fact]
    public void Zu_schmale_Spalte_gilt_als_nicht_frei()
    {
        // Zwei Cockpits haben S schon; das eigene bekäme Spalte 3/3 = 640 < 720 × 1,0 → S ist nicht frei, neben dem Cockpit.
        IReadOnlyList<CockpitEntry> two = [Entry(200, 0, P, S), Entry(300, 1, P, S), Entry(Own, 5, P)];
        Assert.Equal(Beside(new PixelRect(1152, 0, 1920, 1040), new PixelRect(0, 0, 1152, 1040),
                            "freier Bildschirm 2 zu schmal (Spalte 3/3); neben dem Cockpit"),
                     Choose([P, S], Max(P), cockpits: two));
        // Ein weiterer freier Bildschirm kommt dran (Nummern: L = 1, P = 2, S = 3; der erste freie ist voll).
        IReadOnlyList<CockpitEntry> onL = [Entry(200, 0, P, L), Entry(300, 1, P, L), Entry(Own, 5, P)];
        Assert.Equal(Free(S, "freier Bildschirm 1 zu schmal (Spalte 3/3); freier Bildschirm 3, Spalte 1/1"),
                     Choose([L, P, S], Max(P), cockpits: onL));
        // Ohne „neben“ (minimiert) geht es in den Hintergrund wie bisher.
        Assert.Equal(BackgroundOnP with { Rule = "freier Bildschirm 2 zu schmal (Spalte 3/3); Hintergrund: minimiert" },
                     Choose([P, S], new PixelRect(100, 100, 1500, 900), maximized: false, minimized: true, cockpits: two));
        // Mit Skalierung: H (2560 Pixel bei 150 %) – drei Spalten à 853 < 1080 nicht frei, zwei à 1280 schon.
        Assert.StartsWith("freier Bildschirm 2 zu schmal (Spalte 3/3); ",
                          Choose([P, H], Max(P), cockpits: [Entry(200, 0, P, H), Entry(300, 1, P, H), Entry(Own, 5, P)]).Rule);
        Assert.Equal("freier Bildschirm 2, Spalte 2/2",
                     Choose([P, H], Max(P), cockpits: [Entry(200, 0, P, H), Entry(Own, 5, P)]).Rule);
        // Der feste Bildschirm aus monitor.screen bleibt fest, auch mit schmaler Spalte (ausdrücklich gewählt).
        Assert.Equal("fester Bildschirm 2, Spalte 3/3", Choose([P, S], Max(P), cockpits: two, screen: "2").Rule);
    }

    [Fact]
    public void Ohne_Bildschirme_nichts()
    {
        Assert.Equal(new AutoLayout(AutoLayoutKind.None, default, false, null, "keine Bildschirme"), Choose([], Max(P)));
    }

    [Fact]
    public void ScreenOf_liefert_den_Bildschirm_mit_dem_größten_Schnitt()
    {
        // Ganz auf einem Bildschirm, auch maximiert (8 Pixel über den Arbeitsbereich hinaus).
        Assert.Equal(P, AgentWindowLayout.ScreenOf([P, S], new PixelRect(100, 100, 1500, 900)));
        Assert.Equal(S, AgentWindowLayout.ScreenOf([P, S], Max(S)));
        // Über zwei Bildschirme: der mit der größeren Fläche (hier 1120 gegen 800 Pixel Breite auf S).
        Assert.Equal(S, AgentWindowLayout.ScreenOf([P, S, L], new PixelRect(1120, 0, 3040, 1000)));
        Assert.Equal(P, AgentWindowLayout.ScreenOf([P, S, L], new PixelRect(-500, 0, 1300, 1000)));
        // Gleich viel auf beiden: der erste der Liste.
        Assert.Equal(P, AgentWindowLayout.ScreenOf([P, S], new PixelRect(1420, 0, 2420, 500)));
        Assert.Equal(S, AgentWindowLayout.ScreenOf([S, P], new PixelRect(1420, 0, 2420, 500)));
        // Ein Teil reicht, solange er schneidet; der Agent auf dem Arbeitsbereich von H (AutoScreen = H.Bounds).
        Assert.Equal(H, AgentWindowLayout.ScreenOf([P, H], new PixelRect(4400, 1300, 5000, 2000)));
        Assert.Equal(H.Bounds, AgentWindowLayout.ScreenOf([P, H], H.WorkArea)?.Bounds);
    }

    [Fact]
    public void ScreenOf_ohne_Schnitt_oder_ohne_Bildschirme_null()
    {
        // Minimiert liegt das Fenster bei (-32000, -32000): kein Bildschirm (der Host nimmt dann den gemerkten).
        Assert.Null(AgentWindowLayout.ScreenOf([P, S], new PixelRect(-32000, -32000, -31840, -31972)));
        // Nur berührend (rechts/unten ausschließlich) ist kein Schnitt.
        Assert.Null(AgentWindowLayout.ScreenOf([P], new PixelRect(1920, 0, 2500, 500)));
        Assert.Null(AgentWindowLayout.ScreenOf([P], default));
        Assert.Null(AgentWindowLayout.ScreenOf([], new PixelRect(0, 0, 100, 100)));
        Assert.Throws<ArgumentNullException>(() => AgentWindowLayout.ScreenOf(null!, new PixelRect(0, 0, 1, 1)));
    }

    [Fact]
    public void Spalten_ohne_Lücke_Rest_an_die_letzte()
    {
        var wa = new PixelRect(0, 0, 1000, 10);
        Assert.Equal(wa, AgentWindowLayout.Column(wa, 0, 1));
        Assert.Equal(new PixelRect(0, 0, 333, 10), AgentWindowLayout.Column(wa, 0, 3));
        Assert.Equal(new PixelRect(333, 0, 666, 10), AgentWindowLayout.Column(wa, 1, 3));
        Assert.Equal(new PixelRect(666, 0, 1000, 10), AgentWindowLayout.Column(wa, 2, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentWindowLayout.Column(wa, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentWindowLayout.Column(wa, -1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => AgentWindowLayout.Column(wa, 2, 2));
    }

    [Fact]
    public void Spalte_beim_Nachrücken_auf_dem_eigenen_Bildschirm()
    {
        // Allein auf S (eigener Eintrag mit AutoScreen = S): der ganze Arbeitsbereich, Spalte 1/1.
        Assert.Equal(new AutoColumn(S.WorkArea, 0, 1), AgentWindowLayout.ColumnOn(S, [Entry(Own, 5, P, S)], Own));
        // Ein früher gestartetes Cockpit kommt auf S dazu: das eigene rückt nach rechts (2/2).
        Assert.Equal(new AutoColumn(new PixelRect(2880, 0, 3840, 1040), 1, 2),
                     AgentWindowLayout.ColumnOn(S, [Entry(200, 0, P, S), Entry(Own, 5, P, S)], Own));
        // Ein später gestartetes: das eigene bleibt links (1/2).
        Assert.Equal(new AutoColumn(new PixelRect(1920, 0, 2880, 1040), 0, 2),
                     AgentWindowLayout.ColumnOn(S, [Entry(Own, 5, P, S), Entry(300, 9, P, S)], Own));
        // Das andere schließt (AutoScreen null bzw. Eintrag weg): wieder allein.
        Assert.Equal(new AutoColumn(S.WorkArea, 0, 1), AgentWindowLayout.ColumnOn(S, [Entry(200, 0, P), Entry(Own, 5, P, S)], Own));
        Assert.Equal(new AutoColumn(S.WorkArea, 0, 1), AgentWindowLayout.ColumnOn(S, [Entry(Own, 5, P, S)], Own));
        // Fenster auf anderen Bildschirmen zählen nicht; eine Pid zählt einmal; gleiche Startzeit → kleinere Pid zuerst.
        Assert.Equal(new AutoColumn(new PixelRect(2880, 0, 3840, 1040), 1, 2),
                     AgentWindowLayout.ColumnOn(S, [Entry(50, 5, P, S), Entry(50, 5, P, S), Entry(300, 0, P, L), Entry(Own, 5, P, S)], Own));
        Assert.Equal(new AutoColumn(new PixelRect(1920, 0, 2880, 1040), 0, 2),
                     AgentWindowLayout.ColumnOn(S, [Entry(200, 5, P, S), Entry(Own, 5, P, S)], Own));
        // Drei Spalten, Rest an die letzte; ohne eigenen Eintrag (Registry ohne ihn) zuletzt.
        Assert.Equal(new AutoColumn(new PixelRect(3200, 0, 3840, 1040), 2, 3),
                     AgentWindowLayout.ColumnOn(S, [Entry(200, 0, P, S), Entry(300, 1, P, S)], Own));
        // Leere Liste (Registry nicht erreichbar): allein.
        Assert.Equal(new AutoColumn(S.WorkArea, 0, 1), AgentWindowLayout.ColumnOn(S, [], Own));
        Assert.Throws<ArgumentNullException>(() => AgentWindowLayout.ColumnOn(null!, [], Own));
        Assert.Throws<ArgumentNullException>(() => AgentWindowLayout.ColumnOn(S, null!, Own));
    }
}
