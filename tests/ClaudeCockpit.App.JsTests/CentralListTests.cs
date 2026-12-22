// CentralListTests.cs – Tests für central-list.js
// Zweck: Die Liste der Zentrale mit dem gemeinsamen Schein-DOM (AgentWindowDom.FakeDom) ohne Fenster: Aufbau als Baum, „Alle Projekte“, Projekte mit Ordnerliste, höchstens 5 Sitzungen und „n weitere zeigen“, „Ordner
//        unbekannt“, „Nach Zeit“ mit Tagesgruppen; der rollende tabindex und die Tastatur nach 6.17 (↑ ↓ Pos1 Ende wählen,
//        → ← klappen, Enter = onActivate ohne Wiederholung, Entf nur für Ordner der Liste, Kontextmenütaste); Bildlauf nur
//        über scrollWithin, nie scrollIntoView; ein neuer Stand verliert weder Fokus noch Bildlauf und meldet keine Auswahl, die Auswahl folgt einem Cockpit von pid:‹pid› zu seiner
//        Kennung; Maus über der Liste oder offenes Menü halten die Anordnung (Neues hinten); leere Zustände mit Textknopf,
//        Laden mit Platzhaltern; das Entprellen von central-select (200 ms bei Tasten, sofort beim Klick). Dazu der
//        Quelltext von central-format.js und central-list.js ohne innerHTML und scrollIntoView. Zeitzone der Engine
//        Europe/Berlin; „jetzt“ ist Fr 20.11.2026 15:05 Ortszeit.
//        Lage-Marken (data-lage, gefüllt/umrandet, Tooltip, Wort im Namen, Ort in der Zeile), Zeile
//        „Nebeneinander“ nur ab zwei Spalten, Strg+Klick und Strg+Leertaste (onSideToggle, ohne Wiederholung, Pfeile nie),
//        Eingabe und Kontextmenü an „Nebeneinander“.
// Stand: 2026-12-22
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralListTests
{
    private static void Run(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-list.js", "central-format.js")
            .Check(AgentWindowDom.FakeDom + Rig + body);

    /// <summary>Zeilen und Ordner wie vom Host, die Liste und ihre Rückrufe.</summary>
    private const string Rig = """
        const L = (y, mo, d, h = 12, mi = 0) => new Date(y, mo - 1, d, h, mi).getTime();
        const at = (...a) => new Date(L(...a)).toISOString();
        const T0 = L(2026, 11, 20, 15, 5);
        const row = (id, f = {}) => ({ sessionId: id, source: 'past', open: 'notOpen', cwd: 'C:\\Projekte\\Alpha', title: 'Titel ' + id,
          state: 'ended', waitingFor: null, lastActivity: at(2026, 11, 20, 10, 0), pid: null, context: null, model: null,
          effort: null, backgroundId: null, endHint: null, attached: false, ...f });
        const folder = (path, f = {}) => ({ path, name: path.split('\\').pop(), branch: null, lastUsed: at(2026, 11, 19, 10, 0), exists: true, ...f });
        const ALPHA = 'C:\\Projekte\\Alpha', BETA = 'D:\\Beta', DELTA = 'G:\\Delta', GAMMA = 'E:\\Gamma';
        const pA = 'p:c:\\projekte\\alpha', pB = 'p:d:\\beta', pD = 'p:g:\\delta', pG = 'p:e:\\gamma', mA = 'm:c:\\projekte\\alpha';
        const sessions = () => [
          row('a-wait', { source: 'cockpit', state: 'waiting', open: 'inCockpit', pid: 4711, waitingFor: 'permission',
            lastActivity: at(2026, 11, 20, 14, 40), context: { used: 62000, size: 200000 }, title: 'Kontaktformular absichern' }),
          row('a-p1', { lastActivity: at(2026, 11, 19, 9) }),
          row('a-p2', { lastActivity: at(2026, 11, 18, 9) }),
          row('a-p3', { lastActivity: at(2026, 11, 17, 9) }),
          row('a-p4', { lastActivity: at(2026, 11, 16, 9) }),
          row('a-p5', { lastActivity: at(2026, 11, 15, 9) }),
          row('a-p6', { lastActivity: at(2026, 11, 14, 9) }),
          row('b-run', { cwd: BETA, source: 'cockpit', state: 'working', open: 'inCockpit', pid: 5120, title: 'Zentrale bauen',
            lastActivity: at(2026, 11, 20, 14, 2), context: { used: 310000, size: 1000000 } }),
          row('b-past', { cwd: BETA, lastActivity: at(2026, 11, 10, 9) }),
          row('d-past', { cwd: DELTA, lastActivity: at(2026, 11, 20, 11, 0) }),
          row('o1', { cwd: null, lastActivity: at(2026, 11, 1, 9) }),
        ];
        const folders = () => [folder(ALPHA, { branch: 'main' }), folder(GAMMA, { exists: false, lastUsed: at(2026, 11, 19, 8) })];
        const view = (list, f = {}) => ({ sessions: list, folders: [], selected: null, mode: 'project',
          filter: { query: '', period: 'all', onlyActive: false }, now: T0, ...f });
        const calls = [];
        function rig(options = {}) {
          const root = node('div', 'list', 'wb-list');
          body.append(root);
          const list = createCentralList(root, Object.assign({
            onSelect: (key, info) => calls.push(['select', key, info.source, info.changed]),
            onActivate: key => calls.push(['activate', key]),
            onContext: (key, info, place) => calls.push(['context', key, place.via]),
            onHide: key => calls.push(['hide', key]),
            onEmptyAction: id => calls.push(['empty', id]),
          }, options));
          return { root, list, tree: one(root, 'wb-tree') };
        }
        const items = tree => tree.children.filter(n => n.getAttribute('role') === 'treeitem');
        const keysOf = tree => items(tree).map(n => n.dataset.key);
        const stop = tree => items(tree).filter(n => n.getAttribute('tabindex') === '0').map(n => n.dataset.key);
        const rowEl = (tree, k) => items(tree).find(n => n.dataset.key === k);
        const press = (target, key, f = {}) => target.fire('keydown', { key, ...f });
        const focused = () => document.activeElement.dataset.key ?? null;

        """;

    [Fact]
    public void Baum_nach_Projekt_mit_Ordnerliste_fuenf_Sitzungen_und_Ordner_unbekannt() => Run("""
        const { list, tree: t } = rig();
        list.update(view(sessions(), { folders: folders() }));
        eq([t.getAttribute('role'), t.getAttribute('aria-label'), t.getAttribute('aria-busy')], ['tree', 'Projekte und Sitzungen', 'false'], 'Baum');
        eq(keysOf(t), ['all', pA, 's:a-wait', 's:a-p1', 's:a-p2', 's:a-p3', 's:a-p4', mA, pB, 's:b-run', 's:b-past', pD, pG, 's:o1'],
          'wartend, laufend, dann nach Zeit; offene Projekte aufgeklappt; höchstens 5 Sitzungen; Ordner unbekannt am Ende');
        const aria = k => { const n = rowEl(t, k); return [n.getAttribute('aria-level'), n.getAttribute('aria-posinset'), n.getAttribute('aria-setsize')]; };
        eq([aria('all'), aria(pA), aria('s:a-wait'), aria(mA), aria(pB), aria('s:b-past'), aria(pG), aria('s:o1')],
          [['1', '1', '6'], ['1', '2', '6'], ['2', '1', '6'], ['2', '6', '6'], ['1', '3', '6'], ['2', '2', '2'], ['1', '5', '6'], ['1', '6', '6']],
          'Ebene, Stelle und Zahl der Geschwister');
        eq([pA, pB, pD, pG].map(k => rowEl(t, k).getAttribute('aria-expanded')), ['true', 'true', 'false', null],
          'aria-expanded; ein Projekt ohne Sitzung ist ein Blatt');
        eq([one(rowEl(t, pD), 'wb-chev').hidden, one(rowEl(t, pG), 'wb-chev').hidden], [false, true], 'Pfeil nur mit Sitzungen');
        eq(rowEl(t, 'all').getAttribute('aria-selected'), 'true', 'Alle Projekte ist gewählt');
        eq(stop(t), ['all'], 'genau ein Tab-Halt');
        eq([text(rowEl(t, 'all'), 'wb-row__title'), text(rowEl(t, 'all'), 'wb-row__count')], ['Alle Projekte', '11 Sitzungen'], 'Alle Projekte');
        const groupEl = t.children.find(n => n.className === 'wb-group');
        eq([groupEl.getAttribute('role'), groupEl.textContent, t.children.indexOf(groupEl) === t.children.indexOf(rowEl(t, 's:o1')) - 1],
          ['presentation', 'Ordner unbekannt', true], 'Gruppe vor den Sitzungen ohne Ordner');
        const alpha = rowEl(t, pA);
        eq([text(alpha, 'wb-row__name'), text(alpha, 'wb-row__branch'), text(alpha, 'wb-row__time'), alpha.getAttribute('title')],
          ['Alpha', 'main', '14:40', ALPHA], 'Projekt aufgeklappt: Branch, Zeit, voller Pfad im Tooltip');
        eq(alpha.getAttribute('aria-label'), 'Alpha, Projekt, 7 Sitzungen, 1 wartet, Branch main', 'Name des Projekts');
        const gamma = rowEl(t, pG);
        eq([gamma.className.includes('wb-row--missing'), text(gamma, 'wb-row__miss'), gamma.getAttribute('aria-label')],
          [true, 'nicht gefunden', 'Gamma, Projekt, 0 Sitzungen, Ordner nicht gefunden'], 'fehlender Ordner');
        eq([text(rowEl(t, mA), 'wb-row__label'), rowEl(t, mA).className.includes('wb-row--more')], ['2 weitere zeigen', true], 'n weitere zeigen');
        """);

    [Fact]
    public void Zeilen_einer_Sitzung_mit_Zustand_Marke_Kontext_und_Namen() => Run("""
        const { list, tree } = rig();
        const extra = [row('t1', { cwd: BETA, source: 'terminal', state: 'idle', open: 'elsewhere', title: 'Im Terminal', lastActivity: at(2026, 11, 20, 13, 0) })];
        list.update(view(sessions().concat(extra), { folders: folders() }));
        const wait = rowEl(tree, 's:a-wait');
        eq([wait.getAttribute('aria-label'), text(wait, 'wb-row__title'), text(wait, 'wb-row__state'), text(wait, 'wb-row__time'), wait.getAttribute('title')],
          ['Kontaktformular absichern, wartet seit 14:40, Kontext 31 Prozent', 'Kontaktformular absichern', 'wartet', '14:40', 'Kontaktformular absichern'],
          'Name, Titel, Zustandswort, Zeit, Tooltip');
        eq(one(wait, 'wb-row__icon').className, 'wb-row__icon wb-st--waiting', 'Zustandsfarbe über die Klasse');
        eq([one(wait, 'wb-icon').textContent, one(wait, 'wb-icon').getAttribute('aria-hidden')], ['\uEA8F', 'true'], 'Symbol versteckt');
        const ctx = one(wait, 'wb-ctx');
        eq([ctx.getAttribute('aria-hidden'), ctx.style.getPropertyValue('--wb-pct'), ctx.className], ['true', '31%', 'wb-ctx'], 'Kontextbalken');
        const run = rowEl(tree, 's:b-run');
        eq([one(run, 'wb-icon--spin') !== undefined, one(wait, 'wb-icon--spin')], [true, undefined], 'nur „läuft“ dreht sich');
        eq(text(run, 'wb-row__state'), 'läuft', 'Wort');
        const term = rowEl(tree, 's:t1');
        eq([term.getAttribute('aria-label'), one(term, 'wb-mark').getAttribute('title'), one(term, 'wb-mark').hidden, text(one(term, 'wb-mark'), 'wb-icon'),
          one(term, 'wb-ctx').hidden, one(wait, 'wb-mark').hidden],
          ['Im Terminal, ruhig seit 13:00, Terminal', 'Läuft in einem anderen Programm', false, '\uE756', true, true], 'Marke nur als Symbol, Wort im Namen');
        eq(rowEl(tree, 's:a-p1').getAttribute('aria-label'), 'Titel a-p1, früher, zuletzt gestern 09:00', 'frühere Sitzung');
        eq(rowEl(tree, 's:o1').getAttribute('aria-label'), 'Titel o1, früher, zuletzt 01.11. 09:00, Ordner unbekannt', 'ohne Ordner');
        eq([rowEl(tree, 's:o1').className.includes('wb-row--flat'), text(rowEl(tree, 's:o1'), 'wb-row__proj'), one(rowEl(tree, 's:o1'), 'wb-row__proj').hidden],
          [true, '', true],
          'flach wie Nach Zeit');
        eq(text(rowEl(tree, 's:a-p1'), 'wb-row__state'), 'früher', 'Wort früher');
        """);

    [Fact]
    public void Nach_Zeit_mit_Tagesgruppen_und_Projekt_in_der_Zeile() => Run("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), mode: 'time' }));
        eq(keysOf(tree).slice(0, 6), ['all', 's:a-wait', 's:b-run', 's:d-past', 's:a-p1', 's:a-p2'], 'nach Zeit, jüngste zuerst');
        const groups = tree.children.filter(n => n.className === 'wb-group').map(n => n.textContent);
        eq(groups.slice(0, 4), ['Heute', 'Gestern', 'Mi 18.11.', 'Di 17.11.'], 'Gruppen');
        eq(groups[groups.length - 1], 'So 01.11.', 'älteste Gruppe zuletzt');
        eq(items(tree).every(n => n.getAttribute('aria-level') === '1'), true, 'flach');
        eq(rowEl(tree, 's:a-wait').getAttribute('aria-setsize'), '12', 'alle Zeilen sind Geschwister');
        eq(rowEl(tree, 's:d-past').getAttribute('aria-label'), 'Titel d-past, früher, zuletzt 11:00, Projekt Delta', 'Projekt im Namen');
        eq(text(rowEl(tree, 's:d-past'), 'wb-row__proj'), 'Delta', 'Projekt in der zweiten Zeile');
        eq(rowEl(tree, 's:a-wait').className.includes('wb-row--flat'), true, 'zweizeilige Zeile');
        list.update(view(sessions(), { folders: folders(), mode: 'project' }));
        eq(keysOf(tree)[1], pA, 'zurück nach Projekt');
        """);

    [Fact]
    public void Tastatur_Pfeile_Pos1_Ende_waehlen_und_rollen_nur_ueber_scrollWithin() => Run("""
        const { root, list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        root.rect = { left: 0, top: 0, right: 380, bottom: 96, width: 380, height: 96 };
        root.clientHeight = 96;
        root.scrollHeight = 32 * tree.childNodes.length;
        layout = n => {
          const i = tree.childNodes.indexOf(n);
          if (i < 0) return null;
          const top = i * 32 - root.scrollTop;
          return { left: 0, right: 380, width: 380, top, bottom: top + 32, height: 32 };
        };
        eq(list.focus(), true, 'focus() legt den Fokus auf den Tab-Halt');
        eq(focused(), 'all', 'Alle Projekte');
        press(document.activeElement, 'ArrowDown');
        eq([focused(), list.selected, stop(tree)], [pA, pA, [pA]], '↓ wählt das Projekt');
        eq(calls.pop(), ['select', pA, 'key', true], 'onSelect mit Quelle key');
        press(document.activeElement, 'ArrowDown');
        press(document.activeElement, 'ArrowDown');
        eq([focused(), list.selected, root.scrollTop], ['s:a-p1', 's:a-p1', 32], '↓ rollt nur so weit wie nötig');
        eq(scrolled, [], 'nie scrollIntoView');
        press(document.activeElement, 'ArrowUp');
        eq(focused(), 's:a-wait', '↑');
        press(document.activeElement, 'End');
        eq([focused(), list.selected], ['s:o1', 's:o1'], 'Ende');
        press(document.activeElement, 'ArrowDown');
        eq(focused(), 's:o1', 'am Ende bleibt es');
        press(document.activeElement, 'Home');
        eq([focused(), list.selected, root.scrollTop], ['all', 'all', 0], 'Pos1');
        calls.length = 0;
        press(document.activeElement, 'ArrowDown', { shiftKey: true });
        press(document.activeElement, 'ArrowDown', { ctrlKey: true });
        eq([focused(), calls], ['all', []], 'mit Zusatztaste nichts');
        """);

    [Fact]
    public void Tastatur_Pfeil_rechts_und_links_klappen_und_springen() => Run("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        list.select(pD, { focus: true });
        calls.length = 0;
        press(document.activeElement, 'ArrowRight');
        eq([rowEl(tree, pD).getAttribute('aria-expanded'), keysOf(tree).includes('s:d-past'), focused(), calls],
          ['true', true, pD, []], '→ klappt auf, Fokus bleibt');
        press(document.activeElement, 'ArrowRight');
        eq([focused(), list.selected], ['s:d-past', 's:d-past'], '→ aufgeklappt: zur ersten Sitzung');
        press(document.activeElement, 'ArrowLeft');
        eq([focused(), list.selected], [pD, pD], '← an einer Sitzung: zum Projekt');
        press(document.activeElement, 'ArrowLeft');
        eq([rowEl(tree, pD).getAttribute('aria-expanded'), keysOf(tree).includes('s:d-past'), focused()], ['false', false, pD], '← klappt zu');
        list.select(pA, { focus: true });
        press(document.activeElement, 'ArrowLeft');
        const alpha = rowEl(tree, pA);
        eq([text(alpha, 'wb-row__sum'), one(alpha, 'wb-row__sum').className, one(alpha, 'wb-row__sum').getAttribute('title'), text(alpha, 'wb-row__branch')],
          ['\uEA8F1', 'wb-row__sum wb-st--waiting', '1 wartet', ''], 'zugeklappt: Zusammenfassung, kein Branch');
        eq(alpha.getAttribute('aria-label'), 'Alpha, Projekt, 7 Sitzungen, 1 wartet', 'Name zugeklappt');
        list.select('s:b-run', { focus: true });
        press(document.activeElement, 'ArrowRight');
        eq(focused(), 's:b-run', '→ an einer Sitzung: nichts');
        """);

    [Fact]
    public void Tastatur_Enter_Entf_und_Kontextmenue() => Run("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        list.select('s:b-run', { focus: true });
        calls.length = 0;
        press(document.activeElement, 'Enter');
        press(document.activeElement, 'Enter', { repeat: true });
        press(document.activeElement, 'Enter', { ctrlKey: true });
        eq(calls, [['activate', 's:b-run']], 'Enter = onActivate, nur einmal, ohne Zusatztaste');
        calls.length = 0;
        rowEl(tree, 'all').focus();
        press(document.activeElement, 'Enter');
        eq(calls, [['select', 'all', 'key', true], ['activate', 'all']], 'Enter an einer nicht gewählten Zeile wählt sie zuerst');
        calls.length = 0;
        rowEl(tree, mA).focus();
        press(document.activeElement, 'Enter');
        eq([text(rowEl(tree, mA), 'wb-row__label'), keysOf(tree).includes('s:a-p6'), focused(), calls],
          ['Weniger zeigen', true, mA, []], 'Enter an „n weitere zeigen“ klappt, ohne onActivate');
        press(document.activeElement, 'Enter');
        eq(keysOf(tree).includes('s:a-p6'), false, 'Weniger zeigen');
        list.select(pG, { focus: true });
        calls.length = 0;
        press(document.activeElement, 'Delete', { repeat: true });
        press(document.activeElement, 'Delete', { ctrlKey: true });
        press(document.activeElement, 'Delete');
        eq(calls, [['hide', pG]], 'Entf an einem Projekt: einmal, ohne Zusatztaste');
        list.select(pB, { focus: true });
        calls.length = 0;
        press(document.activeElement, 'Delete');
        list.select('s:b-run', { focus: true });
        press(document.activeElement, 'Delete');
        eq(calls, [], 'Entf an einem Projekt mit offener Sitzung und an einer Sitzung: nichts');
        press(document.activeElement, 'ContextMenu');
        list.select(pB, { focus: true });
        press(document.activeElement, 'F10', { shiftKey: true });
        list.select('all', { focus: true });
        press(document.activeElement, 'ContextMenu');
        eq(calls, [['context', 's:b-run', 'keyboard'], ['context', pB, 'keyboard']], 'Kontextmenü an Sitzung und Projekt, nicht an Alle Projekte');
        """);

    [Fact]
    public void Maus_Klick_waehlt_Pfeil_klappt_nur_Doppelklick_wie_Klick() => Run("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        rowEl(tree, 's:b-run').click();
        rowEl(tree, 's:b-run').click();
        rowEl(tree, 's:b-run').fire('click', { detail: 2 });
        eq(calls, [['select', 's:b-run', 'pointer', true], ['select', 's:b-run', 'pointer', false]],
          'Klick wählt (auch erneut), der zweite Klick eines Doppelklicks nicht');
        eq([focused(), rowEl(tree, 's:b-run').getAttribute('aria-selected'), stop(tree)], ['s:b-run', 'true', ['s:b-run']], 'Fokus und Auswahl');
        calls.length = 0;
        one(rowEl(tree, pD), 'wb-chev').click();
        eq([rowEl(tree, pD).getAttribute('aria-expanded'), list.selected, calls], ['true', 's:b-run', []], 'Pfeil klappt nur');
        """);

    [Fact]
    public void Auswahl_meldet_die_Nutzlast_fuer_central_select() => Run("""
        const got = [];
        const { list, tree } = rig({ onSelect: (key, info) => got.push(info.select) });
        list.update(view(sessions(), { folders: folders() }));
        rowEl(tree, pA).click();
        rowEl(tree, 's:b-run').click();
        rowEl(tree, 'all').click();
        eq(got, [{ scope: 'project', key: ALPHA }, { scope: 'session', key: 'b-run' }, { scope: 'all' }], 'Pfad des Projekts, Kennung, alle');
        eq([projectKey('C:\\Projekte\\Alpha\\'), sessionKey('b-run')], [pA, 's:b-run'], 'Schlüssel für select() der Seite');
        """);

    [Fact]
    public void Neuer_Stand_verliert_weder_Fokus_noch_Bildlauf() => Run("""
        const { root, list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        list.select('s:b-run', { focus: true });
        const before = document.activeElement;
        root.scrollTop = 40;
        calls.length = 0;
        const next = sessions();
        const b = next.find(r => r.sessionId === 'b-run');
        b.state = 'waiting';
        b.lastActivity = at(2026, 11, 20, 15, 0);
        list.update(view(next, { folders: folders() }));
        eq(keysOf(tree).slice(0, 4), ['all', pB, 's:b-run', 's:b-past'], 'Beta wartet jetzt und steht oben');
        eq([document.activeElement === before, focused(), root.scrollTop, calls], [true, 's:b-run', 40, []],
          'derselbe Knoten behält den Fokus, Bildlauf unverändert, keine Meldung');
        eq(text(rowEl(tree, 's:b-run'), 'wb-row__state'), 'wartet', 'Inhalt aktualisiert');
        list.select('s:b-past', { focus: true });
        list.update(view(next.filter(r => r.sessionId !== 'b-past'), { folders: folders() }));
        eq([focused(), list.selected, stop(tree), calls], [pA, 's:b-past', [pA], []],
          'verschwindet die Zeile mit dem Fokus, bekommt ihn die nächste; die Auswahl bleibt lokal stehen');
        """);

    [Fact]
    public void Auswahl_folgt_dem_Cockpit_von_pid_zur_Kennung() => Run("""
        const { list, tree } = rig();
        const cockpit = f => row('pid:4711', { cwd: BETA, source: 'cockpit', state: 'working', open: 'inCockpit', pid: 4711, title: null, ...f });
        list.update(view([cockpit()]));
        rowEl(tree, 's:pid:4711').click();
        calls.length = 0;
        list.update(view([cockpit({ sessionId: '6f1e2d3c-4b5a-4968-8776-5a4b3c2d1e0f' })]));
        eq([list.selected, focused(), calls], ['s:6f1e2d3c-4b5a-4968-8776-5a4b3c2d1e0f', 's:6f1e2d3c-4b5a-4968-8776-5a4b3c2d1e0f',
          [['select', 's:6f1e2d3c-4b5a-4968-8776-5a4b3c2d1e0f', 'follow', true]]], 'Auswahl und Fokus folgen, die Seite erfährt es');
        """);

    [Fact]
    public void Maus_ueber_der_Liste_haelt_die_Anordnung_Neues_hinten() => Run("""
        const { root, list, tree } = rig();
        const projects = () => keysOf(tree).filter(k => k.startsWith('p:'));
        list.update(view(sessions(), { folders: folders() }));
        root.fire('pointerenter');
        const next = sessions().concat([
          row('d-wait', { cwd: DELTA, source: 'terminal', state: 'waiting', open: 'elsewhere', lastActivity: at(2026, 11, 20, 15, 0) }),
          row('z1', { cwd: 'Z:\\Zeta', lastActivity: at(2026, 11, 20, 15, 1) }),
        ]);
        list.update(view(next, { folders: folders() }));
        eq(projects(), [pA, pB, pD, pG, 'p:z:\\zeta'], 'unter der Maus: alte Folge, Neues hinten');
        root.fire('pointerleave');
        eq(projects(), [pD, pA, pB, 'p:z:\\zeta', pG], 'nach dem Verlassen die Anordnung nach ZE25');
        """);

    [Fact]
    public void Offenes_Menue_haelt_die_Anordnung_bis_refresh() => Run("""
        let hold = false;
        const { list, tree } = rig({ held: () => hold });
        const projects = () => keysOf(tree).filter(k => k.startsWith('p:'));
        list.update(view(sessions(), { folders: folders() }));
        hold = true;
        const next = sessions().concat([row('d-wait', { cwd: DELTA, source: 'terminal', state: 'waiting', lastActivity: at(2026, 11, 20, 15, 0) })]);
        list.update(view(next, { folders: folders() }));
        eq(projects()[0], pA, 'Menü offen: gehalten');
        hold = false;
        list.refresh();
        eq(projects()[0], pD, 'nach refresh() neu geordnet');
        """);

    [Fact]
    public void Auswahl_von_aussen_deckt_versteckte_Sitzungen_auf() => Run("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders() }));
        calls.length = 0;
        eq(list.select('s:a-p6', { reveal: true, focus: true }), true, 'sichtbar gemacht');
        eq([keysOf(tree).includes('s:a-p6'), focused(), text(rowEl(tree, mA), 'wb-row__label'), calls], [true, 's:a-p6', 'Weniger zeigen', []],
          'hinter „n weitere zeigen“: aufgedeckt, ohne Meldung');
        list.select('s:d-past', { reveal: true });
        eq([rowEl(tree, pD).getAttribute('aria-expanded'), rowEl(tree, 's:d-past').getAttribute('aria-selected'), stop(tree)],
          ['true', 'true', ['s:d-past']], 'zugeklapptes Projekt aufgeklappt');
        list.select(pD, {});
        press(rowEl(tree, pD), 'ArrowLeft');
        list.select('s:d-past', {});
        eq(stop(tree), [pD], 'versteckte Wahl: Tab-Halt am Projekt');
        """);

    [Fact]
    public void Leere_Zustaende_mit_Textknopf() => Run("""
        const { root, list, tree } = rig();
        const empty = () => one(root, 'wb-list-empty');
        list.update(view([], { folders: [] }));
        eq([empty().getAttribute('role'), empty().textContent, keysOf(tree)],
          ['status', 'Noch keine Sitzungen.Öffne einen Ordner, um die erste zu beginnen.', ['all']], 'nichts da');
        list.update(view(sessions(), { filter: { query: 'xyz', period: 'all', onlyActive: false } }));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn'), text(rowEl(tree, 'all'), 'wb-row__count')],
          ['Keine Sitzung passt zu „xyz“.', 'Suche leeren', '0 Sitzungen'], 'Suche ohne Treffer');
        one(root, 'wb-linkbtn').click();
        list.update(view([row('p1')], { filter: { query: '', period: 'all', onlyActive: true } }));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn')], ['Gerade ist keine Sitzung offen.', '„Nur aktive“ ausschalten'], 'Nur aktive');
        one(root, 'wb-linkbtn').click();
        list.update(view([row('p1', { lastActivity: at(2026, 1, 1, 9) })], { filter: { query: '', period: '7d', onlyActive: false } }));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn')], ['Keine Sitzung in diesem Zeitraum.', 'Zeitraum: Alle'], 'Zeitraum');
        one(root, 'wb-linkbtn').click();
        eq(calls, [['empty', 'clear-search'], ['empty', 'only-active-off'], ['empty', 'period-all']], 'Textknöpfe');
        list.update(view([row('p1', { lastActivity: at(2026, 1, 1, 9) })], { folders: [folder(ALPHA)], filter: { query: '', period: '7d', onlyActive: false } }));
        eq([empty().textContent, keysOf(tree)], ['', ['all', pA]], 'Ordner der Liste bleiben als Projekte stehen');
        list.update(view(sessions()));
        eq(empty().textContent, '', 'mit Zeilen kein Satz');
        """);

    [Fact]
    public void Laden_mit_Platzhaltern_bis_zum_ersten_Stand() => Run("""
        const { root, list, tree } = rig();
        eq([tree.getAttribute('aria-busy'), byClass(root, 'wb-skel').length, text(root, 'wb-list-status'), one(root, 'wb-list-loading').hidden,
          one(root, 'wb-list-loading').getAttribute('aria-hidden'), keysOf(tree)],
          ['true', 9, 'Sitzungen werden gelesen …', false, 'true', []], 'vor dem ersten central-state');
        eq(list.focus(), false, 'nichts zu fokussieren');
        list.update(view(sessions()));
        eq([tree.getAttribute('aria-busy'), one(root, 'wb-list-loading').hidden, text(root, 'wb-list-status')], ['false', true, ''], 'danach');
        """);

    [Fact]
    public void Suche_klappt_Projekte_auf_ohne_die_Wahl_zu_vergessen() => Run("""
        const { list, tree } = rig();
        const f = query => ({ query, period: 'all', onlyActive: false });
        list.update(view(sessions(), { folders: folders() }));
        list.update(view(sessions(), { folders: folders(), filter: f('delta') }));
        eq(keysOf(tree), ['all', pD, 's:d-past'], 'Treffer im zugeklappten Projekt sichtbar');
        list.select(pD, { focus: true });
        press(document.activeElement, 'ArrowLeft');
        eq(keysOf(tree), ['all', pD], 'während der Suche zuklappbar');
        list.update(view(sessions(), { folders: folders(), filter: f('del') }));
        eq(keysOf(tree), ['all', pD, 's:d-past'], 'neue Suche: wieder auf');
        list.update(view(sessions(), { folders: folders(), filter: f('') }));
        eq(rowEl(tree, pD).getAttribute('aria-expanded'), 'false', 'ohne Suche wieder die eigene Wahl');
        """);

    [Fact]
    public void Entprellen_von_central_select() => Run("""
        const sent = [];
        const relay = createSelectRelay((type, payload) => sent.push([type, payload]));
        relay.offer({ scope: 'project', key: 'C:\\A' });
        advance(199);
        relay.offer({ scope: 'session', key: 'abc' });
        advance(199);
        eq(sent, [], 'innerhalb von 200 ms nichts');
        advance(1);
        eq(sent, [['central-select', { scope: 'session', key: 'abc' }]], 'nach 200 ms Ruhe nur die letzte');
        relay.offer({ scope: 'session', key: 'abc' }, { immediate: true });
        eq(sent.length, 1, 'dieselbe Auswahl nicht noch einmal');
        relay.offer({ scope: 'all' }, { immediate: true });
        eq(sent[1], ['central-select', { scope: 'all' }], 'Klick: sofort');
        relay.offer({ scope: 'project', key: 'X' });
        relay.flush();
        eq(sent.length, 3, 'flush schickt sofort');
        relay.reset();
        relay.offer({ scope: 'project', key: 'X' }, { immediate: true });
        eq(sent.length, 4, 'nach reset (neuer Handschlag) wieder');
        """);

    // Lage-Marken, Zeile „Nebeneinander“ nur ab zwei Spalten.
    [Fact]
    public void Lage_Marken_und_Zeile_Nebeneinander() => Run("""
        const { list, tree } = rig();
        const framed = () => sessions().map(r => r.sessionId === 'a-wait' ? { ...r, frame: 'framed', column: 1 }
          : r.sessionId === 'b-run' ? { ...r, frame: 'framed', column: 2 } : r).concat([
            row('a-front', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 6000, frame: 'framed', front: true, title: 'Vorn',
              lastActivity: at(2026, 11, 20, 9, 0) }),
            row('a-loose', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 6001, frame: 'detached', title: 'Lose',
              lastActivity: at(2026, 11, 20, 8, 0) })]);
        list.update(view(framed(), { folders: folders(), frame: { maxColumns: 3, columns: ['a-wait', 'b-run'] } }));
        eq(keysOf(tree).slice(0, 3), ['all', 'side', pA], 'Zeile „Nebeneinander“ direkt unter „Alle Projekte“');
        const side = rowEl(tree, 'side');
        eq([text(side, 'wb-row__title'), text(side, 'wb-row__count'), side.getAttribute('aria-label'), side.getAttribute('title'),
            side.getAttribute('aria-level'), side.getAttribute('aria-posinset'), rowEl(tree, 'all').getAttribute('aria-setsize'), one(side, 'wb-icon').textContent],
          ['Nebeneinander', '2 Sitzungen', 'Nebeneinander, 2 Sitzungen', 'Alle Spalten nach vorn holen', '1', '2', '7', '\uF57C'], 'Zeile „Nebeneinander“');
        const mark = k => { const m = one(rowEl(tree, k), 'wb-lage'); return [m.hidden, m.dataset.lage ?? null, m.className, m.getAttribute('title'), m.getAttribute('aria-hidden'), m.textContent]; };
        eq(mark('s:a-wait'), [false, 'column', 'wb-lage wb-lage--on', 'Nebeneinander, Spalte 1 von 2', 'true', '1'], 'Spalte 1: gefüllt mit Ziffer');
        eq(mark('s:b-run'), [false, 'column', 'wb-lage wb-lage--on', 'Nebeneinander, Spalte 2 von 2', 'true', '2'], 'Spalte 2');
        eq(mark('s:a-front'), [false, 'front', 'wb-lage wb-lage--on', 'Vorn im Rahmen', 'true', '\uE9A6'], 'vorn im Rahmen: gefüllt');
        eq(mark('s:a-loose'), [false, 'detached', 'wb-lage', 'Gelöst – liegt als eigenes Fenster', 'true', '\uE78B'], 'gelöst: umrandet');
        eq(mark('s:a-p1')[0], true, 'frühere Sitzung ohne Lage');
        eq(rowEl(tree, 's:a-wait').getAttribute('aria-label'), 'Kontaktformular absichern, wartet seit 14:40, nebeneinander, Spalte 1 von 2, Kontext 31 Prozent',
          'Wort der Lage im Namen der Zeile');
        eq(rowEl(tree, 's:a-loose').getAttribute('aria-label'), 'Lose, ruhig seit 08:00, gelöst', 'gelöst im Namen');
        const wait = rowEl(tree, 's:a-wait');
        const kids = wait.children.map(n => n.className.split(' ')[0]);
        eq(kids.indexOf('wb-lage') === kids.indexOf('wb-row__title') + 1 && kids.indexOf('wb-mark') === kids.indexOf('wb-lage') + 1, true,
          'Folge Titel · Lage · Quelle');
        list.update(view(framed(), { folders: folders(), mode: 'time', frame: { maxColumns: 3, columns: ['a-wait', 'b-run'] } }));
        const l2 = one(rowEl(tree, 's:a-wait'), 'wb-row__l2').children.map(n => n.className.split(' ')[0]);
        eq([keysOf(tree)[1], l2.indexOf('wb-lage') === l2.indexOf('wb-row__proj') + 1], ['side', true], 'Nach Zeit: Zeile oben, Marke nach dem Projekt');
        list.update(view(framed(), { folders: folders(), frame: { maxColumns: 3, columns: ['a-wait'] } }));
        eq([keysOf(tree).includes('side'), rowEl(tree, 'all').getAttribute('aria-setsize')], [false, '6'], 'unter zwei Spalten keine Zeile');
        list.update(view(sessions(), { folders: folders() }));
        eq(keysOf(tree).includes('side'), false, 'ohne Rahmen keine Zeile');
        """);

    // Strg+Klick und Strg+Leertaste nehmen auf bzw. heraus; Pfeile nie.
    [Fact]
    public void Strg_Klick_und_Strg_Leertaste_ohne_Wiederholung() => Run("""
        const { list, tree } = rig({ onSideToggle: (key, info, how) => calls.push(['side', key, info.kind, how.raise]) });
        list.update(view(sessions(), { folders: folders(), frame: { maxColumns: 3, columns: [] } }));
        list.select('all', { focus: true });
        calls.length = 0;
        rowEl(tree, 's:b-run').fire('click', { detail: 1, ctrlKey: true });
        rowEl(tree, 's:b-run').fire('click', { detail: 2, ctrlKey: true });
        eq(calls, [['side', 's:b-run', 'session', true]], 'Strg+Klick: einmal, der zweite Klick eines Doppelklicks nicht');
        eq([list.selected, focused()], ['all', 's:b-run'], 'die Auswahl bleibt, der Fokus geht auf die Zeile');
        calls.length = 0;
        rowEl(tree, pB).fire('click', { detail: 1, ctrlKey: true });
        eq(calls, [['select', pB, 'pointer', true]], 'Strg+Klick auf ein Projekt wie ein Klick');
        calls.length = 0;
        list.select('s:a-wait', { focus: true });
        const space = f => document.activeElement.fire('keydown', { key: ' ', code: 'Space', ctrlKey: true, altKey: false, shiftKey: false, metaKey: false, ...f });
        const first = space({ repeat: false });
        space({ repeat: true });
        space({ repeat: true });
        eq([calls, first.prevented], [[['side', 's:a-wait', 'session', false]], true], 'Strg+Leertaste: genau einmal je Druck, ohne raise');
        calls.length = 0;
        space({ shiftKey: true });
        press(document.activeElement, ' ');
        eq(calls, [], 'nur Strg+Leertaste');
        list.select(pB, { focus: true });
        space({});
        eq(calls, [], 'an einem Projekt nichts');
        list.select('s:a-wait', { focus: true });
        for (const key of ['ArrowDown', 'ArrowUp', 'Home', 'End']) press(document.activeElement, key);
        press(document.activeElement, 'ArrowDown', { ctrlKey: true });
        eq(calls.filter(c => c[0] === 'side'), [], 'Pfeile lösen nie etwas aus');
        """);

    // Erscheinen und Verschwinden der Zeile „Nebeneinander“ zählen zur Anordnung – unter der Maus wartet sie.
    [Fact]
    public void Unter_der_Maus_wartet_die_Zeile_Nebeneinander() => Run("""
        const { root, list, tree } = rig();
        const two = () => sessions().map(r => r.sessionId === 'a-wait' ? { ...r, frame: 'framed', column: 1 }
          : r.sessionId === 'b-run' ? { ...r, frame: 'framed', column: 2 } : r);
        list.update(view(sessions(), { folders: folders(), frame: { maxColumns: 3, columns: [] } }));
        root.fire('pointerenter');
        list.update(view(two(), { folders: folders(), frame: { maxColumns: 3, columns: ['a-wait', 'b-run'] } }));
        eq([keysOf(tree).includes('side'), one(rowEl(tree, 's:b-run'), 'wb-lage').dataset.lage, rowEl(tree, 'all').getAttribute('aria-setsize')],
          [false, 'column', '6'], 'unter der Maus erscheint die Zeile nicht, die Marken schon');
        list.select('side');
        eq([list.selected, stop(tree).length], ['side', 1], 'die Auswahl darf schon auf „Nebeneinander“ stehen');
        root.fire('pointerleave');
        eq([keysOf(tree)[1], rowEl(tree, 'side').getAttribute('aria-selected')], ['side', 'true'], 'nach dem Verlassen erscheint sie, gewählt');
        root.fire('pointerenter');
        list.update(view(sessions(), { folders: folders(), frame: { maxColumns: 3, columns: [] } }));
        eq([keysOf(tree)[1], text(rowEl(tree, 'side'), 'wb-row__count')], ['side', '2 Sitzungen'], 'unter der Maus bleibt sie stehen');
        root.fire('pointerleave');
        eq(keysOf(tree).includes('side'), false, 'danach verschwindet sie');
        """);

    [Fact]
    public void Kontextmenue_und_Eingabe_an_der_Zeile_Nebeneinander() => Run("""
        const { list, tree } = rig();
        const two = sessions().map(r => r.sessionId === 'a-wait' ? { ...r, frame: 'framed', column: 1 } : r.sessionId === 'b-run' ? { ...r, frame: 'framed', column: 2 } : r);
        list.update(view(two, { folders: folders(), frame: { maxColumns: 2, columns: ['a-wait', 'b-run'] } }));
        rowEl(tree, 'side').click();
        eq(calls, [['select', 'side', 'pointer', true]], 'Klick wählt die Zeile');
        calls.length = 0;
        press(document.activeElement, 'Enter');
        press(document.activeElement, 'ContextMenu');
        eq(calls, [['activate', 'side'], ['context', 'side', 'keyboard']], 'Eingabe und Kontextmenü an „Nebeneinander“');
        """);

    [Fact]
    public void Quelltext_ohne_innerHTML_und_scrollIntoView()
    {
        static string Code(string js) => Regex.Replace(Regex.Replace(js, @"/\*.*?\*/", "", RegexOptions.Singleline), @"^\s*//[^\n]*", "", RegexOptions.Multiline);
        foreach (var file in new[] { "central-format.js", "central-list.js" })
        {
            var code = Code(File.ReadAllText(Path.Combine(JsModule.Root, file)));
            Assert.Contains("export function", code, StringComparison.Ordinal);
            foreach (var banned in new[] { "innerHTML", "outerHTML", "insertAdjacentHTML", "scrollIntoView", "localeCompare" })
                Assert.DoesNotContain(banned, code, StringComparison.Ordinal);
        }
    }

    // Namen der Zeilen, Leertexte, Gruppe „Tasks“ und Rahmen mit ?lang=en.
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void RunEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-list.js", "central-format.js", "central-runs.js")
            .Check(AgentWindowDom.FakeDom + Rig + Laeufe + body);

    [Fact]
    public void Liste_englisch() => RunEn("""
        const { root, list, tree } = rig();
        const framed = () => sessions().map(r => r.sessionId === 'a-wait' ? { ...r, frame: 'framed', column: 1 }
          : r.sessionId === 'b-run' ? { ...r, frame: 'framed', column: 2 } : r).concat([
            row('a-front', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 6000, frame: 'framed', front: true, title: 'Vorn',
              lastActivity: at(2026, 11, 20, 9, 0) }),
            row('a-loose', { source: 'cockpit', state: 'idle', open: 'inCockpit', pid: 6001, frame: 'detached', title: 'Lose',
              lastActivity: at(2026, 11, 20, 8, 0) })]);
        const runs = [run(SID(1)), run(SID(2), { started: at(2026, 11, 19, 2, 0), ended: at(2026, 11, 19, 2, 4) })];
        list.update(view(framed(), { folders: folders(), frame: { maxColumns: 3, columns: ['a-wait', 'b-run'] }, taskRuns: runs }));
        const side = rowEl(tree, 'side');
        eq([text(rowEl(tree, 'all'), 'wb-row__title'), text(side, 'wb-row__title'), side.getAttribute('aria-label'), side.getAttribute('title')],
          ['All projects', 'Side by side', 'Side by side, 2 sessions', 'Bring all columns to the front'], 'Alle Projekte und Nebeneinander');
        eq(rowEl(tree, 'all').getAttribute('aria-label') !== null, true, 'Name von „Alle Projekte“ gesetzt');
        eq(rowEl(tree, 'all').getAttribute('aria-label').startsWith('All projects, '), true, 'Name von „Alle Projekte“ englisch');
        const mark = k => one(rowEl(tree, k), 'wb-lage').getAttribute('title');
        eq([mark('s:a-wait'), mark('s:a-front'), mark('s:a-loose')],
          ['Side by side, column 1 of 2', 'At the front of the frame', 'Detached – lies as its own window'], 'Lagen');
        eq(rowEl(tree, 's:a-wait').getAttribute('aria-label'),
          'Kontaktformular absichern, waiting since 2:40 PM, side by side, column 1 of 2, Context 31 percent', 'Name einer Sitzung');
        eq(rowEl(tree, 's:a-loose').getAttribute('aria-label'), 'Lose, idle since 8:00 AM, detached', 'gelöst im Namen');
        eq(text(rowEl(tree, 's:a-wait'), 'wb-row__state'), 'waiting', 'Zustandswort der Zeile');
        const head = rowEl(tree, pA);
        eq(head.getAttribute('aria-label'), 'Alpha, Project, 9 sessions, 1 waiting, Branch main', 'Projektkopf');
        eq(text(rowEl(tree, pG), 'wb-row__miss'), 'not found', 'Ordner fehlt');
        eq(rowEl(tree, pG).getAttribute('aria-label'), 'Gamma, Project, 0 sessions, Folder not found', 'Ordner fehlt im Namen');
        eq(rowEl(tree, mA).getAttribute('aria-label'), 'Show 4 more', 'weitere zeigen');
        const tasks = rowEl(tree, tA);
        eq([text(tasks, 'wb-row__name'), tasks.getAttribute('title'), tasks.getAttribute('aria-label')],
          ['Tasks', 'Runs of automated tasks', 'Tasks, 2 runs, collapsed'], 'Gruppe „Tasks“');
        tasks.click();
        advance(60);
        eq(text(document.body, 'wb-list-status'), 'Tasks expanded', 'Ansage');
        const empty = () => one(root, 'wb-list-empty');
        const f = (query, extra = {}) => ({ filter: { query, period: 'all', onlyActive: false, ...extra } });
        list.update(view([], { folders: [] }));
        eq(empty().textContent, 'No sessions yet.Open a folder to start the first one.', 'nichts da');
        list.update(view(sessions(), f('xyz')));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn'), text(rowEl(tree, 'all'), 'wb-row__count')],
          ['No session matches "xyz".', 'Clear search', '0 sessions'], 'Suche ohne Treffer');
        list.update(view(sessions(), { folders: folders(), taskRuns: runs, ...f('xyz') }));
        eq(empty().querySelector('b').textContent, 'No session and no run matches "xyz".', 'mit Läufen');
        list.update(view([row('p1')], f('', { onlyActive: true })));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn')], ['No session is open right now.', 'Turn off "Only active"'], 'Nur aktive');
        list.update(view([row('p1', { lastActivity: at(2026, 1, 1, 9) })], f('', { period: '7d' })));
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn')], ['No session in this period.', 'Period: All'], 'Zeitraum');
        eq(tree.getAttribute('aria-label'), 'Projects and sessions', 'Name des Baums');
        """);
}
