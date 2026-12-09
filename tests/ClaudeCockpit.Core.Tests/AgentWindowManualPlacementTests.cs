// AgentWindowManualPlacementTests.cs – Platz beim Öffnen des Agentenfensters von Hand (AgentWindowManualPlacement.Choose,
//                                     Fallback)
// Stand: 2026-11-05
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class AgentWindowManualPlacementTests
{
    // Hauptbildschirm P, rechts S (je 1920 × 1080, Taskleiste 40 px) – wie AgentWindowLayoutTests.
    private static readonly ScreenInfo P = new(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true);
    private static readonly ScreenInfo S = new(new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 0, 3840, 1040), false);

    private const int Own = 100;
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Gespeicherte Lage aus agent-window.json, wo ein Test sie nennt.</summary>
    private static readonly WindowPlacement Saved = WP(200, 150, 1200, 800, false);

    /// <summary>„Neben dem Cockpit“ auf P bei maximiertem Cockpit: Agent rechts 768, Cockpit links 1152.</summary>
    private static readonly ManualPlacement BesideOnP =
        new(ManualPlacementRule.Beside, WP(1152, 0, 768, 1040, false), true, new PixelRect(0, 0, 1152, 1040), "neben dem Cockpit");

    /// <summary>Rechteck eines auf <paramref name="s"/> maximierten Fensters (8 Pixel über den Arbeitsbereich hinaus).</summary>
    private static PixelRect Max(ScreenInfo s) =>
        new(s.WorkArea.Left - 8, s.WorkArea.Top - 8, s.WorkArea.Right + 8, s.WorkArea.Bottom + 8);

    /// <summary>Eintrag der Registry: gestartet <paramref name="minutes"/> nach T0, Hauptfenster auf <paramref name="main"/>,
    /// automatisches Agentenfenster auf <paramref name="auto"/>.</summary>
    private static CockpitEntry Entry(int pid, int minutes, ScreenInfo main, ScreenInfo? auto = null) =>
        new(pid, T0.AddMinutes(minutes), main.Bounds, auto?.Bounds);

    private static WindowPlacement WP(int left, int top, int width, int height, bool max) => new(left, top, width, height, max);

    private static ManualPlacementInput Input(
        IReadOnlyList<ScreenInfo> screens, PixelRect main, WindowPlacement? session = null, WindowPlacement? saved = null,
        bool maximized = true, bool minimized = false, IReadOnlyList<CockpitEntry>? cockpits = null,
        string singleScreen = "beside", string screen = "auto") =>
        new(session, saved, new AutoLayoutInput(screens, main, maximized, minimized, cockpits ?? [], Own, singleScreen, screen));

    private static ManualPlacement Choose(
        IReadOnlyList<ScreenInfo> screens, PixelRect main, WindowPlacement? session = null, WindowPlacement? saved = null,
        bool maximized = true, bool minimized = false, IReadOnlyList<CockpitEntry>? cockpits = null,
        string singleScreen = "beside", string screen = "auto") =>
        AgentWindowManualPlacement.Choose(Input(screens, main, session, saved, maximized, minimized, cockpits, singleScreen, screen));

    /// <summary>Ergebnis der eigenen Lage dieser Sitzung (das Cockpit bleibt stehen).</summary>
    private static ManualPlacement Session(WindowPlacement placement) =>
        new(ManualPlacementRule.Session, placement, false, null, "eigene Lage dieser Sitzung");

    private static ManualPlacement Fallback(WindowPlacement placement, string text) =>
        new(ManualPlacementRule.Fallback, placement, false, null, text);

    [Fact]
    public void Ohne_eigene_Lage_neben_dem_Cockpit()
    {
        Assert.Equal(BesideOnP, Choose([P], Max(P)));
        // Die gespeicherte Lage aus agent-window.json zählt erst im Ersatz (Regel 3).
        Assert.Equal(BesideOnP, Choose([P], Max(P), saved: Saved));
    }

    [Fact]
    public void Eigene_Lage_geht_vor_und_lässt_das_Cockpit_stehen()
    {
        var own = WP(100, 50, 900, 700, false);
        Assert.Equal(Session(own), Choose([P], Max(P), session: own));
        // Auch mit freiem Bildschirm: die eigene Lage geht der Automatik vor.
        Assert.Equal(Session(own), Choose([P, S], Max(P), session: own));
        // Maximiert gemerkt: unverändert, samt „maximiert“.
        var maximized = WP(1152, 0, 768, 1040, true);
        Assert.Equal(Session(maximized), Choose([P], Max(P), session: maximized));
    }

    [Fact]
    public void Eigene_Lage_auch_unter_dem_Cockpit()
    {
        Assert.Equal(Session(WP(200, 100, 800, 600, false)),
                     Choose([P], new PixelRect(0, 0, 1200, 1040), session: WP(200, 100, 800, 600, false), maximized: false));
    }

    [Fact]
    public void Eigene_Lage_abseits_aller_Bildschirme_gilt_nicht()
    {
        // Auf dem abgesteckten zweiten Bildschirm bzw. nur 30 px sichtbar (weniger als 48): Regel 2.
        Assert.Equal(BesideOnP, Choose([P], Max(P), session: WP(2280, 120, 1200, 800, false)));
        Assert.Equal(BesideOnP, Choose([P], Max(P), session: WP(1890, 100, 900, 700, false)));
    }

    [Fact]
    public void Eigene_Lage_am_Rand_wird_in_den_Arbeitsbereich_geschoben()
    {
        // 50 px sichtbar (mindestens 48): sie gilt, ganz in den Arbeitsbereich geschoben, Größe bleibt.
        Assert.Equal(Session(WP(1020, 100, 900, 700, false)), Choose([P], Max(P), session: WP(1870, 100, 900, 700, false)));
    }

    [Fact]
    public void Freier_Bildschirm_allein_maximiert_mit_Standardgröße_darunter()
    {
        // Maximiert über SetWindowPlacement; „Wiederherstellen“ führt auf 1200 × 800 mittig im Arbeitsbereich von S.
        Assert.Equal(new ManualPlacement(ManualPlacementRule.FreeScreen, WP(2280, 120, 1200, 800, true), false, null,
                                         "freier Bildschirm 2, Spalte 1/1"),
                     Choose([P, S], Max(P)));
    }

    [Fact]
    public void Freier_Bildschirm_mit_Spalte_setzt_den_sichtbaren_Rahmen()
    {
        // Ein früher gestartetes Cockpit hat S schon: die rechte Spalte, als sichtbarer Rahmen in Bildschirm-Pixeln.
        Assert.Equal(new ManualPlacement(ManualPlacementRule.FreeScreen, WP(2880, 0, 960, 1040, false), true, null,
                                         "freier Bildschirm 2, Spalte 2/2"),
                     Choose([P, S], Max(P), cockpits: [Entry(200, 0, P, S), Entry(Own, 5, P)]));
    }

    [Fact]
    public void Zu_schmal_gilt_die_Regel_von_Hand_aus_3a()
    {
        var narrow = new PixelRect(0, 0, 1000, 1040);
        Assert.Equal(Fallback(WP(1000, 0, 920, 800, false), "neben dem Hauptfenster (Hintergrund: zu schmal)"),
                     Choose([P], narrow, maximized: false));
        Assert.Equal(Fallback(WP(200, 150, 1200, 800, false), "gespeichert (Hintergrund: zu schmal)"),
                     Choose([P], narrow, saved: Saved, maximized: false));
    }

    [Fact]
    public void Hintergrund_und_never_aus_den_Einstellungen_gelten_als_Ersatz()
    {
        Assert.Equal(Fallback(Saved, "gespeichert (Hintergrund: monitor.singleScreen = background)"),
                     Choose([P], Max(P), saved: Saved, singleScreen: "background"));
        Assert.Equal(Fallback(Saved, "gespeichert (nicht öffnen: monitor.singleScreen = never)"),
                     Choose([P], Max(P), saved: Saved, singleScreen: "never"));
    }

    [Fact]
    public void Minimiertes_Cockpit_und_keine_Bildschirme_öffnen_trotzdem()
    {
        Assert.Equal(Fallback(Saved, "gespeichert (Hintergrund: minimiert)"),
                     Choose([P], new PixelRect(-32000, -32000, -31840, -31972), saved: Saved, minimized: true));
        // Ohne Bildschirme gilt auch die eigene Lage nicht: (100, 100) in Standardgröße.
        Assert.Equal(Fallback(WP(100, 100, 1200, 800, false), "ohne Bildschirm (keine Bildschirme)"),
                     Choose([], Max(P), session: WP(100, 50, 900, 700, false)));
    }

    [Fact]
    public void Fester_Bildschirm_des_Cockpits_neben_auch_bei_background()
    {
        Assert.Equal(BesideOnP with { Text = "fester Bildschirm 1 ist der des Cockpits; neben dem Cockpit" },
                     Choose([P], Max(P), singleScreen: "background", screen: "1"));
    }

    [Fact]
    public void Ersatz_mit_eigenem_Grund()
    {
        Assert.Equal(Fallback(WP(720, 0, 1200, 800, false), "neben dem Hauptfenster (Cockpit nicht schmaler gesetzt)"),
                     AgentWindowManualPlacement.Fallback(Input([P], Max(P)), "Cockpit nicht schmaler gesetzt"));
    }
}
