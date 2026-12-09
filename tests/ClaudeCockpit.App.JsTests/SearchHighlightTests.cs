// SearchHighlightTests.cs – Tests für search-highlight.js (matchSegments, rangeOfSegments, sameRange, selectionLength,
//        searchRefreshAction)
// Zweck: prüft die Zerlegung des aktiven Suchtreffers in Zeilenstücke für die eigene Dekoration über der Auswahl: Das Search-Addon wählt den aktiven Treffer aus (term.select), und xterm.js malt die
//        Auswahl über seine Dekorationen der unteren Ebene; der Treffer erschien deshalb in der grauen Farbe der
//        inaktiven Auswahl. Die Stücke stammen aus term.getSelectionPosition() (Ende ausschließlich, Zeilen absolut im
//        Puffer; reicht der Treffer genau bis zum Zeilenende, ist das Ende x = cols in derselben Zeile, xterm.js 6.0.0
//        SelectionModel.finalSelectionEnd). Dazu der Rückweg (Lage des gemerkten aktiven Treffers), der Vergleich zweier
//        Lagen und die Entscheidung, ob eine Neusuche die Auswahl anfassen darf.
// Stand: 2026-10-21
namespace ClaudeCockpit.App.JsTests;

public sealed class SearchHighlightTests
{
    private static void Check(string body) => JsModule.Load("search-highlight.js").Check(body);

    [Fact]
    public void Treffer_in_einer_Zeile() => Check("""
        eq(matchSegments({ start: { x: 4, y: 10 }, end: { x: 10, y: 10 } }, 80), [{ row: 10, x: 4, width: 6 }], 'eine Zeile');
        """);

    [Fact]
    public void Treffer_über_den_Zeilenumbruch() => Check("""
        eq(matchSegments({ start: { x: 76, y: 3 }, end: { x: 4, y: 4 } }, 80),
           [{ row: 3, x: 76, width: 4 }, { row: 4, x: 0, width: 4 }], 'zwei Zeilen');
        eq(matchSegments({ start: { x: 78, y: 1 }, end: { x: 2, y: 3 } }, 80),
           [{ row: 1, x: 78, width: 2 }, { row: 2, x: 0, width: 80 }, { row: 3, x: 0, width: 2 }], 'drei Zeilen');
        """);

    [Fact]
    public void Treffer_bis_zum_Zeilenende() => Check("""
        // xterm.js meldet dann x = cols in derselben Zeile; x = 0 in der nächsten Zeile ergibt kein leeres Stück.
        eq(matchSegments({ start: { x: 70, y: 3 }, end: { x: 80, y: 3 } }, 80), [{ row: 3, x: 70, width: 10 }], 'Ende = cols');
        eq(matchSegments({ start: { x: 70, y: 3 }, end: { x: 0, y: 4 } }, 80), [{ row: 3, x: 70, width: 10 }], 'Ende am Anfang der nächsten Zeile');
        """);

    [Fact]
    public void Ungültige_Auswahl_ergibt_nichts() => Check("""
        eq(matchSegments(undefined, 80), [], 'keine Auswahl');
        eq(matchSegments({ start: { x: 5, y: 2 }, end: { x: 5, y: 2 } }, 80), [], 'leer');
        eq(matchSegments({ start: { x: 5, y: 3 }, end: { x: 1, y: 2 } }, 80), [], 'Ende vor dem Anfang');
        eq(matchSegments({ start: { x: 1, y: 2 }, end: { x: 3, y: 2 } }, 0), [], 'keine Spalten');
        eq(matchSegments({ start: { x: 1.5, y: 2 }, end: { x: 3, y: 2 } }, 80), [], 'keine ganze Zahl');
        eq(matchSegments({ start: { x: 0, y: 0 }, end: { x: 3, y: 5000 } }, 80).length, 0, 'unplausibel viele Zeilen');
        """);

