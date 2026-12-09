// OwnerPlacementTests.cs
// Stand: 2026-11-05
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class OwnerPlacementTests
{
    // Zuletzt selbst gesetzt: rechte Spalte „neben“ auf 1920 × 1080 (Fensterrechteck mit unsichtbarem Rand 7/0/7/7).
    private static readonly PixelRect Set = new(1145, 0, 1927, 1039);

    private static OwnerPlacementChange Detect(PixelRect? now, bool maximized = false, bool minimized = false,
                                               bool snapped = false, bool own = false, PixelRect? set = null,
                                               bool setMaximized = false) =>
        OwnerPlacement.Detect(set ?? Set, now, maximized, minimized, snapped, own, setMaximized);

    [Fact]
    public void Eigene_Platzierung_Minimieren_und_kleine_Abweichung_zählen_nicht()
    {
        // Unverändert und innerhalb von ± 2 px je Kante.
        Assert.Equal(OwnerPlacementChange.None, Detect(Set));
        Assert.Equal(OwnerPlacementChange.None, Detect(new PixelRect(1147, -2, 1925, 1041)));
        // Eigene Platzierung läuft (Setzen beim Öffnen, Nachsetzen nach WM_DPICHANGED, Randausgleich, Spalte): nie.
        Assert.Equal(OwnerPlacementChange.None, Detect(new PixelRect(0, 0, 1152, 1032), own: true));
        Assert.Equal(OwnerPlacementChange.None, Detect(new PixelRect(-8, -8, 1928, 1040), maximized: true, own: true));
        // Minimiert (GetWindowRect bei −32000) und danach auf dasselbe Rechteck wiederhergestellt.
        Assert.Equal(OwnerPlacementChange.None, Detect(new PixelRect(-32000, -32000, -31840, -31972), minimized: true));
        Assert.Equal(OwnerPlacementChange.None, Detect(Set));
        // Ohne Vergleichsrechteck (noch nichts gesetzt) oder ohne Messung: keine Aussage.
        Assert.Equal(OwnerPlacementChange.None, OwnerPlacement.Detect(null, new PixelRect(0, 0, 800, 600), false, false, false, false));
        Assert.Equal(OwnerPlacementChange.None, Detect(null));
    }

    [Fact]
    public void Maximieren_Andocken_und_Verschieben_zählen()
    {
        // Doppelklick auf den Titel oder Win+↑.
        Assert.Equal(OwnerPlacementChange.Maximized, Detect(new PixelRect(-8, -8, 1928, 1040), maximized: true));
        // Win+← bzw. Win+→: angedockt, auch wenn das Rechteck zufällig gleich bleibt (ein Zustand wie „maximiert“).
        Assert.Equal(OwnerPlacementChange.Snapped, Detect(new PixelRect(-7, 0, 967, 1039), snapped: true));
        Assert.Equal(OwnerPlacementChange.Snapped, Detect(Set, snapped: true));
        // „Maximiert“ geht „angedockt“ vor (schließen sich laut Learn aus; falls doch beide gemeldet werden).
        Assert.Equal(OwnerPlacementChange.Maximized, Detect(new PixelRect(-8, -8, 1928, 1040), maximized: true, snapped: true));
        // Win+Umschalt+→ auf einen anderen Bildschirm, ein Stück verschoben (3 px reichen), Größe geändert.
        Assert.Equal(OwnerPlacementChange.Moved, Detect(new PixelRect(3065, 0, 3847, 1039)));
        Assert.Equal(OwnerPlacementChange.Moved, Detect(new PixelRect(1148, 0, 1930, 1039)));
        Assert.Equal(OwnerPlacementChange.Moved, Detect(new PixelRect(1145, 0, 1927, 900)));
        // Minimieren geht vor: ein minimiertes Fenster sagt nichts über seine Lage.
        Assert.Equal(OwnerPlacementChange.None, Detect(new PixelRect(-32000, -32000, -31840, -31972), minimized: true, snapped: true));
    }

    [Fact]
    public void Selbst_maximiert_gesetzt_zählt_erst_nach_einer_Änderung()
    {
        var max = new PixelRect(-8, -8, 1928, 1040);
        Assert.Equal(OwnerPlacementChange.None, Detect(max, maximized: true, set: max, setMaximized: true));        // nur aktiviert
        Assert.Equal(OwnerPlacementChange.Moved, Detect(new PixelRect(200, 100, 1400, 900), set: max, setMaximized: true)); // wiederhergestellt
        Assert.Equal(OwnerPlacementChange.Moved, Detect(new PixelRect(1912, -8, 3848, 1040), maximized: true, set: max, setMaximized: true)); // anderer Bildschirm
        Assert.Equal(OwnerPlacementChange.None, OwnerPlacement.Detect(null, max, true, false, false, false, setMaximized: true));
        Assert.Equal(OwnerPlacementChange.Maximized, Detect(max, maximized: true, set: max));   // ohne setMaximized wie bisher
    }

    [Fact]
    public void Lage_beim_Schließen_angedockt_nimmt_das_Fensterrechteck()
    {
        ScreenInfo p = new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true);
        ScreenInfo top = new(new(0, 0, 1920, 1080), new(0, 40, 1920, 1080), true);   // Taskleiste oben
        var normal = new WindowPlacement(300, 200, 1200, 800, false);
        Assert.Equal(new WindowPlacement(-7, 0, 974, 1047, false), OwnerPlacement.AtClose(normal, new(-7, 0, 967, 1047), true, [p]));
        Assert.Equal(new WindowPlacement(953, 0, 974, 1047, false), OwnerPlacement.AtClose(normal, new(953, 40, 1927, 1087), true, [top]));
        Assert.Equal(normal, OwnerPlacement.AtClose(normal, new(-7, 0, 967, 1047), false, [p]));
        Assert.Equal(normal with { Maximized = true }, OwnerPlacement.AtClose(normal with { Maximized = true }, new(-8, -8, 1928, 1048), false, [p]));
        Assert.Equal(normal, OwnerPlacement.AtClose(normal, null, true, [p]));
    }
}
