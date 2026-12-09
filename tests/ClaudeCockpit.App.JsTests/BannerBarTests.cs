// BannerBarTests.cs – Tests für banner-bar.js (normalizeLevel, bannerView, createBannerList, scope der Hinweise)
// Zweck: übernimmt die Prüfungen der Task-9-Vorlage (task-9-jstests.mjs, Abschnitt banner-bar.js) wörtlich in das Gate.
//        Seit Fix 7, Runde 2: ✕ mit der Eingabetaste meldet das keydown an onClosed (Schein-Elemente). Seit Plan
//        notice – kurzer Hinweis, der nach NOTICE_MS von selbst verschwindet.
//        ein kurzer Hinweis verdrängt bei voller Liste nie eine bleibende Meldung.
//        Knopf „Anzeigen“ bei showArtifact.
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class BannerBarTests
{
    private static void Check(string body) => JsModule.Load("banner-bar.js").Check(body);

    [Fact]
    public void NormalizeLevel_und_bannerView() => Check("""
        eq([normalizeLevel('error'), normalizeLevel('info'), normalizeLevel('warn'), normalizeLevel(undefined)],
           ['error', 'info', 'warn', 'info'], 'Stufen');
        eq(BANNER_ICONS, { info: 'info', warn: 'warn', error: 'error' }, 'Namen der Symbole in ICONS');
        eq(bannerView('error'), { level: 'error', icon: BANNER_ICONS.error, label: 'Fehler' }, 'Fehler');
        eq(bannerView('info'), { level: 'info', icon: BANNER_ICONS.info, label: 'Hinweis' }, 'Hinweis');
        eq(bannerView('warn'), { level: 'warn', icon: BANNER_ICONS.warn, label: 'Warnung' }, 'Warnung');
        eq(bannerView('x'), { level: 'info', icon: BANNER_ICONS.info, label: 'Hinweis' }, 'unbekannt');
        eq(new Set(['error', 'warn', 'info'].map(l => bannerView(l).icon)).size, 3, 'jede Stufe trägt ein eigenes Symbol');
        """);

    [Fact]
    public void Bannerliste_hinzufügen_gleiche_ersetzen_älteste_verdrängen() => Check("""
        const list = createBannerList(3);
        eq(list.add('info', 'a'), { id: 1, removed: [] }, 'a');
        eq(list.add('error', 'b'), { id: 2, removed: [] }, 'b');
        eq(list.add('info', 'a'), { id: 3, removed: [1] }, 'a erneut ersetzt');
        eq(list.add('info', 'c'), { id: 4, removed: [] }, 'c');
        eq(list.add('info', 'd'), { id: 5, removed: [2] }, 'd verdrängt die älteste');
        eq(list.ids(), [3, 4, 5], 'ids');
        eq([list.remove(4), list.remove(4)], [true, false], 'entfernen');
        eq(list.ids(), [3, 5], 'nach entfernen');
        """);

    [Fact]
    public void Bannerliste_leerer_Text_wird_übergangen_Stufe_gehört_zum_Schlüssel() => Check("""
        const list = createBannerList(5);
        eq(list.add('info', ''), { id: null, removed: [] }, 'leer');
        list.add('info', 'x');
        eq(list.add('error', 'x').removed, [], 'andere Stufe ersetzt nicht');
        eq(list.add('warn', 'x').removed, [], 'Warnung ersetzt weder Hinweis noch Fehler');
        """);

    [Fact]
    public void Bannerliste_entfernt_nur_Hinweise_mit_dem_scope() => Check("""
        const list = createBannerList(5);
        list.add('info', 'Claude ist fertig', 'session');
        list.add('error', 'Startfehler');
        list.add('info', 'Sitzung beendet (prompt_input_exit)', 'session');
        list.add('warn', 'anderer Bereich', 'other');
        eq(list.removeScope('session'), [1, 3], 'beide Hinweise der Sitzung');
        eq(list.ids(), [2, 4], 'Hinweise ohne scope und mit anderem scope bleiben');
        eq(list.removeScope('session'), [], 'zweimal: nichts mehr');
        eq(list.removeScope(undefined), [], 'ohne scope entfernt nichts');
        eq(list.add('info', 'Claude ist fertig').removed, [], 'gleicher Text danach neu');
        """);

    // ✕ mit der Eingabetaste gibt onClosed das keydown (kein Klick des Browsers) –
    // main.js legt den Fokus damit erst nach dem Loslassen ins Terminal; ein Klick gibt den Klick.
    [Fact]
    public void Schließen_mit_der_Eingabetaste_meldet_das_keydown() => Check("""
        const node = tag => {
          const listeners = {};
          return {
            tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null,
            setAttribute(k, v) { this.attrs[k] = String(v); },
            append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
            remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          };
        };
        const container = node('div');
        const got = [];
        const bar = createBannerBar(container, { createElement: node }, { onClosed: t => got.push(t ? t.type : 'ohne') });
        const closeOf = row => row.children.find(c => c.className === 'icon-button banner__close');
        bar.show('info', 'a');
        const enter = closeOf(container.children[0]).fire('keydown', { key: 'Enter' });
        eq([got, enter.prevented, container.children.length], [['keydown'], true, 0], 'Eingabe auf ✕: onClosed mit dem keydown, ohne Klick des Browsers');
        bar.show('warn', 'b');
        closeOf(container.children[0]).fire('click', { detail: 1 });
        eq([got, container.children.length], [['keydown', 'click'], 0], 'Klick auf ✕: onClosed mit dem Klick');
        """);

    [Fact]
    public void Gleiche_Meldung_übernimmt_den_scope_der_neuen() => Check("""
        const list = createBannerList(5);
        list.add('info', 'Claude ist fertig');
        eq(list.add('info', 'Claude ist fertig', 'session').removed, [1], 'ersetzt die alte');
        eq(list.removeScope('session'), [2], 'die neue trägt den scope');
        """);

    // Rückmeldung „kopiert“ aus dem Kontextmenü als Hinweis (info), der
    // nach NOTICE_MS von selbst verschwindet. Gleicher Text ersetzt den alten (neue Frist); lag der Fokus auf seinem ✕,
    // geht er über onClosed ohne Auslöser in die aktive Ansicht (nie ins Nichts).
    [Fact]
    public void Kurzer_Hinweis_verschwindet_von_selbst() => Check("""
        let clock = 0;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          clock += ms;
          for (const [id, timer] of [...timers]) if (timer.at <= clock) { timers.delete(id); timer.fn(); }
        };
        const node = tag => {
          const listeners = {};
          return {
            tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null,
            setAttribute(k, v) { this.attrs[k] = String(v); },
            append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
            remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
            contains(other) { for (let n = other; n; n = n.parent) if (n === this) return true; return false; },
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          };
        };
        const container = node('div');
        const doc = { createElement: node, activeElement: null };
        const got = [];
        const bar = createBannerBar(container, doc, { onClosed: t => got.push(t ? t.type : 'ohne'), fold: false });
        const texts = () => container.children.map(row => [row.dataset.level, row.children[2].textContent]);
        eq(NOTICE_MS, 3000, 'Frist des kurzen Hinweises');
        bar.notice('Pfad kopiert.');
        eq(texts(), [['info', 'Pfad kopiert.']], 'Hinweis der Stufe info');
        advance(2999);
        eq(texts().length, 1, 'vor der Frist noch da');
        bar.notice('Pfad kopiert.');
        advance(1);
        eq(texts(), [['info', 'Pfad kopiert.']], 'gleicher Text: ersetzt, die alte Frist gilt nicht mehr');
        advance(2999);
        eq([texts(), got], [[], []], 'nach der Frist weg, ohne onClosed (der Fokus lag nicht darin)');
        bar.show('warn', 'bleibt');
        bar.notice('Relativer Pfad kopiert.');
        doc.activeElement = container.children[1].children[3];
        advance(3000);
        eq([texts(), got], [[['warn', 'bleibt']], ['ohne']], 'Fokus auf seinem ✕: weg, onClosed ohne Auslöser; andere Hinweise bleiben');
        doc.activeElement = null;
        bar.notice('Pfad kopiert.');
        container.children[1].children[3].fire('click', { detail: 1 });
        eq([texts(), got], [[['warn', 'bleibt']], ['ohne', 'click']], '✕ vor der Frist: zu wie jeder Hinweis');
        advance(3000);
        eq([texts(), got.length], [[['warn', 'bleibt']], 2], 'schon geschlossen: die Frist tut nichts');
        bar.show('info', 'ohne Frist');
        advance(60000);
        eq(texts().length, 2, 'show bleibt wie bisher stehen');
        """);

    // Schein-Uhr und Schein-Elemente für die Leiste.
    private const string FakeBar = """
        let clock = 0;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          clock += ms;
          for (const [id, timer] of [...timers]) if (timer.at <= clock) { timers.delete(id); timer.fn(); }
        };
        const node = tag => ({
          tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null,
          setAttribute(k, v) { this.attrs[k] = String(v); },
          append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
          remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
          contains(other) { for (let n = other; n; n = n.parent) if (n === this) return true; return false; },
          addEventListener() {},
        });
        const container = node('div');
        const bar = createBannerBar(container, { createElement: node, activeElement: null }, { onClosed() {}, fold: false });
        const texts = () => container.children.map(row => row.children[2].textContent);
        """;

    // (a) Ein kurzer Hinweis verdrängt nie eine bleibende Meldung: Bei fünf bleibenden steht er vorübergehend über der
    // Grenze und verschwindet nach NOTICE_MS; danach stehen wieder genau die fünf.
    [Fact]
    public void Kurzer_Hinweis_verdrängt_bei_voller_Liste_keine_bleibende_Meldung() => Check(FakeBar + """
        eq(MAX_BANNERS, 5, 'Grenze');
        bar.show('error', 'Startfehler');
        bar.show('warn', 'w1');
        bar.show('info', 'i1');
        bar.show('info', 'i2');
        bar.show('warn', 'w2');
        bar.notice('Pfad kopiert.');
        eq(texts(), ['Startfehler', 'w1', 'i1', 'i2', 'w2', 'Pfad kopiert.'], 'alle fünf bleiben, der Hinweis steht darüber');
        advance(NOTICE_MS);
        eq(texts(), ['Startfehler', 'w1', 'i1', 'i2', 'w2'], 'nach der Frist wieder genau die fünf');
        bar.notice('Pfad kopiert.');
        advance(NOTICE_MS - 1);
        bar.notice('Relativer Pfad kopiert.');
        eq(texts(), ['Startfehler', 'w1', 'i1', 'i2', 'w2', 'Relativer Pfad kopiert.'], 'neuer Hinweis ersetzt nur den Hinweis');
        advance(NOTICE_MS);
        eq(texts(), ['Startfehler', 'w1', 'i1', 'i2', 'w2'], 'mehrmals kopiert: keine bleibende Meldung geht verloren');
        """);

    // (b) Bei voller Liste weicht für einen kurzen Hinweis der älteste andere Hinweis; die bleibenden Meldungen bleiben.
    [Fact]
    public void Kurzer_Hinweis_verdrängt_bei_voller_Liste_den_älteren_Hinweis() => Check(FakeBar + """
        bar.show('warn', 'w1');
        bar.show('info', 'i1');
        bar.notice('Pfad kopiert.');
        bar.show('error', 'e1');
        bar.show('info', 'i2');
        bar.notice('Relativer Pfad kopiert.');
        eq(texts(), ['w1', 'i1', 'e1', 'i2', 'Relativer Pfad kopiert.'], 'der ältere Hinweis ist ersetzt, die vier bleiben');
        advance(NOTICE_MS);
        eq(texts(), ['w1', 'i1', 'e1', 'i2'], 'nach der Frist die vier');
        """);

    // (c) show bei voller Liste wie bisher: die älteste Meldung weicht.
    [Fact]
    public void Bleibende_Meldung_bei_voller_Liste_verdrängt_wie_bisher_die_älteste() => Check(FakeBar + """
        for (const t of ['a', 'b', 'c', 'd', 'e']) bar.show('info', t);
        bar.show('warn', 'f');
        eq(texts(), ['b', 'c', 'd', 'e', 'f'], 'die älteste weicht');
        bar.show('error', 'g');
        eq(texts(), ['c', 'd', 'e', 'f', 'g'], 'wieder die älteste');
        """);

    // (d) Entscheidung der Umsetzung: Steht ein kurzer Hinweis in der vollen Liste, weicht für eine neue bleibende Meldung
    // zuerst er, nie eine bleibende an seiner Stelle; gleicher Text in einem Hinweis ersetzt keine bleibende Meldung.
    [Fact]
    public void Bleibende_Meldung_verdrängt_zuerst_einen_kurzen_Hinweis() => Check(FakeBar + """
        for (const t of ['a', 'b', 'c', 'd', 'e']) bar.show('info', t);
        bar.notice('Pfad kopiert.');
        bar.show('error', 'f');
        eq(texts(), ['b', 'c', 'd', 'e', 'f'], 'über der Grenze: der Hinweis und die älteste weichen, sonst keine');
        bar.show('info', 'x');
        eq(texts(), ['c', 'd', 'e', 'f', 'x'], 'danach wie bisher');
        const list = createBannerList(3);
        list.add('info', 'x');
        eq(list.add('info', 'n1', undefined, true), { id: 2, removed: [] }, 'Hinweis bei Platz');
        eq(list.add('warn', 'y'), { id: 3, removed: [] }, 'voll');
        eq(list.add('error', 'z'), { id: 4, removed: [2] }, 'für eine bleibende weicht zuerst der Hinweis');
        eq(list.add('info', 'x', undefined, true), { id: 5, removed: [] }, 'gleicher Text im Hinweis ersetzt die bleibende nicht');
        eq(list.ids(), [1, 3, 4, 5], 'die drei bleibenden und der Hinweis über der Grenze');
        eq(list.add('info', 'x'), { id: 6, removed: [1, 5] }, 'gleicher Text als bleibende Meldung ersetzt beide');
        """);

    // Ein banner mit showArtifact (Schlüssel) trägt vor ✕ den Knopf
    // „Anzeigen“; sein Druck ruft onShowArtifact(Schlüssel), schließt die Zeile und gibt den Fokus wie ✕ über onClosed
    // zurück. Ohne das Feld (oder mit leerem bzw. falschem Typ) kein Knopf. showArtifact(false) verbirgt die Knöpfe
    // (Einstellung aus: ein Druck bliebe beim Host ohne Wirkung), showArtifact(true) zeigt sie wieder.
    private const string FakeShow = """
        const node = tag => {
          const listeners = {};
          return {
            tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null, hidden: false, type: '',
            setAttribute(k, v) { this.attrs[k] = String(v); },
            append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
            insertBefore(k, ref) { k.parent = this; this.children.splice(ref ? this.children.indexOf(ref) : this.children.length, 0, k); },
            remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
            contains(other) { for (let n = other; n; n = n.parent) if (n === this) return true; return false; },
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          };
        };
        const container = node('div');
        const shown = [];
        const closed = [];
        const doc = { createElement: node, activeElement: null };
        const bar = createBannerBar(container, doc, {
          onClosed: t => closed.push(t ? t.type : 'ohne'),
          onShowArtifact: key => shown.push(key),
          fold: false,
        });
        const actionOf = row => row.children.find(c => c.className.includes('banner__action')) ?? null;

        """;

    [Fact]
    public void Leiste_wartet_ersetzen_entfernen_und_beim_Neustart_weg() => Check(FakeShow + """
        const texts = () => container.children.map(row => row.children.find(c => c.className === 'banner__text').textContent);
        bar.show('info', 'Claude wartet auf 2 Agenten', 'agents-wait');
        bar.show('error', 'Startfehler');
        bar.clearScope('agents-wait');
        bar.show('info', 'Claude wartet auf 1 Agenten', 'agents-wait');
        eq(texts(), ['Startfehler', 'Claude wartet auf 1 Agenten'], 'andere Zahl: die neue Leiste ersetzt die alte');
        bar.clearScope('agents-wait');
        bar.show('info', 'Claude ist fertig', 'done');
        eq(texts(), ['Startfehler', 'Claude ist fertig'], '„fertig“: die Leiste „wartet“ ist weg');
        bar.clearScope('done');
        bar.show('info', 'Claude wartet auf 3 Agenten', 'agents-wait');
        eq(texts(), ['Startfehler', 'Claude wartet auf 3 Agenten'], '„wartet“: die Leiste „fertig“ ist weg (K1)');
        bar.show('info', 'Claude ist fertig', 'done');
        bar.show('info', 'Sitzung beendet (other)', 'session');
        bar.clearSession();
        eq(texts(), ['Startfehler'], 'Neustart: Hinweise der Sitzung, „wartet“ und „fertig“ weg, der Rest bleibt');
        eq(SESSION_SCOPES, ['session', 'agents-wait', 'done'], 'scopes, die der Neustart entfernt');
        """);

    // Entfernt banner-clear (bzw. der Neustart) eine Leiste, in der der Fokus liegt,
    // geht er wie beim kurzen Hinweis über onClosed ohne Auslöser in die aktive Ansicht – nie ins Nichts. Lag er
    // woanders, ruft das Entfernen onClosed nicht.
    [Fact]
    public void Entfernen_einer_Leiste_mit_Fokus_gibt_ihn_der_aktiven_Ansicht() => Check(FakeShow + """
        const closeOf = row => row.children.find(c => c.className === 'icon-button banner__close');
        bar.show('error', 'Startfehler');
        bar.show('info', 'Claude wartet auf 2 Agenten', 'agents-wait');
        doc.activeElement = closeOf(container.children[0]);
        bar.clearScope('agents-wait');
        eq([container.children.length, closed], [1, []], 'Fokus auf einer anderen Leiste: kein onClosed');
        bar.show('info', 'Claude wartet auf 1 Agenten', 'agents-wait');
        doc.activeElement = closeOf(container.children[1]);
        bar.clearScope('agents-wait');
        eq([container.children.length, closed], [1, ['ohne']], 'Fokus auf ✕ der entfernten Leiste: onClosed ohne Auslöser');
        bar.clearScope('agents-wait');
        eq(closed, ['ohne'], 'nichts entfernt: kein weiteres onClosed');
        bar.show('info', 'Claude ist fertig', 'done');
        doc.activeElement = closeOf(container.children[1]);
        bar.clearSession();
        eq([container.children.length, closed], [1, ['ohne', 'ohne']], 'Neustart mit Fokus auf „fertig“: ebenso, einmal');
        doc.activeElement = null;
        bar.show('info', 'Claude ist fertig', 'done');
        bar.clearScope('done');
        eq([container.children.length, closed.length], [1, 2], 'ohne Fokus: kein onClosed');
        """);

    [Fact]
    public void Banner_mit_showArtifact_hat_Knopf_Anzeigen() => Check(FakeShow + """
        bar.show('info', 'Neues Artefakt: Plan', 'session', 'art-1');
        const row = container.children[0];
        const button = actionOf(row);
        eq([button !== null, button && button.tag, button && button.textContent, button && button.type],
           [true, 'button', 'Anzeigen', 'button'], 'Knopf „Anzeigen“ (echter button)');
        eq(row.children.map(c => c.className),
           ['banner__symbol', 'banner__label visually-hidden', 'banner__text', 'button button--primary banner__action', 'icon-button banner__close'],
           'Reihenfolge: Symbol, Stufe, Text, „Anzeigen“ (erste Aktion, gefüllt), ✕');
        button.fire('click', { detail: 1 });
        eq([shown, container.children.length, closed], [['art-1'], 0, ['click']],
           'Druck: onShowArtifact mit dem Schlüssel, Zeile zu, Fokus wie bei ✕ über onClosed');
        bar.show('info', 'Neues Artefakt: Zwei', 'session', 'link:0123456789abcdef');
        const enter = actionOf(container.children[0]).fire('keydown', { key: 'Enter' });
        eq([shown, enter.prevented, closed, container.children.length], [['art-1', 'link:0123456789abcdef'], true, ['click', 'keydown'], 0],
           'Eingabetaste: einmal, ohne Klick des Browsers, onClosed mit dem keydown (Schlüssel link:‹Hex›, R-P2)');
        """);

    // Mit onShowInCentral steht „In der Zentrale“ nach „Anzeigen“; der Druck schließt die
    // Zeile und ruft den Rückruf mit dem Schlüssel; showArtifact(false) verbirgt beide Knöpfe; ohne die Option unverändert.
    [Fact]
    public void Banner_mit_onShowInCentral_hat_Knopf_In_der_Zentrale() => Check(FakeShow + """
        const box = node('div');
        const central = [];
        const closedHere = [];
        const two = createBannerBar(box, { createElement: node, activeElement: null }, {
          onClosed: t => closedHere.push(t ? t.type : 'ohne'),
          onShowArtifact: key => shown.push(key),
          onShowInCentral: key => central.push(key),
        });
        two.show('info', 'Neues Artefakt: Plan', 'session', 'art-2');
        const row = box.children[0];
        eq(row.children.map(c => c.className),
           ['banner__symbol', 'banner__label visually-hidden', 'banner__text', 'button button--primary banner__action', 'button banner__action', 'icon-button banner__close'],
           'Reihenfolge: Symbol, Stufe, Text, „Anzeigen“ (gefüllt), „In der Zentrale“, ✕');
        const acts = r => r.children.filter(c => c.className.includes('banner__action'));
        eq(acts(row).map(c => c.textContent), ['Anzeigen', 'In der Zentrale'], 'Texte');
        two.showArtifact(false);
        eq(acts(row).map(c => c.hidden), [true, true], 'Einstellung aus: beide verborgen');
        two.showArtifact(true);
        row.children[4].fire('click', { detail: 1 });
        eq([central, shown, box.children.length, closedHere], [['art-2'], [], 0, ['click']], 'Druck: Rückruf mit dem Schlüssel, Zeile zu, Fokus über onClosed');
        bar.show('info', 'Neues Artefakt: Plan', 'session', 'art-3');
        eq(container.children[0].children.filter(c => c.className.includes('banner__action')).length, 1, 'ohne die Option nur „Anzeigen“');
        """);

    // oneLine (Kopf des Fensters der Anzeige claude.ai) – der Text trägt sich selbst als Tooltip; sonst kein Tooltip.
    [Fact]
    public void Eine_Zeile_mit_Tooltip_nur_auf_Wunsch() => Check(FakeShow + """
        bar.show('info', 'Lang und länger');
        eq(container.children[0].children[2].title, undefined, 'Hinweisleiste der Hauptseite: kein Tooltip');
        const box = node('div');
        const one = createBannerBar(box, { createElement: node, activeElement: null }, { onClosed() {}, oneLine: true });
        one.show('warn', 'Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.');
        eq(box.children[0].children[2].title, 'Andocken geht gerade nicht: Das Hauptfenster baut seine Anzeige neu auf.', 'oneLine: ganzer Text im Tooltip');
        """);

    [Fact]
    public void Banner_ohne_showArtifact_hat_keinen_Knopf() => Check(FakeShow + """
        bar.show('info', 'Claude ist fertig', 'session');
        bar.show('info', 'Leer', undefined, '');
        bar.show('warn', 'Zahl', undefined, 42);
        eq(container.children.map(row => actionOf(row) === null), [true, true, true], 'ohne Feld, leer oder kein Text: kein Knopf');
        """);

    // allgemeine Aktionsknöpfe { id, label, data } (höchstens drei), Klick → onAction(id, data), Zeile zu.
    [Fact]
    public void Aktionsknöpfe_erscheinen_und_rufen_onAction() => Check("""
        const node = tag => {
          const listeners = {};
          return {
            tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null, hidden: false, type: '',
            setAttribute(k, v) { this.attrs[k] = String(v); },
            append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
            remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
            contains(other) { for (let n = other; n; n = n.parent) if (n === this) return true; return false; },
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          };
        };
        const container = node('div');
        const acted = [];
        const closed = [];
        const bar = createBannerBar(container, { createElement: node, activeElement: null }, {
          onClosed: t => closed.push(t ? t.type : 'ohne'),
          onAction: (id, data) => acted.push([id, data]),
          fold: false,
        });
        const btns = row => row.children.filter(c => c.className.includes('banner__action'));
        bar.show('info', 'Claude plant …', 'session', undefined,
          [{ id: 'keep-cron', label: 'Als Aufgabe behalten', data: 'cron-1' }, { id: 'a', label: 'B', data: 'x' },
           { id: 'c', label: 'C', data: 'y' }, { id: 'd', label: 'D', data: 'z' }, { label: 'ohne id' }]);
        const row = container.children[0];
        eq(btns(row).map(b => [b.tag, b.type, b.textContent]),
           [['button', 'button', 'Als Aufgabe behalten'], ['button', 'button', 'B'], ['button', 'button', 'C']], 'höchstens drei echte Knöpfe');
        eq(btns(row).map(b => b.className), ['button button--primary banner__action', 'button banner__action', 'button banner__action'],
           'nur die erste Aktion ist gefüllt');
        eq(row.children[row.children.length - 1].className, 'icon-button banner__close', '✕ bleibt zuletzt');
        btns(row)[0].fire('click', { detail: 1 });
        eq([acted, container.children.length, closed], [[['keep-cron', 'cron-1']], 0, ['click']], 'Klick: onAction(id, data), Zeile zu, Fokus über onClosed');
        bar.show('info', 'Zwei', undefined, undefined, [{ id: 'k', label: 'K', data: 'd' }]);
        const enter = btns(container.children[0])[0].fire('keydown', { key: 'Enter' });
        eq([acted.length, enter.prevented, container.children.length], [2, true, 0], 'Eingabetaste einmal');
        bar.show('info', 'Ohne', undefined, undefined, undefined);
        eq(btns(container.children[0]).length, 0, 'ohne Aktionen kein Knopf');
        """);

    [Fact]
    public void Knopf_Anzeigen_nur_mit_eingeschalteter_Anzeige() => Check(FakeShow + """
        bar.show('info', 'Neues Artefakt: Plan', 'session', 'art-1');
        bar.showArtifact(false);
        eq(actionOf(container.children[0]).hidden, true, 'Einstellung aus: Knopf verborgen');
        bar.show('info', 'Neues Artefakt: Zwei', 'session', 'art-2');
        eq(actionOf(container.children[1]).hidden, true, 'auch eine neue Zeile');
        bar.showArtifact(true);
        eq(container.children.map(row => actionOf(row).hidden), [false, false], 'wieder an: sichtbar');
        """);

    // Aussehen der Zentrale nur auf Wunsch – Glas, Glyphen der Stufen, unsichtbares
    // „Hinweis:“ und höchstens drei; ohne Optionen bleibt die Leiste des Cockpits wie bisher.
    [Fact]
    public void Aussehen_der_Zentrale_nur_auf_Wunsch() => Check(FakeShow + """
        const box = node('div');
        const look = { rowClass: 'wb-toast wb-glass', symbolClass: 'wb-icon', symbols: { info: '\uE946', warn: '\uE7BA', error: '\uEA39' },
          labelHidden: true, closeText: '\uE711', closeClass: 'wb-iconbtn wb-icon' };
        const central = createBannerBar(box, { createElement: node, activeElement: null }, { onClosed() {}, max: 3, look });
        central.show('error', 'Start gescheitert.');
        const row = box.children[0];
        eq([row.className, row.children.map(c => [c.className, c.textContent])],
          ['banner wb-toast wb-glass', [['banner__symbol wb-icon', '\uEA39'], ['banner__label visually-hidden', 'Fehler:'],
           ['banner__text', 'Start gescheitert.'], ['icon-button banner__close wb-iconbtn wb-icon', '\uE711']]], 'Glas und Glyphen');
        for (let i = 0; i < 4; i++) central.show('warn', 'W' + i);
        eq(box.children.length, 3, 'höchstens drei');
        bar.show('error', 'Cockpit');
        const old = container.children[0];
        eq([old.className, old.children[0].textContent, old.children.map(c => plainWords(c.textContent)), old.children.at(-1).textContent],
           ['banner', '', ['', 'Fehler:', 'Cockpit', ''], ''], 'Cockpit: Symbole der Tabelle ICONS, Stufe unsichtbar');
        """);

    // Den Live-Bereich der Zentrale trägt der
    // Stapel dauerhaft (role="status" in central.html); die Zeilen bauen mit dem Aussehen der Zentrale genau wie im Cockpit – nur
    // Fehler mit role="alert", Hinweise und Warnungen ohne eigene Rolle –, und die Leiste fasst Rolle und aria-live des Stapels
    // nie an.
    [Fact]
    public void Zeilen_der_Zentrale_bauen_wie_im_Cockpit_der_Stapel_traegt_den_Live_Bereich() => Check(FakeShow + """
        globalThis.setTimeout = () => 1;   // notice: die Frist läuft hier nicht ab
        globalThis.clearTimeout = () => {};
        const roles = rows => rows.map(r => [r.dataset.level, r.children.find(c => c.className === 'banner__text').textContent, r.attrs.role ?? null]);
        const BUILT = [['info', 'I', null], ['warn', 'W', null], ['error', 'E', 'alert'], ['info', 'N', null]];
        const fill = b => { b.show('info', 'I'); b.show('warn', 'W'); b.show('error', 'E'); b.notice('N'); };
        const centralStack = node('div');
        centralStack.setAttribute('role', 'status');
        fill(createBannerBar(centralStack, { createElement: node, activeElement: null }, { onClosed() {}, max: 5,
          look: { rowClass: 'wb-toast wb-glass', symbolClass: 'wb-icon', symbols: { info: '', warn: '', error: '' },
            labelHidden: true, closeText: '', closeClass: 'wb-iconbtn wb-icon' } }));
        eq([roles(centralStack.children), centralStack.attrs], [BUILT, { role: 'status' }],
          'Zentrale: Zeilen wie im Cockpit, der Stapel bleibt dauerhaft role="status" ohne aria-live');
        const cockpitStack = node('div');
        cockpitStack.setAttribute('aria-live', 'polite');
        fill(createBannerBar(cockpitStack, { createElement: node, activeElement: null }, { onClosed() {}, fold: false }));
        eq([roles(cockpitStack.children), cockpitStack.attrs], [BUILT, { 'aria-live': 'polite' }],
          'Cockpit unverändert: Stapel aria-live="polite" ohne Rolle, nur Fehler mit role="alert"');
        """);

    // Der Stapel der Hinweise im Cockpit zeigt einen Hinweis – den neuesten der
    // schwersten Stufe –, darunter der Knopf „‹n› weitere“; aufgeklappt stehen alle da, der Knopf heißt „Weniger“.
    private const string FakeFold = """
        let clock = 0;
        const timers = new Map();
        let nextTimer = 1;
        globalThis.setTimeout = (fn, ms) => { const id = nextTimer++; timers.set(id, { fn, at: clock + ms }); return id; };
        globalThis.clearTimeout = id => { timers.delete(id); };
        const advance = ms => {
          clock += ms;
          for (const [id, timer] of [...timers]) if (timer.at <= clock) { timers.delete(id); timer.fn(); }
        };
        const node = tag => {
          const listeners = {};
          return {
            tag, className: '', dataset: {}, attrs: {}, textContent: '', children: [], parent: null, hidden: false, type: '',
            setAttribute(k, v) { this.attrs[k] = String(v); },
            append(...kids) { for (const k of kids) { k.parent = this; this.children.push(k); } },
            insertBefore(k, ref) { k.parent = this; this.children.splice(ref ? this.children.indexOf(ref) : this.children.length, 0, k); },
            remove() { if (this.parent) { this.parent.children.splice(this.parent.children.indexOf(this), 1); this.parent = null; } },
            contains(other) { for (let n = other; n; n = n.parent) if (n === this) return true; return false; },
            addEventListener(t, h) { (listeners[t] ??= []).push(h); },
            fire(t, ev = {}) {
              const e = { type: t, prevented: false, preventDefault() { this.prevented = true; }, ...ev };
              for (const h of listeners[t] ?? []) h(e);
              return e;
            },
          };
        };
        const container = node('div');
        const closed = [];
        const doc = { createElement: node, activeElement: null };
        const bar = createBannerBar(container, doc, { onClosed: t => closed.push(t ? t.type : 'ohne') });
        const rowsOf = () => container.children.filter(c => c.dataset.level);
        const moreOf = () => container.children.find(c => c.className.includes('banner__more')) ?? null;
        const textOf = row => row.children.find(c => c.className === 'banner__text').textContent;
        const shownTexts = () => rowsOf().filter(r => !r.hidden).map(textOf);
        const moreText = () => { const m = moreOf(); return m ? m.children[0].textContent : null; };

        """;

    [Fact]
    public void Faltung_zeigt_den_neuesten_der_schwersten_Stufe() => Check(FakeFold + """
        bar.show('info', 'A');
        bar.show('error', 'B');
        bar.show('info', 'C');
        bar.show('warn', 'D');
        eq(shownTexts(), ['B'], 'sichtbar nur der Fehler');
        const more = moreOf();
        eq([more.tag, more.type, moreText(), more.attrs['aria-expanded'], more.attrs['aria-label'], container.children.at(-1) === more],
           ['button', 'button', '3 weitere', 'false', '3 weitere Hinweise zeigen', true], 'Knopf nach den Zeilen, Name, nicht aufgeklappt');
        more.fire('click', { detail: 1 });
        eq(rowsOf().map(r => [textOf(r), r.hidden]), [['A', false], ['B', false], ['C', false], ['D', false]], 'aufgeklappt: alle in heutiger Folge');
        eq([moreText(), more.attrs['aria-expanded'], more.attrs['aria-label'], closed], ['Weniger', 'true', 'Weitere Hinweise ausblenden', []],
           'Knopf „Weniger“, der Fokus bleibt (kein onClosed)');
        more.fire('keydown', { key: 'Enter' });
        eq([shownTexts(), moreText(), more.attrs['aria-expanded']], [['B'], '3 weitere', 'false'], 'Eingabetaste klappt wieder zu');
        const box2 = node('div');
        const bar2 = createBannerBar(box2, doc, { onClosed() {} });
        bar2.show('info', 'x'); bar2.show('warn', 'y'); bar2.show('info', 'z');
        eq(box2.children.filter(c => c.dataset.level && !c.hidden).map(textOf), ['y'], 'Warnung vor Hinweis');
        """);

    [Fact]
    public void Neuer_Hinweis_bei_offenem_Stapel() => Check(FakeFold + """
        bar.show('info', 'A');
        bar.show('warn', 'B');
        moreOf().fire('click', { detail: 1 });
        bar.show('info', 'C');
        eq([shownTexts(), moreText(), moreOf().attrs['aria-expanded'], container.children.at(-1) === moreOf()], [['A', 'B', 'C'], 'Weniger', 'true', true],
           'aufgeklappt bleibt aufgeklappt, der Knopf bleibt am Ende');
        moreOf().fire('click', { detail: 1 });
        eq([shownTexts(), moreText()], [['B'], '2 weitere'], 'zugeklappt: die Warnung');
        bar.show('info', 'D');
        eq([shownTexts(), moreText()], [['B'], '3 weitere'], 'ein leichterer neuer Hinweis wird nicht sichtbar');
        bar.show('warn', 'E');
        eq([shownTexts(), moreText()], [['E'], '4 weitere'], 'ein gleich schwerer neuer Hinweis wird der sichtbare');
        bar.show('error', 'F');
        eq([shownTexts(), moreText()], [['F'], '4 weitere'], 'ein schwererer ebenso (höchstens fünf, der älteste weicht)');
        """);

    [Fact]
    public void Kurzer_Hinweis_zaehlt_mit_und_verschwindet() => Check(FakeFold + """
        // Fix-Welle, Befund 3 a: kurze Hinweise falten nie und zählen nicht in „‹n› weitere“.
        bar.show('error', 'Startfehler');
        eq(moreOf(), null, 'ein Hinweis: kein Knopf');
        bar.notice('Pfad kopiert.');
        eq([shownTexts(), moreOf()], [['Startfehler', 'Pfad kopiert.'], null], 'der kurze Hinweis steht sichtbar daneben, ohne Knopf');
        advance(NOTICE_MS);
        eq([shownTexts(), moreOf(), rowsOf().length], [['Startfehler'], null, 1], 'nach 3 s wie vorher');
        bar.show('warn', 'W');
        bar.show('info', 'I');
        bar.notice('Relativer Pfad kopiert.');
        eq([shownTexts(), moreText()], [['Startfehler', 'Relativer Pfad kopiert.'], '2 weitere'], 'der Hinweis steht immer da und zählt nicht mit');
        moreOf().fire('click', { detail: 1 });
        eq([shownTexts(), moreText()], [['Startfehler', 'W', 'I', 'Relativer Pfad kopiert.'], 'Weniger'], 'aufgeklappt stehen alle da');
        moreOf().fire('click', { detail: 1 });
        advance(NOTICE_MS);
        eq([shownTexts(), moreText()], [['Startfehler'], '2 weitere'], 'nach 3 s ist der Hinweis weg, die Zahl bleibt');
        """);

    [Fact]
    public void Kurzer_Hinweis_neben_einem_anderen_braucht_keinen_Knopf() => Check(FakeFold + """
        bar.show('info', 'A');
        bar.notice('Pfad kopiert.');
        eq([shownTexts(), moreOf()], [['A', 'Pfad kopiert.'], null], 'ein anderer Hinweis plus ein kurzer: beide da, kein Knopf');
        advance(NOTICE_MS);
        eq([shownTexts(), moreOf()], [['A'], null], 'danach nur A');
        """);

    [Fact]
    public void Fokus_haelt_die_Zeile_sichtbar_bis_er_sie_verlaesst() => Check(FakeFold + """
        const closeOf = row => row.children.find(c => c.className === 'icon-button banner__close');
        bar.show('info', 'A');
        const rowA = rowsOf()[0];
        doc.activeElement = closeOf(rowA);
        bar.show('warn', 'B');
        eq(shownTexts(), ['A', 'B'], 'eine schwerere Zeile kommt dazu: A hat den Fokus und bleibt');
        bar.show('error', 'C');
        eq([shownTexts(), moreText(), closed], [['A', 'C'], '2 weitere', []], 'A hat den Fokus: bleibt sichtbar (Befund 3 b), kein onClosed');
        rowA.fire('focusout', { relatedTarget: closeOf(rowA) });
        eq(shownTexts(), ['A', 'C'], 'der Fokus bleibt innerhalb der Zeile: sie bleibt');
        doc.activeElement = moreOf();
        rowA.fire('focusout', { relatedTarget: moreOf() });
        eq([shownTexts(), moreText(), doc.activeElement === moreOf()], [['C'], '2 weitere', true], 'Fokus weg: verborgen, der Fokus bleibt, wo der Nutzer ihn setzte');
        // Wird eine Zeile mit Fokus wirklich entfernt (volle Liste), übernimmt der Knopf den Fokus.
        const box = node('div');
        const full = createBannerBar(box, doc, { onClosed: t => closed.push('box') });
        for (const t of ['a', 'b', 'c', 'd', 'e']) full.show('info', t);
        const first = box.children.find(c => c.dataset.level);
        doc.activeElement = closeOf(first);
        let focusedMore = 0;
        box.children.find(c => c.className.includes('banner__more')).focus = () => { focusedMore++; };
        full.show('warn', 'f');
        eq([focusedMore, first.parent], [1, null], 'Zeile entfernt: der Knopf „weitere“ übernimmt den Fokus');
        """);

    [Fact]
    public void Zugeklappt_verborgene_Zeile_wird_angesagt() => Check(FakeFold + """
        const closeOf = row => row.children.find(c => c.className === 'icon-button banner__close');
        const announceOf = () => container.children.find(c => c.className.includes('banner__announce')) ?? null;
        bar.show('info', 'A');
        bar.show('error', 'B');
        eq(announceOf(), null, 'die Zeile B ist sichtbar: keine Ansage');
        bar.show('info', 'C <b>x</b>');
        const note = announceOf();
        eq([note !== null, note.className.includes('visually-hidden'), note.textContent, container.children.at(-1) === moreOf()],
           [true, true, 'Weiterer Hinweis: C <b>x</b>', true], 'C kommt verborgen hinzu: verborgener Ansagetext, nur als Text; der Knopf bleibt der letzte');
        moreOf().fire('click', { detail: 1 });
        bar.show('info', 'D');
        eq(note.textContent, 'Weiterer Hinweis: C <b>x</b>', 'aufgeklappt ist D sichtbar: keine neue Ansage');
        for (const row of rowsOf()) closeOf(row).fire('click', { detail: 1 });
        eq([container.children.length, announceOf()], [0, null], 'ohne Zeilen bleibt nichts im Stapel (.banner-stack:empty)');
        """);

    [Fact]
    public void Ohne_Faltung_kein_Ansagetext_und_nichts_verborgen() => Check(FakeFold + """
        const look = { rowClass: 'wb-toast wb-glass', symbolClass: 'wb-icon', symbols: { info: '', warn: '', error: '' },
          labelHidden: true, closeText: '', closeClass: 'wb-iconbtn wb-icon' };
        const box = node('div');
        const central = createBannerBar(box, doc, { onClosed() {}, max: 5, look, fold: false });
        central.show('error', 'E'); central.show('info', 'I'); central.show('warn', 'W'); central.notice('N');
        eq([box.children.length, box.children.every(r => !r.hidden && r.className.includes('banner') && !r.className.includes('announce'))], [4, true],
           'Zentrale: vier Zeilen sichtbar, kein Ansagetext, kein Knopf');
        """);

    [Fact]
    public void Ein_Hinweis_ohne_Knopf_weitere() => Check(FakeFold + """
        bar.show('info', 'A');
        eq([moreOf(), shownTexts()], [null, ['A']], 'genau ein Hinweis: kein Knopf');
        bar.show('info', 'B');
        const more = moreOf();
        eq([shownTexts(), moreText()], [['B'], '1 weitere'], 'zwei: der neueste, ein Knopf');
        const closeOf = row => row.children.find(c => c.className === 'icon-button banner__close');
        doc.activeElement = more;
        closeOf(rowsOf()[1]).fire('click', { detail: 1 });
        eq([moreOf(), shownTexts(), closed.slice().sort()], [null, ['A'], ['click', 'ohne']],
           'bleibt einer, geht der Knopf; lag der Fokus darauf, geht er über onClosed in die aktive Ansicht');
        """);

    [Fact]
    public void Stufen_mit_Symbol_und_verstecktem_Etikett() => Check(FakeFold + """
        eq(BANNER_ICONS, { info: 'info', warn: 'warn', error: 'error' }, 'Namen in ICONS');
        for (const [level, glyph, word] of [['info', '', 'Hinweis:'], ['warn', '', 'Warnung:'], ['error', '', 'Fehler:']]) {
          const box = node('div');
          const one = createBannerBar(box, doc, { onClosed() {}, onAction() {} });
          one.show(level, 'Text ' + level, undefined, undefined,
            [{ id: 'a', label: 'Einschalten' }, { id: 'b', label: 'Nicht mehr fragen' }, { id: 'c', label: 'Ausblenden' }]);
          const row = box.children[0];
          const [symbol, label, text] = row.children;
          eq([symbol.className, symbol.textContent, symbol.attrs['aria-hidden'], label.className, label.textContent, text.textContent],
             ['banner__symbol', glyph, 'true', 'banner__label visually-hidden', word, 'Text ' + level], 'Symbol und verstecktes Etikett ' + level);
          const buttons = row.children.filter(c => c.className.includes('banner__action'));
          eq(buttons.map(b => [b.textContent, b.className]),
             [['Einschalten', 'button button--primary banner__action'], ['Nicht mehr fragen', 'button button--text banner__action'],
              ['Ausblenden', 'button button--text banner__action']], 'erste Aktion gefüllt, ausblendende Aktionen als Textknopf');
          const close = row.children.at(-1);
          eq([close.className, close.textContent, close.attrs['aria-label'], close.title], ['icon-button banner__close', '', 'Hinweis schließen', 'Schließen'],
             'Schließen mit dem Symbol close');
        }
        """);

    [Fact]
    public void Erste_Aktion_ohne_Textknopf_ist_gefuellt() => Check(FakeFold + """
        const box = node('div');
        const one = createBannerBar(box, doc, { onClosed() {}, onAction() {} });
        one.show('info', 'Text', undefined, undefined,
          [{ id: 'a', label: 'Ausblenden' }, { id: 'b', label: 'Einschalten' }, { id: 'c', label: 'Weiter' }]);
        const buttons = box.children[0].children.filter(c => c.className.includes('banner__action'));
        eq(buttons.map(b => [b.textContent, b.className]),
           [['Ausblenden', 'button button--text banner__action'], ['Einschalten', 'button button--primary banner__action'],
            ['Weiter', 'button banner__action']], 'die erste Aktion, die kein Textknopf ist, ist gefüllt; sonst keine');
        """);

    [Fact]
    public void Zentrale_faltet_nicht_und_sieht_aus_wie_bisher() => Check(FakeFold + """
        const look = { rowClass: 'wb-toast wb-glass', symbolClass: 'wb-icon', symbols: { info: '', warn: '', error: '' },
          labelHidden: true, closeText: '', closeClass: 'wb-iconbtn wb-icon' };
        const box = node('div');
        const central = createBannerBar(box, doc, { onClosed() {}, max: 3, look, fold: false });
        central.show('error', 'E'); central.show('warn', 'W'); central.show('info', 'I');
        eq([box.children.map(r => [r.className, r.hidden]), box.children.some(c => c.className.includes('banner__more'))],
           [[['banner wb-toast wb-glass', false], ['banner wb-toast wb-glass', false], ['banner wb-toast wb-glass', false]], false], 'drei Zeilen, keine Faltung');
        eq(box.children[0].children.map(c => c.className), ['banner__symbol wb-icon', 'banner__label visually-hidden', 'banner__text', 'icon-button banner__close wb-iconbtn wb-icon'],
           'Klassen der Zentrale unverändert');
        eq(box.children[0].children.at(-1).textContent, '', 'Schließzeichen der Zentrale');
        const plain = node('div');
        const off = createBannerBar(plain, doc, { onClosed() {}, fold: false });
        off.show('info', 'A'); off.show('info', 'B');
        eq([plain.children.length, plain.children.every(r => !r.hidden)], [2, true], 'fold: false im Cockpit: beide sichtbar, kein Knopf');
        const one = node('div');
        const line = createBannerBar(one, doc, { onClosed() {}, oneLine: true });
        line.show('info', 'A'); line.show('info', 'B');
        eq(one.children.length, 2, 'eine Zeile im Kopf der Anzeige: ohne Knopf (die Regel dort zeigt nur die neueste)');
        """);

    // Stufen, Knöpfe, Faltung und Ansage englisch; ausblendende Aktionen heißen englisch „Don't ask again“
    // und „Hide“ (Textknopf), nach Sprache des Moduls.
    [Fact]
    public void Leiste_englisch() => JsModule.LoadWithQuery("?lang=en", "banner-bar.js", "icons.js").Check(FakeFold + """
        eq([bannerView('error').label, bannerView('warn').label, bannerView('info').label], ['Error', 'Warning', 'Notice'], 'Stufen');
        bar.show('info', 'A');
        bar.show('error', 'B');
        bar.show('info', 'C');
        bar.show('warn', 'D');
        const more = moreOf();
        eq([moreText(), more.attrs['aria-label']], ['3 more', 'Show 3 more notices'], 'Knopf zugeklappt');
        more.fire('click', { detail: 1 });
        eq([moreText(), more.attrs['aria-label']], ['Less', 'Hide the other notices'], 'aufgeklappt');
        const row = rowsOf()[0];
        const close = row.children.at(-1);
        eq([close.attrs['aria-label'], close.title, row.children[1].textContent], ['Close notice', 'Close', 'Notice:'], 'Schließen und Stufe');
        const box = node('div');
        const one = createBannerBar(box, doc, { onClosed() {}, onAction() {}, onShowArtifact() {}, onShowInCentral() {} });
        one.show('info', 'Text', undefined, 'art-1',
          [{ id: 'b', label: "Don't ask again" }, { id: 'c', label: 'Hide' }, { id: 'd', label: 'Ausblenden' }]);
        const buttons = box.children[0].children.filter(c => c.className.includes('banner__action'));
        eq(buttons.map(b => [b.textContent, b.className]),
           [['Show', 'button button--primary banner__action'], ['In the Hub', 'button banner__action'],
            ["Don't ask again", 'button button--text banner__action'], ['Hide', 'button button--text banner__action'],
            ['Ausblenden', 'button banner__action']], 'Knöpfe englisch, Textknöpfe nach der Sprache');
        """);
}
