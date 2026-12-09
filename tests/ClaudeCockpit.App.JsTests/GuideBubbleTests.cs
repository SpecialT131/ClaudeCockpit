// GuideBubbleTests.cs – Tests für guide-bubble.js (Ablauf der Blase) mit einem Schein-Dokument
// Zweck: jede Anzeige fragt zuerst den Stand (`guide-request`),
//        eine Folge braucht die Freigabe, Weiter/Verstanden/X/Haken merken wie in G 6, eine Taste im Terminal blendet ungemerkt aus,
//        die Blase wartet bei verdecktem Ziel und kleinem Fenster, ein Mausdruck lässt den Fokus (keepFocus), der Anfang
//        „Seitenleiste:“ ist fett (als eigener Knoten, nie als HTML). Jint hat kein DOM; das Schein-Dokument genügt für el() und
//        die Popover-Aufrufe.
// Stand: 2026-12-04
namespace ClaudeCockpit.App.JsTests;

public sealed class GuideBubbleTests
{
    private const string Prelude = """
        const sent = [];
        const timers = [];
        const spoken = [];
        const rect = (l, t, w, h) => ({ left: l, top: t, right: l + w, bottom: t + h, width: w, height: h });
        const mk = (tag) => {
          const n = { tag, children: [], attrs: {}, listeners: {}, dataset: {}, className: '', textContent: '', open: false, isConnected: true,
            style: { setProperty() {} }, checked: false,
            classList: { add(...c) { n.className += ' ' + c.join(' '); } },
            setAttribute(k, v) { n.attrs[k] = String(v); }, getAttribute(k) { return k in n.attrs ? n.attrs[k] : null; },
            removeAttribute(k) { delete n.attrs[k]; }, toggleAttribute(k, on) { if (on) n.attrs[k] = ''; else delete n.attrs[k]; },
            addEventListener(t, h) { (n.listeners[t] ||= []).push(h); },
            append(...k) { for (const c of k) n.children.push(c); }, replaceChildren(...k) { n.children = []; n.append(...k); },
            remove() { n.isConnected = false; },
            contains(o) { return o === n || n.children.some(c => c && c.contains && c.contains(o)); },
            matches() { return n.open; }, showPopover() { n.open = true; }, hidePopover() { n.open = false; },
            focus() { doc.activeElement = n; },
            getBoundingClientRect() { return n.rect ?? rect(0, 0, 0, 0); },
            get offsetHeight() { return 180; } };
          return n;
        };
        const view = { addEventListener() {}, setTimeout(fn) { timers.push(fn); return timers.length; } };
        const targets = {};
        const doc = { body: mk('body'), documentElement: { clientWidth: 1280, clientHeight: 760 }, defaultView: view, activeElement: null,
          createElement: mk, createTextNode: (text) => ({ text }), querySelector: (s) => targets[s] ?? null, addEventListener() {} };
        globalThis.document = doc;
        const put = (sel, l, t, w, h) => { const n = mk('div'); n.rect = rect(l, t, w, h); targets[sel] = n; return n; };
        const find = (root, cls) => {
          if (!root || typeof root !== 'object') return null;
          if ((' ' + root.className + ' ').includes(' ' + cls + ' ')) return root;
          for (const c of root.children || []) { const f = find(c, cls); if (f) return f; }
          return null;
        };
        const click = (n, type = 'click') => { const ev = { prevented: 0, preventDefault() { this.prevented++; } }; for (const h of n.listeners[type] || []) h(ev); return ev; };
        const fresh = (extra = {}) => ({ type: 'guide-state', error: false, install: 'new', seen: {}, offer: { starts: 0, accepted: false }, granted: false, ...extra });
        const make = (o = {}) => createGuide({ doc, win: 'central', send: (type, fields) => sent.push({ type, ...fields }), announce: t => spoken.push(t), ...o });
        const bubbleOf = () => find(doc.body, 'wb-guide');
        const lastSeen = () => sent.filter(m => m.type === 'guide-seen').at(-1);
        const centralTargets = () => {
          put('#central-list', 10, 80, 300, 600); put('#central-open-folder', 20, 40, 120, 28);
          put('#central-list .wb-row--all[data-key="all"]', 12, 90, 290, 30); put('#central-areas', 330, 10, 500, 30);
        };
        """;

    private static void Check(string body) => JsModule.Load("guide-bubble.js", "guide-hints.js").Check(Prelude + body);

