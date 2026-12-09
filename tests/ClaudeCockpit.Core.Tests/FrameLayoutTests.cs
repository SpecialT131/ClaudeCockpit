// FrameLayoutTests.cs – Tests der Rahmen- und Spaltenrechnung (FrameLayout)
// Zweck: Spaltenzahl, Spaltenrechtecke, Prüfung eines Rahmens und Kodierung des Rechtecks im lParam.
// Stand: 2026-11-21
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public class FrameLayoutTests
{
    private static ScreenInfo Screen(int l, int t, int r, int b, double scale = 1.0, bool primary = true) =>
        new(new PixelRect(l, t, r, b), new PixelRect(l, t, r, b), primary, scale);

    [Fact]
    public void MaxColumnsFor_2150_bei_Scale_1_ist_3_und_1510_ist_2()
    {
        Assert.Equal(3, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 2150, 1000), 1.0));
        Assert.Equal(2, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 1510, 1000), 1.0));
    }

    [Fact]
    public void MaxColumnsFor_nie_unter_1_und_nie_ueber_3()
    {
        Assert.Equal(1, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 100, 100), 1.0));
        Assert.Equal(1, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 1000, 100), 1.5));
        Assert.Equal(3, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 9000, 100), 1.0));
    }

    [Fact]
    public void MaxColumnsFor_rechnet_mit_dem_Faktor()
    {
        // 700 DIP bei 1,5 = 1050 Pixel: 2150 passt zweimal.
        Assert.Equal(2, FrameLayout.MaxColumnsFor(new PixelRect(0, 0, 2150, 1000), 1.5));
    }

    [Fact]
    public void Columns_sind_lueckenlos_und_der_Rest_geht_an_die_letzte()
    {
        var frame = new PixelRect(-100, 10, 2051, 900); // Breite 2151
        var cols = FrameLayout.Columns(frame, 3);
        Assert.Equal(3, cols.Count);
        Assert.Equal(frame.Left, cols[0].Left);
        Assert.Equal(cols[0].Right, cols[1].Left);
        Assert.Equal(cols[1].Right, cols[2].Left);
        Assert.Equal(frame.Right, cols[2].Right);
        Assert.Equal(717, cols[0].Right - cols[0].Left);
        Assert.Equal(717, cols[1].Right - cols[1].Left);
        Assert.Equal(717, cols[2].Right - cols[2].Left);
        var cols2 = FrameLayout.Columns(new PixelRect(0, 0, 2150, 500), 3);
        Assert.Equal(716, cols2[0].Right);
        Assert.Equal(2150 - 1432, cols2[2].Right - cols2[2].Left);
        Assert.All(cols2, c => { Assert.Equal(0, c.Top); Assert.Equal(500, c.Bottom); });
    }

    [Fact]
    public void Check_kleiner_als_600_mal_400_DIP_ist_TooSmall_und_bei_Scale_1_5_entsprechend()
    {
        var s1 = new[] { Screen(0, 0, 2560, 1440) };
        Assert.Equal(FrameRectCheck.Ok, FrameLayout.Check(new PixelRect(0, 0, 600, 400), s1));
        Assert.Equal(FrameRectCheck.TooSmall, FrameLayout.Check(new PixelRect(0, 0, 599, 400), s1));
        Assert.Equal(FrameRectCheck.TooSmall, FrameLayout.Check(new PixelRect(0, 0, 600, 399), s1));
        var s15 = new[] { Screen(0, 0, 2560, 1440, 1.5) };
        Assert.Equal(FrameRectCheck.TooSmall, FrameLayout.Check(new PixelRect(0, 0, 899, 600), s15));
        Assert.Equal(FrameRectCheck.TooSmall, FrameLayout.Check(new PixelRect(0, 0, 900, 599), s15));
        Assert.Equal(FrameRectCheck.Ok, FrameLayout.Check(new PixelRect(0, 0, 900, 600), s15));
    }

    [Fact]
    public void Check_ausserhalb_aller_Bildschirme_ist_OffScreen()
    {
        var screens = new[] { Screen(0, 0, 1920, 1080) };
        Assert.Equal(FrameRectCheck.OffScreen, FrameLayout.Check(new PixelRect(5000, 0, 6000, 800), screens));
        Assert.Equal(FrameRectCheck.OffScreen, FrameLayout.Check(new PixelRect(1900, 0, 2900, 800), screens)); // 20 px sichtbar
        Assert.Equal(FrameRectCheck.Ok, FrameLayout.Check(new PixelRect(-300, 0, 700, 800), screens));
        Assert.Equal(FrameRectCheck.OffScreen, FrameLayout.Check(new PixelRect(0, 0, 1000, 800), Array.Empty<ScreenInfo>()));
    }

    [Fact]
    public void Rect_kodieren_und_dekodieren_mit_negativen_Werten()
    {
        var r = new PixelRect(-2560, -40, -2560 + 1510, -40 + 900);
        Assert.True(FrameLayout.TryDecodeRect(FrameLayout.EncodeRect(r), out var back));
        Assert.Equal(r, back);
        var r2 = new PixelRect(100, 200, 1300, 1000);
        Assert.True(FrameLayout.TryDecodeRect(FrameLayout.EncodeRect(r2), out var back2));
        Assert.Equal(r2, back2);
    }

    [Fact]
    public void Rect_ueber_32767_wirft()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameLayout.EncodeRect(new PixelRect(40000, 0, 41000, 500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameLayout.EncodeRect(new PixelRect(0, 0, 33000, 500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameLayout.EncodeRect(new PixelRect(-40000, 0, 0, 500)));
    }

    [Fact]
    public void Dekodieren_lehnt_Breite_oder_Hoehe_null_ab()
    {
        Assert.False(FrameLayout.TryDecodeRect(0, out _));
        Assert.False(FrameLayout.TryDecodeRect(FrameLayout.EncodeRect(new PixelRect(5, 5, 5, 100)) , out _));
    }
}
