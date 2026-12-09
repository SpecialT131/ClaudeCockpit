// ArtifactWindowPlacementTests.cs – Platz des Fensters der abgedockten Anzeige claude.ai (ArtifactWindowPlacement)
// Zweck: Regeln wie beim Agentenfenster
//        (AgentWindowPlacement.Choose: gespeichert, zweiter Bildschirm, neben dem Hauptfenster, ohne Bildschirm) mit
//        1000 × 800 DIP Standard und 480 × 320 DIP Mindestgröße. links Haupt 2560 × 1440, rechts
//        1920 × 1080, 96 dpi.
// Stand: 2026-11-12
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class ArtifactWindowPlacementTests
{
    private static readonly ScreenInfo Left = new(new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true);
    private static readonly ScreenInfo Right = new(new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), false);
    private static readonly PixelRect Main = new(100, 100, 2000, 1300);

    private static (int, int, int, int) Box(WindowPlacement p) => (p.Left, p.Top, p.Width, p.Height);

    [Fact]
    public void Masse_des_Fensters()
    {
        Assert.Equal(1000, ArtifactWindowPlacement.DefaultWidth);
        Assert.Equal(800, ArtifactWindowPlacement.DefaultHeight);
        Assert.Equal(480, ArtifactWindowPlacement.MinWidth);
        Assert.Equal(320, ArtifactWindowPlacement.MinHeight);
    }

    [Fact]
    public void Erstes_Fenster_auf_dem_zweiten_Bildschirm()
    {
        var (p, rule) = ArtifactWindowPlacement.Choose(null, [Left, Right], Main);
        Assert.Equal((3020, 116, 1000, 800), Box(p));
        Assert.False(p.Maximized);
        Assert.Equal("zweiter Bildschirm", rule);
    }

    [Fact]
    public void Ein_Bildschirm_neben_dem_Hauptfenster()
    {
        var (p, rule) = ArtifactWindowPlacement.Choose(null, [Left], new PixelRect(0, 0, 2560, 1392));
        Assert.Equal((1560, 0, 1000, 800), Box(p));
        Assert.Equal("neben dem Hauptfenster", rule);
    }

    [Fact]
    public void Gespeicherte_Lage_gilt_mit_Mindestgroesse_480_mal_320()
    {
        var (kept, rule) = ArtifactWindowPlacement.Choose(new WindowPlacement(3100, 50, 500, 340, false), [Left, Right], Main);
        Assert.Equal((3100, 50, 500, 340), Box(kept));
        Assert.Equal("gespeichert", rule);
        // Kleiner als die Mindestgröße (etwa eine von Hand bearbeitete Datei): auf 480 × 320 vergrößert, nicht auf die
        // Mindestgröße des Agentenfensters (720 × 480).
        var (grown, _) = ArtifactWindowPlacement.Choose(new WindowPlacement(3100, 50, 300, 200, false), [Left, Right], Main);
        Assert.Equal((3100, 50, 480, 320), Box(grown));

        var max = new WindowPlacement(3100, 50, 1000, 800, true);
        Assert.Equal(max, ArtifactWindowPlacement.Choose(max, [Left, Right], Main).Placement);
    }

    [Fact]
    public void Ohne_Bildschirm_feste_Lage()
    {
        var (p, rule) = ArtifactWindowPlacement.Choose(null, [], Main);
        Assert.Equal((100, 100, 1000, 800), Box(p));
        Assert.Equal("ohne Bildschirm", rule);
    }
}