    [Fact]
    public void Einzelhinweis_fragt_zuerst_den_Stand_und_Verstanden_merkt() => Check("""
        put('#central-tab-files', 100, 40, 80, 30);
        const g = make();
        g.trigger('central.tab.files');
        eq(sent.length, 0, 'ausgeschaltet: nichts gesendet');
        g.setEnabled(true);
        g.trigger('central.tab.files');
        eq(sent[0].type, 'guide-request', 'erst die Anfrage');
        eq(sent[0].known.length, 18, 'alle Kennungen');
        eq(sent[0].series, undefined, 'Einzelhinweis ohne Folge');
        eq(g.isOpen(), false, 'noch nichts gezeigt');
        g.setState(fresh());
        eq(g.isOpen(), true, 'mit dem Stand gezeigt');
        const b = bubbleOf();
        eq(b.attrs.role, 'dialog', 'Rolle');
        eq('aria-modal' in b.attrs, false, 'kein aria-modal');
        eq(b.attrs.popover, 'manual', 'popover manual');
        eq(find(b, 'wb-guide__title').textContent, 'Dateien', 'Titel');
        eq(find(b, 'wb-guide-btn--primary').textContent, 'Verstanden', 'Einzelhinweis: Verstanden');
        eq(find(b, 'wb-guide__step').textContent, '', 'ohne Zählung');
        eq(spoken, ['Hinweis: Dateien.'], 'Ansage');
        eq(doc.activeElement, null, 'nie von selbst den Fokus');
        click(find(b, 'wb-guide-btn--primary'));
        eq(lastSeen(), { type: 'guide-seen', items: [{ id: 'central.tab.files', v: 1 }], release: false }, 'gemerkt');
        eq(g.isOpen(), false, 'geschlossen');
        """);

    [Fact]
    public void Folge_braucht_Freigabe_Weiter_merkt_und_X_merkt_den_Rest() => Check("""
        centralTargets();
        const g = make();
        g.setEnabled(true);
        g.openWindow();
        eq(sent[0].series, 'central', 'Folge fragt mit Namen');
        g.setState(fresh({ granted: false }));
        eq(g.isOpen(), false, 'ohne Freigabe nichts');
        timers.splice(0).forEach(f => f());
        g.openWindow();
        const n = sent.filter(m => m.type === 'guide-request').length;
        g.setState(fresh({ granted: true }));
        eq(g.isOpen(), true, 'mit Freigabe');
        const b = bubbleOf();
        eq(find(b, 'wb-guide__step').textContent, '1 von 4', 'Zählung');
        eq(find(b, 'wb-guide-btn--primary').textContent, 'Weiter', 'Weiter');
        eq(find(b, 'wb-guide__close').attrs['aria-label'], 'Hinweise schließen', 'X-Name der Folge');
        click(find(b, 'wb-guide-btn--primary'));
        eq(lastSeen(), { type: 'guide-seen', items: [{ id: 'central.projects', v: 1 }], release: false }, 'Weiter merkt');
        eq(find(b, 'wb-guide__step').textContent, '2 von 4', 'zweiter Schritt');
        eq(find(b, 'wb-guide__title').textContent, 'Projekt aufnehmen', 'Titel des zweiten');
        click(find(b, 'wb-guide__close'));
        eq(lastSeen().items.map(i => i.id), ['central.add', 'central.scope', 'central.tabs'], 'X merkt den Rest (EA4)');
        eq(lastSeen().release, true, 'X gibt die Freigabe zurück');
        eq(g.isOpen(), false, 'geschlossen');
        """);

    [Fact]
    public void Haken_schaltet_beim_Schliessen_aus_und_aendert_den_Knopf() => Check("""
        put('#central-tab-stats', 100, 40, 80, 30);
        const g = make();
        g.setEnabled(true);
        g.trigger('central.tab.stats');
        g.setState(fresh());
        const b = bubbleOf();
        const check = find(b, 'wb-guide__check').children[0];
        check.checked = true;
        click(check, 'change');
        eq(find(b, 'wb-guide-btn--primary').textContent, 'Schließen', 'Knopf heißt Schließen');
        eq(find(b, 'wb-guide__note').attrs.hidden, undefined, 'Hinweis zum Wiedereinschalten sichtbar');
        eq(find(b, 'wb-guide__note').textContent, 'Wieder einschalten: ⚙ → „Anleitung“', 'Text');
        click(find(b, 'wb-guide-btn--primary'));
        eq(sent.some(m => m.type === 'guide-enabled' && m.on === false), true, 'guide-enabled aus');
        eq(g.getState().enabled, false, 'lokal sofort aus');
        eq(g.isOpen(), false, 'geschlossen');
        """);