    [Fact]
    public void Lage_aus_den_Zeilenstücken_ist_der_Rückweg_von_matchSegments() => Check("""
        const ranges = [
          { start: { x: 4, y: 10 }, end: { x: 10, y: 10 } },
          { start: { x: 76, y: 3 }, end: { x: 4, y: 4 } },
          { start: { x: 78, y: 1 }, end: { x: 2, y: 3 } },
          { start: { x: 70, y: 3 }, end: { x: 80, y: 3 } },
        ];
        for (const range of ranges) eq(rangeOfSegments(matchSegments(range, 80)), range, 'hin und zurück ' + JSON.stringify(range));
        eq(rangeOfSegments([{ row: 7, x: 2, width: 5 }]), { start: { x: 2, y: 7 }, end: { x: 7, y: 7 } }, 'ein Stück');
        """);

    [Fact]
    public void Lage_aus_ungültigen_Zeilenstücken_ergibt_nichts() => Check("""
        eq(rangeOfSegments([]), undefined, 'keine Stücke');
        eq(rangeOfSegments(undefined), undefined, 'nichts');
        eq(rangeOfSegments([{ row: -1, x: 0, width: 3 }]), undefined, 'Marker frei (Zeile -1)');
        eq(rangeOfSegments([{ row: 2, x: 0, width: 0 }]), undefined, 'leeres Stück');
        eq(rangeOfSegments([{ row: 2, x: 1.5, width: 2 }]), undefined, 'keine ganze Zahl');
        eq(rangeOfSegments([{ row: 4, x: 0, width: 2 }, { row: 3, x: 0, width: 2 }]), undefined, 'Zeilen rückwärts');
        eq(rangeOfSegments([{ row: 3, x: 70, width: 10 }, { row: 5, x: 0, width: 2 }]), undefined, 'Zeile übersprungen');
        """);

    [Fact]
    public void Gleiche_Lage() => Check("""
        const a = { start: { x: 4, y: 10 }, end: { x: 10, y: 10 } };
        eq(sameRange(a, { start: { x: 4, y: 10 }, end: { x: 10, y: 10 } }), true, 'gleich');
        eq(sameRange(a, { start: { x: 4, y: 10 }, end: { x: 11, y: 10 } }), false, 'Ende anders');
        eq(sameRange(a, { start: { x: 4, y: 9 }, end: { x: 10, y: 10 } }), false, 'Anfang anders');
        eq(sameRange(a, undefined), false, 'zweite fehlt');
        eq(sameRange(undefined, a), false, 'erste fehlt');
        eq(sameRange(undefined, undefined), false, 'beide fehlen');
        """);

    [Fact]
    public void Länge_für_term_select() => Check("""
        eq(selectionLength({ start: { x: 4, y: 10 }, end: { x: 10, y: 10 } }, 80), 6, 'eine Zeile');
        eq(selectionLength({ start: { x: 76, y: 3 }, end: { x: 4, y: 4 } }, 80), 8, 'über den Umbruch');
        eq(selectionLength({ start: { x: 78, y: 1 }, end: { x: 2, y: 3 } }, 80), 84, 'drei Zeilen');
        eq(selectionLength({ start: { x: 70, y: 3 }, end: { x: 80, y: 3 } }, 80), 10, 'bis zum Zeilenende');
        """);

    [Fact]
    public void Neusuche_lässt_eine_eigene_Auswahl_stehen() => Check("""
        // searchRefreshAction(hasSelection, userSelection, pointerHeld) – Herkunft aus Ereignissen (Review F14, W1)
        eq(searchRefreshAction(true, false), 'run', 'Auswahl der Suche bzw. des Addons: suchen wie das Addon');
        eq(searchRefreshAction(true, true), 'defer', 'eigene Auswahl: aufschieben');
        eq(searchRefreshAction(false, false), 'run-unselected', 'keine Auswahl: suchen, danach wieder ohne Auswahl');
        eq(searchRefreshAction(false, true), 'run-unselected', 'eigene Auswahl still weg (Trim): wie ohne Auswahl');
        eq(searchRefreshAction(true, false, true), 'defer', 'Maustaste gedrückt (Ziehen, noch nicht gemeldet): aufschieben');
        eq(searchRefreshAction(false, false, true), 'defer', 'Maustaste gedrückt ohne Auswahl: aufschieben (Klick nicht abbrechen)');
        eq(searchRefreshAction(true, false, false), 'run', 'Maustaste los');
        """);
}
