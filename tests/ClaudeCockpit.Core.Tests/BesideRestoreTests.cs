// BesideRestoreTests.cs
// Stand: 2026-11-03
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class BesideRestoreTests
{
    // Hauptbildschirm mit Taskleiste unten; zweiter Bildschirm rechts mit Taskleiste oben (40 px); dritter links mit
    // Taskleiste links (48 px).
    private static readonly ScreenInfo P = new(new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1032), true);
    private static readonly ScreenInfo Top = new(new PixelRect(1920, 0, 3840, 1080), new PixelRect(1920, 40, 3840, 1080), false);
    private static readonly ScreenInfo Left = new(new PixelRect(-1920, 0, 0, 1080), new PixelRect(-1872, 0, 0, 1080), false);

    /// <summary>Normal, nicht maximiert, nicht minimiert.</summary>
    private static WindowShape Normal(PixelRect rect) => new(rect, false, false, rect);

    /// <summary>Maximiert auf P (8 px über den Arbeitsbereich hinaus), Wiederherstellungsrechteck 156,156 1100×720.</summary>
    private static readonly WindowShape MaxOnP =
        new(new PixelRect(-8, -8, 1928, 1040), true, false, new PixelRect(156, 156, 1256, 876));

    [Fact]
    public void Rand_wird_je_Seite_zugeschlagen()
    {
        // GetWindowRect 7 px links, rechts und unten größer als der sichtbare Rahmen (DWMWA_EXTENDED_FRAME_BOUNDS), oben 0:
        // das gesetzte Rechteck wächst genau darum, die sichtbaren Ränder liegen dann auf dem Ziel.
        var window = new PixelRect(100, 50, 1214, 777);
        var frame = new PixelRect(107, 50, 1207, 770);
        Assert.Equal(new PixelRect(-7, 0, 1159, 1039), BesideRestore.Outer(new PixelRect(0, 0, 1152, 1032), window, frame));
        // Bei 150 % ist der Rand breiter (hier 11 px), oben weiter 0.
        Assert.Equal(new PixelRect(1909, 0, 3851, 1091),
                     BesideRestore.Outer(new PixelRect(1920, 0, 3840, 1080), new PixelRect(0, 0, 1022, 811), new PixelRect(11, 0, 1011, 800)));
    }

    [Fact]
    public void Ohne_messbaren_Rand_bleibt_das_Rechteck()
    {
        var visible = new PixelRect(0, 0, 1152, 1032);
        var window = new PixelRect(100, 50, 1214, 777);
        Assert.Equal(visible, BesideRestore.Outer(visible, window, window));   // DWM-Abfrage gescheitert: Fensterrechteck
        Assert.Equal(visible, BesideRestore.Outer(visible, window, default));  // leer: wie gescheitert
    }

    [Fact]
    public void Unplausibler_Rand_zählt_als_null()
    {
        var visible = new PixelRect(0, 0, 1000, 800);
        var window = new PixelRect(100, 100, 1100, 900);
        // Rahmen ragt links über das Fenster hinaus (negativ) und unten 40 px hinein (mehr als MaxFrameBorder): je 0.
        Assert.Equal(new PixelRect(0, 0, 1007, 800),
                     BesideRestore.Outer(visible, window, new PixelRect(95, 100, 1093, 860)));
        Assert.Equal(32, BesideRestore.MaxFrameBorder);
        Assert.Equal(new PixelRect(-32, 0, 1000, 800),
                     BesideRestore.Outer(visible, window, new PixelRect(132, 100, 1100, 900)));
    }

    [Fact]
    public void Arbeitsbereichs_Koordinaten_um_die_Taskleiste_oben_oder_links()
    {
        // Taskleiste unten: Arbeitsbereich beginnt bei (0,0) – keine Verschiebung.
        Assert.Equal(new PixelRect(0, 0, 1152, 1032), BesideRestore.ToWorkspace(new PixelRect(0, 0, 1152, 1032), P));
        // Taskleiste oben (40 px): 40 px nach oben.
        Assert.Equal(new PixelRect(1920, 0, 3072, 1040), BesideRestore.ToWorkspace(new PixelRect(1920, 40, 3072, 1080), Top));
        // Taskleiste links (48 px): 48 px nach links.
        Assert.Equal(new PixelRect(-1920, 0, -768, 1080), BesideRestore.ToWorkspace(new PixelRect(-1872, 0, -720, 1080), Left));
        // Ohne Bildschirm unverändert.
        Assert.Equal(new PixelRect(5, 6, 7, 8), BesideRestore.ToWorkspace(new PixelRect(5, 6, 7, 8), null));
    }

    [Fact]
    public void Unverändert_mit_Toleranz_von_zwei_Pixeln()
    {
        var set = Normal(new PixelRect(-7, 0, 1159, 1039));
        Assert.Equal(2, BesideRestore.Tolerance);
        Assert.True(BesideRestore.Unchanged(set, set));
        Assert.True(BesideRestore.Unchanged(set, Normal(new PixelRect(-5, 2, 1161, 1037))));
        Assert.False(BesideRestore.Unchanged(set, Normal(new PixelRect(-4, 0, 1159, 1039))));    // 3 px verschoben
        Assert.False(BesideRestore.Unchanged(set, Normal(new PixelRect(43, 0, 1209, 1039))));
        Assert.False(BesideRestore.Unchanged(set, Normal(new PixelRect(-7, 0, 1159, 1000))));    // niedriger
        // Das Wiederherstellungsrechteck zählt bei einem normalen Fenster nicht (angedockt weicht es ab).
        Assert.True(BesideRestore.Unchanged(set, set with { NormalRect = new PixelRect(1, 2, 3, 4) }));
    }

    [Fact]
    public void Maximiert_oder_minimiert_gilt_als_geändert()
    {
        var set = Normal(new PixelRect(-7, 0, 1159, 1039));
        Assert.False(BesideRestore.Unchanged(set, set with { Maximized = true }));
        Assert.False(BesideRestore.Unchanged(set, set with { Minimized = true, Rect = new PixelRect(-32000, -32000, -31840, -31972) }));
        // Auch mit gleichem Rechteck: der Zustand zählt.
        Assert.False(BesideRestore.Unchanged(set, set with { Minimized = true }));
    }

    [Fact]
    public void Minimiert_gesetzt_vergleicht_das_Wiederherstellungsrechteck()
    {
        // War das Hauptfenster minimiert, setzt „neben“ nur das Wiederherstellungsrechteck (Arbeitsbereichs-Koordinaten).
        var minimized = new PixelRect(-32000, -32000, -31840, -31972);
        var set = new WindowShape(minimized, false, true, new PixelRect(0, 0, 1152, 1032));
        Assert.True(BesideRestore.Unchanged(set, set));
        Assert.True(BesideRestore.Unchanged(set, set with { NormalRect = new PixelRect(1, 1, 1153, 1031) }));
        Assert.False(BesideRestore.Unchanged(set, set with { NormalRect = new PixelRect(0, 0, 1000, 1032) }));
        Assert.False(BesideRestore.Unchanged(set, Normal(new PixelRect(0, 0, 1152, 1032))));
    }

    [Fact]
    public void Schritt_beim_Zurückstellen()
    {
        var set = Normal(new PixelRect(-7, 0, 1159, 1039));
        var moved = Normal(new PixelRect(43, 0, 1209, 1039));
        // Vorher maximiert: aktiv sofort maximieren, sonst normal im Arbeitsbereich und beim nächsten Aktivieren maximieren.
        Assert.Equal(BesideRestoreStep.Maximize, BesideRestore.Decide(MaxOnP, set, set, active: true));
        Assert.Equal(BesideRestoreStep.NormalThenMaximize, BesideRestore.Decide(MaxOnP, set, set, active: false));
        // Vorher normal: das alte Rechteck, ob aktiv oder nicht.
        var before = Normal(new PixelRect(156, 156, 1256, 876));
        Assert.Equal(BesideRestoreStep.Normal, BesideRestore.Decide(before, set, set, active: true));
        Assert.Equal(BesideRestoreStep.Normal, BesideRestore.Decide(before, set, set, active: false));
        // Vorher minimiert: nur das Gemerkte zurück, ohne Anzeigen.
        var minimizedBefore = new WindowShape(new PixelRect(-32000, -32000, -31840, -31972), false, true, new PixelRect(156, 156, 1256, 876));
        var minimizedSet = minimizedBefore with { NormalRect = new PixelRect(0, 0, 1152, 1032) };
        Assert.Equal(BesideRestoreStep.Minimized, BesideRestore.Decide(minimizedBefore, minimizedSet, minimizedSet, active: false));
        Assert.Equal(BesideRestoreStep.OwnerChanged, BesideRestore.Decide(MaxOnP, set, moved, active: true));
        Assert.Equal(BesideRestoreStep.OwnerChanged, BesideRestore.Decide(before, set, set with { Maximized = true }, active: true));
        Assert.Equal(BesideRestoreStep.OwnerChanged,
                     BesideRestore.Decide(minimizedBefore, minimizedSet, Normal(new PixelRect(0, 0, 1152, 1032)), active: true));
    }

    [Fact]
    public void Ohne_Angaben_Ausnahme()
    {
        var set = Normal(new PixelRect(0, 0, 10, 10));
        Assert.Throws<ArgumentNullException>(() => BesideRestore.Unchanged(null!, set));
        Assert.Throws<ArgumentNullException>(() => BesideRestore.Unchanged(set, null!));
        Assert.Throws<ArgumentNullException>(() => BesideRestore.Decide(null!, set, set, true));
    }
}
