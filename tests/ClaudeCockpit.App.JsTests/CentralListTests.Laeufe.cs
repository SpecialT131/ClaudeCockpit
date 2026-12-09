// CentralListTests.Laeufe.cs – Tests für die Gruppe „Aufgaben“ in central-list.js
// Zweck: Teilklasse von CentralListTests mit demselben Rig (Zeilen und Ordner wie vom Host), erweitert um Läufe wie aus
//        central-task-runs (run(id, f)) und das Feld taskRuns der Eingabe: Gruppe unten im Projekt, beim ersten Zeigen zu, Kopf mit
//        Zahl und Marken (nur zugeklappt), Läufe auf Ebene 3 mit eigenen Positionen, höchstens fünf plus „weitere“ (laufende und im
//        Cockpit offene außerhalb der Grenze), Projekt nur mit Läufen, erstes Zeigen offener Projekte, Tasten im Baum (Tabelle 6),
//        Klick auf den Kopf, Strg+Klick und Strg+Leertaste, Fokus beim Verschwinden, Suche und leerer Satz, „Nach Zeit“, select mit
//        s:‹id›, keine Sitzung zweimal, Projektkopf ohne Läufe und der Zeitgeber „läuft seit“ nur bei aktiver Zentrale. Verglichen
//        werden Zustand, Klassen, aria-* und Wörter, nie Zeichen der Oberfläche (Symbole nur als Codepunkte der Symbolschrift).
//        Zeitzone der Engine Europe/Berlin; „jetzt“ ist Fr 20.11.2026 15:05 Ortszeit.
// Stand: 2026-11-28
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralListTests
{
    private static void RunLaeufe(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-list.js", "central-format.js", "central-runs.js")
            .Check(AgentWindowDom.FakeDom + Rig + Laeufe + body);

    /// <summary>Läufe wie aus central-task-runs (HostMessages.CentralTaskRuns) und Helfer der Gruppe.</summary>
    private const string Laeufe = """
        const SID = n => `5a6b7c8d-9e0f-4a1b-8c2d-3e4f5a6b7c${String(n).padStart(2, '0')}`;
        const run = (id, f = {}) => ({ sessionId: id, taskId: 't1', runId: 'r-' + id.slice(-2), name: 'Nachtbericht', folder: ALPHA,
          started: at(2026, 11, 20, 2, 0), ended: at(2026, 11, 20, 2, 5), state: 'done', costUsd: 0.12, seen: true, ...f });
        const tA = 't:c:\\projekte\\alpha', tD = 't:g:\\delta';
        const rk = n => 'r:' + SID(n);
        const ticking = () => [...timers.values()].filter(t => t.repeat).length;
        const marksOf = n => byClass(n, 'wb-tmark').map(m => [m.dataset.mark, m.className, m.getAttribute('title'), m.children[1].textContent]);
        const ariaOf = (t, k) => { const n = rowEl(t, k); return [n.getAttribute('aria-level'), n.getAttribute('aria-posinset'), n.getAttribute('aria-setsize')]; };

        """;

    [Fact]
    public void Ohne_Liste_keine_Gruppe() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions().concat([row(SID(1), { lastActivity: at(2026, 11, 20, 13, 0) })]), { folders: folders() }));
        eq(keysOf(tree).some(k => k.startsWith('t:') || k.startsWith('r:') || k.startsWith('mt:')), false, 'vor der ersten Liste keine Gruppe und kein Platzhalter');
        eq(keysOf(tree).includes('s:' + SID(1)), true, 'die Kennung eines späteren Laufs steht wie bisher als Sitzung');
        eq(rowEl(tree, pA).getAttribute('aria-label'), 'Alpha, Projekt, 8 Sitzungen, 1 wartet, Branch main', 'Projekt wie bisher');
        """);

    [Fact]
    public void Zeitgeber_laeuft_nur_aktiv_und_mit_laufender_Zeile() => RunLaeufe("""
        let elapsed = 0;
        const { list, tree } = rig({ now: () => T0 + elapsed });
        const running = run(SID(2), { state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 1) });
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1))] }));
        rowEl(tree, tA).click();
        eq([keysOf(tree).includes(rk(1)), ticking()], [true, 0], 'ohne laufende Laufzeile kein Zeitgeber');
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1)), running] }));
        const state = () => text(one(rowEl(tree, rk(2)), 'wb-row__l2'), 'wb-row__state');
        eq([ticking(), state()], [1, 'läuft seit 4:00'], 'laufende Zeile gezeigt, Zentrale aktiv: ein Zeitgeber');
        elapsed = 1000;
        advance(1000);
        eq([ticking(), state()], [1, 'läuft seit 4:01'], 'zählt je Sekunde');
        document.documentElement.setAttribute('data-window', 'inactive');
        elapsed = 2000;
        advance(1000);
        eq([ticking(), state()], [0, 'läuft seit 4:01'], 'nicht aktiv: der Zeitgeber endet, die Zeit steht');
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1)), running] }));
        eq(ticking(), 0, 'auch ein neuer Stand startet ihn nicht');
        document.documentElement.setAttribute('data-window', 'active');
        elapsed = 5000;
        list.syncTimer();
        eq([ticking(), state()], [1, 'läuft seit 4:05'], 'wieder aktiv: zählt weiter');
        rowEl(tree, tA).click();
        eq(ticking(), 0, 'Gruppe zu: keine laufende Zeile gezeigt');
        """);

    [Fact]
    public void Gruppe_steht_unten_im_Projekt_und_ist_zugeklappt() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1)),
          run(SID(2), { started: at(2026, 11, 19, 2, 0), ended: at(2026, 11, 19, 2, 4) })] }));
        eq(keysOf(tree).slice(0, 9), ['all', pA, 's:a-wait', 's:a-p1', 's:a-p2', 's:a-p3', 's:a-p4', mA, tA],
          'Gruppe unten im Projekt, nach den Sitzungen und „weitere“');
        eq(keysOf(tree).filter(k => k.startsWith('r:')), [], 'beim ersten Zeigen zu: keine Läufe');
        const head = rowEl(tree, tA);
        eq([head.getAttribute('aria-expanded'), head.getAttribute('aria-level'), head.className, head.getAttribute('title')],
          ['false', '2', 'wb-row wb-row--tgroup', 'Läufe automatischer Aufgaben'], 'Kopf: zu, Ebene 2, Tooltip');
        eq([text(head, 'wb-row__name'), text(head, 'wb-count'), head.getAttribute('aria-label')], ['Aufgaben', '2', 'Aufgaben, 2 Läufe, zugeklappt'],
          'Wort, Zahl und Name für Bildschirmleser');
        eq(byClass(head, 'wb-icon').map(n => n.textContent), ['\uE76C', '\uE916'], 'Pfeil zu, Symbol des Bereichs „Aufgaben“');
        eq(keysOf(tree).includes('t:d:\\beta'), false, 'ein Projekt ohne Läufe hat keine Gruppe');
        """);

    [Fact]
    public void Kopf_zugeklappt_zeigt_Zahl_und_Marken_in_der_Folge() => RunLaeufe("""
        const { list, tree } = rig();
        const live = row(SID(5), { source: 'cockpit', open: 'inCockpit', state: 'waiting', pid: 7005, lastActivity: at(2026, 11, 20, 15, 0), title: 'Fortgesetzt' });
        list.update(view(sessions().concat([live]), { folders: folders(), taskRuns: [
          run(SID(3), { state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 0) }),
          run(SID(4), { state: 'error', seen: false }),
          run(SID(5)),
        ] }));
        const head = rowEl(tree, tA);
        eq([text(head, 'wb-count'), marksOf(head)], ['3', [
          ['waiting', 'wb-tmark wb-st--waiting', '1 wartet', '1'],
          ['error', 'wb-tmark wb-st--error', '1 mit neuem Problem', '1'],
          ['running', 'wb-tmark wb-st--running', '1 läuft', '1'],
        ]], 'zu: Zahl und Marken wartet, Fehler, läuft');
        eq(byClass(head, 'wb-tmark').map(m => m.children[0].className), ['wb-icon', 'wb-icon', 'wb-icon wb-icon--spin'], 'nur „läuft“ dreht');
        eq(byClass(head, 'wb-tmark').map(m => m.children[0].textContent), ['\uEA8F', '\uEA39', '\uE895'], 'Symbole der Marken');
        eq(head.getAttribute('aria-label'), 'Aufgaben, 3 Läufe, 1 wartet, 1 mit neuem Problem, 1 läuft, zugeklappt', 'Name zu');
        eq(keysOf(tree).includes('s:' + SID(5)), false, 'der fortgesetzte Lauf steht nicht bei den Sitzungen');
        head.click();
        eq([byClass(head, 'wb-tmark').length, head.getAttribute('aria-label'), head.getAttribute('aria-expanded')],
          [0, 'Aufgaben, 3 Läufe, 1 wartet, 1 mit neuem Problem, 1 läuft, aufgeklappt', 'true'], 'aufgeklappt keine Marken');
        const resumed = rowEl(tree, rk(5));
        eq([text(one(resumed, 'wb-row__l2'), 'wb-row__state'), one(resumed, 'wb-mark').hidden, one(resumed, 'wb-mark').getAttribute('title'),
          one(resumed, 'wb-mark').children[0].textContent], ['wartet', false, 'Im Cockpit offen', '\uE7C4'], 'fortgesetzt: lebender Zustand, Marke „Im Cockpit offen“');
        eq(resumed.getAttribute('aria-label'), 'Aufgabe, Nachtbericht, wartet, 02:00, im Cockpit offen', 'Name des fortgesetzten Laufs');
        const failed = rowEl(tree, rk(4));
        eq([one(failed, 'wb-row__dot').hidden, one(failed, 'wb-mark').hidden, text(failed, 'wb-row__title'), text(failed, 'wb-row__time'),
          one(failed, 'wb-row__icon').className, text(one(failed, 'wb-row__l2'), 'wb-row__state')],
          [false, true, 'Nachtbericht', '02:00', 'wb-row__icon wb-st--error', 'Fehler'], 'ungesehener Fehler: Punkt, Name, Zeit, Wort');
        eq(failed.getAttribute('aria-label'), 'Aufgabe, Nachtbericht, Fehler, 02:00, ungesehen', 'Name mit „ungesehen“');
        eq([one(rowEl(tree, rk(3)), 'wb-row__dot').hidden, one(rowEl(tree, rk(3)), 'wb-icon--spin') !== undefined, rowEl(tree, rk(3)).className],
          [true, true, 'wb-row wb-row--run'], 'laufend: dreht, ohne Punkt, zweizeilige Laufzeile');
        """);

    [Fact]
    public void Laeufe_auf_Ebene_drei_mit_eigenen_Positionen() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), taskRuns: [
          run(SID(1), { folder: DELTA }), run(SID(2), { folder: DELTA, started: at(2026, 11, 19, 2, 0) }),
          run(SID(3), { folder: DELTA, started: at(2026, 11, 18, 2, 0) }), run(SID(4), { started: at(2026, 11, 17, 2, 0) })] }));
        list.select(pD, { focus: true });
        press(document.activeElement, 'ArrowRight');
        rowEl(tree, tD).click();
        eq([ariaOf(tree, 's:d-past'), ariaOf(tree, tD)], [['2', '1', '2'], ['2', '2', '2']], 'Kopf ist Geschwister der Sitzungen, hinter ihnen');
        eq([rk(1), rk(2), rk(3)].map(k => ariaOf(tree, k)), [['3', '1', '3'], ['3', '2', '3'], ['3', '3', '3']], 'Läufe auf Ebene 3, eigene Menge');
        eq([ariaOf(tree, mA), ariaOf(tree, tA)], [['2', '6', '7'], ['2', '7', '7']], 'im Projekt mit „weitere“: Kopf nach „weitere“');
        eq(keysOf(tree).indexOf(tD) - keysOf(tree).indexOf('s:d-past'), 1, 'Folge: Sitzung, dann Kopf');
        """);

    [Fact]
    public void Fuenf_Laeufe_dann_weitere_laufende_zaehlen_nicht() => RunLaeufe("""
        const { list, tree } = rig();
        const runs = [1, 2, 3, 4, 5, 6, 7, 8].map(i => run(SID(i), { started: at(2026, 11, 21 - i, 2, 0), ended: at(2026, 11, 21 - i, 2, 5) }))
          .concat([run(SID(9), { state: 'running', ended: null, started: at(2026, 11, 20, 15, 0) })]);
        list.update(view(sessions(), { folders: folders(), taskRuns: runs }));
        rowEl(tree, tA).click();
        const shown = () => keysOf(tree).filter(k => k.startsWith('r:'));
        const mtA = 'mt:c:\\projekte\\alpha';
        eq(shown(), [rk(9), rk(1), rk(2), rk(3), rk(4), rk(5)], 'laufender zuerst und außerhalb der Grenze, dann fünf neueste');
        eq([text(rowEl(tree, mtA), 'wb-row__label'), rowEl(tree, mtA).getAttribute('aria-level'), rowEl(tree, mtA).className],
          ['3 weitere zeigen', '3', 'wb-row wb-row--more wb-row--deep'], '„3 weitere zeigen“ auf Ebene 3');
        eq(text(rowEl(tree, tA), 'wb-count'), '9', 'der Kopf zählt alle');
        rowEl(tree, mtA).click();
        eq([shown().length, text(rowEl(tree, mtA), 'wb-row__label')], [9, 'Weniger zeigen'], 'alle und „Weniger zeigen“');
        rowEl(tree, mtA).click();
        eq(shown().length, 6, 'wieder fünf plus der laufende');
        """);

    [Fact]
    public void Projekt_nur_mit_Laeufen_erscheint() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1), { folder: 'K:\\Kappa', started: at(2026, 11, 20, 13, 0),
          ended: at(2026, 11, 20, 13, 5) })] }));
        const pK = 'p:k:\\kappa';
        eq(keysOf(tree).filter(k => k.startsWith('p:')), [pA, pB, pK, pD, pG], 'Rang nach der Zeit des jüngsten Laufs');
        const kappa = rowEl(tree, pK);
        eq([kappa.getAttribute('aria-label'), kappa.getAttribute('aria-expanded'), one(kappa, 'wb-chev').hidden, kappa.getAttribute('title'),
          text(kappa, 'wb-row__name'), text(kappa, 'wb-row__time')],
          ['Kappa, Projekt, keine Sitzungen', 'false', false, 'K:\\Kappa', 'Kappa', '13:05'], 'wie ein Projekt, ohne Zählung der Sitzungen');
        eq(rowEl(tree, pG).getAttribute('aria-label'), 'Gamma, Projekt, 0 Sitzungen, Ordner nicht gefunden', 'ohne Läufe wie bisher');
        list.select(pK, { focus: true });
        press(document.activeElement, 'ArrowRight');
        eq(keysOf(tree).slice(keysOf(tree).indexOf(pK), keysOf(tree).indexOf(pK) + 2), [pK, 't:k:\\kappa'], 'darunter nur die Gruppe');
        press(document.activeElement, 'ArrowRight');
        eq(focused(), 't:k:\\kappa', '→ zur Gruppe');
        """);

    [Fact]   // laufende Läufe stehen in der offenen Gruppe zuerst – auch der jüngste neue Lauf
    public void Laufender_Lauf_steht_in_der_Gruppe_an_erster_Stelle() => RunLaeufe("""
        const { list, tree } = rig();
        const folded = [run(SID(1), { started: at(2026, 11, 19, 2, 0) }), run(SID(2), { state: 'error', seen: false, started: at(2026, 11, 20, 2, 0) }),
          run(SID(3), { started: at(2026, 11, 18, 2, 0) })];
        list.update(view(sessions(), { folders: folders(), taskRuns: folded }));
        rowEl(tree, tA).click();
        eq(keysOf(tree).filter(k => k.startsWith('r:')), [rk(2), rk(1), rk(3)], 'ohne laufenden Lauf: neueste oben');
        // Der Lauf kommt später, nur aus der Liste „running“ (der Zustand der Anzeige und der der Sortierung sind derselbe).
        const running = run(SID(4), { state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 0) });
        list.update(view(sessions(), { folders: folders(), taskRuns: folded.concat([running]) }));
        eq(keysOf(tree).filter(k => k.startsWith('r:')), [rk(4), rk(2), rk(1), rk(3)], 'laufender Lauf zuerst, dann neueste oben');
        eq(text(one(rowEl(tree, rk(4)), 'wb-row__l2'), 'wb-row__state').startsWith('läuft'), true, 'die Zeile zeigt „läuft“');
        """);

    [Fact]   // mit der Maus über der Liste bleibt die Anordnung (Neues hinten) – nach dem Verlassen steht „läuft“ oben
    public void Laufender_Lauf_unter_der_Maus_hinten_nach_dem_Verlassen_zuerst() => RunLaeufe("""
        const { root, list, tree } = rig();
        const folded = [run(SID(1), { started: at(2026, 11, 19, 2, 0) }), run(SID(2), { started: at(2026, 11, 18, 2, 0) })];
        list.update(view(sessions(), { folders: folders(), taskRuns: folded }));
        rowEl(tree, tA).click();
        const keys = () => keysOf(tree).filter(k => k.startsWith('r:'));
        root.fire('pointerenter');
        const running = run(SID(4), { state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 0) });
        list.update(view(sessions(), { folders: folders(), taskRuns: folded.concat([running]) }));
        eq(keys(), [rk(1), rk(2), rk(4)], 'unter der Maus: alte Folge, Neues hinten');
        root.fire('pointerleave');
        eq(keys(), [rk(4), rk(1), rk(2)], 'nach dem Verlassen: laufende zuerst');
        """);

    [Fact]
    public void Erstes_Zeigen_klappt_Projekt_mit_laufendem_Lauf_auf_Gruppe_bleibt_zu() => RunLaeufe("""
        const runningDelta = run(SID(1), { folder: DELTA, state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 0) });
        const errorGamma = run(SID(2), { folder: GAMMA, state: 'error', seen: false });
        const doneKappa = run(SID(3), { folder: 'K:\\Kappa' });
        const a = rig();
        a.list.update(view(sessions(), { folders: folders(), taskRuns: [runningDelta, errorGamma, doneKappa] }));
        eq([pD, pG, 'p:k:\\kappa'].map(k => rowEl(a.tree, k).getAttribute('aria-expanded')), ['true', 'true', 'false'],
          'laufender Lauf und ungesehenes Problem: auf; sonst zu');
        eq([rowEl(a.tree, tD).getAttribute('aria-expanded'), rowEl(a.tree, 't:e:\\gamma').getAttribute('aria-expanded')], ['false', 'false'], 'die Gruppe bleibt zu');
        const b = rig();
        b.list.update(view(sessions(), { folders: folders() }));
        eq(rowEl(b.tree, pD).getAttribute('aria-expanded'), 'false', 'vor der Liste der Läufe zu');
        b.list.update(view(sessions(), { folders: folders(), taskRuns: [runningDelta] }));
        eq(rowEl(b.tree, pD).getAttribute('aria-expanded'), 'true', 'kommt die Liste später, klappt das Projekt einmal auf');
        b.list.select(pD, { focus: true });
        press(document.activeElement, 'ArrowLeft');
        b.list.update(view(sessions(), { folders: folders(), taskRuns: [runningDelta] }));
        eq(rowEl(b.tree, pD).getAttribute('aria-expanded'), 'false', 'danach gilt die Wahl des Owners');
        """);

    [Fact]
    public void Tasten_im_Baum() => RunLaeufe("""
        const { list, tree } = rig({ onSelect: (key, info) => calls.push(['select', key, info.kind, info.select]) });
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1), { folder: DELTA }),
          run(SID(2), { folder: DELTA, started: at(2026, 11, 19, 2, 0) })] }));
        list.select(pD, { focus: true });
        calls.length = 0;
        press(document.activeElement, 'ArrowRight');
        press(document.activeElement, 'ArrowRight');
        eq([focused(), calls], ['s:d-past', [['select', 's:d-past', 'session', { scope: 'session', key: 'd-past' }]]], '→ auf, → zur ersten Zeile');
        calls.length = 0;
        press(document.activeElement, 'ArrowDown');
        eq([focused(), list.selected, calls], [tD, 's:d-past', []], '↓ fokussiert den Kopf nur, wählt nicht');
        press(document.activeElement, 'ArrowRight');
        eq([rowEl(tree, tD).getAttribute('aria-expanded'), focused(), calls], ['true', tD, []], '→ am Kopf: aufklappen, Fokus bleibt');
        press(document.activeElement, 'ArrowRight');
        eq([focused(), calls], [rk(1), [['select', rk(1), 'run', { scope: 'session', key: SID(1) }]]], '→ aufgeklappt: zum ersten Lauf, wählt ihn');
        calls.length = 0;
        press(document.activeElement, 'ArrowDown');
        eq([focused(), calls], [rk(2), [['select', rk(2), 'run', { scope: 'session', key: SID(2) }]]], '↓ wählt Läufe wie Sitzungen');
        calls.length = 0;
        press(document.activeElement, 'ArrowLeft');
        eq([focused(), calls], [tD, []], '← vom Lauf zum Kopf');
        press(document.activeElement, 'ArrowLeft');
        eq([rowEl(tree, tD).getAttribute('aria-expanded'), keysOf(tree).includes(rk(1)), focused()], ['false', false, tD], '← am Kopf: zuklappen');
        press(document.activeElement, 'ArrowLeft');
        eq([focused(), calls], [pD, [['select', pD, 'project', { scope: 'project', key: DELTA }]]], '← am zugeklappten Kopf: zum Projekt');
        rowEl(tree, tD).focus();
        calls.length = 0;
        press(document.activeElement, 'Enter');
        press(document.activeElement, 'Enter', { repeat: true });
        eq([rowEl(tree, tD).getAttribute('aria-expanded'), calls], ['true', []], 'Eingabe am Kopf klappt auf, ohne Wiederholung, wählt nichts');
        const space = press(document.activeElement, ' ');
        press(document.activeElement, ' ', { repeat: true });
        eq([rowEl(tree, tD).getAttribute('aria-expanded'), space.prevented, calls], ['false', true, []], 'Leertaste klappt zu, ohne Wiederholung');
        press(document.activeElement, ' ');
        press(document.activeElement, 'ArrowRight');
        calls.length = 0;
        press(document.activeElement, 'Enter');
        eq(calls, [['activate', rk(1)]], 'Eingabe am gewählten Lauf: onActivate');
        rowEl(tree, rk(2)).focus();
        calls.length = 0;
        press(document.activeElement, 'Enter');
        eq(calls.map(c => c.slice(0, 2)), [['select', rk(2)], ['activate', rk(2)]], 'Eingabe an einem nicht gewählten Lauf: wählt, dann onActivate');
        """);

    [Fact]
    public void Klick_auf_Kopf_klappt_und_waehlt_nichts() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1))] }));
        calls.length = 0;
        rowEl(tree, tA).click();
        eq([rowEl(tree, tA).getAttribute('aria-expanded'), focused(), list.selected, calls], ['true', tA, 'all', []], 'Klick klappt auf, wählt nichts');
        eq(text(document.body, 'wb-list-status'), '', 'die Ansage folgt nach einem Augenblick');
        advance(60);
        eq(text(document.body, 'wb-list-status'), 'Aufgaben aufgeklappt', 'role="status" sagt es einmal');
        rowEl(tree, tA).fire('click', { detail: 2 });
        eq(rowEl(tree, tA).getAttribute('aria-expanded'), 'true', 'der zweite Klick eines Doppelklicks nicht');
        one(rowEl(tree, tA), 'wb-chev').click();
        advance(60);
        eq([rowEl(tree, tA).getAttribute('aria-expanded'), text(document.body, 'wb-list-status'), calls], ['false', 'Aufgaben zugeklappt', []],
          'Klick auf den Pfeil klappt genau einmal zu');
        rowEl(tree, tA).click();
        rowEl(tree, rk(1)).click();
        eq([calls, list.selected], [[['select', rk(1), 'pointer', true]], rk(1)], 'Klick auf einen Lauf wählt ihn');
        """);

    [Fact]
    public void Strg_Klick_auf_laufenden_Lauf_wirkt_nicht_auf_beendeten_wie_Sitzung() => RunLaeufe("""
        const { list, tree } = rig({ onSideToggle: (key, info, how) => calls.push(['side', key, info.kind, how.raise, info.session]) });
        const past = row(SID(8), { cwd: DELTA, title: 'Gespräch des Laufs' });
        list.update(view(sessions().concat([past]), { folders: folders(), taskRuns: [
          run(SID(7), { folder: DELTA, state: 'running', ended: null, seen: false, started: at(2026, 11, 20, 15, 0) }),
          run(SID(8), { folder: DELTA }), run(SID(9), { folder: DELTA, started: at(2026, 11, 19, 2, 0) })] }));
        rowEl(tree, tD).click();
        calls.length = 0;
        rowEl(tree, rk(7)).fire('click', { detail: 1, ctrlKey: true });
        eq([calls, focused(), list.selected], [[], rk(7), 'all'], 'Strg+Klick auf einen laufenden Lauf: keine Wirkung');
        eq(rowEl(tree, rk(7)).getAttribute('title'), 'Nachtbericht\nDer Lauf arbeitet ohne Terminal.', 'Tooltip nennt den Grund');
        eq(rowEl(tree, rk(8)).getAttribute('title'), 'Nachtbericht', 'sonst der volle Name');
        rowEl(tree, rk(8)).fire('click', { detail: 1, ctrlKey: true });
        eq(calls.map(c => c.slice(0, 4)), [['side', 's:' + SID(8), 'session', true]], 'Strg+Klick auf einen beendeten Lauf wie bei einer Sitzung');
        eq(calls[0][4] === past, true, 'mit der Sitzungszeile aus den Daten');
        eq([list.selected, focused()], ['all', rk(8)], 'wählt nicht, Fokus auf der Zeile');
        calls.length = 0;
        const space = target => target.fire('keydown', { key: ' ', code: 'Space', ctrlKey: true, altKey: false, shiftKey: false, metaKey: false });
        rowEl(tree, rk(9)).focus();
        space(document.activeElement);
        eq(calls, [['side', 's:' + SID(9), 'session', false, { sessionId: SID(9), source: 'past', cwd: DELTA, state: 'ended' }]],
          'Strg+Leertaste ohne Sitzungszeile: eine Zeile der früheren Sitzung im Ordner des Laufs');
        calls.length = 0;
        rowEl(tree, rk(7)).focus();
        const ev = space(document.activeElement);
        eq([calls, ev.prevented], [[], true], 'Strg+Leertaste auf einen laufenden Lauf: keine Wirkung');
        """);

    [Fact]
    public void Fokus_faellt_auf_den_Kopf_wenn_der_Lauf_verschwindet() => RunLaeufe("""
        const { list, tree } = rig();
        const running = run(SID(1), { state: 'running', ended: null, started: at(2026, 11, 20, 15, 0) });
        const only = { query: '', period: 'all', onlyActive: true };
        list.update(view(sessions(), { folders: folders(), taskRuns: [running, run(SID(2))] }));
        rowEl(tree, tA).click();
        list.select(rk(2), { focus: true });
        calls.length = 0;
        list.update(view(sessions(), { folders: folders(), taskRuns: [running, run(SID(2))], filter: only }));
        eq([keysOf(tree).includes(rk(2)), focused(), calls], [false, tA, []], '„Nur aktive“ nimmt den Lauf: Fokus auf den Kopf, ohne Meldung');
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1)), run(SID(2))], filter: only }));
        eq([keysOf(tree).includes(tA), focused(), document.activeElement !== document.body], [false, pA, true],
          'die ganze Gruppe ist weg: Fokus auf das Projekt, nie auf body');
        """);

    [Fact]
    public void Suche_klappt_die_Gruppe_auf_und_leerer_Satz_nennt_Laeufe() => RunLaeufe("""
        const { root, list, tree } = rig();
        const f = query => ({ query, period: 'all', onlyActive: false });
        const runs = [run(SID(1))];
        list.update(view(sessions(), { folders: folders(), taskRuns: runs }));
        list.update(view(sessions(), { folders: folders(), taskRuns: runs, filter: f('nacht') }));
        eq(keysOf(tree), ['all', pA, tA, rk(1)], 'Treffer im Namen: Projekt und Gruppe auf');
        list.update(view(sessions(), { folders: folders(), taskRuns: runs, filter: f('fertig') }));
        eq(keysOf(tree), ['all', pA, tA, rk(1)], 'Treffer im Zustandswort');
        list.select(tA, { focus: true });
        press(document.activeElement, 'ArrowLeft');
        eq(keysOf(tree), ['all', pA, tA], 'während der Suche zuklappbar');
        list.update(view(sessions(), { folders: folders(), taskRuns: runs, filter: f('xyz') }));
        const empty = () => one(root, 'wb-list-empty');
        eq([empty().querySelector('b').textContent, text(root, 'wb-linkbtn')], ['Keine Sitzung und kein Lauf passt zu „xyz“.', 'Suche leeren'],
          'mit Läufen nennt der Satz auch Läufe');
        list.update(view(sessions(), { folders: folders(), filter: f('xyz') }));
        eq(empty().querySelector('b').textContent, 'Keine Sitzung passt zu „xyz“.', 'ohne Läufe wie bisher');
        list.update(view(sessions(), { folders: folders(), taskRuns: runs, filter: f('') }));
        eq(rowEl(tree, tA).getAttribute('aria-expanded'), 'false', 'ohne Suche wieder die eigene Wahl (zu)');
        """);

    [Fact]
    public void Nach_Zeit_Gruppe_am_Ende_Ebene_eins() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), mode: 'time', taskRuns: [run(SID(1)),
          run(SID(2), { folder: DELTA, started: at(2026, 11, 19, 2, 0), ended: at(2026, 11, 19, 2, 5) })] }));
        const keys = keysOf(tree);
        eq(keys[keys.length - 1], 't:*', 'eigene Gruppe am Ende der Liste');
        const head = rowEl(tree, 't:*');
        eq([head.getAttribute('aria-level'), head.getAttribute('aria-posinset'), head.getAttribute('aria-setsize'), head.getAttribute('aria-expanded'),
          head.className, head.getAttribute('role')], ['1', '13', '13', 'false', 'wb-row wb-row--tgroup wb-row--end', 'treeitem'],
          'Ebene 1, zugeklappt, ein Baumknoten (keine klebende Zeitgruppe)');
        eq(tree.children.filter(n => n.className === 'wb-group').map(n => n.textContent).includes('Aufgaben'), false, 'keine Zeitgruppe „Aufgaben“');
        head.click();
        eq([ariaOf(tree, rk(1)), ariaOf(tree, rk(2))], [['2', '1', '2'], ['2', '2', '2']], 'Läufe auf Ebene 2');
        eq([rk(1), rk(2)].map(k => [text(rowEl(tree, k), 'wb-row__proj'), one(rowEl(tree, k), 'wb-row__proj').hidden, rowEl(tree, k).className]),
          [['Alpha', false, 'wb-row wb-row--run wb-row--end'], ['Delta', false, 'wb-row wb-row--run wb-row--end']], 'Projektname in Zeile 2');
        eq(rowEl(tree, rk(2)).getAttribute('aria-label'), 'Aufgabe, Nachtbericht, fertig, Gestern 02:00, Projekt Delta', 'Name mit Projekt');
        eq(keys.filter(k => k.startsWith('s:')).length, 11, 'die Sitzungen stehen wie bisher in den Tagesgruppen');
        list.update(view(sessions(), { folders: folders(), mode: 'project', taskRuns: [run(SID(1))] }));
        eq(text(rowEl(tree, tA), 'wb-row__name'), 'Aufgaben', 'zurück nach Projekt: die Gruppe im Projekt');
        """);

    [Fact]
    public void select_s_trifft_die_Laufzeile() => RunLaeufe("""
        const { list, tree } = rig();
        list.update(view(sessions(), { folders: folders(), taskRuns: [run(SID(1), { folder: DELTA })] }));
        eq(list.select('s:' + SID(1), { reveal: true, focus: true }), true, 'sichtbar gemacht');
        eq([list.selected, focused(), rowEl(tree, pD).getAttribute('aria-expanded'), rowEl(tree, tD).getAttribute('aria-expanded'),
          rowEl(tree, rk(1)).getAttribute('aria-selected')], [rk(1), rk(1), 'true', 'true', 'true'], 'Projekt und Gruppe auf, die Laufzeile gewählt');
        calls.length = 0;
        const b = rig();
        const own = sessions().concat([row(SID(3), { cwd: DELTA })]);
        b.list.update(view(own, { folders: folders() }));
        b.list.select('s:' + SID(3));
        b.list.update(view(own, { folders: folders(), taskRuns: [run(SID(3), { folder: DELTA })] }));
        eq([b.list.selected, calls], [rk(3), [['select', rk(3), 'follow', true]]], 'erscheint die Laufzeile später, folgt die Auswahl');
        """);

    [Fact]
    public void Sitzung_eines_Laufs_steht_nie_zweimal() => RunLaeufe("""
        const { list, tree } = rig();
        const upper = SID(1).toUpperCase();
        const own = sessions().concat([row(upper, { lastActivity: at(2026, 11, 20, 14, 0) })]);
        list.update(view(own, { folders: folders() }));
        eq(keysOf(tree).includes('s:' + upper), true, 'Gegenprobe: ohne Liste eine Sitzung');
        list.update(view(own, { folders: folders(), taskRuns: [run(SID(1))] }));
        rowEl(tree, tA).click();
        eq([keysOf(tree).includes('s:' + upper), keysOf(tree).includes(rk(1)), text(rowEl(tree, 'all'), 'wb-row__count')],
          [false, true, '11 Sitzungen'], 'genau eine Zeile, die des Laufs (Groß/Klein egal); „Alle Projekte“ zählt ihn nicht');
        """);

    [Fact]
    public void Projektkopf_zaehlt_Laeufe_nicht() => RunLaeufe("""
        const { list, tree } = rig();
        const live = row(SID(5), { cwd: DELTA, source: 'cockpit', open: 'inCockpit', state: 'waiting', pid: 7005, lastActivity: at(2026, 11, 20, 15, 0) });
        list.update(view(sessions().concat([live]), { folders: folders(), taskRuns: [run(SID(5), { folder: DELTA })] }));
        eq(keysOf(tree).filter(k => k.startsWith('p:')), [pA, pB, pD, pG], 'der wartende fortgesetzte Lauf hebt das Projekt nicht');
        eq(rowEl(tree, pD).getAttribute('aria-expanded'), 'true', 'im Cockpit offen: beim ersten Zeigen auf');
        list.select(pD, { focus: true });
        press(document.activeElement, 'ArrowLeft');
        const delta = rowEl(tree, pD);
        eq([one(delta, 'wb-row__sum').hidden, delta.getAttribute('aria-label')], [true, 'Delta, Projekt, 1 Sitzung'], 'Projektkopf ohne den Lauf');
        press(document.activeElement, 'ArrowRight');
        eq(marksOf(rowEl(tree, tD)).map(m => m[0]), ['waiting'], 'die Marke „wartet“ steht am Kopf der Gruppe');
        """);
}
