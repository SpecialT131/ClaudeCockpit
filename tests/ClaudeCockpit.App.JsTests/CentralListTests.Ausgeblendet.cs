// CentralListTests.Ausgeblendet.cs – Tests für ausgeblendete Projekte in buildListRows
// Zweck: Teilklasse von CentralListTests mit denselben Zeilen, Ordnern und Läufen. Ein ausgeblendetes Projekt fehlt samt Sitzungen und
//        Läufen in „Nach Projekt“ und „Nach Zeit“ und in der Zahl von „Alle Projekte“; am Ende steht die Zeile „hidden“ mit allen
//        ausgeblendeten Projekten als Blättern. Dazu Zeichnen, Tasten und Fokus im Schein-DOM. Zeitzone der Engine Europe/Berlin; „jetzt“ ist Fr 20.11.2026 15:05 Ortszeit.
// Stand: 2026-12-22
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralListTests
{
    private static void RunAusgeblendet(string body) => RunLaeufe(Ausgeblendet + body);

    /// <summary>Alpha und Beta haben offene Sitzungen, Delta eine frühere, Gamma steht nur in der Ordnerliste; dazu Epsilon, Lambda und Kappa.</summary>
    private const string Ausgeblendet = """
        const EPSILON = 'F:\\Epsilon', LAMBDA = 'H:\\Lambda', KAPPA = 'K:\\Kappa';
        const pE = 'p:f:\\epsilon', pL = 'p:h:\\lambda', pK = 'p:k:\\kappa';
        const hide = path => ({ path, hiddenAt: at(2026, 11, 20, 12, 0) });
        const built = (f = {}, ui = {}) => buildListRows(view(sessions(), { folders: folders(), taskRuns: [], hidden: [hide(DELTA)], ...f }), ui);
        const rowKeys = b => b.rows.map(r => r.key);
        const last = b => b.rows[b.rows.length - 1];
        const under = b => b.rows.filter(r => r.parent === 'hidden').map(r => r.key);
        const OPEN = { expanded: new Map([['hidden', true]]) };
        const filter = f => ({ query: '', period: 'all', onlyActive: false, ...f });
        // Fünf Quellen: Sitzung heute, nur Lauf, nur Ordnerliste, Sitzung vor dem Zeitraum, nur die Liste der Ausgeblendeten.
        const five = (f = {}) => ({ sessions: sessions().concat([row('e-past', { cwd: EPSILON, lastActivity: at(2026, 11, 10, 9, 0), title: 'Altes Gespräch' })]),
          taskRuns: [run(SID(1), { folder: LAMBDA })], hidden: [KAPPA, EPSILON, GAMMA, LAMBDA, DELTA].map(hide), ...f });

        """;

    [Fact]
    public void Ausgeblendetes_Projekt_fehlt_nach_Projekt_und_nach_Zeit() => RunAusgeblendet("""
        const runs = [run(SID(1), { folder: DELTA }), run(SID(2))];
        const shown = built({ hidden: [], taskRuns: runs });
        eq([rowKeys(shown).includes(pD), rowKeys(shown).includes('hidden'), shown.count], [true, false, 11], 'ohne Ausgeblendete: Projekt da, keine Zeile unten');
        const all = { expanded: new Map([[pD, true], [tD, true], ['t:*', true]]) };
        const project = built({ taskRuns: runs }, all);
        eq(rowKeys(project).filter(k => [pD, 's:d-past', tD, rk(1)].includes(k)), [], 'nach Projekt: weder Projekt noch Sitzung noch Lauf');
        eq([project.rows[0].count, project.count], ['10 Sitzungen', 10], '„Alle Projekte“ zählt seine Sitzung nicht');
        eq([last(project).key, rowKeys(project).filter(k => k === 'hidden').length], ['hidden', 1], 'letzte Zeile, auch nach „Ordner unbekannt“');
        const time = built({ taskRuns: runs, mode: 'time' }, all);
        eq(rowKeys(time).filter(k => ['s:d-past', rk(1)].includes(k)), [], 'nach Zeit: weder Sitzung noch Lauf');
        eq([time.byKey.get('t:*').head.count, rowKeys(time).includes(rk(2)), time.count, last(time).key], [1, true, 10, 'hidden'],
          'nach Zeit: Läufe anderer Projekte bleiben, die Zeile steht am Ende');
        """);

    [Fact]
    public void Zeile_am_Ende_nennt_die_Zahl() => RunAusgeblendet("""
        const one1 = last(built());
        eq([one1.key, one1.kind, one1.level, one1.parent, one1.end, one1.count, one1.expanded, one1.label, one1.ariaLabel],
          ['hidden', 'hgroup', 1, null, true, 1, false, '1 ausgeblendetes anzeigen', '1 ausgeblendetes anzeigen'], 'zu, Einzahl');
        const three = [DELTA, GAMMA, KAPPA].map(hide);
        eq([last(built({ hidden: three })).label, last(built({ hidden: three })).count], ['3 ausgeblendete anzeigen', 3], 'zu, Mehrzahl');
        const head = b => b.byKey.get('hidden');
        eq([head(built({}, OPEN)).label, head(built({}, OPEN)).expanded], ['1 ausgeblendetes Projekt', true], 'offen, Einzahl');
        eq(head(built({ hidden: three }, OPEN)).label, '3 ausgeblendete Projekte', 'offen, Mehrzahl');
        """);

    [Fact]
    public void Zeile_am_Ende_englisch() => RunEn(Ausgeblendet + """
        const three = [DELTA, GAMMA, KAPPA].map(hide);
        const labels = ui => [built({}, ui).byKey.get('hidden').label, built({ hidden: three }, ui).byKey.get('hidden').label];
        eq([labels({}), labels(OPEN)], [['Show 1 hidden', 'Show 3 hidden'], ['1 hidden project', '3 hidden projects']], 'Beschriftung');
        eq(built({}, OPEN).byKey.get(pD).ariaLabel, 'Delta, Project, 1 session, hidden', 'Name mit Zusatz');
        """);

    [Fact]
    public void Aufgeklappt_stehen_alle_ausgeblendeten_Projekte_darunter() => RunAusgeblendet("""
        for (const mode of ['project', 'time']) {
          const b = built({ ...five(), mode, filter: filter({ period: 'today' }) }, OPEN);
          eq(under(b), [pD, pL, pG, pE, pK], mode + ': jüngste Aktivität zuerst, auch vor dem Zeitraum und ohne jede Quelle');
          eq(rowKeys(b).slice(-6), ['hidden', pD, pL, pG, pE, pK], mode + ': am Ende');
        }
        const b = built(five(), OPEN);
        const names = [pD, pL, pG, pE, pK].map(k => b.byKey.get(k));
        eq(names.map(r => r.ariaLabel), ['Delta, Projekt, 1 Sitzung, ausgeblendet', 'Lambda, Projekt, keine Sitzungen, ausgeblendet',
          'Gamma, Projekt, 0 Sitzungen, Ordner nicht gefunden, ausgeblendet', 'Epsilon, Projekt, 1 Sitzung, ausgeblendet',
          'Kappa, Projekt, 0 Sitzungen, ausgeblendet'], 'Namen für Bildschirmleser');
        eq(names.map(r => [r.kind, r.level, r.parent, r.hidden, r.expandable, r.expanded, r.end]).every(v =>
          JSON.stringify(v) === JSON.stringify(['project', 2, 'hidden', true, false, false, true])), true, 'Blätter auf Ebene 2');
        eq([names[4].cwd, names[0].project.sessions.length, names[1].project.runs.length], [KAPPA, 1, 1], 'Pfad, Sitzungen und Läufe des Projekts');
        eq(under(built(five())), [], 'zu: nichts darunter');
        const forced = built(five(), { expanded: new Map([['hidden', true], [pD, true]]) });
        eq(rowKeys(forced).includes('s:d-past'), false, 'ein gemerktes Aufklappen zeigt keine Sitzung (PA14)');
        """);

    [Fact]
    public void Suche_zeigt_Treffer_im_Abschnitt_und_nur_diese() => RunAusgeblendet("""
        const find = (query, ui = {}, f = {}) => built({ ...five(), filter: filter({ query, period: 'today', ...f }) }, ui);
        eq([under(find('kappa')), under(find(' GAMMA ')), under(find('f:\\'))], [[pK], [pG], [pE]], 'Name und Pfad, ohne Groß/Klein und Rand');
        eq([under(find('altes')), under(find('nachtb'))], [[pE], [pL]], 'Titel einer Sitzung vor dem Zeitraum und Name eines Laufs zeigen ihr Projekt');
        eq([find('kappa').byKey.get('hidden').label, find('kappa').empty], ['1 ausgeblendetes Projekt', null], 'offen, zählt die Treffer; kein leerer Satz');
        const shut = find('kappa', { searchCollapsed: new Set(['hidden']) });
        eq([under(shut), shut.byKey.get('hidden').expanded, shut.byKey.get('hidden').label, shut.empty], [[], false, '1 ausgeblendetes anzeigen', null],
          'während der Suche zugeklappt');
        const none = find('gibtesnicht');
        eq([none.byKey.has('hidden'), none.empty.kind], [false, 'query'], 'ohne Treffer fehlt der Abschnitt, der Satz zur Suche steht');
        const b = find('zentrale bauen');
        eq([b.byKey.has('hidden'), b.byKey.has('s:b-run')], [false, true], 'Treffer nur im Sichtbaren: kein Abschnitt');
        const active = built({ ...five(), filter: filter({ onlyActive: true }) }, OPEN);
        eq([active.byKey.has('hidden'), under(active)], [false, []], '„Nur aktive“: kein Abschnitt');
        """);

    [Fact]
    public void Eltern_fuehren_von_der_Sitzung_ueber_das_Projekt_zum_Abschnitt() => RunAusgeblendet("""
        const chain = (b, key) => { const out = []; for (let k = b.parentOf.get(key); k; k = b.parentOf.get(k)) out.push(k); return out; };
        for (const mode of ['project', 'time']) {
          const b = built({ ...five(), mode, filter: filter({ period: 'today' }) });
          eq([chain(b, 's:d-past'), chain(b, 's:e-past'), chain(b, rk(1)), chain(b, pK)], [[pD, 'hidden'], [pE, 'hidden'], [pL, 'hidden'], ['hidden']],
            mode + ': auch zugeklappt und vor dem Zeitraum');
        }
        """);

    [Fact]
    public void Stellen_im_Baum_zaehlen_den_Abschnitt_zu_Ebene_eins() => RunAusgeblendet("""
        const b = built(five({ hidden: [DELTA, GAMMA, KAPPA].map(hide) }), OPEN);
        const pos = k => [b.byKey.get(k).posinset, b.byKey.get(k).setsize];
        // Ebene 1: Alle Projekte, Alpha, Beta, Lambda, Epsilon, die Sitzung ohne Ordner, der Abschnitt.
        eq([pos('all'), pos('s:o1'), pos('hidden')], [[1, 7], [6, 7], [7, 7]], 'Ebene 1 gemeinsam');
        eq([pos(pD), pos(pG), pos(pK)], [[1, 3], [2, 3], [3, 3]], 'die Projekte darunter sind eine eigene Menge');
        """);

    [Fact]   // die Regel aus central-hidden.js mit den Daten der Liste
    public void Projekt_kommt_mit_neuer_Arbeit_zurueck_aber_nicht_durch_einen_Lauf() => RunAusgeblendet("""
        const later = row(SID(1), { cwd: DELTA, lastActivity: at(2026, 11, 20, 13, 0) });
        const back = f => { const b = built({ sessions: sessions().concat([later]), ...f }); return [b.byKey.has(pD), b.byKey.has('hidden')]; };
        eq(back({}), [true, false], 'eine spätere Sitzung holt es zurück, die Zeile unten fehlt');
        eq(back({ taskRuns: [run(SID(1), { folder: DELTA, started: at(2026, 11, 20, 13, 0), ended: at(2026, 11, 20, 13, 5) })] }), [false, true],
          'dieselbe Kennung als Lauf nicht');
        eq(back({ taskRuns: undefined }), [false, true], 'vor der ersten Liste der Läufe nicht');
        eq(back({ taskRuns: [], taskRunsError: 'unreadable' }), [false, true], 'nicht lesbar und nie gelesen: nicht');
        eq(built({ hidden: undefined }).byKey.has('hidden'), false, 'ohne das Feld hidden bleibt alles wie bisher');
        """);

    [Fact]   // die Zeile sagt, ob sich das Projekt gerade ausblenden lässt
    public void Zeilen_der_Projekte_tragen_open_und_hidden() => RunAusgeblendet("""
        const b = built({ hidden: [hide(GAMMA)] }, OPEN);
        eq([pA, pB, pD, pG].map(k => [b.byKey.get(k).open, b.byKey.get(k).hidden]), [[true, false], [true, false], [false, false], [false, true]],
          'Alpha und Beta mit offener Sitzung, Delta ohne, Gamma ausgeblendet');
        """);

    [Fact]
    public void Leerer_Satz_steht_nicht_ueber_nur_Ausgeblendetem() => RunAusgeblendet("""
        const only = { sessions: [row('d-past', { cwd: DELTA, lastActivity: at(2026, 11, 10, 11, 0) })], folders: [] };
        eq([built(only).empty, built({ ...only, filter: filter({ period: 'today' }) }).empty], [null, null], 'nur Ausgeblendetes: kein Satz');
        eq(built({ ...only, filter: filter({ onlyActive: true }) }).empty.kind, 'only', 'mit „Nur aktive“ der Satz dazu');
        const old = { sessions: only.sessions.concat([row('a-old', { lastActivity: at(2026, 11, 10, 9, 0) })]), folders: [], filter: filter({ period: 'today' }) };
        eq([built(old).empty.kind, built(old, OPEN).empty.kind], ['period', 'period'], 'Sichtbares gibt es nur außerhalb des Zeitraums: der Satz steht, offen wie zu');
        eq(built({ sessions: [], folders: [], hidden: [] }).empty.kind, 'none', 'nichts da');
        """);

    [Fact]
    public void Unter_der_Maus_bleibt_die_Folge_im_Abschnitt() => RunAusgeblendet("""
        const first = built(five({ hidden: [DELTA, EPSILON].map(hide) }), OPEN);
        eq(under(first), [pD, pE], 'Ausgang');
        const newer = five({ hidden: [DELTA, EPSILON, KAPPA].map(hide) });
        newer.sessions = newer.sessions.map(s => (s.sessionId === 'e-past' ? { ...s, lastActivity: at(2026, 11, 20, 11, 30) } : s));
        eq(under(built(newer, OPEN)), [pE, pD, pK], 'ohne Maus nach der Zeit');
        eq(under(built(newer, { ...OPEN, hold: first.order })), [pD, pE, pK], 'gehalten: alte Folge, Neues hinten');
        """);

    // ---------- Zeichnen und Bedienen ----------

    private static void RunBedienung(string body) => RunAusgeblendet(Bedienung + body);

    /// <summary>Stand für die Liste: show([Pfade], weitere Felder) zeichnet mit diesen ausgeblendeten Projekten.</summary>
    private const string Bedienung = """
        focusEvents = true;
        const { list, tree } = rig();
        const show = (paths, f = {}) => list.update(view(sessions(), { folders: folders(), taskRuns: [], hidden: paths.map(hide), ...f }));
        const up = (k, name) => rowEl(tree, k).getAttribute(name);
        const has = (k, cls) => rowEl(tree, k).className.split(' ').includes(cls);
        const openHidden = () => { if (up('hidden', 'aria-expanded') === 'false') rowEl(tree, 'hidden').click(); };

        """;

    [Fact]
    public void Abschnitt_steht_im_Baum_mit_Pfeil_Zahl_und_gedaempften_Projekten() => RunBedienung("""
        show([DELTA, GAMMA]);
        eq([keysOf(tree).slice(-1), rowEl(tree, pD) === undefined], [['hidden'], true], 'letzte Zeile, das Projekt fehlt');
        const head = rowEl(tree, 'hidden');
        eq([head.className, text(head, 'wb-row__name'), head.getAttribute('aria-label'), head.getAttribute('aria-level')],
          ['wb-row wb-row--hgroup wb-row--end', '2 ausgeblendete anzeigen', '2 ausgeblendete anzeigen', '1'], 'Kopf');
        const shut = [up('hidden', 'aria-expanded'), one(head, 'wb-chev').children[0].textContent];
        head.click();
        eq([up('hidden', 'aria-expanded'), text(head, 'wb-row__name'), head.getAttribute('aria-label')],
          ['true', '2 ausgeblendete Projekte', '2 ausgeblendete Projekte'], 'offen');
        eq([shut[0], shut[1] !== one(head, 'wb-chev').children[0].textContent], ['false', true], 'vorher zu, der Pfeil dreht sich');
        eq([pD, pG].map(k => [has(k, 'wb-row--hidden'), has(k, 'wb-row--end'), has(k, 'wb-row--missing'), up(k, 'aria-level'), up(k, 'aria-expanded')]),
          [[true, true, false, '2', null], [true, true, true, '2', null]], 'Projekte darunter gedämpft, auf Ebene 2, ohne Pfeil');
        show([GAMMA]);
        eq([has(pD, 'wb-row--hidden'), has(pD, 'wb-row--end'), up(pD, 'aria-level'), up(pD, 'aria-expanded')], [false, false, '1', 'false'], 'wieder eingeblendet');
        show([DELTA], { taskRuns: [], taskRunsError: 'unreadable',
          sessions: sessions().concat([row('d-new', { cwd: DELTA, lastActivity: at(2026, 11, 20, 13, 0) })]) });
        eq(keysOf(tree).includes(pD) && !has(pD, 'wb-row--hidden'), false, 'ohne lesbare Läufe holt eine spätere Sitzung es nicht zurück');
        """);

    [Fact]
    public void Kopf_klappt_nur_und_waehlt_nichts() => RunBedienung("""
        show([DELTA, GAMMA]);
        list.select('s:b-run');
        const state = () => [up('hidden', 'aria-expanded'), focused()];
        rowEl(tree, 'hidden').click();
        eq(state(), ['true', 'hidden'], 'Klick klappt auf');
        rowEl(tree, 'hidden').fire('click', { detail: 2 });
        eq(state(), ['true', 'hidden'], 'der zweite Klick eines Doppelklicks zählt nicht');
        const seen = [];
        for (const [key, f] of [['Enter'], ['Enter', { repeat: true }], [' '], [' ', { repeat: true }], ['ArrowLeft'], ['ArrowLeft'], ['ArrowRight']]) {
          press(document.activeElement, key, f);
          seen.push(...state());
        }
        eq(seen, ['false', 'hidden', 'false', 'hidden', 'true', 'hidden', 'true', 'hidden', 'false', 'hidden', 'false', 'hidden', 'true', 'hidden'],
          'Enter, Leertaste, ← und →; Wiederholung klappt nicht');
        press(document.activeElement, 'ArrowRight');
        eq(focused(), pD, '→ am offenen Kopf: erstes Projekt darunter');
        press(document.activeElement, 'ArrowRight');
        eq(focused(), pD, '→ an einem ausgeblendeten Projekt: nichts');
        calls.length = 0;
        press(document.activeElement, 'ArrowLeft');
        eq([focused(), up('hidden', 'aria-expanded')], ['hidden', 'true'], '← an einem ausgeblendeten Projekt: zum Kopf');
        press(document.activeElement, 'ContextMenu');
        press(document.activeElement, 'F10', { shiftKey: true });
        press(document.activeElement, 'Delete');
        eq([calls, list.selected], [[], pD], 'kein Menü, kein Ausblenden, keine Wahl am Kopf');
        rowEl(tree, pD).focus();
        press(document.activeElement, 'ContextMenu');
        eq(calls, [['context', pD, 'keyboard']], 'das Projekt darunter hat ein Menü');
        """);

    [Fact]
    public void Entf_blendet_ein_Projekt_genau_einmal_aus() => RunBedienung("""
        show([GAMMA]);
        openHidden();
        calls.length = 0;
        const del = (k, f) => { rowEl(tree, k).focus(); press(document.activeElement, 'Delete', f); };
        del(pD);
        del(pD, { repeat: true });
        eq(calls, [['hide', pD]], 'ohne Ordnerliste, ohne Wiederholung');
        calls.length = 0;
        for (const k of [pA, pB, pG, 'hidden', 'all', 's:b-run']) del(k);
        eq(calls, [], 'offene Sitzung, schon ausgeblendet und andere Zeilen: nichts');
        """);

    [Fact]
    public void Fokus_geht_nach_dem_Ausblenden_zur_naechsten_sonst_zur_vorigen_Zeile() => RunBedienung("""
        const away = (key, paths, f = {}, before = []) => { show(before, f); rowEl(tree, key).focus(); show([...before, ...paths], f); return focused(); };
        eq(away(pD, [DELTA]), pG, 'zu: nächste Zeile');
        const noTail = { sessions: sessions().filter(s => s.sessionId !== 'o1') };
        eq(away(pG, [GAMMA], noTail), pD, 'zu, letzte Zeile: vorige');
        show([]);
        list.toggle(pD, true);
        rowEl(tree, 's:d-past').focus();
        show([DELTA]);
        eq(focused(), pG, 'Fokus auf einer Sitzung darin');
        show([GAMMA]);
        openHidden();
        eq(away(pD, [DELTA], {}, [GAMMA]), 's:o1', 'offen: die Zeile steht im Abschnitt, der Fokus geht trotzdem weiter');
        eq([has(pD, 'wb-row--hidden'), stop(tree)], [true, ['s:o1']], 'ein Tab-Halt an der neuen Stelle');
        rowEl(tree, pD).focus();
        show([DELTA, GAMMA], { now: T0 + 60000 });
        eq(focused(), pD, 'ein neuer Stand ohne Wechsel lässt den Fokus stehen');
        show([GAMMA]);
        eq([focused(), has(pD, 'wb-row--hidden')], [pD, false], 'beim Wiedereinblenden folgt der Fokus der Zeile');
        list.select('all', { keepFocus: true });
        eq([list.selected, focused(), stop(tree)], ['all', pD, [pD]], 'keepFocus: Auswahl ohne den Tab-Halt');
        document.activeElement.blur();
        show([DELTA, GAMMA]);
        eq([stop(tree), focused()], [['s:o1'], null], 'ohne Fokus in der Liste rückt nur der Tab-Halt');
        """);

    [Fact]   // ein verschwundener Lauf gäbe den Fokus an sein Projekt
    public void Fokus_auf_einem_Lauf_folgt_nicht_in_den_Abschnitt() => RunBedienung("""
        const runs = { taskRuns: [run(SID(1), { folder: DELTA })] };
        show([GAMMA], runs);
        openHidden();
        list.toggle(pD, true);
        list.toggle(tD, true);
        rowEl(tree, rk(1)).focus();
        eq(focused(), rk(1), 'Ausgang');
        show([DELTA, GAMMA], runs);
        eq(focused(), 's:o1', 'nächste Zeile statt des Projekts im Abschnitt');
        """);

    [Fact]
    public void Eine_gewaehlte_Sitzung_eines_ausgeblendeten_Projekts_zeigt_ihr_Projekt() => RunBedienung("""
        show([DELTA]);
        eq([list.select('s:d-past', { reveal: true }), keysOf(tree).includes('s:d-past')], [false, false], 'die Sitzung hat keine Zeile');
        eq([up('hidden', 'aria-expanded'), stop(tree)], ['true', [pD]], 'der Abschnitt klappt auf, das Projekt ist der Tab-Halt');
        show([]);
        eq(up(pD, 'aria-expanded'), 'false', 'das Aufdecken hat das Projekt nicht aufgeklappt');
        """);
}
