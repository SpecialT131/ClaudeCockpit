// GuidePlaceTests.cs – Tests für guide-place.js
// Zweck: Seitenfolge, hohes Ziel, ausgerichtet unten, Ausweichen ohne Pfeil,
//        Warten unter 300×220, Raster über das ganze Fenster (Blase mit 8 px Rand im Fenster, Pfeil ≥ 18 px von den Ecken).
// Stand: 2026-12-04
namespace ClaudeCockpit.App.JsTests;

public sealed class GuidePlaceTests
{
    private static void Check(string body) => JsModule.Load("guide-place.js").Check("""
        const view = { w: 1280, h: 760 };
        const rect = (l, t, w, h) => ({ left: l, top: t, right: l + w, bottom: t + h });
        """ + body);

    [Fact]
    public void Konstanten_und_Breite() => Check("""
        eq([GUIDE_GAP, GUIDE_MARGIN, GUIDE_EDGE, GUIDE_MAX_WIDTH], [12, 8, 18, 336], 'Maße');
        eq(GUIDE_MIN_VIEW, { w: 300, h: 220 }, 'kleinstes Fenster');
        eq(guideWidth(1280), 336, 'breit');
        eq(guideWidth(300), 284, 'schmal');
        eq(unionRect([rect(10, 20, 30, 40), rect(100, 5, 10, 10)]), { left: 10, top: 5, right: 110, bottom: 60 }, 'Vereinigung');
        eq(unionRect([]), null, 'leer');
        """);

    [Fact]
    public void Rechts_wenn_Platz_sonst_links() => Check("""
        const t = rect(100, 300, 80, 30);
        const r = placeGuide({ target: t, height: 150, view, side: 'right' });
        eq(r.side, 'right', 'rechts');
        eq(r.x, t.right + 12, 'Abstand 12');
        eq(r.width, 336, 'Breite');
        const t2 = rect(1150, 300, 80, 30);
        const l = placeGuide({ target: t2, height: 150, view, side: 'right' });
        eq(l.side, 'left', 'links');
        eq(l.x, t2.left - 12 - 336, 'links Abstand');
        """);

    [Fact]
    public void Hohes_Ziel_oben_buendig() => Check("""
        const t = rect(20, 100, 260, 500);
        const r = placeGuide({ target: t, height: 200, view, side: 'right', tall: true });
        eq(r.side, 'right', 'rechts');
        eq(r.y, t.top + 8, 'oben + 8');
        eq(r.ay, 26, 'Pfeil 26');
        """);

    [Fact]
    public void Unten_links_buendig() => Check("""
        const t = rect(300, 100, 400, 40);
        const r = placeGuide({ target: t, height: 140, view, side: 'below', align: 'start' });
        eq(r.side, 'below', 'unten');
        eq(r.y, t.bottom + 12, 'Abstand 12');
        eq(r.x, Math.min(t.left - 12, (t.left + t.right) / 2 - 40), 'links bündig');
        eq(r.ax >= 18 && r.ax <= r.width - 18, true, 'Pfeil im Rand');
        """);

    [Fact]
    public void Keine_Seite_passt_ohne_Pfeil() => Check("""
        const r = placeGuide({ target: rect(0, 0, 1280, 760), height: 150, view, side: 'right' });
        eq(r.side, 'none', 'ohne Pfeil');
        eq('ax' in r || 'ay' in r, false, 'kein Pfeil');
        eq(r.x >= 8 && r.x + r.width <= 1272, true, 'im Fenster');
        """);

    [Fact]
    public void placeGuide_wartet_unter_300x220() => Check("""
        const t = rect(10, 10, 50, 20);
        eq(placeGuide({ target: t, height: 100, view: { w: 299, h: 600 }, side: 'right' }), { side: 'wait' }, 'zu schmal');
        eq(placeGuide({ target: t, height: 100, view: { w: 600, h: 219 }, side: 'right' }), { side: 'wait' }, 'zu niedrig');
        eq(placeGuide({ target: t, height: 100, view: { w: 300, h: 220 }, side: 'right' }).side !== 'wait', true, 'genau 300×220 geht');
        """);

    [Fact]
    public void Raster_Blase_im_Fenster_Pfeil_weg_von_den_Ecken() => Check("""
        let counted = 0;
        for (const v of [{ w: 760, h: 520 }, { w: 1280, h: 760 }]) {
          for (let x = 8; x < v.w - 60; x += 56) for (let y = 8; y < v.h - 30; y += 44) {
            for (const side of ['right', 'left', 'below', 'above']) {
              const t = rect(x, y, 56, 28);
              const r = placeGuide({ target: t, height: 150, view: v, side, align: side === 'below' ? 'start' : null });
              if (r.side === 'wait' || r.side === 'none') continue;
              counted++;
              const tag = JSON.stringify([v, t, side, r]);
              eq(r.x >= 8 && r.x + r.width <= v.w - 8 && r.y >= 8 && r.y + 150 <= v.h - 8, true, 'im Fenster ' + tag);
              if (r.side === 'right' || r.side === 'left') eq(r.ay >= 18 && r.ay <= 150 - 18, true, 'ay ' + tag);
              else eq(r.ax >= 18 && r.ax <= r.width - 18, true, 'ax ' + tag);
            }
          }
        }
        eq(counted > 500, true, 'viele Fälle geprüft');
        """);
}
