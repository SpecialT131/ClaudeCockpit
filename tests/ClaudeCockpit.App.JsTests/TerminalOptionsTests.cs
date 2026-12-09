// TerminalOptionsTests.cs – Tests für die reinen Teile von terminal.js (terminalOptions, stepFontSize, wantsWebgl)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt terminal.js) wörtlich in das Gate.
//        terminal.js lädt in Jint, weil es die xterm-Globalen und das DOM nur in createTerminal benutzt. Seit Plan
//        Das Schema des Terminals (config.terminal.colorScheme) wirkt nur über data-term-scheme und
//        die Tokens; die Optionen für xterm.js tragen es nicht (Farben kommen allein über theme).
// Stand: 2026-11-25
namespace ClaudeCockpit.App.JsTests;

public sealed class TerminalOptionsTests
{
    private static void Check(string body) => JsModule.Load("terminal.js").Check(body);

    [Fact]
    public void TerminalOptions() => Check("""
        const o = terminalOptions(
          { fontFamily: 'Cascadia Mono, Consolas', fontSize: 15, scrollback: 5000, renderer: 'webgl', unicode11: true, theme: 'system' },
          26200, { background: '#0c0c0c' });
        eq([o.allowProposedApi, o.windowsPty, o.scrollback, o.fontFamily, o.fontSize, o.theme],
           [true, { backend: 'conpty', buildNumber: 26200 }, 5000, 'Cascadia Mono, Consolas', 15, { background: '#0c0c0c' }], 'Optionen');
        """);

    [Fact]
    public void TerminalOptions_ohne_Terminalschema() => Check("""
        const o = terminalOptions({ colorScheme: 'windows', theme: 'light', fontSize: 14 }, 26200, { background: '#0f1a20' });
        eq([Object.keys(o).sort(), o.theme], [['allowProposedApi', 'fontFamily', 'fontSize', 'scrollback', 'theme', 'windowsPty'],
          { background: '#0f1a20' }], 'nur bekannte Optionen; Farben allein aus den Tokens');
        """);

    [Fact]
    public void StepFontSize() => Check("""
        eq([stepFontSize(14, -100), stepFontSize(14, 100), stepFontSize(FONT_SIZE_MAX, -1), stepFontSize(FONT_SIZE_MIN, 1), stepFontSize(14, 0)],
           [15, 13, 72, 6, 14], 'Schritte');
        """);

    [Fact]
    public void WantsWebgl() => Check("""
        eq([wantsWebgl({ renderer: 'webgl' }), wantsWebgl({ renderer: 'dom' }), wantsWebgl({})], [true, false, true], 'Renderer');
        """);

    [Fact]
    public void Strg_Mausrad_ändert_je_Rastung_eine_Stufe() => Check("""
        // Review Task 9, K7: Präzisions-Touchpads und die Zwei-Finger-Geste melden viele kleine wheel-Ereignisse mit
        // ctrlKey; 1 px je Ereignis ließ die Schrift springen. Ein Mausrad meldet je Rastung |deltaY| ≥ 50 (Chromium
        // unter Windows 100) → eine Stufe; kleine Werte werden bis 100 gesammelt. Ergebnis step: +1 größer, -1 kleiner.
        eq(wheelZoomStep(0, -100, 0), { step: 1, rest: 0 }, 'Rastung nach oben: größer');
        eq(wheelZoomStep(0, 100, 0), { step: -1, rest: 0 }, 'Rastung nach unten: kleiner');
        eq(wheelZoomStep(0, -250, 0), { step: 1, rest: 0 }, 'zusammengefasste Rastungen: eine Stufe je Ereignis');
        let s = { step: 0, rest: 0 };
        const steps = [];
        for (let i = 0; i < 10; i++) { s = wheelZoomStep(s.rest, -15, 0); steps.push(s.step); }
        eq(steps, [0, 0, 0, 0, 0, 0, 1, 0, 0, 0], 'Touchpad: erst nach 100 px eine Stufe');
        eq(wheelZoomStep(-60, 20, 0), { step: 0, rest: 20 }, 'Richtungswechsel verwirft das Gesammelte');
        eq(wheelZoomStep(0, -1, 1), { step: 1, rest: 0 }, 'Zeilen-Modus: je Ereignis eine Stufe');
        eq(wheelZoomStep(30, 0, 0), { step: 0, rest: 30 }, 'ohne Bewegung nichts');
        eq(wheelZoomStep(undefined, -40, 0), { step: 0, rest: -40 }, 'ohne Vorrat');
        """);

    [Fact]
    public void Größe_0_und_Minigrößen_passen_nicht_an() => Check("""
        // Review Task 9, K3: #terminal hat 8 px Innenabstand, clientWidth war darum nie 0. Gemessen wird die
        // Inhaltsgröße (getComputedStyle), und die Größe des Fit-Addons muss über seinen Untergrenzen 2 × 1 liegen –
        // sonst bekäme Claude beim Minimieren 2 Spalten (das Fenster selbst ist mindestens 400 × 300 groß).
        const ok = { cols: 120, rows: 30 };
        eq(fitAllowed(800, 500, ok), true, 'normale Größe');
        eq(fitAllowed(0, 500, ok), false, 'Breite 0');
        eq(fitAllowed(800, 0, ok), false, 'Höhe 0');
        eq(fitAllowed(NaN, 500, ok), false, 'Breite unbekannt');
        eq(fitAllowed(800, 500, undefined), false, 'Fit-Addon kennt keine Größe (Zellen noch nicht gemessen)');
        eq(fitAllowed(10, 500, { cols: 2, rows: 30 }), false, 'nur die Untergrenze 2 Spalten');
        eq(fitAllowed(800, 5, { cols: 120, rows: 1 }), false, 'nur die Untergrenze 1 Zeile');
        eq(fitAllowed(40, 40, { cols: 3, rows: 2 }), true, 'klein, aber echt');
        """);

    [Fact]
    public void WebGL_nach_Kontextverlust_erst_wieder_nach_Wechsel_der_Einstellung() => Check("""
        // Review Task 9, K8: Nach Kontextverlust oder gescheitertem Laden bleibt DOM; jede neu geladene config (auch nur
        // fontSize) lud WebGL sonst still wieder. Neu versucht wird erst, wenn renderer von "dom" zurück wechselt.
        eq(rendererAction(true, { active: false, failed: false, wantedBefore: false }), 'load', 'Start mit WebGL');
        eq(rendererAction(true, { active: true, failed: false, wantedBefore: true }), 'keep', 'läuft schon');
        eq(rendererAction(true, { active: false, failed: true, wantedBefore: true }), 'keep', 'nach Verlust: DOM bleibt');
        eq(rendererAction(false, { active: true, failed: false, wantedBefore: true }), 'unload', 'Einstellung dom');
        eq(rendererAction(false, { active: false, failed: true, wantedBefore: true }), 'keep', 'dom nach Verlust');
        eq(rendererAction(true, { active: false, failed: true, wantedBefore: false }), 'load', 'zurück auf webgl: neuer Versuch');
        """);
}
