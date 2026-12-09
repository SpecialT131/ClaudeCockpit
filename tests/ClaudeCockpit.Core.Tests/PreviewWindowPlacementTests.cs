// PreviewWindowPlacementTests.cs – Platz der Vorschaufenster (PreviewWindowPlacement)
// Stand: 2026-11-08
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewWindowPlacementTests
{
    private static readonly ScreenInfo Left = new(new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true);
    private static readonly ScreenInfo Right = new(new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), false);
    private static readonly PixelRect Main = new(100, 100, 2000, 1300);

    private static (int, int, int, int) Box(WindowPlacement p) => (p.Left, p.Top, p.Width, p.Height);

    private static (WindowPlacement Placement, string Rule) Choose(
        WindowPlacement? saved, ScreenInfo[] screens, PixelRect main, int slot) =>
        PreviewWindowPlacement.Choose(saved, screens, main, slot);

    [Fact]
    public void Erstes_Fenster_auf_dem_zweiten_Bildschirm()
    {
        var (p, rule) = Choose(null, [Left, Right], Main, 0);
        Assert.Equal((3020, 116, 1000, 800), Box(p));
        Assert.False(p.Maximized);
        Assert.Equal("zweiter Bildschirm", rule);
    }

    [Fact]
    public void Weitere_Fenster_um_32_versetzt()
    {
        var (p1, rule1) = Choose(null, [Left, Right], Main, 1);
        Assert.Equal((3052, 148), (p1.Left, p1.Top));
        Assert.Equal("zweiter Bildschirm, versetzt 1", rule1);
        var (p3, _) = Choose(null, [Left, Right], Main, 3);
        Assert.Equal((3116, 212), (p3.Left, p3.Top));
    }

    [Fact]
    public void Versatz_je_Achse_einzeln()
    {
        var (p, rule) = Choose(null, [Left, Right], Main, 4);
        Assert.Equal((3148, 116), (p.Left, p.Top));   // unten: 116+128+800 = 1044 > 1032, oben: 116-128 < 0 → 0 Versatz
        Assert.Equal("zweiter Bildschirm, versetzt 4", rule);
    }

    [Fact]
    public void Versatz_nach_links_oben_am_Rand()
    {
        var maxMain = new PixelRect(0, 0, 2560, 1392);
        var (p0, rule0) = Choose(null, [Left], maxMain, 0);
        Assert.Equal((1560, 0, 1000, 800), Box(p0));
        Assert.Equal("neben dem Hauptfenster", rule0);
        var (p1, rule1) = Choose(null, [Left], maxMain, 1);
        Assert.Equal((1528, 32), (p1.Left, p1.Top));   // rechts passt +32 nicht (2592 > 2560), links schon
        Assert.Equal("neben dem Hauptfenster, versetzt 1", rule1);
    }

    [Fact]
    public void Kein_Versatz_wenn_keine_Richtung_passt()
    {
        var one = new ScreenInfo(new PixelRect(0, 0, 1000, 800), new PixelRect(0, 0, 1000, 800), true);
        var (p, rule) = Choose(null, [one], new PixelRect(0, 0, 1000, 800), 1);
        Assert.Equal((0, 0, 1000, 800), Box(p));
        Assert.DoesNotContain("versetzt", rule);
    }

    [Fact]
    public void Gespeicherte_Lage_gilt_und_wird_versetzt()
    {
        var saved = new WindowPlacement(3100, 50, 1000, 800, false);
        var (p, rule) = Choose(saved, [Left, Right], Main, 1);
        Assert.Equal((3132, 82, 1000, 800), Box(p));
        Assert.Equal("gespeichert, versetzt 1", rule);

        var max = new WindowPlacement(3100, 50, 1000, 800, true);
        var (m, mrule) = Choose(max, [Left, Right], Main, 1);
        Assert.Equal(max, m);
        Assert.Equal("gespeichert", mrule);
    }

    [Fact]
    public void Ein_Bildschirm_neben_dem_Hauptfenster()
    {
        var (p, rule) = Choose(null, [Left], new PixelRect(0, 0, 1200, 1000), 0);
        Assert.Equal((1200, 0, 1000, 800), Box(p));
        Assert.Equal("neben dem Hauptfenster", rule);
    }

    [Fact]
    public void Skalierung_150()
    {
        var right = new ScreenInfo(new PixelRect(2560, 0, 6400, 2160), new PixelRect(2560, 0, 6400, 2112), false, 1.5);
        var (p0, _) = Choose(null, [Left, right], Main, 0);
        Assert.Equal((3730, 456, 1500, 1200), Box(p0));
        var (p1, rule1) = Choose(null, [Left, right], Main, 1);
        Assert.Equal((3778, 504), (p1.Left, p1.Top));   // Versatz 48 px
        Assert.Equal("zweiter Bildschirm, versetzt 1", rule1);
    }

    [Fact]
    public void Mindestgroesse_480_mal_320()
    {
        var (p, rule) = Choose(new WindowPlacement(100, 100, 300, 200, false), [Left], Main, 0);
        Assert.Equal((100, 100, 480, 320), Box(p));
        Assert.Equal("gespeichert", rule);
    }

    [Fact]
    public void Arbeitsbereich_kleiner_als_die_Mindestgroesse()
    {
        var tiny = new ScreenInfo(new PixelRect(0, 0, 400, 300), new PixelRect(0, 0, 400, 300), true);
        var (p, rule) = Choose(null, [tiny], new PixelRect(0, 0, 400, 300), 0);
        Assert.Equal((0, 0, 400, 300), Box(p));
        Assert.Equal("neben dem Hauptfenster", rule);
    }

    [Fact]
    public void Ohne_Bildschirm()
    {
        var (p, rule) = Choose(null, [], Main, 0);
        Assert.Equal((100, 100, 1000, 800), Box(p));
        Assert.Equal("ohne Bildschirm", rule);
    }

    [Fact]
    public void Freie_Platznummer_ist_die_kleinste_ohne_Fenster()
    {
        Assert.Equal(0, PreviewWindowPlacement.FreeSlot([]));
        Assert.Equal(1, PreviewWindowPlacement.FreeSlot([0]));
        Assert.Equal(3, PreviewWindowPlacement.FreeSlot([0, 1, 2]));
        // Das erste von zweien schloss: das nächste nimmt dessen Platz, nicht den des zweiten (Count wäre 1).
        Assert.Equal(0, PreviewWindowPlacement.FreeSlot([1]));
        Assert.Equal(1, PreviewWindowPlacement.FreeSlot([2, 0, 3]));
        Assert.Equal(2, PreviewWindowPlacement.FreeSlot([1, 0, 1]));   // doppelt (angedockt, noch nicht zu) zählt einmal
        Assert.Equal(0, PreviewWindowPlacement.FreeSlot([-1, 5]));
        Assert.Throws<ArgumentNullException>(() => PreviewWindowPlacement.FreeSlot(null!));
    }
}
