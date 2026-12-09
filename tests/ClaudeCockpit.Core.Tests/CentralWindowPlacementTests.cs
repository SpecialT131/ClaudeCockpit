// CentralWindowPlacementTests.cs – Platz des Fensters der Zentrale (CentralWindowPlacement)
// Stand: 2026-11-20
using System.Globalization;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralWindowPlacementTests
{
    private static readonly ScreenInfo Left = new(new PixelRect(0, 0, 2560, 1440), new PixelRect(0, 0, 2560, 1392), true);
    private static readonly ScreenInfo Right = new(new PixelRect(2560, 0, 4480, 1080), new PixelRect(2560, 0, 4480, 1032), false);

    private static (int, int, int, int) Box(WindowPlacement p) => (p.Left, p.Top, p.Width, p.Height);

    [Fact]
    public void Masse_des_Fensters_der_Zentrale()
    {
        Assert.Equal(1200, CentralWindowPlacement.DefaultWidth);
        Assert.Equal(800, CentralWindowPlacement.DefaultHeight);
        Assert.Equal(1024, CentralWindowPlacement.MinWidth);   // die Detailseite behält ≥ 600 px
        Assert.Equal(640, CentralWindowPlacement.MinHeight);
    }

    [Fact]
    public void Masse_im_XAML_wie_in_Core()
    {
        // Das Fenster setzt Width, Height, MinWidth und MinHeight im XAML (DIP); die Platzwahl rechnet mit denselben Werten.
        var xaml = File.ReadAllText(Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App", "CentralWindow.xaml"));
        int Attribute(string name)
        {
            var match = Regex.Match(xaml, @"\s" + name + @"=""(\d+)""");
            Assert.True(match.Success, $"CentralWindow.xaml setzt {name} nicht.");
            return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        Assert.Equal(CentralWindowPlacement.DefaultWidth, Attribute("Width"));
        Assert.Equal(CentralWindowPlacement.DefaultHeight, Attribute("Height"));
        Assert.Equal(CentralWindowPlacement.MinWidth, Attribute("MinWidth"));
        Assert.Equal(CentralWindowPlacement.MinHeight, Attribute("MinHeight"));
    }

    [Fact]
    public void Erster_Start_mittig_auf_dem_Hauptbildschirm()
    {
        var (p, rule) = CentralWindowPlacement.Choose(null, [Right, Left]);
        Assert.Equal((680, 296, 1200, 800), Box(p));   // mittig im Arbeitsbereich links (Hauptbildschirm), nie der zweite
        Assert.False(p.Maximized);
        Assert.Equal("Hauptbildschirm", rule);

        var primaryRight = Right with { Primary = true };
        var (q, _) = CentralWindowPlacement.Choose(null, [Left with { Primary = false }, primaryRight]);
        Assert.Equal((2560 + 360, 116, 1200, 800), Box(q));

        // 150 %: Standardgröße in Pixeln des Bildschirms; zu kleiner Arbeitsbereich: höchstens dessen Größe.
        var scaled = new ScreenInfo(new PixelRect(0, 0, 3840, 2160), new PixelRect(0, 0, 3840, 2100), true, 1.5);
        Assert.Equal((1020, 450, 1800, 1200), Box(CentralWindowPlacement.Choose(null, [scaled]).Placement));
        var small = new ScreenInfo(new PixelRect(0, 0, 1024, 720), new PixelRect(0, 0, 1024, 690), true);
        Assert.Equal((0, 0, 1024, 690), Box(CentralWindowPlacement.Choose(null, [small]).Placement));
        // Ohne Hauptbildschirm in der Liste: der erste.
        Assert.Equal((2560 + 360, 116, 1200, 800), Box(CentralWindowPlacement.Choose(null, [Right]).Placement));
    }

    [Fact]
    public void Gespeicherte_Lage_aus_central_window_json_gilt()
    {
        var (kept, rule) = CentralWindowPlacement.Choose(new WindowPlacement(3000, 40, 1100, 700, false), [Left, Right]);
        Assert.Equal((3000, 40, 1100, 700), Box(kept));
        Assert.Equal("gespeichert", rule);

        // Kleiner als die Mindestgröße: auf 1024 × 640 gehoben.
        Assert.Equal((3000, 40, 1024, 640), Box(CentralWindowPlacement.Choose(new WindowPlacement(3000, 40, 900, 600, false), [Left, Right]).Placement));
        var (grown, grownRule) = CentralWindowPlacement.Choose(new WindowPlacement(3000, 40, 300, 200, false), [Left, Right]);
        Assert.Equal((3000, 40, 1024, 640), Box(grown));
        Assert.Equal("gespeichert", grownRule);
        // Am rechten Rand: gehoben und in den Arbeitsbereich zurückgeschoben (links/oben gewinnen).
        Assert.Equal((4480 - 1024, 1032 - 640, 1024, 640),
            Box(CentralWindowPlacement.Choose(new WindowPlacement(4200, 900, 720, 480, false), [Left, Right]).Placement));
        // 150 %: die Mindestgröße in Pixeln dieses Bildschirms.
        var scaled = new ScreenInfo(new PixelRect(0, 0, 3840, 2160), new PixelRect(0, 0, 3840, 2100), true, 1.5);
        Assert.Equal((100, 100, 1536, 960), Box(CentralWindowPlacement.Choose(new WindowPlacement(100, 100, 1080, 720, false), [scaled]).Placement));

        var max = new WindowPlacement(100, 100, 1200, 800, true);
        Assert.Equal(max, CentralWindowPlacement.Choose(max, [Left, Right]).Placement);   // maximiert unverändert

        // Abseits aller Bildschirme (Bildschirm abgezogen): wie beim ersten Start.
        var (away, awayRule) = CentralWindowPlacement.Choose(new WindowPlacement(9000, 9000, 900, 600, false), [Left, Right]);
        Assert.Equal((680, 296, 1200, 800), Box(away));
        Assert.Equal("Hauptbildschirm", awayRule);
    }

    [Fact]
    public void Mindestgroesse_hoechstens_der_Arbeitsbereich()
    {
        // Großer Bildschirm: 1024 × 640 wie festgelegt.
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(new PixelRect(100, 100, 1300, 900), [Left, Right]));

        // 1366 × 768 bei 125 %: Arbeitsbereich 1366 × 728 Pixel = 1092,8 × 582,4 DIP → Höhe höchstens 582 (abgerundet, damit
        // das Fenster ganz passt), Breite bleibt 1024.
        var laptop = new ScreenInfo(new PixelRect(0, 0, 1366, 768), new PixelRect(0, 0, 1366, 728), true, 1.25);
        Assert.Equal((1024.0, 582.0), CentralWindowPlacement.MinSizeFor(new PixelRect(0, 0, 1280, 728), [laptop]));
        // 1280 × 720 bei 150 %: auch die Breite (1280 / 1,5 = 853,3; 680 / 1,5 = 453,3).
        var small = new ScreenInfo(new PixelRect(0, 0, 1280, 720), new PixelRect(0, 0, 1280, 680), true, 1.5);
        Assert.Equal((853.0, 453.0), CentralWindowPlacement.MinSizeFor(new PixelRect(0, 0, 1280, 680), [small]));
        // Wechsel der DPI: derselbe Bildschirm bei 100 % hat Platz; ein ungültiger Faktor zählt wie 1,0.
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(new PixelRect(0, 0, 1280, 728), [laptop with { Scale = 1.0 }]));
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(new PixelRect(0, 0, 1280, 728), [laptop with { Scale = double.NaN }]));

        // Wechsel des Bildschirms: es zählt der Bildschirm, auf dem das Fenster am meisten liegt.
        var rightSmall = new ScreenInfo(new PixelRect(2560, 0, 3926, 768), new PixelRect(2560, 0, 3926, 728), false, 1.25);
        Assert.Equal((1024.0, 582.0), CentralWindowPlacement.MinSizeFor(new PixelRect(2600, 10, 3800, 700), [Left, rightSmall]));
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(new PixelRect(100, 10, 1300, 700), [Left, rightSmall]));
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(new PixelRect(1900, 10, 3100, 700), [Left, rightSmall]));   // 660 zu 540 px
        Assert.Equal((1024.0, 582.0), CentralWindowPlacement.MinSizeFor(new PixelRect(2400, 10, 3600, 700), [Left, rightSmall]));   // 160 zu 1040 px
        // Abseits aller Bildschirme: der Hauptbildschirm, ohne ihn der erste; ohne Bildschirm die festen Maße.
        var away = new PixelRect(9000, 9000, 9100, 9100);
        Assert.Equal((1024.0, 582.0), CentralWindowPlacement.MinSizeFor(away, [Left with { Primary = false }, rightSmall with { Primary = true }]));
        Assert.Equal((1024.0, 582.0), CentralWindowPlacement.MinSizeFor(away, [rightSmall, Left with { Primary = false }]));
        Assert.Equal((1024.0, 640.0), CentralWindowPlacement.MinSizeFor(away, []));
        Assert.Throws<ArgumentNullException>(() => CentralWindowPlacement.MinSizeFor(away, null!));

        // Eine kleine gespeicherte Lage auf dem kleinen Bildschirm: Choose hebt sie höchstens auf den Arbeitsbereich, und die
        // Mindestgröße dazu passt in das Fenster (1280 / 1,25 = 1024 ≥ 1024; 728 / 1,25 = 582,4 ≥ 582).
        var (saved, _) = CentralWindowPlacement.Choose(new WindowPlacement(0, 0, 300, 200, false), [laptop]);
        Assert.Equal((0, 0, 1280, 728), Box(saved));
        var (minWidth, minHeight) = CentralWindowPlacement.MinSizeFor(new PixelRect(0, 0, saved.Width, saved.Height), [laptop]);
        Assert.True(minWidth * 1.25 <= saved.Width && minHeight * 1.25 <= saved.Height);
    }

    [Fact]
    public void Ohne_Bildschirm_feste_Lage()
    {
        var (p, rule) = CentralWindowPlacement.Choose(new WindowPlacement(10, 10, 900, 600, false), []);
        Assert.Equal((100, 100, 1200, 800), Box(p));
        Assert.False(p.Maximized);
        Assert.Equal("ohne Bildschirm", rule);
        Assert.Throws<ArgumentNullException>(() => CentralWindowPlacement.Choose(null, null!));
    }
}
