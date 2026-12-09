// TasksWindowPlacementTests.cs – Platz des Fensters „Aufgaben“ (TasksWindowPlacement)
// Zweck:
//        Regeln wie beim Agentenfenster (AgentWindowPlacement.Choose: gespeichert, zweiter Bildschirm, neben dem
//        Hauptfenster, ohne Bildschirm) mit den Maßen des Fensters „Aufgaben“. links Haupt
//        2560 × 1440, rechts 1920 × 1080, 96 dpi.
// Stand: 2026-11-17
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class TasksWindowPlacementTests
{
    private static readonly ScreenInfo Left = new(new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true);
    private static readonly ScreenInfo Right = new(new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), false);
    private static readonly PixelRect Main = new(100, 100, 2000, 1300);

    private static (int, int, int, int) Box(WindowPlacement p) => (p.Left, p.Top, p.Width, p.Height);

    [Fact]
    public void Masse_des_Fensters()
    {
        Assert.Equal(1100, TasksWindowPlacement.DefaultWidth);
        Assert.Equal(760, TasksWindowPlacement.DefaultHeight);
        Assert.Equal(720, TasksWindowPlacement.MinWidth);
        Assert.Equal(480, TasksWindowPlacement.MinHeight);
    }

    [Fact]
    public void Erstes_Fenster_auf_dem_zweiten_Bildschirm()
    {
        var (p, rule) = TasksWindowPlacement.Choose(null, [Left, Right], Main);
        Assert.Equal((2970, 136, 1100, 760), Box(p));   // mittig im Arbeitsbereich rechts
        Assert.False(p.Maximized);
        Assert.Equal("zweiter Bildschirm", rule);
    }

    [Fact]
    public void Ein_Bildschirm_neben_dem_Hauptfenster()
    {
        var (p, rule) = TasksWindowPlacement.Choose(null, [Left], new PixelRect(0, 0, 2560, 1392));
        Assert.Equal((1460, 0, 1100, 760), Box(p));
        Assert.Equal("neben dem Hauptfenster", rule);
    }

    [Fact]
    public void Gespeicherte_Lage_gilt_mit_Mindestgroesse_720_mal_480()
    {
        var (kept, rule) = TasksWindowPlacement.Choose(new WindowPlacement(3100, 50, 800, 500, false), [Left, Right], Main);
        Assert.Equal((3100, 50, 800, 500), Box(kept));
        Assert.Equal("gespeichert", rule);
        var (grown, _) = TasksWindowPlacement.Choose(new WindowPlacement(3100, 50, 300, 200, false), [Left, Right], Main);
        Assert.Equal((3100, 50, 720, 480), Box(grown));

        var max = new WindowPlacement(3100, 50, 1100, 760, true);
        Assert.Equal(max, TasksWindowPlacement.Choose(max, [Left, Right], Main).Placement);
    }

    [Fact]
    public void Ohne_Bildschirm_feste_Lage()
    {
        var (p, rule) = TasksWindowPlacement.Choose(null, [], Main);
        Assert.Equal((100, 100, 1100, 760), Box(p));
        Assert.Equal("ohne Bildschirm", rule);
    }
}