    [Fact]
    public void Taste_im_Terminal_verbirgt_ohne_zu_merken() => Check("""
        centralTargets();
        const g = make();
        g.setEnabled(true);
        g.startSeries({ force: true });
        g.setState(fresh({ granted: true }));
        eq(g.isOpen(), true, 'Folge offen');
        const before = sent.length;
        eq(g.hideSoft(), true, 'ausgeblendet');
        eq(g.isOpen(), false, 'zu');
        const out = sent.slice(before);
        eq(out, [{ type: 'guide-seen', items: [], release: true }], 'nur die Freigabe, keine Kennung');
        eq(g.hideSoft(), false, 'zweites Mal nichts');
        """);

    [Fact]
    public void Wartet_bei_verdecktem_Ziel_und_kleinem_Fenster() => Check("""
        put('#central-tab-tasks', 100, 40, 80, 30);
        let covered = true;
        const g = make({ isCovered: () => covered });
        g.setEnabled(true);
        g.trigger('central.tab.tasks');
        g.setState(fresh());
        eq(g.isOpen(), false, 'verdeckt: wartet');
        covered = false;
        g.relayout();
        eq(g.isOpen(), true, 'danach sichtbar');
        doc.documentElement.clientWidth = 280;
        g.relayout();
        eq(g.isOpen(), false, 'unter 300 px Breite: wartet');
        eq(sent.filter(m => m.type === 'guide-seen').length, 0, 'nichts gemerkt');
        doc.documentElement.clientWidth = 1280;
        delete targets['#central-tab-tasks'];
        g.relayout();
        eq(g.isOpen(), false, 'Ziel weg: wartet');
        """);

    [Fact]
    public void Mausdruck_laesst_den_Fokus_nur_mit_keepFocus() => Check("""
        put('#central-tab-files', 100, 40, 80, 30);
        for (const keep of [true, false]) {
          const g = make({ keepFocus: keep });
          g.setEnabled(true);
          g.trigger('central.tab.files');
          g.setState(fresh());
          const b = doc.body.children.filter(c => c.className.includes('wb-guide') && !c.className.includes('ring')).at(-1);
          const primary = find(b, 'wb-guide-btn--primary');
          eq(click(primary, 'pointerdown').prevented, keep ? 1 : 0, 'Knopf, keepFocus ' + keep);
          eq(click(find(b, 'wb-guide__check'), 'pointerdown').prevented, keep ? 1 : 0, 'Haken, keepFocus ' + keep);
          eq(click(find(b, 'wb-guide__check').children[0], 'mousedown').prevented, keep ? 1 : 0, 'Kästchen mousedown, keepFocus ' + keep);
          g.hideSoft();
        }
        """);

    [Fact]
    public void Ausschalten_schliesst_sofort_und_Fenster_Anfang_der_Seitenleiste_ist_fett() => Check("""
        put('#search-open', 10, 700, 60, 24); put('#sidebar-toggle', 80, 700, 90, 24);
        const g = make({ win: 'cockpit' });
        g.setEnabled(true);
        g.trigger('cockpit.sidebar');
        g.setState(fresh());
        const text = find(bubbleOf(), 'wb-guide__text');
        eq([text.children[0].tag, text.children[0].textContent], ['strong', 'Seitenleiste:'], 'fetter Anfang als Knoten');
        eq(text.children[1].text.startsWith(' rechts Agenten'), true, 'Rest als Text-Knoten');
        eq(spoken.at(-1), 'Hinweis: Seitenleiste und Suche.', 'Cockpit sagt ohne Zählung an');
        g.setEnabled(false);
        eq(g.isOpen(), false, 'sofort zu');
        g.trigger('cockpit.sidebar');
        eq(sent.filter(m => m.type === 'guide-request').length, 1, 'danach keine Anfrage mehr');
        """);

    [Fact]
    public void Folge_in_Cockpit_wird_nur_mit_force_gezeigt_und_Chip_ruft_onAction() => Check("""
        put('#status-model', 400, 730, 90, 24); put('#status-voice', 500, 730, 30, 24); put('#search-open', 10, 730, 60, 24);
        put('#sidebar-toggle', 80, 730, 90, 24);
        const g = make({ win: 'cockpit' });
        g.setEnabled(true);
        g.openWindow();
        eq(sent.length, 0, 'Cockpit öffnet keine Folge');
        g.startSeries();
        eq(sent[0].series, 'cockpit', 'Folge des Cockpits');
        g.setState(fresh({ granted: true }));
        eq(find(bubbleOf(), 'wb-guide__title').textContent, 'Modell und Diktat', 'erster Schritt mit Diktat');
        g.hideSoft();
        const slot = mk('div');
        const actions = [];
        const node = g.chip('cockpit.offer', { slot, onAction: a => actions.push(a) });
        eq(node.attrs.role, 'group', 'Chip ist eine Gruppe');
        eq(node.attrs['aria-label'], 'Hinweis', 'Name');
        click(find(node, 'wb-guide-chip__btn--primary'));
        click(find(node, 'wb-guide-chip__btn'));
        eq(actions.length >= 1 && actions[0], 'show', 'Zeigen');
        g.clearChip('cockpit.offer');
        eq(node.isConnected, false, 'Chip entfernt');
        """);

