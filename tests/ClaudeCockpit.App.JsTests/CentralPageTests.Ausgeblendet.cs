// CentralPageTests.Ausgeblendet.cs – Tests für „Projekt ausblenden“ und „Wieder einblenden“ auf der Seite der Zentrale
// Zweck: Teilklasse von CentralPageTests. Menü der Zeile, „Weitere Aktionen“ und die Seite mit fehlendem Ordner bieten je Projekt genau eine
//        der beiden Aktionen, bei offener Sitzung gesperrt mit Grund; ausgeblendet wird über central-hide, zurück über central-unhide. Danach
//        stehen Auswahl und Fokus dort, wo der Entwurf sie verlangt.
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralPageTests
{
    private const string Hide = """
        const ALPHA = 'C:\\Projekte\\Alpha', GAMMA = 'E:\\Gamma';
        const pA = 'p:c:\\projekte\\alpha', pB = 'p:d:\\beta', pG = 'p:e:\\gamma';
        const project = (f = {}) => ({ key: pA, cwd: ALPHA, name: 'Alpha', exists: true, sessions: [], hidden: false, open: false, ...f });
        const menuOf = (f = {}) => rowMenuItems({ kind: 'project', project: project(f) }, { canStart: true, latest: null });
        const ids = m => m.items.map(i => i.id ?? i.kind);

        """;

    [Fact]
    public void Menue_eines_Projekts_blendet_aus_und_wieder_ein() => Check(Hide + """
        const menu = menuOf();
        eq(ids(menu), ['new', 'continue-last', 'separator', 'reveal', 'separator', 'hide'], 'auch ohne Ordnerliste: am Ende „Projekt ausblenden“');
        const hide = menu.items.find(i => i.id === 'hide');
        eq([hide.label, hide.hint, hide.shortcut, hide.disabled, hide.title], ['Projekt ausblenden', 'Entf', 'Delete', false, ''], 'Eintrag');
        eq(menu.actions.get('hide').message, { type: 'central-hide', fields: { cwd: ALPHA } }, 'Nachricht');
        const locked = menuOf({ open: true }).items.find(i => i.id === 'hide');
        eq([locked.disabled, locked.title], [true, 'Dort ist noch eine Sitzung offen.'], 'offene Sitzung: gesperrt mit Grund');
        const hidden = menuOf({ hidden: true });
        eq(ids(hidden), ['new', 'continue-last', 'separator', 'reveal', 'separator', 'unhide'], 'ausgeblendet: statt dessen „Wieder einblenden“');
        const unhide = hidden.items.find(i => i.id === 'unhide');
        eq([unhide.label, unhide.hint, unhide.shortcut, unhide.disabled], ['Wieder einblenden', '', '', false], 'Eintrag ohne Taste');
        eq(hidden.actions.get('unhide').message, { type: 'central-unhide', fields: { cwd: ALPHA } }, 'Nachricht');
        eq([ids(menuOf({ exists: false })), ids(menuOf({ exists: false, hidden: true }))], [['hide'], ['unhide']], 'fehlender Ordner: nur das');
        eq(ids(menuOf({ cwd: null })).filter(id => id === 'hide' || id === 'unhide'), [], 'Ordner unbekannt: keines von beiden');
        """);

    [Fact]
    public void Aktionen_der_Projektseite_tragen_dasselbe() => Check(Hide + """
        const acts = f => projectActions(project(f), null, { canStart: true }).map(a => a.act);
        eq([acts({}), acts({ hidden: true }), acts({ cwd: null })],
          [['new', 'continue-last', 'reveal', 'more'], ['new', 'continue-last', 'reveal', 'more'], ['new', 'continue-last', 'reveal']],
          '„Weitere Aktionen“ an jedem Projekt mit Ordner');
        eq([acts({ exists: false }), acts({ exists: false, hidden: true })], [['hide', 'open-folder'], ['unhide', 'open-folder']], 'fehlender Ordner');
        const missing = projectActions(project({ exists: false, open: true }), null, { canStart: true })[0];
        eq([missing.act, missing.reason], ['hide', 'Dort ist noch eine Sitzung offen.'], 'fehlender Ordner mit offener Sitzung: gesperrt');
        """);

    [Fact]
    public void Menue_englisch() => CheckPageEn(Hide + """
        eq([menuOf({ open: true }), menuOf({ hidden: true })].map(m => { const i = m.items[m.items.length - 1]; return [i.label, i.hint, i.title]; }),
          [['Hide project', 'Del', 'A session is still open there.'], ['Show again', '', '']], 'Beschriftung, Taste und Grund');
        """);

    // ---------- Seite ----------

    /// <summary>Zwei ruhige Projekte (Gamma, Delta) neben Alpha und Beta mit offener Sitzung; begin() mit gelesener Liste der Läufe.</summary>
    private const string HidePage = Three + """
        focusEvents = true;
        const GAMMA = 'E:\\Gamma', DELTA = 'F:\\Delta';
        const pA = 'p:c:\\projekte\\alpha', pG = 'p:e:\\gamma', pD = 'p:f:\\delta', OLD = G(5), OLDER = G(6), NIGHT = G(7);
        const quiet = () => [...three(), row(OLD, { cwd: GAMMA, lastActivity: iso(-9000), title: 'Gamma alt' }),
          row(OLDER, { cwd: DELTA, lastActivity: iso(-9900), title: 'Delta alt' })];
        const hid = (...paths) => ({ hidden: paths.map(path => ({ path, hiddenAt: iso(-60) })) });
        const night = { sessionId: NIGHT, taskId: 'c0000001', runId: 'r-1', name: 'Nachtbericht', folder: GAMMA, started: iso(-5400), ended: iso(-5300),
          state: 'done', costUsd: 0.1, seen: true };
        const begin = (f = {}, runs = []) => { open(); config(); host('central-task-runs', { runs, error: null }); state(quiet(), f); };
        const click = key => rowEl(key).fire('click', { detail: 1 });
        const expand = key => { if (rowEl(key).getAttribute('aria-expanded') === 'false') { rowEl(key).focus(); press(rowEl(key), 'ArrowRight'); } };
        const del = (key, f) => { rowEl(key).focus(); press(rowEl(key), 'Delete', f); };
        const focusKey = () => document.activeElement?.dataset?.key ?? null;
        const chosen = () => [items().filter(n => n.getAttribute('aria-selected') === 'true').map(n => n.dataset.key), view().dataset.key ?? view().dataset.view];
        const ALL = { type: 'central-select', scope: 'all' };
        const menuEl = () => document.getElementById('central-menu');
        const entries = () => walk(menuEl(), n => n.getAttribute('role') === 'menuitem');
        const names = () => entries().map(n => text(n, 'context-menu__label'));
        const entry = name => entries().find(n => text(n, 'context-menu__label') === name);
        const menuAt = key => { rowEl(key).focus(); press(rowEl(key), 'ContextMenu'); };

        """;

    [Fact]
    public void Entf_am_gewaehlten_Projekt_blendet_aus_und_waehlt_Alle_Projekte() => Check(HidePage + """
        begin();
        click(pG);
        del(pG);
        press(rowEl(pG), 'Delete', { repeat: true });
        eq([count('central-hide'), last('central-hide')], [1, { type: 'central-hide', cwd: GAMMA }], 'genau eine Nachricht');
        eq([view().dataset.view, last('central-select')], ['all', ALL], 'Auswahl „Alle Projekte“');
        state(quiet(), hid(GAMMA));
        eq([rowEl(pG) === null, rowEl('hidden') !== null, focusKey(), chosen()[0]], [true, true, pD, ['all']], 'weg, unten die Zeile, der Fokus auf der nächsten Zeile');
        const before = sent().length;
        del(pA);
        eq(sent().length, before, 'offene Sitzung: nichts');
        onlyAllowed();
        """);

    [Fact]   // „oder eine seiner Sitzungen“, auch ein Lauf darin
    public void Gewaehlte_Sitzung_oder_Lauf_darin_waehlt_Alle_Projekte() => Check(HidePage + """
        begin({}, [night]);
        for (const [key, id] of [['s:' + OLD, OLD], ['r:' + NIGHT, NIGHT]]) {
          expand(pG);
          expand('t:e:\\gamma');
          click(key);
          eq(last('central-select'), { type: 'central-select', scope: 'session', key: id }, key + ': gewählt');
          del(pG);
          eq([view().dataset.view, last('central-select')], ['all', ALL], key + ': danach „Alle Projekte“');
        }
        eq(count('central-hide'), 2, 'je Druck eine Nachricht');
        """);

    [Fact]
    public void Andere_Auswahl_bleibt_beim_Ausblenden() => Check(HidePage + """
        begin();
        click('s:' + PAST);
        const before = count('central-select');
        menuAt(pG);
        entry('Projekt ausblenden').fire('click', { detail: 1 });
        state(quiet(), hid(GAMMA));
        eq([last('central-hide'), count('central-select'), chosen()], [{ type: 'central-hide', cwd: GAMMA }, before, [['s:' + PAST], 's:' + PAST]],
          'Kontextmenü: ausgeblendet, die gewählte Sitzung eines anderen Projekts bleibt');
        """);

    [Fact]
    public void Kontextmenue_sperrt_bei_offener_Sitzung_und_blendet_wieder_ein() => Check(HidePage + """
        begin(hid(GAMMA));
        menuAt(pA);
        const locked = entry('Projekt ausblenden');
        eq([locked.getAttribute('aria-disabled'), locked.getAttribute('title')], ['true', 'Dort ist noch eine Sitzung offen.'], 'gesperrt mit Grund');
        locked.fire('click', { detail: 1 });
        press(document.activeElement, 'Escape');
        eq(count('central-hide'), 0, 'gesperrt schickt nichts');
        expand('hidden');
        click(pG);
        const selects = count('central-select');
        menuAt(pG);
        eq([names().includes('Projekt ausblenden'), names().slice(-1)], [false, ['Wieder einblenden']], 'ausgeblendet: nur zurück');
        entry('Wieder einblenden').fire('click', { detail: 1 });
        eq([count('central-unhide'), last('central-unhide')], [1, { type: 'central-unhide', cwd: GAMMA }], 'genau eine Nachricht');
        state(quiet());
        eq([rowEl('hidden') === null, chosen(), count('central-select')], [true, [[pG], 'project'], selects], 'wieder da, die Auswahl bleibt');
        onlyAllowed();
        """);

    [Fact]   // „Weitere Aktionen“ bietet dasselbe wie die Zeile
    public void Weitere_Aktionen_blendet_aus_und_wieder_ein() => Check(HidePage + """
        begin();
        const more = () => { act('more').fire('click', { detail: 1 }); return entries().map(n => [text(n, 'context-menu__label'), n.getAttribute('aria-disabled'),
          n.getAttribute('aria-keyshortcuts'), n.getAttribute('title')]); };
        click(pA);
        eq(more(), [['Projekt ausblenden', 'true', 'Delete', 'Dort ist noch eine Sitzung offen.']], 'offene Sitzung: gesperrt mit Grund');
        press(document.activeElement, 'Escape');
        click(pG);
        eq(more(), [['Projekt ausblenden', null, 'Delete', null]], 'ein Projekt nur aus Sitzungen');
        entry('Projekt ausblenden').fire('click', { detail: 1 });
        eq([count('central-hide'), last('central-hide'), view().dataset.view], [1, { type: 'central-hide', cwd: GAMMA }, 'all'], 'ausgeblendet, „Alle Projekte“');
        state(quiet(), hid(GAMMA));
        expand('hidden');
        click(pG);
        eq(more(), [['Wieder einblenden', null, null, null]], 'ausgeblendet');
        entry('Wieder einblenden').fire('click', { detail: 1 });
        eq([count('central-unhide'), last('central-unhide'), chosen()], [1, { type: 'central-unhide', cwd: GAMMA }, [[pG], 'project']], 'zurück, die Seite bleibt');
        onlyAllowed();
        """);

    [Fact]   // die Übersicht rechnet wie die Liste
    public void Uebersicht_zaehlt_ohne_Ausgeblendete() => Check(HidePage + """
        const chips = () => byClass(view(), 'wb-chip__text').map(n => n.textContent);
        begin();
        eq(chips(), ['4 Projekte', '5 Sitzungen insgesamt'], 'alle');
        state(quiet(), hid(GAMMA, DELTA));
        eq(chips(), ['2 Projekte', '3 Sitzungen insgesamt'], 'ohne die beiden');
        const later = [...quiet(), row(NIGHT, { cwd: GAMMA, lastActivity: iso(-30), title: 'Neu' })];
        state(later, hid(GAMMA, DELTA));
        eq(chips(), ['3 Projekte', '5 Sitzungen insgesamt'], 'eine spätere Sitzung holt Gamma zurück');
        host('central-task-runs', { runs: [{ ...night, started: iso(-40), ended: iso(-30) }], error: null });
        eq([chips(), rowEl(pG) === null], [['2 Projekte', '3 Sitzungen insgesamt'], true], 'dieselbe Kennung als Lauf nicht, Liste und Übersicht gleich');
        """);

    [Fact]   // die Bereiche zeigen ein gewähltes ausgeblendetes Projekt wie jedes andere
    public void Bereich_Dateien_kennt_das_ausgeblendete_Projekt() => Check(HidePage + """
        const gone = f => ({ folders: [folder(GAMMA, { exists: false })], ...f });
        const button = () => walk(byId('central-files'), n => n.tagName === 'BUTTON' && n.textContent === 'Projekt ausblenden')[0];
        begin(gone(hid(GAMMA)));
        expand('hidden');
        click(pG);
        eq(byId('central-tab-files').getAttribute('aria-disabled') === 'true', false, 'der Reiter ist frei');
        byId('central-tab-files').fire('click', { detail: 1 });
        eq(button().hidden, true, 'schon ausgeblendet: kein Knopf');
        state(quiet(), gone());
        eq(button().hidden, false, 'Ordner fehlt: „Projekt ausblenden“');
        button().fire('click', { detail: 1 });
        eq([count('central-hide'), last('central-hide'), chosen()[0]], [1, { type: 'central-hide', cwd: GAMMA }, ['all']], 'ausgeblendet, „Alle Projekte“');
        """);

    [Fact]   // Hinweis „Alle Projekte“ der Anleitung: braucht ein Projekt, das zu sehen ist
    public void Anleitung_zaehlt_nur_sichtbare_Projekte() => Check(HidePage + GuideRig + """
        open();
        guideOn();
        host('central-task-runs', { runs: [], error: null });
        state([]);
        fail();
        const n = requests().length;
        const only = [row(OLD, { cwd: GAMMA, lastActivity: iso(-9000) })];
        state(only, hid(GAMMA));
        eq(requests().length, n, 'nur Ausgeblendetes: kein Hinweis');
        state(only);
        eq(requests().length, n + 1, 'das erste sichtbare Projekt löst ihn aus');
        """);
}
