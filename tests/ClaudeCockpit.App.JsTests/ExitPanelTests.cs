// ExitPanelTests.cs – Tests für exit-panel.js (exitView, createExitPanel)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt exit-panel.js) wörtlich in das Gate.
//        Seit Fix 7, Runde 2: „Neu starten“ mit der Eingabetaste gibt onRestart das keydown (kein Klick des
//        Browsers) – main.js legt den Fokus damit erst nach dem Loslassen ins Terminal; ein Klick gibt den Klick.
//        Satz nach /bg – nur bei sichtbarer Anzeige und gültiger Kennung,
//        „Neu starten“ blendet ihn aus und vergisst die Kennung.
//        exitView(code, hint) – Hinweis no-conversation zeigt „Kein Gespräch zum Fortsetzen.“
//        dritter Knopf „◈ Zentrale“ (central, onCentral über onPress, genau einmal,
//        die Anzeige bleibt stehen).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ExitPanelTests
{
    [Fact]
    public void ExitView() => JsModule.Load("exit-panel.js", "icons.js").Check("""
        eq(exitView(0), { icon: EXIT_ICONS.ended, text: 'Claude beendet (Code 0)', level: 'neutral' }, '0');
        eq(exitView(1), { icon: EXIT_ICONS.error, text: 'Claude beendet (Code 1)', level: 'error' }, '1');
        eq(exitView(-1), { icon: EXIT_ICONS.error, text: 'Claude beendet (Code -1)', level: 'error' }, '-1');
        eq(exitView(undefined), { icon: EXIT_ICONS.error, text: 'Claude beendet', level: 'error' }, 'ohne Code');
        eq(exitView(1, 'no-conversation'), { icon: EXIT_ICONS.error, text: 'Kein Gespräch zum Fortsetzen.', level: 'error' }, 'Hinweis: kein Gespräch');
        eq(exitView(1, 'unbekannt'), { icon: EXIT_ICONS.error, text: 'Claude beendet (Code 1)', level: 'error' }, 'unbekannter Hinweis = Code');
        eq(exitView(1, null), { icon: EXIT_ICONS.error, text: 'Claude beendet (Code 1)', level: 'error' }, 'ohne Hinweis');
        eq(EXIT_ICONS, { ended: 'ended', error: 'error' }, 'Namen der Symbole in ICONS');
        """);

    [Fact]
    public void Neu_starten_mit_der_Eingabetaste_meldet_das_keydown() => JsModule.Load("exit-panel.js", "icons.js").Check("""
        const node = (extra = {}) => {
          const listeners = {};
          return Object.assign({
            hidden: false, dataset: {}, textContent: '',
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          }, extra);
        };
        const els = { panel: node({ hidden: true }), symbol: node(), text: node(), restart: node(), close: node() };
        const got = [];
        const panel = createExitPanel(els, { onRestart: t => got.push(t ? t.type : 'ohne'), onClose: () => got.push('close') });
        panel.show(1);
        const enter = els.restart.fire('keydown', { key: 'Enter' });
        eq([got, enter.prevented, els.panel.hidden], [['keydown'], true, true], 'Eingabe: onRestart mit dem keydown, ohne Klick des Browsers, Anzeige weg');
        panel.show(1);
        els.restart.fire('click', { detail: 1 });
        eq([got, els.panel.hidden], [['keydown', 'click'], true], 'Klick: onRestart mit dem Klick');
        els.close.fire('click', { detail: 1 });
        eq(got.at(-1), 'close', '„Schließen“ unverändert');
        """);

    [Fact]
    public void Zentrale_meldet_genau_einmal_und_die_Anzeige_bleibt() => JsModule.Load("exit-panel.js", "icons.js").Check("""
        // Plan 7a-1, Task 13b (ZE43, P-13): „Neu starten“, „Schließen“ und „Zentrale“; der Satz des ContinueHint bleibt.
        // „Zentrale“ meldet über onPress genau einmal (gehaltenes Enter wiederholt nicht) und lässt die Anzeige stehen.
        const node = (extra = {}) => {
          const listeners = {};
          return Object.assign({
            hidden: false, dataset: {}, textContent: '',
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          }, extra);
        };
        const els = { panel: node({ hidden: true }), symbol: node(), text: node(), restart: node(), close: node(), central: node() };
        const got = [];
        const panel = createExitPanel(els, {
          onRestart: () => got.push('restart'), onClose: () => got.push('close'), onCentral: () => got.push('central'),
        });
        panel.show(1, 'no-conversation');
        eq([els.text.textContent, els.symbol.textContent, els.panel.dataset.level, panel.visible],
           ['Kein Gespräch zum Fortsetzen.', ICONS.error, 'error', true], 'Satz des Hinweises bleibt');
        els.central.fire('click', { detail: 1 });
        eq([got, panel.visible, els.text.textContent], [['central'], true, 'Kein Gespräch zum Fortsetzen.'], 'Klick: einmal, Anzeige bleibt stehen');
        const enter = els.central.fire('keydown', { key: 'Enter', repeat: false });
        els.central.fire('keydown', { key: 'Enter', repeat: true });
        els.central.fire('keydown', { key: 'Enter', repeat: true });
        eq([got, enter.prevented, panel.visible], [['central', 'central'], true, true], 'gehaltenes Enter: genau einmal, ohne Klick des Browsers');
        els.close.fire('click', { detail: 1 });
        eq(got.at(-1), 'close', '„Schließen“ unverändert');
        const bare = createExitPanel({ panel: node({ hidden: true }), symbol: node(), text: node(), restart: node(), close: node() },
          { onRestart: () => {}, onClose: () => {} });
        bare.show(0);
        eq(bare.visible, true, 'ohne Knopf „Zentrale“ kein Fehler');
        const quiet = { panel: node({ hidden: true }), symbol: node(), text: node(), restart: node(), close: node(), central: node() };
        const silent = createExitPanel(quiet, { onRestart: () => {}, onClose: () => {} });
        silent.show(0);
        quiet.central.fire('click', { detail: 1 });
        eq(silent.visible, true, 'ohne onCentral kein Fehler');
        """);

    // Das Zustandsfeld zeichnet icon('ended') bzw. icon('error') aus ICONS, die Knöpfe tragen
    // ihre Symbole (play, close, central) in .exit-panel__icon; „Zentrale“ steht als Wort ohne Zeichen.
    [Fact]
    public void Zustandsfeld_und_Knoepfe_zeichnen_Symbole_aus_ICONS() => JsModule.Load("exit-panel.js", "icons.js").Check("""
        globalThis.document = { createElement: tag => ({ tagName: tag, className: '', textContent: '', attrs: {},
          setAttribute(k, v) { this.attrs[k] = String(v); } }) };
        const place = () => ({ children: [], textContent: '', replaceChildren(...nodes) { this.children = nodes; } });
        const glyph = node => (node.children.length === 1 ? [node.children[0].className, node.children[0].textContent] : null);
        const node = (extra = {}) => Object.assign({ hidden: false, dataset: {}, textContent: '', addEventListener() {} }, extra);
        const button = slot => node({ querySelector: sel => (sel === '.exit-panel__icon' ? slot : null) });
        const slots = { restart: place(), close: place(), central: place() };
        const els = { panel: node({ hidden: true }), symbol: place(), text: node(),
          restart: button(slots.restart), close: button(slots.close), central: button(slots.central) };
        const panel = createExitPanel(els, { onRestart: () => {}, onClose: () => {} });
        eq([glyph(slots.restart), glyph(slots.close), glyph(slots.central)],
           [['wb-icon', ICONS.play], ['wb-icon', ICONS.close], ['wb-icon', ICONS.central]], 'Symbole der Knöpfe');
        panel.show(0);
        eq([glyph(els.symbol), els.panel.dataset.level], [['wb-icon', ICONS.ended], 'neutral'], 'beendet: ended');
        panel.show(2);
        eq([glyph(els.symbol), els.panel.dataset.level], [['wb-icon', ICONS.error], 'error'], 'Fehler: error');
        panel.show(1, 'no-conversation');
        eq([glyph(els.symbol), els.text.textContent], [['wb-icon', ICONS.error], 'Kein Gespräch zum Fortsetzen.'], 'ohne Gespräch: Fehler mit Satz');
        """);

    [Fact]
    public void Satz_nach_bg() => JsModule.Load("exit-panel.js", "icons.js").Check("""
        // Teil 3c-2, Task 4 (Entwurf 3c, H10): Nach /bg nennt der Endbereich die Hintergrund-Sitzung (agents.snapshot.background.movedTo).
        const node = (extra = {}) => {
          const listeners = {};
          return Object.assign({
            hidden: false, dataset: {}, textContent: '',
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          }, extra);
        };
        const SATZ = 'Die Sitzung läuft als Hintergrund-Sitzung e111df78 weiter. Erreichbar über „Neu starten“ und ← bei leerer Eingabe (Claudes Agentenansicht).';
        const els = { panel: node({ hidden: true }), symbol: node(), text: node(), note: node({ hidden: true }), restart: node(), close: node() };
        const restarts = [];
        const panel = createExitPanel(els, { onRestart: t => restarts.push(t.type), onClose: () => {} });
        panel.setMovedTo('e111df78');
        eq([els.note.hidden, els.panel.hidden], [true, true], 'gemerkt, solange Claude läuft: nichts zu sehen');
        panel.show(0);
        eq([els.panel.hidden, els.note.hidden, els.note.textContent, els.text.textContent], [false, false, SATZ, 'Claude beendet (Code 0)'],
          'Ende: Satz wörtlich unter der Zeile „Claude beendet“');
        panel.show(1, 'no-conversation');
        eq([els.text.textContent, els.panel.dataset.level], ['Kein Gespräch zum Fortsetzen.', 'error'], 'show(code, hint) zeigt den Satz des Hinweises');
        els.restart.fire('click', { detail: 1 });
        eq([restarts, els.panel.hidden, els.note.hidden], [['click'], true, true], '„Neu starten“ blendet ihn aus');
        panel.show(0);
        eq(els.note.hidden, true, 'nach „Neu starten“ vergessen: das nächste Ende ohne Satz');
        panel.setMovedTo('e111df78');
        eq([els.note.hidden, els.note.textContent], [false, SATZ], 'kommt die Kennung erst nach dem Ende, erscheint der Satz sofort');
        panel.setMovedTo(null);
        eq(els.note.hidden, true, 'setMovedTo(null) → verborgen');
        panel.setMovedTo('-rf');
        eq(els.note.hidden, true, 'ungültige Kennung → verborgen');
        panel.hide();
        panel.setMovedTo('e111df78');
        eq([els.panel.hidden, els.note.hidden], [true, true], 'Anzeige zu: der Satz bleibt verborgen');
        const bare = createExitPanel({ panel: node({ hidden: true }), symbol: node(), text: node(), restart: node(), close: node() },
          { onRestart: () => {}, onClose: () => {} });
        bare.setMovedTo('e111df78');
        bare.show(0);
        eq(bare.visible, true, 'ohne Element für den Satz kein Fehler');
        """);

    // Ende-Anzeige englisch („Restart“ steht im Markup, Satz nach /bg aus dem Textmodul agents).
    [Fact]
    public void Ende_englisch() => JsModule.LoadWithQuery("?lang=en", "exit-panel.js", "icons.js", "texts/cockpit.js").Check("""
        eq(exitView(0), { icon: EXIT_ICONS.ended, text: 'Claude ended (code 0)', level: 'neutral' }, '0');
        eq(exitView(1), { icon: EXIT_ICONS.error, text: 'Claude ended (code 1)', level: 'error' }, '1');
        eq(exitView(undefined).text, 'Claude ended', 'ohne Code');
        eq(exitView(1, 'no-conversation').text, 'No conversation to resume.', 'kein Gespräch');
        eq([cockpitTexts.exit.restart, cockpitTexts.exit.close, cockpitTexts.exit.central], ['Restart', 'Close', 'Hub'], 'Knöpfe der Anzeige');
        """);

}
