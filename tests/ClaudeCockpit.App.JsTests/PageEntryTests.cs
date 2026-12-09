// PageEntryTests.cs – Tests für page-entry.js (createPageEntry) mit Schein-Fenster, Schein-Dokument und Schein-WebView
// Zweck: belegt das gemeinsame Einstiegsmodul der Seiten: Farbschema nach
//        Einstellung und System (data-theme nur bei Änderung, Rückruf je Änderung genau einmal, kein Thema beim
//        Anlegen, ohne matchMedia dunkel, ein Systemwechsel liest matches neu), Empfänger „message“ genau einmal,
//        ohne chrome.webview genau eine Warnung über win.console und ein Senden, das nicht wirft, Fehler der Seite als
//        „log“ an den Host. Jint hat kein DOM, kein window und kein console; alles kommt als Schein-Objekt. Seit Plan
//        Schema des Terminals (setTermScheme: data-term-scheme nur bei Änderung, danach
//        onThemeApplied; Unbekanntes und fehlend → werkbank; beim Anlegen keins).
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class PageEntryTests
{
    private const string Setup = """
        /** Schein-Ziel für Ereignisse: hält die Empfänger je Typ, fire ruft sie auf. */
        function target(extra) {
          const listeners = {};
          return Object.assign({
            listeners,
            addEventListener(type, h) { (listeners[type] ??= []).push(h); },
            fire(type, ev) { (listeners[type] ?? []).forEach(h => h(ev)); },
            count(type) { return (listeners[type] ?? []).length; },
          }, extra);
        }
        /** Schein-matchMedia: eine Abfrage, deren matches der Test umstellt. */
        function media(dark) {
          const query = target({ matches: dark, media: '' });
          return { query, matchMedia(q) { query.media = q; return query; } };
        }
        /**
         * Seite mit den Optionen: webview (true/false), dark (true/false/undefined = ohne matchMedia).
         * Liefert entry, die Schein-Ziele, die gesendeten Nachrichten, die Warnungen und die Rückrufe von onThemeApplied.
         */
        function page({ webview = true, dark } = {}) {
          const posted = [];
          const warnings = [];
          const applied = [];
          const view = webview ? target({ postMessage(json) { posted.push(JSON.parse(json)); } }) : null;
          const m = dark === undefined ? null : media(dark);
          const win = target({ console: { warn(text) { warnings.push(text); } } });
          if (view) win.chrome = { webview: view };
          if (m) win.matchMedia = m.matchMedia;
          const elements = { terminal: { id: 'terminal' } };
          const doc = target({ documentElement: { dataset: {} }, getElementById(id) { return elements[id] ?? null; } });
          const entry = createPageEntry({ win, doc, onThemeApplied: resolved => applied.push(resolved) });
          return { entry, win, doc, view, query: m ? m.query : null, posted, warnings, applied };
        }
        """;

    private static void Check(string body) =>
        JsModule.Load("page-entry.js", "bridge.js", "page-errors.js", "theme.js").Check(Setup + "\n" + body);

    [Fact]
    public void Thema_folgt_Einstellung_und_System() => Check("""
        const p = page({ dark: true });
        eq(p.doc.documentElement.dataset.theme, undefined, 'beim Anlegen kein Thema (wie bisher in main.js)');
        eq(p.applied, [], 'beim Anlegen kein Rückruf');
        eq(p.query.media, '(prefers-color-scheme: dark)', 'Abfrage des Systems');
        eq(p.entry.theme(), 'system', 'Einstellung zu Beginn');
        p.entry.setTheme('system');
        eq(p.doc.documentElement.dataset.theme, 'dark', 'system bei dunklem System');
        eq(p.entry.theme(), 'system', 'Einstellung gemerkt');
        p.query.matches = false;
        p.query.fire('change', {});
        eq(p.doc.documentElement.dataset.theme, 'light', 'Systemwechsel liest matches neu');
        p.entry.setTheme('dark');
        eq(p.doc.documentElement.dataset.theme, 'dark', 'dark wörtlich');
        eq(p.entry.theme(), 'dark', 'neue Einstellung');
        p.query.matches = true;
        p.query.fire('change', { matches: true });
        p.query.matches = false;
        p.query.fire('change', { matches: false });
        eq(p.doc.documentElement.dataset.theme, 'dark', 'dark bleibt beim Systemwechsel');
        p.entry.setTheme('light');
        p.entry.setTheme(undefined);
        eq(p.doc.documentElement.dataset.theme, 'light', 'ohne Einstellung wie system (System hell)');
        eq(p.entry.theme(), undefined, 'die Einstellung bleibt, wie sie kam (Menü)');
        eq(p.applied, ['dark', 'light', 'dark', 'light'], 'onThemeApplied je Änderung genau einmal, mit dem Ergebnis');
        """);

    [Fact]
    public void data_window_folgt_hasFocus_blur_und_focus() => Check("""
        // Teil 1 der UX-Überarbeitung, Task 3 (P-4): data-window am Wurzelelement jeder Seite, die über createPageEntry startet.
        // Fix-Welle, Befund 2: blur zählt erst nach einem Takt und nur bei hasFocus() falsch; Fokus in einem
        // Kind-iframe (Markdown-Vorschau) lässt das Fenster aktiv, ein späteres blur des iframes macht es inaktiv.
        const ticks = [];
        globalThis.setTimeout = fn => { ticks.push(fn); return ticks.length; };
        const tick = () => { while (ticks.length) ticks.shift()(); };
        const withFocus = hasFocus => {
          const win = target({});
          const doc = target({ documentElement: { dataset: {} }, getElementById() { return null; }, activeElement: null });
          if (hasFocus !== undefined) doc.hasFocus = () => doc.focused;
          doc.focused = hasFocus;
          createPageEntry({ win, doc });
          return { win, doc, root: doc.documentElement };
        };
        const a = withFocus(true);
        eq(a.root.dataset.window, 'active', 'hasFocus wahr → active');
        a.doc.focused = false;
        a.win.fire('blur', {});
        eq(a.root.dataset.window, 'active', 'blur: erst nach einem Takt entschieden');
        tick();
        eq(a.root.dataset.window, 'inactive', 'blur mit hasFocus falsch → inactive (c)');
        a.doc.focused = true;
        a.win.fire('focus', {});
        eq(a.root.dataset.window, 'active', 'focus → active (d)');
        eq(withFocus(false).root.dataset.window, 'inactive', 'hasFocus falsch → inactive');
        const c = withFocus(undefined);
        eq(c.root.dataset.window, 'inactive', 'ohne hasFocus (Schein-DOM) → inactive');
        c.win.fire('focus', {});
        eq(c.root.dataset.window, 'active', 'focus danach → active');

        const b = withFocus(true);
        const frameWin = target({});
        b.doc.activeElement = { tagName: 'IFRAME', contentWindow: frameWin, contentDocument: {} };
        b.win.fire('blur', {});
        tick();
        eq([b.root.dataset.window, frameWin.count('blur')], ['active', 1], 'blur in den iframe, hasFocus wahr → bleibt active (a), Hörer am iframe');
        b.win.fire('blur', {});
        tick();
        eq(frameWin.count('blur'), 1, 'derselbe iframe: kein zweiter Hörer');
        b.doc.focused = false;
        frameWin.fire('blur', {});
        tick();
        eq(b.root.dataset.window, 'inactive', 'Fenster verliert den Fokus im iframe → inactive (b)');
        b.doc.focused = true;
        b.win.fire('focus', {});
        eq(b.root.dataset.window, 'active', 'focus → active');
        const d = withFocus(true);
        d.doc.activeElement = { tagName: 'IFRAME', get contentWindow() { throw new Error('fremder Ursprung'); } };
        d.win.fire('blur', {});
        tick();
        eq(d.root.dataset.window, 'active', 'fremder iframe: kein Hörer, kein Fehler');
        """);

    [Fact]   // Navigation im iframe (srcdoc der Vorschau)
    public void data_window_Navigation_im_iframe_hängt_die_Hörer_neu_an() => Check("""
        // contentWindow ist wie die WindowProxy im Browser immer dasselbe Objekt, die Hörer landen aber am Fenster dahinter, das jede
        // Navigation ersetzt; contentDocument wechselt mit. Nach load am iframe hängen die Hörer am neuen Fenster.
        const ticks = [];
        globalThis.setTimeout = fn => { ticks.push(fn); return ticks.length; };
        const tick = () => { while (ticks.length) ticks.shift()(); };
        const fakeWin = () => ({
          ls: [],
          addEventListener(t, fn, o) { this.ls.push({ t, fn, once: !!(o && o.once) }); },
          fire(t) { const l = this.ls.filter(x => x.t === t); this.ls = this.ls.filter(x => !(x.t === t && x.once)); l.forEach(x => x.fn({})); },
          count(t) { return this.ls.filter(x => x.t === t).length; },
        });
        let winNow = fakeWin();
        let docNow = { n: 1 };
        const proxy = { addEventListener(t, fn, o) { winNow.addEventListener(t, fn, o); } };
        const frame = target({ tagName: 'IFRAME', contentWindow: proxy });
        Object.defineProperty(frame, 'contentDocument', { get: () => docNow }); // Object.assign in target kopierte nur den Wert
        const navigate = () => { winNow = fakeWin(); docNow = { n: docNow.n + 1 }; frame.fire('load', {}); return winNow; };
        const win = target({});
        const doc = target({ documentElement: { dataset: {} }, getElementById() { return null; }, activeElement: null });
        let focused = true;
        doc.hasFocus = () => focused;
        createPageEntry({ win, doc });
        const root = doc.documentElement;
        const winA = winNow;
        doc.activeElement = frame;
        win.fire('blur', {});
        tick();
        eq([root.dataset.window, winA.count('blur'), frame.count('load')], ['active', 1, 1], 'Fokus im iframe: active, blur-Hörer, ein load-Hörer');
        // Abfolge 1: Navigation (Fenster B), dann verliert das ganze Fenster den Fokus – nur B bekommt blur.
        const winB = navigate();
        eq(winB.count('blur'), 1, 'nach der Navigation: blur-Hörer am neuen Fenster');
        win.fire('blur', {});
        tick();
        eq(winB.count('blur'), 1, 'neues Dokument: kein zweiter Hörer');
        focused = false;
        winB.fire('blur');
        tick();
        eq([root.dataset.window, winB.count('focus')], ['inactive', 1], 'blur nur am neuen Fenster → inactive, focus-Hörer für die Rückkehr');
        // Abfolge 2: inaktiv, Navigation (Fenster C), Rückkehr mit Fokus im iframe – nur C bekommt focus.
        const winC = navigate();
        eq([winC.count('focus'), root.dataset.window], [1, 'inactive'], 'inaktiv, Navigation: focus-Hörer am neuen Fenster');
        focused = true;
        winC.fire('focus');
        tick();
        eq([root.dataset.window, winC.count('blur'), frame.count('load')], ['active', 1, 1],
          'focus nur am neuen Fenster → active, blur-Hörer neu, weiter genau ein load-Hörer');
        doc.activeElement = null;
        const winD = navigate();
        eq([winD.count('blur'), winD.count('focus')], [0, 0], 'Fokus nicht im iframe: nichts angehängt');
        """);

    [Fact]
    public void Ohne_Änderung_kein_Rückruf() => Check("""
        const p = page({ dark: false });
        p.entry.applyTheme();
        p.entry.applyTheme();
        eq(p.doc.documentElement.dataset.theme, 'light', 'system bei hellem System');
        eq(p.applied, ['light'], 'zweimal applyTheme → ein Rückruf');
        p.entry.setTheme('light');
        p.query.fire('change', {});
        eq(p.applied, ['light'], 'gleiches Ergebnis aus Menü und System → kein Rückruf');
        """);

    [Fact]
    public void Terminalschema_nur_bei_Änderung() => Check("""
        const p = page({ dark: true });
        // Schreibzugriffe auf data-term-scheme zählen (dataset.termScheme): gesetzt wird nur bei Änderung.
        const writes = [];
        let stored;
        Object.defineProperty(p.doc.documentElement.dataset, 'termScheme', {
          get() { return stored; }, set(v) { stored = v; writes.push(v); }, configurable: true, enumerable: true,
        });
        eq(stored, undefined, 'beim Anlegen kein Schema (Seite unsichtbar bis zum ersten config)');
        p.entry.setTheme('dark');
        eq(p.applied, ['dark'], 'Thema gesetzt');
        p.entry.setTermScheme(undefined);
        eq([stored, writes, p.applied], ['werkbank', ['werkbank'], ['dark', 'dark']], 'fehlt → werkbank, danach onThemeApplied mit dem Thema');
        p.entry.setTermScheme('werkbank');
        p.entry.setTermScheme('xyz');
        eq([writes, p.applied.length], [['werkbank'], 2], 'gleiches Ergebnis (auch Unbekanntes) → kein Schreiben, kein Rückruf');
        p.entry.setTermScheme('windows');
        eq([stored, writes, p.applied], ['windows', ['werkbank', 'windows'], ['dark', 'dark', 'dark']], 'windows wörtlich, ein Rückruf');
        p.entry.setTermScheme('windows');
        eq(writes.length, 2, 'zweimal windows → einmal geschrieben');
        p.entry.setTheme('light');
        eq([stored, p.applied], ['windows', ['dark', 'dark', 'dark', 'light']], 'ein Themawechsel lässt das Schema');
        eq(p.entry.termScheme(), 'windows', 'termScheme() liest das wirksame Schema (nur lesend)');
        p.entry.setTermScheme('xyz');
        eq(p.entry.termScheme(), 'werkbank', 'unbekannt → werkbank');
        """);

    [Fact]
    public void Ohne_matchMedia_gilt_dunkel() => Check("""
        const p = page();
        eq(p.query, null, 'Schein-Fenster ohne matchMedia');
        p.entry.applyTheme();
        eq(p.doc.documentElement.dataset.theme, 'dark', 'system ohne Abfrage → dunkel (wie bisher)');
        p.entry.setTheme('light');
        eq(p.doc.documentElement.dataset.theme, 'light', 'light wörtlich');
        eq(p.applied, ['dark', 'light'], 'Rückrufe');
        """);

    [Fact]
    public void Empfänger_genau_einmal() => Check("""
        const p = page({ dark: true });
        const got = [];
        p.entry.bridge.on('config', message => got.push(message.terminal.theme));
        eq(p.view.count('message'), 0, 'vor start() kein Empfänger');
        p.entry.start();
        p.entry.start();
        eq(p.view.count('message'), 1, 'start() zweimal → ein Empfänger');
        p.view.fire('message', { data: '{"type":"config","terminal":{"theme":"light"}}' });
        eq(got, ['light'], 'Nachricht des Hosts erreicht den Empfänger der Bridge');
        p.entry.bridge.send('ready', { term: 'main' });
        eq(p.posted, [{ type: 'ready', term: 'main' }], 'Senden über chrome.webview.postMessage');
        eq(p.warnings, [], 'mit WebView keine Warnung');
        eq(p.entry.webview === p.view, true, 'webview ist das WebView des Fensters');
        eq(p.entry.byId('terminal'), { id: 'terminal' }, 'byId fragt das Dokument');
        eq(p.entry.byId('fehlt'), null, 'byId ohne Treffer');
        """);

    [Fact]
    public void Ohne_webview_eine_Warnung() => Check("""
        const p = page({ webview: false, dark: true });
        eq(p.entry.webview, null, 'webview ist null');
        p.entry.start();
        p.entry.start();
        eq(p.warnings, ['Claude Cockpit: chrome.webview fehlt – die Seite läuft nur im Cockpit.'], 'genau eine Warnung');
        let threw = false;
        try { p.entry.bridge.send('ready', { term: 'main' }); p.entry.bridge.log('warn', 'x'); } catch (e) { threw = true; }
        eq(threw, false, 'Senden ohne WebView wirft nicht');
        const silent = target({});
        let threwSilent = false;
        try { createPageEntry({ win: silent, doc: target({ documentElement: { dataset: {} } }) }).start(); } catch (e) { threwSilent = true; }
        eq(threwSilent, false, 'ohne console (Jint) wirft start() nicht');
        """);

    [Fact]
    public void Fehler_der_Seite_gehen_ins_Protokoll() => Check("""
        const p = page({ dark: true });
        p.win.fire('error', { message: 'kaputt', filename: 'http://x/js/a.js', lineno: 7 });
        eq(p.posted, [{ type: 'log', level: 'error', text: 'kaputt (a.js:7)' }], 'error am Fenster → log');
        p.posted.length = 0;
        p.win.fire('unhandledrejection', { reason: 'weg' });
        eq(p.posted, [{ type: 'log', level: 'error', text: 'Unbehandelte Ablehnung: weg' }], 'Ablehnung am Fenster → log');
        p.posted.length = 0;
        p.doc.fire('securitypolicyviolation', { effectiveDirective: 'img-src', blockedURI: '' });
        eq(p.posted, [{ type: 'log', level: 'warn', text: 'Content-Security-Policy: img-src blockiert (inline)' }], 'CSP am Dokument → log');
        """);
}
