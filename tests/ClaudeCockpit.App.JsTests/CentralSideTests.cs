// CentralSideTests.cs – Tests für central-side.js
// Stand: 2026-12-08
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralSideTests
{
    private static void Run(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-side.js").Check(Rig + body);

    private const string Rig = """
        const g = h => String.fromCharCode(h);
        const G = n => `0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d${String(n).padStart(2, '0')}`;
        const row = (id, f = {}) => ({ sessionId: id, source: 'cockpit', open: 'inCockpit', cwd: 'C:\\Projekte\\Alpha', title: 'Titel ' + id,
          state: 'idle', waitingFor: null, lastActivity: '2026-11-20T10:00:00Z', pid: null, context: null, attached: false, endedCockpit: false,
          frame: 'none', front: false, column: null, ...f });
        const ctxOf = (frame, sessions = []) => ({ canStart: true, frame, sessions, folders: [] });
        let clock = 1000000;
        const now = () => clock;

        """;

    [Fact]
    public void Zustand_des_Nebeneinanders_und_Gruende() => Run("""
        const A = row(G(1), { pid: 1, frame: 'framed', column: 1 }), B = row(G(2), { pid: 2, frame: 'framed', column: 2 });
        const two = { maxColumns: 2, columns: [G(1), G(2)] };
        eq(sideState(two, [A, B]), { on: true, count: 2, max: 2, full: true, narrow: false }, 'zwei von zwei: voll');
        eq(sideState(two, [A]), { on: false, count: 0, max: 2, full: false, narrow: false }, 'ohne Zeilen besteht es nicht (wie sideView, K-5)');
        eq(sideState({ maxColumns: 1, columns: [] }, []).narrow, true, 'eine Spalte passt: zu schmal');
        eq(sideState(null, []), { on: false, count: 0, max: 3, full: false, narrow: false }, 'ohne Fläche: nichts gesperrt, der Host entscheidet');
        const C = row(G(3), { pid: 3, frame: 'framed' });
        const entry = (r, frame, sessions) => { const e = sideMenuEntry(r, { canStart: true, frame, sessions }); return e && [e.checked, e.action.reason]; };
        eq(entry(C, two, [A, B, C]), [false, 'Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.'], 'voll: derselbe Satz wie der Hinweis (UX N4)');
        eq(entry(A, two, [A, B, C]), [true, null], 'eine Spalte darf immer heraus');
        eq(entry(C, { maxColumns: 1, columns: [] }, [C]), [false, 'Der Rahmen ist zu schmal für ein Nebeneinander.'], 'zu schmal (K-3)');
        eq(entry(row(G(4), { source: 'terminal', open: 'elsewhere' }), null, []),
          [false, 'Diese Sitzung läuft in einem anderen Programm – nebeneinander geht nur mit Cockpits.'], 'Terminal: Satz aus 4.8 (UX K6)');
        eq(entry(row(G(5), { source: 'past', open: 'notOpen', state: 'ended', cwd: null }), null, []),
          [false, 'Ordner unbekannt – diese Sitzung kann nicht nebeneinander liegen.'], 'ohne Ordner: Satz aus 4.8');
        eq(entry(row(G(6), { source: 'background', open: 'backgroundRunning' }), null, []),
          [false, 'Eine Hintergrund-Sitzung kommt erst nach „Anhängen“ ins Nebeneinander.'], 'Hintergrund');
        eq(entry(row(G(7), { source: 'past', open: 'gone', state: 'ended', backgroundId: 'a1b2c3d4' }), null, []),
          [false, 'Diese Hintergrund-Sitzung lässt sich nicht mehr öffnen.'], 'verwaist');
        const button = (r, frame, sessions) => { const b = sideButton(r, rowTarget(r), ctxOf(frame, sessions)); return [b.act, b.reason]; };
        eq(button(C, { maxColumns: 1, columns: [] }, [C, B]), ['side', 'Der Rahmen ist zu schmal für ein Nebeneinander.'], '„Nebeneinander“ mit Pfeil, zu schmal');
        eq(button(C, two, [A, B, C]), ['side-add', 'Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.'], 'hinzufügen voll');
        eq(button(C, { maxColumns: 3, columns: [] }, [C]), ['side', 'Kein anderes Cockpit offen – ruhende Sitzungen mit Strg+Klick in der Liste dazunehmen.'],
          'kein anderes Cockpit');
        eq(button(C, { maxColumns: 3, columns: [] }, [C, B]), ['side', null], 'frei');
        """);

    [Fact]
    public void Menue_Nebeneinander_mit_und_eine_Nachricht() => Run("""
        const S = row(G(1), { pid: 11, frame: 'framed', front: true, title: 'Diese' });
        const W = row(G(2), { pid: 12, state: 'waiting', cwd: 'D:\\Beta', title: 'Wartet', lastActivity: '2026-11-20T09:00:00Z' });
        const R = row(G(3), { pid: 13, state: 'working', title: 'Läuft' });
        const P = row('pid:14', { pid: 14, state: 'idle', title: 'Ohne Kennung' });
        const cands = sideCandidates(S, [S, R, W, P, row(G(9), { source: 'terminal', open: 'elsewhere' })], []);
        eq(cands.map(c => [c.title, c.project, c.state, c.symbol, c.cls, c.target]),
          [['Wartet', 'Beta', 'wartet', g(0xEA8F), 'waiting', { sessionId: G(2) }], ['Läuft', 'Alpha', 'läuft', g(0xE895), 'running', { sessionId: G(3) }],
            ['Ohne Kennung', 'Alpha', 'ruhig', g(0xE708), 'idle', { pid: 14 }]], 'andere offene Cockpits mit Zustandssymbol, nach Zustand');
        const items = sideMenuItems(cands);
        eq(items.map(i => i.kind ?? 'item'), ['heading', 'item', 'item', 'item', 'separator', 'note'], 'Kopf, Einträge, Trenner, Fuß als Hinweis');
        eq([items[0].label, items[5].label], ['Nebeneinander mit', 'Weitere Sitzungen: Strg+Klick oder Strg+Leertaste in der Liste'],
          'Kopf und Fuß mit Bezugswort (UX K7, N3)');
        eq([items[1].label, items[1].hint, items[1].symbol, items[1].symbolClass, items[1].title],
          ['Wartet', 'Beta', g(0xEA8F), 'wb-st--waiting', 'wartet, Projekt Beta'], 'Eintrag: Symbol mit Farbe, Titel, Projekt rechts');
        eq(sideWithMessage(S, cands[0]), { type: 'central-side-with', fields: { sessionId: G(1), withSessionId: G(2) } }, 'eine Nachricht, beide Kennungen');
        eq(sideWithMessage(P, cands[0]).fields, { pid: 14, withSessionId: G(2) }, 'diese Zeile ohne Kennung über pid');
        eq(sideWithMessage(S, cands[2]).fields, { sessionId: G(1), withPid: 14 }, 'die gewählte ohne Kennung über withPid');
        eq(sideWithMessage(S, { target: null }), null, 'ohne Ziel nichts');
        """);

    [Fact]
    public void Antworten_auf_Handlungen() => Run("""
        const A = row(G(1), { pid: 1, frame: 'framed', column: 1 }), B = row(G(2), { pid: 2, frame: 'framed', column: 2 });
        const P = row('pid:7000', { pid: 7000, frame: 'detached', title: 'Ohne Kennung' });
        const side2 = { maxColumns: 3, columns: [G(1), G(2)] };
        const answers = createSideAnswers({ now });
        const first = answers.expect({ kind: 'toggle', key: 's:pid:7000', row: P, frame: side2, sessions: [A, B, P], select: true });
        eq([answers.answer([A, B, P], side2), answers.isPending(first)], [[], true], 'unveränderter Stand: keine Antwort');
        const P2 = row(G(8), { pid: 7000, frame: 'framed', column: 3, title: 'Ohne Kennung' });
        eq(answers.answer([A, B, P2], { maxColumns: 3, columns: [G(1), G(2), G(8)] }),
          [{ id: first, text: 'Nebeneinander: Spalte 3 von 3.', select: true, key: 's:' + G(8) }], 'die Zeile bekommt ihre Kennung: über pid gefunden (K-4)');
        eq([answers.pending(), answers.isPending(first)], [false, false], 'beantwortet');
        const F = row(G(4), { pid: 4, frame: 'framed' });
        answers.expect({ kind: 'toggle', key: 's:' + G(4), row: F, frame: null, sessions: [F], select: false, viaKey: true });
        eq(answers.answer([{ ...F, front: true }], { maxColumns: 3, columns: [] }).map(r => r.text),
          ['Liegt vorn im Rahmen. Strg+Leertaste auf einer weiteren Sitzung legt sie daneben.'], 'nach Strg+Leertaste die Taste nennen (UX K7)');
        answers.expect({ kind: 'toggle', key: 's:' + G(4), row: F, frame: null, sessions: [F], select: true });
        eq(answers.answer([{ ...F, front: true }], { maxColumns: 3, columns: [] }).map(r => r.text),
          ['Liegt vorn im Rahmen. Strg+Klick auf eine weitere Sitzung legt sie daneben.'], 'nach Strg+Klick');
        // Code N-4: eine zweite Handlung ersetzt die Erwartung eines laufenden Starts nicht.
        const R = row(G(5), { source: 'past', open: 'notOpen', state: 'ended', cwd: 'C:\\Projekte\\Alpha' });
        const C = row(G(6), { pid: 6, frame: 'framed', front: true });
        const start = answers.expect({ kind: 'with', key: 's:' + G(5), row: R, frame: null, sessions: [R, C], select: true, start: true });
        const toggle = answers.expect({ kind: 'toggle', key: 's:' + G(6), row: C, frame: null, sessions: [R, C], select: false, viaKey: true });
        const C2 = { ...C, front: false, column: 1 }, D = row(G(7), { pid: 7, frame: 'framed', column: 2 });
        eq(answers.answer([R, C2, D], { maxColumns: 3, columns: [G(6), G(7)] }).map(r => [r.id, r.text]), [[toggle, 'Nebeneinander: Spalte 1 von 2.']],
          'die zweite Handlung wird beantwortet');
        eq([answers.isPending(start), answers.isPending(toggle)], [true, false], 'der Start wartet weiter');
        const R2 = { ...R, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 55, frame: 'framed', column: 3 };
        eq(answers.answer([R2, C2, D], { maxColumns: 3, columns: [G(6), G(7), G(5)] }), [{ id: start, text: 'Nebeneinander: Spalte 3 von 3.', select: true,
          key: 's:' + G(5) }], 'dann der Start (Auswahl „Nebeneinander“ bleibt erhalten)');
        // R6-12: ein Hinweis mit scope „frame“ beendet genau eine Handlung – die älteste ohne Start, sonst die älteste; Fristen.
        const one = answers.expect({ kind: 'toggle', key: 's:' + G(4), row: F, frame: null, sessions: [F], select: true });
        const two = answers.expect({ kind: 'toggle', key: 's:' + G(1), row: A, frame: side2, sessions: [A, B], select: true });
        eq([answers.cancelNotice(), answers.isPending(one), answers.isPending(two)], [one, false, true], 'Hinweis zur Handlung: die älteste endet');
        eq([answers.cancelNotice(), answers.cancelNotice(), answers.pending()], [two, null, false], 'danach die nächste, dann keine');
        const started = answers.expect({ kind: 'with', key: 's:' + G(5), row: R, frame: null, sessions: [R], select: true, start: true });
        const later = answers.expect({ kind: 'toggle', key: 's:' + G(1), row: A, frame: side2, sessions: [A, B], select: false });
        eq([answers.cancelNotice(), answers.isPending(started)], [later, true], 'ein Start endet zuletzt: sein Ablauf beim Host ist meist schon vorbei');
        eq([answers.cancelNotice(), answers.pending()], [started, false], 'dann der Start');
        const again = answers.expect({ kind: 'toggle', key: 's:' + G(1), row: A, frame: side2, sessions: [A, B], select: false });
        const replaced = answers.expect({ kind: 'remove', key: 's:' + G(1), row: A, frame: side2, sessions: [A, B], select: false });
        eq([answers.isPending(again), answers.isPending(replaced)], [false, true], 'eine neue Handlung an derselben Zeile ersetzt die alte');
        answers.cancel();
        const resting = answers.expect({ kind: 'with', key: 's:' + G(5), row: R, frame: null, sessions: [R], select: true, start: true });
        clock += 20000;
        eq([answers.answer([R], null), answers.isPending(resting)], [[], true], 'ein Start darf bis 30 s dauern (R6-7)');
        clock += 11000;
        eq([answers.answer([R], null), answers.pending()], [[], false], 'nach 30 s verfällt die Erwartung');
        answers.expect({ kind: 'toggle', key: 's:' + G(4), row: F, frame: null, sessions: [F], select: true });
        clock += 11000;
        eq(answers.pending(), true, 'ohne Start gilt die Frist erst beim nächsten Stand');
        eq([answers.answer([F], null), answers.pending()], [[], false], 'ohne Start nach 10 s verfallen');
        """);
    [Fact]   // ein beendetes Cockpit im Rahmen bietet nichts, was nur mit einem lebenden wirkt
    public void Beendetes_Cockpit_im_Rahmen_bietet_Herausnehmen_gesperrt_mit_Grund() => Run("""
        const A = row(G(1), { pid: 1, frame: 'framed', column: 1 });
        const E = row(G(2), { source: 'past', open: 'notOpen', state: 'ended', endedCockpit: true, frame: 'framed', column: 2 });
        const two = { maxColumns: 3, columns: [G(1), G(2)] };
        const sessions = [A, E];
        const acts = r => frameActions(r, ctxOf(two, sessions), { resting: r.open !== 'inCockpit' }).map(a => [a.act, a.reason]);
        eq(acts(A), [['side-remove', null], ['release', null]], 'lebende Spalte: Herausnehmen und Lösen wirken');
        eq(acts(E), [['side-remove', ENDED_SIDE_REASON]], 'beendete Spalte: nur „Herausnehmen“, gesperrt mit Grund (kein „Lösen“, kein „Hinzufügen“)');
        const e = sideMenuEntry(E, { canStart: true, frame: two, sessions });
        eq([e.checked, e.action.reason, e.action.start], [true, ENDED_SIDE_REASON, false], 'Menüeintrag: angehakt, gesperrt, startet nichts');
        const cols = sideDetailView({ now: Date.parse('2026-11-20T12:00:00Z'), tz: 'Europe/Berlin', folders: [] }, { rows: [A, E], count: 2, max: 3 }).columns;
        eq(cols.map(c => [c.remove.reason, c.front.reason, c.front.message.type]),
          [[null, null, 'central-side-front'], [ENDED_SIDE_REASON, null, 'central-side-front']],
          'Karten: „Nach vorn“ geht bei beiden (das Fenster steht), „Herausnehmen“ nur beim lebenden');
        """);
    [Fact]   // 4.4: fällt ein Nebeneinander auf eine Spalte, geht die Auswahl auf deren Sitzung
    public void Rueckfall_wenn_das_Nebeneinander_endet() => Run("""
        const A = row(G(1), { pid: 1, frame: 'framed' }), B = row(G(2), { pid: 2, frame: 'framed', front: true }), C = row(G(3), { pid: 3, frame: 'framed', front: true });
        eq(leaveSideTarget([C, A, B], { maxColumns: 3, columns: [] }, [G(1), G(2)]).sessionId, G(2), 'vorn unter den bisherigen Spalten zuerst');
        eq(leaveSideTarget([C, A], { maxColumns: 3, columns: [] }, [G(1), G(2)]).sessionId, G(3), 'sonst irgendeine vorn');
        eq(leaveSideTarget([A], { maxColumns: 3, columns: [] }, [G(1), G(2)]).sessionId, G(1), 'sonst die erste bisherige Spalte');
        eq(leaveSideTarget([], null, [G(1)]), null, 'sonst nichts (Alle Projekte)');
        eq([isFrontRow(B, null), isFrontRow(A, null)], [true, false], 'vorn im Rahmen');
        """);

    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    [Fact]
    public void Gruende_Ansagen_und_Knoepfe_englisch_ohne_deutsche_Zeichen() =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-side.js").Check(Rig + """
        const seen = [];
        const A = row(G(1), { pid: 1, frame: 'framed', column: 1 }), B = row(G(2), { pid: 2, frame: 'framed', column: 2 });
        const D = row(G(3), { pid: 3, frame: 'detached' });
        const two = { maxColumns: 2, columns: [G(1), G(2)] };
        eq([NO_CLAUDE_REASON, NO_OTHER_REASON, NARROW_REASON, TERMINAL_SIDE_REASON, BACKGROUND_SIDE_REASON, ENDED_SIDE_REASON, NO_FOLDER_SIDE_REASON,
          SIDE_HINT, SIDE_MORE_NOTE, sideFullReason(2)].map(s => (seen.push(s), s)),
          ['Claude Code was not found – see Prerequisites.',
            'No other Cockpit is open – add idle sessions with Ctrl+click in the list.',
            'The frame is too narrow for side by side.',
            'This session is running in another program – side by side only works with Cockpits.',
            'A background session can only go side by side after "Attach".',
            'The Cockpit has ended – close its window to free the column.',
            'Folder unknown – this session cannot go side by side.',
            'Add another session: Ctrl+click or Ctrl+Space in the list. Clicking another running session ends side by side.',
            'More sessions: Ctrl+click or Ctrl+Space in the list',
            'No more fit side by side – at most 2 columns in the frame.'], 'Gründe');
        eq([SIDE_SAYS.column(1, 2), SIDE_SAYS.removed, SIDE_SAYS.ended, SIDE_SAYS.frontClick, SIDE_SAYS.frontKey].map(s => (seen.push(s), s)),
          ['Side by side: column 1 of 2.', 'Removed from side by side.', 'Side by side ended.',
            'At the front of the frame. Ctrl+click on another session puts it alongside.',
            'At the front of the frame. Ctrl+Space on another session puts it alongside.'], 'Ansagen');
        eq([null, { kind: 'front' }, { kind: 'framed' }, { kind: 'column' }, { kind: 'detached' }].map(l => (seen.push(frontTitle(l)), frontTitle(l))),
          ['Puts the Cockpit in the frame and brings it to the front', 'Brings the Cockpit in the frame to the front', 'Brings the Cockpit in the frame to the front',
            'Brings all columns to the front, this one last', 'Brings the Cockpit to the front where it lies'], 'Tooltips „nach vorn“');
        const acts = r => frameActions(r, ctxOf(two, [A, B, D])).map(a => (seen.push(a.label), seen.push(a.title ?? ''), [a.label, a.title]));
        eq(acts(A), [['Remove from side by side', null], ['Detach', 'Detach from the frame – the Cockpit returns to its previous position']], 'Spalte: Herausnehmen, Detach');
        eq(acts(D), [['Re-attach', 'Puts the Cockpit back into the Hub frame'], ['Add to side by side', null]], 'gelöst: Re-attach');
        eq(frameActions(row(G(4), { pid: 4 }), ctxOf(two, [A, B]))[0].label, 'Add to side by side', 'läuft schon: Hinzufügen');
        const items = sideMenuItems([{ key: 'k', title: 'T', project: 'Beta', symbol: 'x', cls: 'waiting', state: 'waiting' }]);
        eq([items[0].label, items[1].title, items[3].label], ['Side by side with', 'waiting, Project Beta', SIDE_MORE_NOTE], 'Menü');
        const v = sideDetailView({ now: Date.parse('2026-11-20T12:00:00Z'), tz: 'Europe/Berlin', folders: [] }, { rows: [A, B], count: 2, max: 3 });
        eq([v.title, v.chips.map(c => c.text), v.actions.map(a => a.label), v.hint, v.columns[0].label, v.columns[0].front.label, v.columns[0].remove.label],
          ['Side by side', ['2 columns', 'at most 3 in the frame'], ['Bring all to front', 'End side by side'], SIDE_HINT,
            'Column 1 of 2: Titel ' + G(1) + ', idle', 'Bring Cockpit to front', 'Remove from side by side'], 'Seite „Nebeneinander“');
        eq(seen.every(s => !/[äöüÄÖÜß„“]/.test(s)), true, 'kein deutsches Zeichen');
        """);
}