    [Fact]   // ResizeObserver meldet nach jedem observe() einmal; die Lage darf nicht je Frame neu rechnen
    public void Lage_rechnet_nicht_endlos_bei_meldendem_ResizeObserver() => Check("""
        centralTargets();
        const rafs = [];
        let notify = [];
        let observes = 0;
        view.requestAnimationFrame = (fn) => { rafs.push(fn); return rafs.length; };
        view.ResizeObserver = class {
          constructor(cb) { this.cb = cb; this.set = new Set(); }
          observe(t) { observes++; if (!this.set.has(t)) this.set.add(t); notify.push(this.cb); }
          disconnect() { this.set.clear(); }
        };
        let calls = 0;
        const list = targets['#central-list'];
        const orig = list.getBoundingClientRect;
        list.getBoundingClientRect = () => { calls++; return orig(); };
        const g = make();
        g.setEnabled(true);
        g.trigger('central.projects');
        g.setState(fresh());
        eq(g.isOpen(), true, 'Blase sichtbar');
        const frame = () => { const n = notify; notify = []; for (const cb of n) cb(); const r = rafs.splice(0); for (const f of r) f(); };
        for (let i = 0; i < 4; i++) frame();
        const settled = calls;
        const settledObserves = observes;
        for (let i = 0; i < 20; i++) frame();
        eq(calls, settled, 'keine weiteren Lagerechnungen nach dem Einschwingen');
        eq(observes, settledObserves, 'Ziele werden nicht neu angemeldet');
        """);

    [Fact]   // ein wartender (nicht gezeigter) Hinweis hält eine Handlung des Nutzers nicht auf
    public void Handlung_des_Nutzers_ersetzt_einen_wartenden_Hinweis() => Check("""
        centralTargets();
        put('#central-tab-files', 100, 40, 80, 30);
        let covered = true;
        const g = make({ isCovered: () => covered });
        g.setEnabled(true);
        g.trigger('central.tab.files');
        g.setState(fresh());
        eq(g.isOpen(), false, 'verdeckt: wartet, ungezeigt');
        const n = sent.filter(m => m.type === 'guide-request').length;
        g.startSeries({ force: true, all: true });
        const reqs = sent.filter(m => m.type === 'guide-request');
        eq(reqs.length, n + 1, 'Folge des Nutzers fragt trotz wartendem Hinweis an');
        covered = false;
        g.setState(fresh({ granted: true }));
        eq(g.isOpen(), true, 'Folge gezeigt');
        eq(find(bubbleOf(), 'wb-guide__step').textContent, '1 von 4', 'erster Schritt');
        g.hideSoft();
        covered = true;
        g.trigger('central.tab.files');
        g.setState(fresh());
        const m = sent.filter(x => x.type === 'guide-request').length;
        g.trigger('central.projects', { force: true });
        eq(sent.filter(x => x.type === 'guide-request').length, m + 1, 'Zeigen eines Hinweises fragt trotz wartendem Hinweis an');
        """);

    [Fact]   // nach einer beendeten Folge startet „Alle erneut zeigen“ die Folge wieder
    public void Alle_erneut_zeigen_startet_nach_beendeter_Folge_wieder() => Check("""
        centralTargets();
        const g = make();
        g.setEnabled(true);
        g.openWindow();
        g.setState(fresh({ granted: true }));
        for (let i = 0; i < 4; i++) click(find(bubbleOf(), 'wb-guide-btn--primary'));
        eq(g.isOpen(), false, 'erste Folge zu Ende');
        timers.splice(0).forEach(f => f());
        const n = sent.filter(m => m.type === 'guide-request').length;
        g.startSeries({ force: true, all: true });
        const reqs = sent.filter(m => m.type === 'guide-request');
        eq(reqs.length, n + 1, 'neue Anfrage');
        eq(reqs.at(-1).force, true, 'mit force');
        g.setState(fresh({ granted: true, seen: { 'central.projects': { v: 1, at: '2026-12-04' } } }));
        eq(g.isOpen(), true, 'Blase wieder da');
        eq(find(bubbleOf(), 'wb-guide__step').textContent, '1 von 4', 'erster Schritt');
        """);
}
