// PreviewDockStateTests.cs – Tests für preview-dock-state.js (Zustand einer Vorschau-Ansicht beim Ab- und Andocken)
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class PreviewDockStateTests
{
    private const string Prelude = """
        const base = { view: 'preview', diffSource: 'session', line: null, offset: 0, top: null, left: 0, end: false, anchor: null, query: null };
        const P = 'C:\\p\\docs\\plan.md';
        const standard = kind => ({ path: P, kind, view: 'preview', diffSource: 'session', pos: null, anchor: null, query: null });

        """;

    private static void Check(string body) => JsModule.Load("preview-dock-state.js").Check(Prelude + body);

    [Fact]
    public void Texte_der_Knöpfe() => Check("""
        // UX Teil 2, Task 11 (P-14): die Texte tragen nur Wörter, das Symbol steht als Name aus ICONS daneben.
        eq([DOCK_OUT.text, DOCK_OUT.title, DOCK_OUT.label], ['Abdocken', 'In einem eigenen Fenster zeigen', 'Abdocken'], 'Hauptseite');
        eq([DOCK_IN.text, DOCK_IN.title, DOCK_IN.label], ['Andocken', 'Zurück in die Reiterleiste des Cockpits', 'Andocken'], 'Vorschaufenster');
        eq([DOCK_OUT.text === plainWords(DOCK_OUT.text), DOCK_IN.text === plainWords(DOCK_IN.text)], [true, true], 'nur Wörter, kein Zeichen');
        eq(DOCK_ICONS, { out: 'release', in: 'reframe' }, 'Namen der Symbole');
        eq([DOCK_OUT.icon, DOCK_IN.icon], [DOCK_ICONS.out, DOCK_ICONS.in], 'die Knöpfe nennen ihr Symbol');
        eq([Object.isFrozen(DOCK_OUT), Object.isFrozen(DOCK_IN), Object.isFrozen(DOCK_ICONS)], [true, true, true], 'feste Texte');
        """);

    [Fact]
    public void Zustand_aus_Text_Änderungen_Markdown_und_Log() => Check("""
        eq(dockState({ mode: 'preview', diffSource: 'session', pos: { kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 12 } }),
           { ...base, line: 40, offset: 5, left: 12 }, 'Text: oberste Zeile, Rest in der Zeile, waagerechter Bildlauf');
        eq(dockState({ mode: 'preview', pos: { kind: 'line', line: 120 } }), { ...base, line: 120 }, 'Sprung zu einer Zeile: Rest 0');
        eq(dockState({ mode: 'preview', pos: { kind: 'end' } }), { ...base, end: true }, 'Log am Ende');
        eq(dockState({ mode: 'changes', diffSource: 'head', pos: { kind: 'top', top: 120, left: 3 } }),
           { ...base, view: 'changes', diffSource: 'head', top: 120, left: 3 }, '„Änderungen“: Pixel, Quelle „Gegen HEAD“');
        eq(dockState({ mode: 'preview', pos: { kind: 'top', top: 640, left: 0 }, anchor: 'abschnitt-2' }),
           { ...base, top: 640, anchor: 'abschnitt-2' }, 'Markdown: Pixel und Sprungmarke der obersten Überschrift (Q4)');
        eq(dockState({ mode: 'preview', pos: { kind: 'anchor', id: 'start' } }), { ...base, anchor: 'start' }, 'Markdown mit gewünschter Sprungmarke');
        eq(dockState({ mode: 'preview', pos: { kind: 'anchor', id: 'start' }, anchor: 'oben' }), { ...base, anchor: 'oben' }, 'übergebene Sprungmarke geht vor');
        eq(dockState({ mode: 'preview', pos: { kind: 'top', top: 0, left: 0 }, query: 'Zeile' }), { ...base, top: 0, query: 'Zeile' }, 'offene Suche');
        eq(dockState({ mode: 'changes', diffSource: 'session', pos: null }), { ...base, view: 'changes' }, '„Änderungen“ ohne Lesestelle');
        eq(dockState({ mode: 'editor', diffSource: 'HEAD' }), base, 'unbekannte Ansicht und Quelle: Vorschau, In der Sitzung');
        eq([dockState({}), dockState(), dockState(null), dockState('x')], [base, base, base, base], 'ohne Angabe: Standard');
        eq(Object.keys(dockState({})), ['view', 'diffSource', 'line', 'offset', 'top', 'left', 'end', 'anchor', 'query'], 'Felder in der Reihenfolge von Spezifikation 7');
        """);

    [Fact]
    public void Grenzen_und_ungültige_Werte() => Check("""
        const at = pos => dockState({ mode: 'preview', pos });
        eq(at({ kind: 'anchor', anchor: { line: 40, offset: 200000 }, left: 0 }).offset, 100000, 'offset 200 000 → 100 000');
        eq([at({ kind: 'anchor', anchor: { line: 0, offset: 5 }, left: 0 }).line, at({ kind: 'line', line: 0 }).line, at({ kind: 'line', line: -3 }).line],
           [null, null, null], 'line 0 und darunter → null (es gibt keine Zeile 0)');
        eq(at({ kind: 'anchor', anchor: { line: 40.9, offset: 5.7 }, left: 12.5 }), { ...base, line: 40, offset: 5, left: 12 }, 'abgerundet');
        eq(at({ kind: 'anchor', anchor: { line: 20000000, offset: -3 }, left: -1 }), { ...base, line: 10000000, offset: 0, left: 0 }, 'in die Grenzen geklemmt');
        eq(at({ kind: 'top', top: 20000000, left: 20000000 }), { ...base, top: 10000000, left: 10000000 }, 'top und left höchstens 10 000 000');
        eq(at({ kind: 'top', top: -4, left: 7 }), { ...base, top: 0, left: 7 }, 'top unter 0 → 0');
        eq(at({ kind: 'top', top: NaN, left: Infinity }), base, 'NaN und Unendlich fallen weg');
        eq(at({ kind: 'anchor', anchor: { line: NaN, offset: -Infinity }, left: NaN }), base, 'auch in der Text-Ansicht');
        eq(at({ kind: 'top', top: '120', left: null }), base, 'Text und null sind keine Zahlen');
        eq([at({ kind: 'anchor', anchor: null }), at({ kind: 'anchor' }), at({ kind: 'line' }), at({ kind: 'sonstwas', top: 5 }), at('end'), at(null)],
           [base, base, base, base, base, base], 'unvollständige oder unbekannte Lesestelle: Standard');
        eq(at({ kind: 'end', top: 50 }), { ...base, end: true }, 'end trägt nur end');
        const q = query => dockState({ mode: 'preview', query }).query;
        eq([q('x'.repeat(201)), q('x'.repeat(200)).length, q(''), q(5), q(null), q('Größe')], [null, 200, null, null, null, 'Größe'],
           'query nur als Text mit 1–200 Zeichen');
        """);

    // Sprungmarken aus slugOf (markdown-render.js) haben keine Längengrenze und können "" sein – ungültig
    // heißt ohne Sprungmarke, nie ein verworfenes Abdocken.
    [Fact]
    public void Ungültige_Sprungmarke_fällt_weg() => Check("""
        const pos = { kind: 'top', top: 300, left: 2 };
        for (const anchor of ['a'.repeat(250), '', 'a\nb', 'a\u0000b', 'a\u001fb', 'a\u007fb', 'a\u0085b', 'a\u009fb', 'Tab\tx', 42, {}]) {
          eq(dockState({ mode: 'preview', diffSource: 'head', pos, anchor, query: 'Plan' }), { ...base, diffSource: 'head', top: 300, left: 2, query: 'Plan' },
             'Sprungmarke ' + JSON.stringify(anchor) + ' fällt weg, die übrigen Felder bleiben');
        }
        eq(dockState({ mode: 'preview', pos: { kind: 'anchor', id: '' } }), base, 'leere Kennung aus der Lesestelle');
        eq(dockState({ mode: 'preview', pos: { kind: 'anchor', id: 'b'.repeat(201) } }), base, 'zu lange Kennung aus der Lesestelle');
        eq(dockState({ mode: 'preview', pos: { kind: 'anchor', id: 'start' }, anchor: '' }).anchor, 'start', 'ungültige übergebene Sprungmarke: die der Lesestelle gilt');
        eq([dockState({ anchor: 'a'.repeat(200) }).anchor.length, dockState({ anchor: 'Übersicht-ß-2' }).anchor, dockState({ anchor: 'a\u00a0b' }).anchor],
           [200, 'Übersicht-ß-2', 'a\u00a0b'], '200 Zeichen, Umlaute und U+00A0 sind gültig');
        """);

    [Fact]
    public void Anfrage_aus_dem_Zustand_mit_Vorrang() => Check("""
        const full = { view: 'preview', diffSource: 'session', line: 40, offset: 5, top: 120, left: 12, end: true, anchor: 'abschnitt', query: 'Zeile' };
        eq(requestFromState(P, 'text', full),
           { path: P, kind: 'text', view: 'preview', diffSource: 'session', pos: { kind: 'end' }, anchor: 'abschnitt', query: 'Zeile' }, 'end vor line und top');
        eq(requestFromState(P, 'text', { ...full, end: false }).pos, { kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 12 }, 'line vor top');
        eq(requestFromState(P, 'text', { ...full, end: false, line: null }).pos, { kind: 'top', top: 120, left: 12 }, 'top');
        eq(requestFromState(P, 'text', { ...full, end: false, line: null, top: null }).pos, null, 'ohne Lesestelle: oben');
        eq(requestFromState(P, 'text', { ...full, end: 'true', line: null }).pos, { kind: 'top', top: 120, left: 12 }, 'end nur als echtes true');
        eq(['doc', 'text', 'program', 'unknown', 'Doc', 'x', null, 5].map(kind => requestFromState(P, kind, full).kind),
           ['doc', 'text', 'program', 'unknown', null, null, null, null], 'kind nur doc/text/program/unknown, sonst null (der Reiter nimmt fileKind)');
        eq(requestFromState(P, 'doc', dockState({ mode: 'changes', diffSource: 'head', pos: { kind: 'top', top: 120, left: 3 }, query: 'neu' })),
           { path: P, kind: 'doc', view: 'changes', diffSource: 'head', pos: { kind: 'top', top: 120, left: 3 }, anchor: null, query: 'neu' }, 'Hin und zurück: „Änderungen“');
        eq(requestFromState(P, 'doc', dockState({ mode: 'preview', pos: { kind: 'top', top: 640, left: 0 }, anchor: 'abschnitt-2' })),
           { path: P, kind: 'doc', view: 'preview', diffSource: 'session', pos: { kind: 'top', top: 640, left: 0 }, anchor: 'abschnitt-2', query: null }, 'Hin und zurück: Markdown');
        """);

    // Pflicht ist nur der Pfad; jedes fehlende oder ungültige Feld bekommt seinen Standardwert.
    [Fact]
    public void Teilzustand_bekommt_Standardwerte() => Check("""
        eq(requestFromState(P, 'doc', { view: 'changes', top: 120, query: 'Zeile' }),
           { path: P, kind: 'doc', view: 'changes', diffSource: 'session', pos: { kind: 'top', top: 120, left: 0 }, anchor: null, query: 'Zeile' }, 'Teilzustand');
        eq(requestFromState(P, 'doc', { view: 'editor', line: -1 }), standard('doc'), 'ungültige Ansicht und Zeile: Vorschau, oben');
        eq(requestFromState(P, 'text', { line: 40 }).pos, { kind: 'anchor', anchor: { line: 40, offset: 0 }, left: 0 }, 'Zeile ohne Rest und waagerecht');
        eq(requestFromState(P, 'text', { line: 40, offset: 'x', left: NaN }).pos, { kind: 'anchor', anchor: { line: 40, offset: 0 }, left: 0 }, 'ungültiger Rest und waagerecht: 0');
        eq(requestFromState(P, 'text', { line: 40.6, offset: 200000, top: -2 }).pos, { kind: 'anchor', anchor: { line: 40, offset: 100000 }, left: 0 }, 'dieselben Grenzen wie dockState');
        eq(requestFromState(P, 'text', { top: '120' }).pos, null, 'Text ist keine Zahl');
        eq(requestFromState(P, 'doc', { anchor: 'a\nb', query: 'x'.repeat(201), diffSource: 'HEAD' }), standard('doc'), 'Sprungmarke, Suche und Quelle ungültig');
        eq(requestFromState(P, 'doc', { anchor: 'start', view: 'changes', diffSource: 'head' }),
           { ...standard('doc'), view: 'changes', diffSource: 'head', anchor: 'start' }, 'übrige Felder bleiben');
        """);

    [Fact]
    public void Kein_Objekt_gibt_die_Standardanfrage() => Check("""
        for (const state of [null, 'x', 3, undefined, true, ['changes']]) {
          eq(requestFromState(P, 'doc', state), standard('doc'), 'state ' + JSON.stringify(state ?? 'undefined'));
        }
        eq(requestFromState(P, 'zip', null), standard(null), 'auch dann kind nur aus der Liste');
        """);

    // Die Lesestelle einer Anfrage (request.pos in preview-pane.js) prüft dieselbe Stelle
    // mit denselben Grenzen wie dockState und requestFromState – die Grenzen stehen nur hier.
    [Fact]
    public void Lesestelle_einer_Anfrage_mit_denselben_Grenzen() => Check("""
        eq(requestPos({ kind: 'end' }), { kind: 'end' }, 'Log am Ende');
        eq(requestPos({ kind: 'line', line: 70 }), { kind: 'line', line: 70 }, 'Sprung zu einer Zeile');
        eq(requestPos({ kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 3 }), { kind: 'anchor', anchor: { line: 40, offset: 5 }, left: 3 }, 'Text');
        eq(requestPos({ kind: 'anchor', anchor: { line: 40 } }), { kind: 'anchor', anchor: { line: 40, offset: 0 }, left: 0 }, 'Rest und waagerecht fehlen: 0');
        eq(requestPos({ kind: 'top', top: 120, left: 4 }), { kind: 'top', top: 120, left: 4 }, 'Pixel');
        eq(requestPos({ kind: 'anchor', anchor: { line: 40.7, offset: 200000 }, left: -3 }), { kind: 'anchor', anchor: { line: 40, offset: 100000 }, left: 0 },
           'abgerundet und geklemmt wie dockState');
        eq([requestPos({ kind: 'line', line: 2e7 }), requestPos({ kind: 'top', top: 2e7, left: NaN })], [{ kind: 'line', line: MAX_LINE }, { kind: 'top', top: 10000000, left: 0 }],
           'obere Grenzen');
        eq([requestPos(null), requestPos('end'), requestPos([]), requestPos({ kind: 'anchor' }), requestPos({ kind: 'anchor', id: 'start' }),
            requestPos({ kind: 'anchor', anchor: { line: 0 } }), requestPos({ kind: 'line', line: '3' }), requestPos({ kind: 'top', top: Infinity }), requestPos({ kind: 'x' })],
           [null, null, null, null, null, null, null, null, null], 'unvollständig oder ungültig: null (oben bzw. Log am Ende)');
        for (const state of [{ line: 12, offset: 3, left: 2 }, { top: 640 }, { end: true }]) {
          const pos = requestFromState(P, 'text', state).pos;
          eq(requestPos(pos), pos, 'Anfrage aus dem Zustand bleibt unverändert: ' + JSON.stringify(state));
        }
        eq(MAX_LINE, 10000000, 'Grenze der Zeile (Spezifikation 7)');
        """);

    /// <summary>„Undock“ und „Dock“.</summary>
    [Fact]
    public void Texte_der_Knöpfe_englisch() => JsModule.LoadWithQuery("?lang=en", "preview-dock-state.js").Check(Prelude + """
        eq([DOCK_OUT.text, DOCK_OUT.title, DOCK_OUT.label], ['Undock', 'Show in a separate window', 'Undock'], 'Hauptseite');
        eq([DOCK_IN.text, DOCK_IN.title, DOCK_IN.label], ['Dock', 'Back to the Cockpit tab bar', 'Dock'], 'Vorschaufenster');
        eq([DOCK_OUT.icon, DOCK_IN.icon], [DOCK_ICONS.out, DOCK_ICONS.in], 'Symbole unverändert');
        """);
}
