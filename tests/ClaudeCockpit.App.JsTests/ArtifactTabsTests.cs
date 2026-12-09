// ArtifactTabsTests.cs – Tests für artifact-tabs.js und die Kopfseite der Zentrale (artifact-window.js mit der Option tabs)
// Zweck: prüft mit dem Schein-DOM der Agentenseite (AgentWindowDom.FakeDom) ohne Fenster: Reiter zeichnen (Titel, Zustand mit
//        Symbol, ✕ als eigener Knopf mit aria-label, wandernder Tabindex), nie ein Link im DOM, die Tasten der Leiste (Pfeile
//        bewegen nur den Fokus, Eingabe wählt, Pos1/Ende, Entf und Strg+W schließen, Strg+Tab wählt), die Zustandsfläche je Phase
//        (Laden, Weiter, Neu laden, gesperrt ohne Knopf, lädt, Keine Reiter, bei „angezeigt“ leer und verborgen), das Kontextmenü
//        je Reiter (Neu laden, Im Browser öffnen, Schließen, Andere schließen), F6 aus der Anzeige (focusFront) und die Kopfseite
//        mit Option tabs (Handschlag, artifact-tab statt artifact-view-*, „Im Browser öffnen“ mit dem vorderen Schlüssel);
//        ohne die Option bleibt die Kopfseite unverändert (die bestehenden ArtifactViewTests laufen ohne Änderung).
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class ArtifactTabsTests
{
    private const string Setup = """
        const root = node('div', 'aw-tabs'); root.setAttribute('role', 'tablist');
        const panel = node('div', 'aw-panel'); panel.setAttribute('role', 'tabpanel'); panel.hidden = true;
        document.body.append(root, panel);
        const sent = [];
        const send = (type, fields) => sent.push([type, fields]);
        const winHandlers = {};
        const winStub = { addEventListener: (t, f) => { winHandlers[t] = f; } };
        const tabs = createArtifactTabs({ root, panel, doc: document, win: winStub, send });
        const T = (key, phase = 'not-loaded', f = {}) => ({ key, title: 'Titel ' + key, phase, reason: null, ...f });
        const msg = (front, list) => ({ type: 'artifact-tabs', front, tabs: list });
        const wraps = () => walk(root, n => n.className.split(' ').includes('aw-tab'));
        const mainBtn = key => walk(root, n => n.getAttribute('role') === 'tab' && n.dataset.key === key)[0] ?? null;
        const closeBtn = key => walk(root, n => n.className.split(' ').includes('aw-tab__close') && n.dataset.key === key)[0] ?? null;
        const press = (target, k, x = {}) => target.fire('keydown', { key: k, ctrlKey: false, shiftKey: false, altKey: false,
          metaKey: false, repeat: false, isComposing: false, ...x });
        const panelButtons = () => walk(panel, n => n.tagName === 'BUTTON');
        const panelText = () => panel.textContent;
        const abc = () => msg('a', [T('a', 'shown'), T('b'), T('c')]);

        """;

    private static void Check(string body) =>
        JsModule.Load("artifact-tabs.js", "artifact-view-policy.js").Check(AgentWindowDom.FakeDom + Setup + body);

    // ---------- Zeichnen ----------

    [Fact]
    public void Reiter_zeichnen_Titel_Zustand_und_Schliessen() => Check("""
        tabs.update(msg('b', [T('a', 'shown'), T('b', 'loading'), T('c', 'failed', { reason: 'crashed' }),
          T('d', 'not-loaded', { title: 'Ein sehr langer Titel eines Artefakts, der in der Leiste gekürzt werden muss' })]));
        eq(wraps().length, 4, 'ein Reiter je Eintrag');
        eq(['a', 'b', 'c', 'd'].map(k => mainBtn(k).getAttribute('aria-selected')), ['false', 'true', 'false', 'false'], 'nur der vordere ist gewählt');
        eq(['a', 'b', 'c', 'd'].map(k => mainBtn(k).getAttribute('tabindex')), ['-1', '0', '-1', '-1'], 'wandernder Tabindex: der vordere trägt ihn');
        eq(['a', 'b', 'c', 'd'].map(k => text(mainBtn(k), 'aw-tab__title')),
          ['Titel a', 'Titel b', 'Titel c', 'Ein sehr langer Titel eines Artefakts, der in der Leiste gekürzt werden muss'], 'Titel als Text');
        eq(mainBtn('d').getAttribute('title'), 'Ein sehr langer Titel eines Artefakts, der in der Leiste gekürzt werden muss – nicht geladen', 'ganz im Tooltip, mit dem Zustand (K2)');
        eq(['a', 'b', 'c'].map(k => mainBtn(k).getAttribute('title')), ['Titel a', 'Titel b – lädt', 'Titel c – Fehler'], 'Tooltip: angezeigt nur der Titel, sonst Titel – Zustand');
        eq(['a', 'd'].map(k => walk(mainBtn(k), n => n.className === 'aw-tab__title')[0].dataset.text), ['Titel a', 'Ein sehr langer Titel eines Artefakts, der in der Leiste gekürzt werden muss'], 'data-text für das unsichtbare fette Duplikat (K1)');
        eq(['a', 'b', 'c', 'd'].map(k => text(mainBtn(k), 'aw-tab__sym')), ['', '', '', '\uEA3A'], 'Zustand mit Symbol der Symbolschrift (angezeigt ohne)');
        eq(['a', 'b', 'c', 'd'].map(k => wraps().find(w => w.dataset.key === k).dataset.phase), ['shown', 'loading', 'failed', 'not-loaded'], 'Phase als Datenattribut (Farbe)');
        eq(mainBtn('c').getAttribute('aria-label'), 'Titel c, Fehler', 'Name für Bildschirmleser nennt den Zustand');
        eq(mainBtn('a').getAttribute('aria-label'), 'Titel a', 'angezeigt: nur der Titel');
        eq([closeBtn('a').tagName, closeBtn('a').getAttribute('tabindex'), closeBtn('a').getAttribute('aria-label'), closeBtn('a').getAttribute('aria-hidden')],
           ['BUTTON', '-1', 'Titel a schließen', 'true'], '✕ als eigener Knopf, nur für die Maus (K3)');
        eq(text(closeBtn('a'), 'aw-tab__x'), '', '✕ aus der Symbolschrift');
        eq(panel.hidden, false, 'der vordere lädt: die Fläche zeigt es');
        sent.length = 0;
        closeBtn('c').fire('click', { detail: 1 });
        eq(sent, [['artifact-tab', { action: 'close', key: 'c' }]], '✕ schließt genau diesen Reiter');
        tabs.update(msg('b', [T('b', 'loading'), T('c', 'failed')]));
        eq(wraps().map(w => w.dataset.key), ['b', 'c'], 'verschwundene Reiter entfallen');
        """);

    [Fact]
    public void Kein_Link_im_DOM() => Check("""
        const bad = 'https://claude.ai/artifact/geheim';
        tabs.update(msg('a', [{ ...T('a', 'failed'), url: bad, link: bad, href: bad }, { ...T('b'), url: bad }]));
        const all = [root, panel, ...walk(root, () => true), ...walk(panel, () => true)];
        const leaks = all.filter(n => (n.textContent ?? '').includes('claude.ai/artifact') || (n.textContent ?? '').includes('https://')
          || Object.values(n.attrs ?? {}).some(v => String(v).includes('https://') || String(v).includes('claude.ai/artifact')));
        eq(leaks.length, 0, 'weder Text noch Attribut trägt einen Link');
        eq(walk(root, n => n.getAttribute('href') !== null).length, 0, 'kein href');
        """);

    // ---------- Tasten ----------

    [Fact]
    public void Pfeile_bewegen_nur_den_Fokus() => Check("""
        tabs.update(abc());
        mainBtn('a').focus();
        const right = press(mainBtn('a'), 'ArrowRight');
        eq([document.activeElement === mainBtn('b'), right.prevented, sent], [true, true, []], '→: Fokus auf den nächsten, nichts gesendet');
        eq(['a', 'b', 'c'].map(k => mainBtn(k).getAttribute('tabindex')), ['-1', '0', '-1'], 'der Tabindex wandert mit dem Fokus');
        eq(mainBtn('a').getAttribute('aria-selected'), 'true', 'gewählt bleibt der vordere');
        press(mainBtn('b'), 'ArrowRight');
        press(mainBtn('c'), 'ArrowRight');
        eq([document.activeElement === mainBtn('c'), sent], [true, []], 'am Ende bleibt er (kein Umlauf)');
        press(mainBtn('c'), 'ArrowLeft');
        press(mainBtn('b'), 'ArrowLeft');
        press(mainBtn('a'), 'ArrowLeft');
        eq([document.activeElement === mainBtn('a'), sent], [true, []], '← bis zum Anfang, nichts gesendet');
        const withCtrl = press(mainBtn('a'), 'ArrowRight', { ctrlKey: true });
        eq([withCtrl.prevented, document.activeElement === mainBtn('a')], [false, true], 'mit Strg nicht');
        """);

    [Fact]
    public void Eingabe_waehlt_sendet_select() => Check("""
        tabs.update(abc());
        mainBtn('b').focus();
        const enter = press(mainBtn('b'), 'Enter');
        eq([sent, enter.prevented], [[['artifact-tab', { action: 'select', key: 'b' }]], true], 'Eingabe wählt (und lädt damit)');
        sent.length = 0;
        press(mainBtn('b'), 'Enter', { repeat: true });
        eq(sent, [], 'keine Wiederholung');
        mainBtn('c').fire('click', { detail: 1 });
        eq(sent, [['artifact-tab', { action: 'select', key: 'c' }]], 'Klick (auch die Leertaste) wählt');
        sent.length = 0;
        mainBtn('a').fire('click', { detail: 1 });
        eq(sent, [], 'der vordere, geladene Reiter: nichts zu wählen');
        tabs.update(msg('a', [T('a'), T('b')]));
        mainBtn('a').fire('click', { detail: 1 });
        eq(sent, [['artifact-tab', { action: 'load', key: 'a' }]], 'der vordere, nicht geladene Reiter: laden');
        """);

    [Fact]
    public void Pos1_Ende() => Check("""
        tabs.update(abc());
        mainBtn('b').focus();
        press(mainBtn('b'), 'End');
        eq([document.activeElement === mainBtn('c'), mainBtn('c').getAttribute('tabindex')], [true, '0'], 'Ende: letzter Reiter');
        press(mainBtn('c'), 'Home');
        eq([document.activeElement === mainBtn('a'), sent], [true, []], 'Pos1: erster Reiter, nichts gesendet');
        """);

    [Fact]
    public void Entf_und_StrgW_senden_close() => Check("""
        tabs.update(abc());
        mainBtn('b').focus();
        const del = press(mainBtn('b'), 'Delete');
        eq([sent, del.prevented], [[['artifact-tab', { action: 'close', key: 'b' }]], true], 'Entf schließt den Reiter mit dem Fokus');
        sent.length = 0;
        const w = press(mainBtn('b'), 'w', { ctrlKey: true });
        eq([sent, w.prevented], [[['artifact-tab', { action: 'close', key: 'b' }]], true], 'Strg+W ebenso');
        sent.length = 0;
        press(mainBtn('b'), 'w');
        press(mainBtn('b'), 'Delete', { shiftKey: true });
        eq(sent, [], 'ohne Strg bzw. mit Umschalt nicht');
        tabs.update(msg('a', [T('a', 'shown'), T('c')]));
        eq(document.activeElement === mainBtn('c'), true, 'der Fokus geht nach dem Schließen auf den Nachbarn (nie auf body)');
        press(mainBtn('c'), 'Delete');
        tabs.update(msg('a', [T('a', 'shown')]));
        eq(document.activeElement === mainBtn('a'), true, 'ohne Nachfolger auf den Vorgänger');
        """);

    [Fact]
    public void StrgTab_waehlt_naechsten() => Check("""
        tabs.update(msg('b', [T('a', 'shown'), T('b', 'shown'), T('c')]));
        const next = press(document.body, 'Tab', { ctrlKey: true });
        eq([sent, next.prevented], [[['artifact-tab', { action: 'select', key: 'c' }]], true], 'Strg+Tab: nächster Reiter, auch ohne Fokus in der Leiste');
        sent.length = 0;
        press(document.body, 'Tab', { ctrlKey: true, shiftKey: true });
        eq(sent, [['artifact-tab', { action: 'select', key: 'a' }]], 'Strg+Umschalt+Tab: voriger');
        sent.length = 0;
        tabs.update(msg('c', [T('a', 'shown'), T('b', 'shown'), T('c', 'shown')]));
        press(document.body, 'Tab', { ctrlKey: true });
        eq(sent, [['artifact-tab', { action: 'select', key: 'a' }]], 'nach dem letzten kommt der erste');
        sent.length = 0;
        press(document.body, 'Tab', { ctrlKey: true, shiftKey: true, repeat: true });
        eq(sent, [], 'keine Wiederholung');
        tabs.update(msg('a', [T('a', 'shown')]));
        const alone = press(document.body, 'Tab', { ctrlKey: true });
        eq([sent, alone.prevented], [[], false], 'mit einem Reiter nichts');
        """);

    // ---------- Zustandsfläche ----------

    [Fact]
    public void Flaeche_NotLoaded_zeigt_Laden_und_sendet_load() => Check("""
        tabs.update(msg('b', [T('a', 'shown'), T('b')]));
        eq(panel.hidden, false, 'nicht geladen: die Fläche steht da');
        eq([text(panel, 'aw-card__title'), panelButtons().map(b => b.textContent)], ['Titel b', ['Laden']], 'Name und „Laden“');
        eq([text(panel, 'aw-card__text'), text(panel, 'aw-card__symbol')], ['Noch nicht geladen. Der Reiter lädt erst, wenn du auf „Laden“ drückst.', '\uEA3A'], 'Text (K5) und Marke wie im Reiter');
        eq([panel.getAttribute('tabindex'), mainBtn('b').getAttribute('aria-controls'), mainBtn('a').getAttribute('aria-controls')], [null, 'aw-panel', null],
           'mit Knopf: Fläche ohne eigenen Tabstopp; aria-controls nur am vorderen Reiter');
        eq(panelButtons()[0].className.includes('button--primary'), true, 'Hauptaktion');
        panelButtons()[0].fire('keydown', { key: 'Enter', ctrlKey: false, altKey: false, metaKey: false, repeat: false, isComposing: false });
        eq(sent, [['artifact-tab', { action: 'load', key: 'b' }]], 'Eingabe → load mit dem Schlüssel des vorderen');
        """);

    [Fact]
    public void Flaeche_Consent_Weiter() => Check("""
        tabs.update(msg('a', [T('a', 'consent')]));
        eq(text(panel, 'aw-card__text').startsWith('Du meldest dich direkt bei claude.ai an.'), true, 'der Hinweis wie heute');
        eq(panelButtons().map(b => b.textContent), ['Weiter'], '„Weiter“');
        panelButtons()[0].fire('click', { detail: 1 });
        eq(sent, [['artifact-view-consent', {}]], '„Weiter“ schickt den vorhandenen Typ, nicht artifact-tab');
        """);

    [Fact]
    public void Flaeche_Failed_Neu_laden() => Check("""
        tabs.update(msg('a', [T('a', 'failed', { reason: 'crashed' })]));
        eq([text(panel, 'aw-card__text'), panelButtons().map(b => b.textContent)], ['Die Anzeige ist abgestürzt.', ['Neu laden']], 'Absturz');
        panelButtons()[0].fire('click', { detail: 1 });
        eq(sent, [['artifact-tab', { action: 'reload', key: 'a' }]], '„Neu laden“ → reload');
        tabs.update(msg('a', [T('a', 'failed', { reason: 'load-failed' })]));
        eq([text(panel, 'aw-card__text'), panelButtons().map(b => b.textContent)], ['Die Seite ließ sich nicht laden.', ['Neu laden']], 'sonstiger Fehler');
        """);

    [Fact]
    public void Flaeche_Blocked_ohne_Knopf() => Check("""
        tabs.update(msg('a', [T('a', 'blocked', { reason: 'debug-switch' })]));
        eq(text(panel, 'aw-card__text'), 'Anzeige gesperrt: Debug-Schalter im Browserprozess. Das Artefakt öffnet im Browser.', 'gesperrt mit Grund');
        eq(panelButtons().length, 0, 'ohne Knopf');
        tabs.update(msg('a', [T('a', 'loading')]));
        eq([text(panel, 'aw-card__text'), panelButtons().length], ['claude.ai lädt …', 0], 'lädt: Text ohne Knopf');
        tabs.update(msg('a', [T('a', 'shown')]));
        eq([panel.hidden, panel.childNodes.length], [true, 0], 'angezeigt: die Fläche ist leer und verborgen (das WebView2 liegt darüber)');
        """);

    [Fact]
    public void Keine_Reiter_zeigt_Text() => Check("""
        tabs.update(msg(null, []));
        eq([panel.hidden, text(panel, 'aw-card__title'), text(panel, 'aw-card__text'), panelButtons().length, root.childNodes.length],
           [false, 'Keine Reiter', 'Öffne ein Artefakt im Bereich „Artefakte“.', 0, 0], 'Titel mit Hilfesatz (K5), leere Leiste');
        tabs.update(msg('a', [T('a', 'shown')]));
        eq(panel.hidden, true, 'mit einem angezeigten Reiter wieder verborgen');
        tabs.update(msg(null, []));
        eq(text(panel, 'aw-card__title'), 'Keine Reiter', 'und wieder da');
        """);

    // ---------- Kontextmenü und Fokus ----------

    [Fact]   // die Zentrale behält ihr Menü der Reiter ohne Glas
    public void Kontextmenue_der_Reiter_traegt_kein_Glas() => Check("""
        tabs.update(abc());
        const menuRoot = () => document.body.childNodes.find(n => n.getAttribute && n.getAttribute('role') === 'menu');
        mainBtn('b').fire('contextmenu', { clientX: 40, clientY: 20, button: 2 });
        eq([menuRoot().id, menuRoot().className], ['aw-tab-menu', 'context-menu'], 'nur context-menu, kein wb-glass');
        eq(walk(menuRoot(), n => n.className === 'context-menu__check').length, 4, 'Haken-Platz je Eintrag wie vorher');
        eq(walk(menuRoot(), n => n.className === 'context-menu__check').map(n => n.textContent), ['', '', '', ''], 'ohne Auswahl leer');
        """);

    [Fact]
    public void Kontextmenue_Neu_laden_Im_Browser_Schliessen_Andere() => Check("""
        tabs.update(abc());
        const menuRoot = () => document.body.childNodes.find(n => n.getAttribute && n.getAttribute('role') === 'menu');
        const items = () => walk(menuRoot(), n => n.tagName === 'BUTTON');
        const open = key => mainBtn(key).fire('contextmenu', { clientX: 40, clientY: 20, button: 2 });
        open('b');
        eq([menuRoot().hidden, items().map(b => text(b, 'context-menu__label'))], [false, ['Neu laden', 'Im Browser öffnen', 'Schließen', 'Andere schließen']], 'die vier Einträge');
        const choose = (key, index) => { sent.length = 0; open(key); items()[index].fire('click', { detail: 1 }); return sent.filter(s => !String(s[1].action).startsWith('menu-')); };
        eq(choose('b', 0), [['artifact-tab', { action: 'reload', key: 'b' }]], 'Neu laden');
        eq(choose('b', 1), [['artifact-tab', { action: 'browser', key: 'b' }]], 'Im Browser öffnen');
        eq(text(items()[1], 'context-menu__label'), 'Im Browser öffnen', 'Wörter des Eintrags (genau, ohne Pfeilzeichen)');
        eq(choose('c', 2), [['artifact-tab', { action: 'close', key: 'c' }]], 'Schließen (der Reiter, an dem das Menü aufging)');
        eq(choose('c', 3), [['artifact-tab', { action: 'close-others', key: 'c' }]], 'Andere schließen');
        eq(menuRoot().hidden, true, 'nach der Wahl zu');
        tabs.update(msg('a', [T('a', 'shown')]));
        open('a');
        eq(items()[3].getAttribute('aria-disabled'), 'true', 'mit einem Reiter ist „Andere schließen“ gesperrt');
        tabs.update(abc());
        mainBtn('b').focus();
        press(mainBtn('b'), 'F10', { shiftKey: true });
        eq(menuRoot().hidden, false, 'Umschalt+F10 öffnet es an dem Reiter mit dem Fokus');
        tabs.update(msg('a', [T('a', 'shown'), T('c')]));
        eq(menuRoot().hidden, true, 'verschwindet der Reiter, schließt das Menü');
        """);

    // senkrecht unter dem Reiter, Öffnen und Schließen gehen als menu-open und menu-close an den Host.

    private const string MenuSetup = """
        tabs.update(abc());
        const menuRoot = () => document.body.childNodes.find(n => n.getAttribute && n.getAttribute('role') === 'menu');
        const items = () => walk(menuRoot(), n => n.tagName === 'BUTTON');
        const open = key => mainBtn(key).fire('contextmenu', { clientX: 40, clientY: 20, button: 2 });
        const acts = () => sent.filter(s => s[0] === 'artifact-tab' && s[1].action.startsWith('menu-')).map(s => s[1].action);
        const reset = () => { sent.length = 0; };
        """;

    [Fact]
    public void Menue_liegt_senkrecht_unter_dem_Reiter_ohne_Klasse_aw_menu() => Check(MenuSetup + """
        const wrap = wraps().find(w => w.dataset.key === 'b');
        wrap.rect = { left: 120, top: 4, right: 240, bottom: 36, width: 120, height: 32 };
        document.documentElement.clientWidth = 1000; document.documentElement.clientHeight = 700;
        open('b');
        eq(menuRoot().hidden, false, 'offen');
        eq(menuRoot().className.split(' ').includes('aw-menu'), false, 'keine Klasse aw-menu');
        eq(menuRoot().style.left, '120px', 'links bündig am Reiter');
        eq(menuRoot().style.top, '36px', 'direkt unter dem Reiter (Unterkante der Kopfzeile)');
        """);

    [Fact]
    public void Menue_auf_sendet_menu_open_ohne_key() => Check(MenuSetup + """
        reset(); open('b');
        eq(sent, [['artifact-tab', { action: 'menu-open' }]], 'genau menu-open, ohne key');
        """);

    [Fact]
    public void Menue_zu_durch_Wahl_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('b'); reset(); items()[1].fire('click', { detail: 1 });
        eq(sent.map(s => s[1].action), ['menu-close', 'browser'], 'erst menu-close, dann die Aktion');
        """);

    [Fact]
    public void Menue_zu_durch_Esc_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('b'); reset(); press(items()[0], 'Escape');
        eq(acts(), ['menu-close'], 'Esc');
        """);

    [Fact]
    public void Menue_zu_durch_Tab_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('b'); reset(); press(items()[0], 'Tab');
        eq(acts(), ['menu-close'], 'Tab');
        """);

    [Fact]
    public void Menue_zu_durch_Druck_daneben_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('b'); reset(); document.fire('pointerdown', { target: panel });
        eq(acts(), ['menu-close'], 'Druck außerhalb');
        document.fire('pointerdown', { target: panel });
        eq(acts(), ['menu-close'], 'ein zweiter Druck sendet nichts mehr');
        """);

    [Fact]
    public void Menue_zu_durch_Fokus_daneben_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('b'); reset(); document.fire('focusin', { target: panel });
        eq(acts(), ['menu-close'], 'Fokus außerhalb');
        """);

    [Fact]
    public void Menue_zu_durch_Fensterwechsel_sendet_genau_ein_menu_close() => Check("""
        const handlers = {};
        const win = { addEventListener: (t, f) => { handlers[t] = f; } };
        const r2 = node('div', 'aw-tabs2'); r2.setAttribute('role', 'tablist');
        const p2 = node('div', 'aw-panel2'); p2.setAttribute('role', 'tabpanel');
        document.body.append(r2, p2);
        const out = [];
        const t2 = createArtifactTabs({ root: r2, panel: p2, doc: document, win, send: (type, f) => out.push([type, f]) });
        t2.update({ type: 'artifact-tabs', front: 'a', tabs: [{ key: 'a', title: 'A', phase: 'shown', reason: null }] });
        const b = walk(r2, n => n.getAttribute('role') === 'tab')[0];
        b.fire('contextmenu', { clientX: 4, clientY: 4, button: 2 });
        out.length = 0; handlers.blur();
        eq(out.map(s => s[1].action), ['menu-close'], 'blur (Fensterwechsel)');
        handlers.blur();
        eq(out.length, 1, 'ein zweiter blur sendet nichts');
        out.length = 0; handlers.resize?.();
        eq(out.length, 0, 'ein zu hat nichts mehr zu melden');
        """);

    [Fact]
    public void Menue_zu_wenn_der_Reiter_verschwindet_sendet_genau_ein_menu_close() => Check(MenuSetup + """
        open('c'); reset();
        tabs.update(msg('a', [T('a', 'shown'), T('b')]));
        eq(acts(), ['menu-close'], 'der Reiter des Menüs ist weg');
        tabs.update(msg('a', [T('a', 'shown')]));
        eq(acts(), ['menu-close'], 'und danach kein weiteres');
        """);

    [Fact]
    public void Menue_zu_bei_neuer_Reiterliste_auch_wenn_der_Reiter_bleibt() => Check(MenuSetup + """
        open('b'); reset();
        tabs.update(msg('a', [T('a', 'shown'), T('b', 'loading'), T('c')]));
        eq(acts(), ['menu-close'], 'jede neue Liste schließt (der Host gibt den Reiter ohnehin frei)');
        eq(menuRoot().hidden, true, 'zu');
        """);

    [Fact]
    public void Menue_an_anderem_Reiter_oeffnen_sendet_close_dann_open() => Check(MenuSetup + """
        open('b'); reset(); open('c');
        eq(acts(), ['menu-close', 'menu-open'], 'das alte zu, das neue auf');
        reset(); items()[2].fire('click', { detail: 1 });
        eq(acts(), ['menu-close'], 'danach genau ein menu-close');
        """);

    [Fact]
    public void F6_head_fokussiert_vorderen_Reiter() => Check("""
        eq(tabs.focusFront(), false, 'ohne Reiter nichts');
        tabs.update(msg('c', [T('a', 'shown'), T('b'), T('c', 'shown')]));
        mainBtn('a').focus();
        press(mainBtn('a'), 'ArrowRight');
        eq(tabs.focusFront(), true, 'mit Reitern gelingt es');
        eq([document.activeElement === mainBtn('c'), ['a', 'b', 'c'].map(k => mainBtn(k).getAttribute('tabindex'))], [true, ['-1', '-1', '0']], 'der vordere hat den Fokus und den Tabindex');
        eq(sent, [], 'ohne Nachricht');
        """);


    [Fact]
    public void StrgTab_legt_den_Fokus_auf_den_neuen_Reiter_und_Eingabe_laedt() => Check("""
        tabs.update(msg('a', [T('a', 'shown'), T('b'), T('c')]));
        mainBtn('a').focus();
        press(document.body, 'Tab', { ctrlKey: true });
        eq([document.activeElement === mainBtn('b'), mainBtn('b').getAttribute('tabindex'), sent], [true, '0', [['artifact-tab', { action: 'select', key: 'b' }]]],
           'Strg+Tab: select gesendet, Fokus und Tabindex auf dem neuen Reiter (K4)');
        tabs.update(msg('b', [T('a', 'shown'), T('b'), T('c')]));
        sent.length = 0;
        press(mainBtn('b'), 'Enter');
        eq(sent, [['artifact-tab', { action: 'load', key: 'b' }]], 'der Host hat gewählt: Eingabe lädt den vorderen, nicht geladenen Reiter sofort');
        """);

    [Fact]
    public void Flaeche_ohne_Knopf_nimmt_den_Fokus_selbst() => Check("""
        tabs.update(msg('a', [T('a', 'loading')]));
        eq([panel.getAttribute('tabindex'), mainBtn('a').getAttribute('aria-controls')], ['0', 'aw-panel'], 'lädt: Fläche mit tabindex 0');
        tabs.update(msg('a', [T('a', 'failed')]));
        eq(panel.getAttribute('tabindex'), null, 'mit Knopf („Neu laden“): keiner');
        tabs.update(msg('a', [T('a', 'blocked')]));
        eq(panel.getAttribute('tabindex'), '0', 'gesperrt (ohne Knopf)');
        tabs.update(msg(null, []));
        eq(panel.getAttribute('tabindex'), '0', 'Keine Reiter');
        tabs.update(msg('a', [T('a', 'shown'), T('b')]));
        eq([panel.hidden, panel.getAttribute('tabindex'), mainBtn('a').getAttribute('aria-controls'), mainBtn('b').getAttribute('aria-controls')], [true, null, null, null],
           'angezeigt: Fläche verborgen, kein tabindex, nirgends aria-controls');
        """);

    [Fact]
    public void Symbole_in_Reiter_und_Karte_gleich() => Check("""
        for (const [phase, code] of [['not-loaded', '\uEA3A'], ['consent', ''], ['loading', ''], ['failed', ''], ['blocked', '']]) {
          tabs.update(msg('a', [T('a', phase)]));
          eq([text(mainBtn('a'), 'aw-tab__sym'), text(panel, 'aw-card__symbol')], [code, code], 'Marke in Reiter und Karte: ' + phase);
        }
        """);

    [Fact]
    public void Kontextmenue_hat_Trennlinie_vor_Schliessen() => Check(MenuSetup + """
        open('b');
        const kinds = walk(menuRoot(), n => n.getAttribute('role') === 'separator' || n.tagName === 'BUTTON').map(n => n.tagName === 'BUTTON' ? text(n, 'context-menu__label') : '---');
        eq(kinds, ['Neu laden', 'Im Browser öffnen', '---', 'Schließen', 'Andere schließen'], 'Trennlinie vor „Schließen“ (Bilder-Klein 4)');
        """);

    private const string ScrollSetup = """
        // Schein-Layout: jeder Reiter 150 px breit in der Folge der Leiste, die Leiste 300 px sichtbar bei 8 Reitern (1200 px).
        const create = document.createElement.bind(document);
        document.createElement = tag => {
          const n = create(tag);
          n.rect = () => {
            if (n.className !== 'aw-tab') return null;
            const i = n.parentNode ? n.parentNode.childNodes.indexOf(n) : 0;
            const left = i * 150 - (root.scrollLeft ?? 0);
            return { left, right: left + 150, top: 0, bottom: 32, width: 150, height: 32 };
          };
          return n;
        };
        root.rect = { left: 0, right: 300, top: 0, bottom: 40, width: 300, height: 40 };
        root.clientWidth = 300; root.scrollWidth = 1200;
        const eight = phase => ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'h'].map(k => T(k, phase));
        """;

    [Fact]
    public void Vorderer_Reiter_kommt_beim_ersten_Stand_und_bei_der_Wahl_ins_Bild() => Check(ScrollSetup + """
        tabs.update(msg('g', eight('shown')));
        eq(root.scrollLeft, 900 + 150 - 300, 'erster Stand: der vordere (7. Reiter, 900–1050) liegt am rechten Rand');
        tabs.update(msg('a', eight('shown')));
        eq(root.scrollLeft, 0, 'Wahl: Strg+Tab-Sprung zurück zum ersten Reiter');
        root.scrollLeft = 450;
        tabs.update(msg('a', eight('loading')));
        eq(root.scrollLeft, 450, 'eine Änderung der Phase rollt die Leiste nicht gegen die Maus zurück');
        tabs.update(msg('a', [...eight('shown'), T('i')]));
        eq(root.scrollLeft, 0, 'kommt ein Reiter dazu, kommt der vordere wieder ins Bild');
        """);

    [Fact]
    public void Erster_Stand_ohne_Breite_rollt_nicht_und_holt_das_Bild_beim_resize_nach() => Check(ScrollSetup + """
        root.clientWidth = 0;
        tabs.update(msg('g', eight('shown')));
        eq(root.scrollLeft ?? 0, 0, 'ohne Breite (Fenster noch verborgen) wird nicht ins Leere gerollt');
        root.clientWidth = 300;
        winHandlers.resize();
        eq(root.scrollLeft, 900 + 150 - 300, 'resize mit Breite: der vordere Reiter kommt ins Bild');
        root.scrollLeft = 0; winHandlers.resize();
        eq(root.scrollLeft, 900 + 150 - 300, 'eine Größenänderung, bei der er aus dem Bild fiele, holt ihn zurück');
        """);

    [Fact]   // ohne Breite höchstens zehn Bildaufbauten nachfragen, nie endlos (Ressourcen)
    public void Erster_Stand_ohne_Breite_fragt_hoechstens_zehn_Bildaufbauten_nach() => Check(ScrollSetup + """
        const frames = [];
        winStub.requestAnimationFrame = fn => { frames.push(fn); return frames.length; };
        root.clientWidth = 0;
        tabs.update(msg('g', eight('shown')));
        let ran = 0;
        while (frames.length > 0 && ran < 100) { frames.shift()(); ran += 1; }
        eq(ran, 10, 'solange die Leiste keine Breite hat, höchstens zehn Bildaufbauten');
        root.clientWidth = 300;
        winHandlers.resize();
        eq(root.scrollLeft, 900 + 150 - 300, 'danach holt resize den vorderen Reiter ins Bild');
        eq(frames.length, 0, 'mit Breite kein weiterer Bildaufbau');
        """);

    [Fact]
    public void Erster_Stand_ohne_Breite_holt_das_Bild_bei_visibilitychange_und_focus_nach() => Check(ScrollSetup + """
        root.clientWidth = 0;
        tabs.update(msg('g', eight('shown')));
        root.clientWidth = 300;
        document.fire('visibilitychange', {});
        eq(root.scrollLeft, 900 + 150 - 300, 'visibilitychange holt nach');
        root.clientWidth = 0; root.scrollLeft = 0;
        tabs.update(msg('h', eight('shown')));
        root.clientWidth = 300;
        winHandlers.focus();
        eq(root.scrollLeft, 1200 - 300, 'focus des Fensters holt nach');
        """);

    [Fact]
    public void Bloesser_Phasenwechsel_und_resize_bei_sichtbarem_Reiter_rollen_nicht_zurueck() => Check(ScrollSetup + """
        tabs.update(msg('a', eight('shown')));
        root.scrollLeft = 150; // der vordere Reiter a (0–150) liegt links aus dem Bild: der Owner hat gerollt
        tabs.update(msg('a', eight('loading')));
        eq(root.scrollLeft, 150, 'Phasenwechsel rollt nicht');
        root.scrollLeft = 0;
        tabs.update(msg('b', eight('shown')));
        root.scrollLeft = 150; // b (150–300) liegt vollständig im Bild
        winHandlers.resize();
        eq(root.scrollLeft, 150, 'resize ändert nichts, solange der vordere Reiter im Bild liegt');
        """);

    [Fact]
    public void Fokus_per_Pfeil_rollt_den_Reiter_ins_Bild()=> Check(ScrollSetup + """
        tabs.update(msg('a', eight('shown')));
        mainBtn('a').focus();
        for (const k of ['a', 'b', 'c']) press(mainBtn(k), 'ArrowRight');
        eq([document.activeElement === mainBtn('d'), root.scrollLeft], [true, 300], 'der fokussierte Reiter (450–600) liegt am rechten Rand');
        """);

    [Fact]
    public void Mausrad_rollt_waagerecht_ohne_Rollbalken() => Check(ScrollSetup + """
        tabs.update(msg('a', eight('shown')));
        const wheel = (x = {}) => root.fire('wheel', { deltaX: 0, deltaY: 100, deltaMode: 0, ctrlKey: false, ...x });
        const w = wheel();
        eq([root.scrollLeft, w.prevented], [100, true], 'Rad rollt waagerecht und frisst das Ereignis');
        eq(wheel({ deltaMode: 1, deltaY: 2 }).prevented, true, 'Zeilenmodus');
        eq(root.scrollLeft, 180, '2 Zeilen = 80 px');
        eq(wheel({ deltaX: 90, deltaY: 10 }).prevented, false, 'waagerechte Geste: der Browser rollt selbst');
        eq(wheel({ ctrlKey: true }).prevented, false, 'Strg+Rad (Zoom) nicht');
        root.scrollWidth = 200;
        eq(wheel().prevented, false, 'ohne Überlauf nichts');
        """);

    [Fact]
    public void Verlauf_nur_auf_der_Seite_mit_weiterem_Inhalt() => Check(ScrollSetup + """
        const fades = () => [root.dataset.fadeStart, root.dataset.fadeEnd];
        tabs.update(msg('a', eight('shown')));
        eq(fades(), ['false', 'true'], 'am Anfang: nur rechts');
        root.scrollLeft = 450; root.fire('scroll', {});
        eq(fades(), ['true', 'true'], 'in der Mitte: beidseitig');
        root.scrollLeft = 900; root.fire('scroll', {});
        eq(fades(), ['true', 'false'], 'am Ende: nur links');
        root.scrollWidth = 300; root.scrollLeft = 0; root.fire('scroll', {});
        eq(fades(), ['false', 'false'], 'ohne Überlauf: keiner');
        """);

    // ---------- Kopfseite der Zentrale (artifact-window.js mit tabs) ----------

    private const string WindowSetup = """
        const ids = { 'aw-title': 'span', 'aw-symbol': 'span', 'aw-state': 'span', 'aw-consent': 'button', 'aw-reload': 'button',
          'aw-browser': 'button', 'aw-dock': 'button' };
        const head = node('header', 'aw-head', 'aw-head');
        const strip = node('div', 'aw-tabs', 'aw-tabs'); strip.setAttribute('role', 'tablist'); strip.hidden = true;
        head.append(strip);
        for (const [id, tag] of Object.entries(ids)) head.append(node(tag, id));
        const stateBox = node('span', 'aw-state-box', 'aw-head__state');
        head.append(stateBox);
        head.append(node('div', 'banners', 'banner-stack aw-head__banners'));
        const area = node('div', 'aw-panel', 'aw-panel'); area.setAttribute('role', 'tabpanel'); area.hidden = true;
        document.body.append(head, area);
        const byId = id => document.getElementById(id);
        const sent = [];
        const handlers = {};
        const bridge = { send: (type, fields) => sent.push([type, fields]), on: (type, fn) => { handlers[type] = fn; }, log() {} };
        const make = (extra = {}) => createArtifactWindow({ bridge, byId, doc: document, startBridge: () => sent.push(['start-bridge']), setTheme: () => {}, ...extra });
        const T = (key, phase = 'shown') => ({ key, title: 'Titel ' + key, phase, reason: null });
        const mainBtn = key => walk(strip, n => n.getAttribute('role') === 'tab' && n.dataset.key === key)[0] ?? null;

        """;

    private static void CheckWindow(string body) =>
        JsModule.Load("artifact-window.js", "artifact-view-policy.js", "icons.js").Check(AgentWindowDom.FakeDom + WindowSetup + body);

    [Fact]
    public void Fenster_der_Anzeige_Zentrale_setzt_central() => CheckWindow("""
        // Teil 1 der UX-Überarbeitung, Task 3 (P-1): die Seiten tragen statisch data-surface="cockpit"; mit #central (Fenster der
        // Zentrale) setzt markSurface „central“ vor dem ersten Zeichnen, sonst bleibt es unberührt.
        const root = document.documentElement;
        root.setAttribute('data-surface', 'cockpit');
        markSurface(document, '');
        eq(root.getAttribute('data-surface'), 'cockpit', 'ohne Fragment bleibt cockpit');
        markSurface(document, '#andere');
        eq(root.getAttribute('data-surface'), 'cockpit', 'anderes Fragment bleibt cockpit');
        markSurface(document, '#central');
        eq(root.getAttribute('data-surface'), 'central', 'mit #central: central');
        """);

    [Fact]
    public void Kopfseite_mit_tabs_Handschlag_Browser_und_Fokus() => CheckWindow("""
        const page = make({ canDock: false, tabs: true });
        page.start();
        eq(sent, [['start-bridge'], ['artifact-window-ready', {}]], 'Handschlag unverändert');
        eq([typeof handlers['artifact-tabs'], typeof handlers['artifact-view']], ['function', 'undefined'], 'artifact-tabs statt artifact-view');
        eq([head.dataset.tabs, strip.hidden], ['true', false], 'die Kopfzeile zeigt die Leiste');
        eq(byId('aw-browser').hidden, true, 'ohne Reiter kein „Im Browser öffnen“');
        handlers['artifact-tabs']({ type: 'artifact-tabs', front: 'b', tabs: [T('a'), T('b')] });
        eq([byId('aw-browser').hidden, byId('aw-browser').childNodes[1].textContent, byId('aw-dock').hidden], [false, 'Im Browser öffnen', true], 'mit Reitern; kein Andocken');
        eq(byId('aw-browser').childNodes.map(n => [n.className, n.textContent]), [['wb-icon', ICONS[VIEW_ICONS.browser]], ['button__label', 'Im Browser öffnen']], 'Knopf: Symbol und Wort getrennt, kein Pfeilzeichen im Text (P-14)');
        sent.length = 0;
        byId('aw-browser').fire('click', { detail: 1 });
        eq(sent, [['artifact-tab', { action: 'browser', key: 'b' }]], '„Im Browser öffnen“ meint den vorderen Reiter');
        sent.length = 0;
        handlers['artifact-view-focus']({ target: 'head' });
        eq([document.activeElement === mainBtn('b'), sent], [true, []], 'F6 aus der Anzeige: der vordere Reiter bekommt den Fokus');
        mainBtn('a').focus();
        handlers['artifact-view-focus']({ target: 'back' });
        eq(document.activeElement === mainBtn('b'), true, 'Umschalt+F6 ebenso (kein Andocken)');
        handlers.banner({ type: 'banner', level: 'info', text: 'Ein Hinweis.' });
        one(byId('banners').childNodes[0], 'banner__close').fire('click', { detail: 1 });
        eq(document.activeElement === mainBtn('b'), true, '✕ am Hinweis: der vordere Reiter');
        handlers['artifact-tabs']({ type: 'artifact-tabs', front: null, tabs: [] });
        eq([byId('aw-browser').hidden, area.hidden, area.textContent.startsWith('Keine Reiter')], [true, false, true], 'ohne Reiter wieder leer');
        """);

    // „claude.ai“ als Marke im Kopf des Cockpit-Fensters; im Fenster der Zentrale verbirgt data-tabs sie
    // (Regel in files.css, PageMarkupTests), die Leiste bleibt unverändert; die Zustandsmarke ist dort nie running.
    [Fact]
    public void Kopfseite_mit_tabs_setzt_data_tabs_und_keinen_Laufzustand() => CheckWindow("""
        const page = make({ canDock: false, tabs: true });
        page.start();
        eq([head.dataset.tabs, strip.hidden, stateBox.dataset.state], ['true', false, undefined], 'data-tabs verbirgt Marke, Titel und Zustand; Leiste sichtbar');
        handlers['artifact-tabs']({ type: 'artifact-tabs', front: 'a', tabs: [T('a', 'loading')] });
        eq([stateBox.dataset.state, byId('aw-symbol').childNodes.length, byId('aw-state').textContent], [undefined, 0, ''], 'ein ladender Reiter setzt keinen Laufzustand an den Kopf (seine Marke steht still)');
        """);

    [Fact]
    public void ohne_central_unveraendert() => CheckWindow("""
        const page = make();
        page.start();
        eq([typeof handlers['artifact-view'], typeof handlers['artifact-tabs']], ['function', 'undefined'], 'ohne tabs: artifact-view wie bisher');
        eq([head.dataset.tabs === undefined, strip.hidden, area.hidden, byId('aw-dock').hidden], [true, true, true, false], 'Leiste und Fläche bleiben verborgen');
        sent.length = 0;
        byId('aw-browser').fire('click', { detail: 1 });
        eq(sent, [['artifact-view-browser', {}]], 'die Knöpfe senden die alten Nachrichten');
        const noDock = make({ canDock: false });
        eq(typeof handlers['artifact-view'], 'function', 'auch ohne Andocken (Fenster des Cockpits) bleibt artifact-view');
        """);

    /// <summary>Leiste und Fläche der Reiter in Englisch.</summary>
    [Fact]
    public void Reiter_englisch() => JsModule.LoadWithQuery("?lang=en", "artifact-tabs.js", "artifact-view-policy.js").Check(AgentWindowDom.FakeDom + Setup + """
        eq(root.getAttribute('aria-label'), 'Tabs of the claude.ai view', 'Name der Leiste');
        tabs.update(msg('b', [T('a', 'shown'), T('b', 'loading'), T('c', 'failed', { reason: 'crashed' }), T('d')]));
        eq(['a', 'b', 'c', 'd'].map(k => mainBtn(k).getAttribute('title')),
           ['Titel a', 'Titel b – loading', 'Titel c – error', 'Titel d – not loaded'], 'Tooltip mit dem Zustand');
        eq(mainBtn('c').getAttribute('aria-label'), 'Titel c, error', 'Name für Bildschirmleser');
        eq([closeBtn('a').getAttribute('aria-label'), closeBtn('a').getAttribute('title')], ['Close Titel a', 'Close'], '✕');
        tabs.update(msg('d', [T('a', 'shown'), T('d')]));
        const shown = () => panelText().replace(/[\uE000-\uF8FF]/g, '');
        eq(shown(), 'Titel dNot loaded yet. The tab loads only when you press "Load".Load', 'nicht geladen: Hinweis und „Load“');
        tabs.update(msg('a', [T('a', 'blocked', { reason: 'folder' })]));
        eq(shown(), 'Titel aView blocked: foreign data folder. The artifact opens in the browser.', 'gesperrt');
        tabs.update(msg(null, []));
        eq(shown(), 'No tabsOpen an artifact in the "Artifacts" area.', 'Keine Reiter');
        tabs.update(abc());
        """);
}
