// BackgroundFormatTests.cs – Tests für background-format.js
// Zweck: hält die reinen Regeln fest: gültige Einträge aus
//        snapshot.background.sessions, Zustände mit Symbol, Text und Klasse, Titel mit und ohne Kurzkennung, Ein- und
//        Mehrzahl aller Zähler, die Zeile der Seitenleiste (auch in Teilen), der Satz im Endbereich nach /bg und die
//        Texte des Dialogs beim Schließen. Ungültige Kennungen (Regel der Kurzkennung aus HookOrigin)
//        erscheinen nie als Kurzkennung. backgroundWaitingText für den Kopf des Rahmens.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class BackgroundFormatTests
{
    private static void Check(string body) => JsModule.Load("background-format.js", "icons.js").Check("""
        const bg = (key, f = {}) => ({ key, jobId: key, state: 'running', agents: 0, since: '2026-11-07T10:00:00Z',
          lastActivity: '2026-11-07T10:05:00Z', attention: null, ...f });

        """ + body);

    [Fact]
    public void Konstanten() => Check("""
        eq(BACKGROUND_FRAME, 'background', 'Schlüssel des Rahmens (AgentWindowFrames.Background)');
        eq(BACKGROUND_HINT, 'In Claudes Agentenansicht öffnen: ← bei leerer Eingabe', 'Satz der Kachel (H4)');
        """);

    [Fact]
    public void Zustaende_mit_Symbol_Text_und_Klasse() => Check("""
        const bsv = s => backgroundStateView(s);
        eq(bsv('running'), { icon: 'running', text: 'läuft', cls: 'state-running' }, 'läuft');
        eq(bsv('waiting'), { icon: 'waiting', text: 'wartet', cls: 'state-waiting' }, 'wartet');
        eq(bsv('ready'), { icon: 'idle', text: 'bereit', cls: 'state-idle' }, 'bereit');
        eq(new Set(['running', 'waiting', 'ready'].map(s => backgroundStateView(s).icon)).size, 3, 'Symbole unterscheiden sich');
        eq(['running', 'waiting', 'ready', 'done'].map(s => 'symbol' in backgroundStateView(s)), [false, false, false, false], 'kein Feld symbol (R0-10)');
        eq(backgroundStateView('done').icon !== backgroundStateView('running').icon && backgroundStateView('done').icon === backgroundStateView(1).icon, true, 'Symbol des unbekannten Zustands: eigenes, immer dasselbe');
        const unknown = { icon: 'unknown', text: 'unbekannt', cls: 'state-unknown' };
        eq([bsv('done'), bsv('toString'), bsv(undefined), bsv(1)],
          [unknown, unknown, unknown, unknown], 'sonst unbekannt (auch geerbte Namen)');
        eq(['running', 'waiting', 'ready', '?'].map(s => backgroundStateView(s).icon), ['running', 'waiting', 'idle', 'unknown'], 'icon je Zustand');
        eq(['running', 'waiting', 'ready', '?'].every(s => backgroundStateView(s).icon in ICONS), true, 'icon ist Schlüssel von ICONS');
        const view = backgroundStateView('running');
        view.text = 'x';
        eq(backgroundStateView('running').text, 'läuft', 'Rückgabe ist eine Kopie');
        """);

    [Fact]
    public void Gueltige_Sitzungen_aus_dem_Schnappschuss() => Check("""
        const a = bg('e111df78');
        const b = bg('s:bg-2', { jobId: null, state: 'waiting' });
        const c = bg('c3', { state: 'ready' });
        eq(backgroundSessions({ background: { sessions: [a, b, c], movedTo: null } }).map(s => s.key), ['e111df78', 's:bg-2', 'c3'],
          'alle gültigen in der Folge des Hosts');
        eq(backgroundSessions({ background: { sessions: [a] } })[0] === a, true, 'die Einträge selbst');
        const bad = [null, 7, 'x', {}, { key: '', state: 'running' }, { key: 5, state: 'running' }, { key: 'x', state: 'done' },
          { key: 'y', state: 'toString' }, { key: 'z' }];
        eq(backgroundSessions({ background: { sessions: [...bad, c] } }).map(s => s.key), ['c3'], 'ungültige fallen weg');
        const late = bg('e111df78', { state: 'waiting' });
        const twice = backgroundSessions({ background: { sessions: [a, c, late] } });
        eq([twice.map(s => s.key), twice[0] === late], [['e111df78', 'c3'], true], 'doppelte Kennung: der letzte Eintrag gilt, an der ersten Stelle');
        eq([backgroundSessions(null), backgroundSessions(undefined), backgroundSessions({}), backgroundSessions({ background: null }),
          backgroundSessions({ background: { sessions: null } }), backgroundSessions({ background: { sessions: {} } })],
          [[], [], [], [], [], []], 'ohne Liste leer');
        """);

    [Fact]
    public void Titel_mit_und_ohne_Kurzkennung() => Check("""
        eq(backgroundTitle(bg('e111df78')), 'Hintergrund e111df78', 'mit Kurzkennung');
        eq(backgroundTitle(bg('s:bg-2', { jobId: null })), 'Hintergrund-Sitzung ohne Kurzkennung', 'ohne Kurzkennung');
        const none = 'Hintergrund-Sitzung ohne Kurzkennung';
        eq(['-rf', '', ' ', 'a b', '<b>x</b>', 'a'.repeat(65), 'e111df7ä', 5].map(id => backgroundTitle(bg('k', { jobId: id }))),
          [none, none, none, none, none, none, none, none], 'ungültige Kennung gilt als keine (Regel der Kurzkennung)');
        eq([backgroundTitle(bg('k', { jobId: 'a'.repeat(64) })), backgroundTitle(bg('k', { jobId: 'A_b-9' }))],
          ['Hintergrund ' + 'a'.repeat(64), 'Hintergrund A_b-9'], 'Grenzen der Regel');
        eq([backgroundTitle(null), backgroundTitle(undefined)], [none, none], 'ohne Sitzung');
        """);

    [Fact]
    public void Ein_und_Mehrzahl_der_Zaehler() => Check("""
        eq([agentsText(0), agentsText(1), agentsText(2), agentsText(12)], ['', '1 Agent', '2 Agenten', '12 Agenten'], 'Agenten (0: nichts)');
        eq([agentsText(-1), agentsText(1.5), agentsText('2'), agentsText(null), agentsText(NaN)], ['', '', '', '', ''], 'ungültig: nichts');
        eq([sessionsCountText(1), sessionsCountText(2), sessionsCountText(10)], ['1 Sitzung', '2 Sitzungen', '10 Sitzungen'], 'Sitzungen');
        eq([sessionsCountText(0), sessionsCountText(-3), sessionsCountText(undefined)], ['0 Sitzungen', '0 Sitzungen', '0 Sitzungen'], 'ungültig: 0');
        """);

    [Fact]
    public void Zeile_der_Seitenleiste() => Check("""
        eq(typeof sidebarLineText, 'undefined', 'sidebarLineText entfällt');
        eq([sidebarLineParts([bg('a'), bg('b', { state: 'waiting' })]), sidebarLineParts([bg('a')]), sidebarLineParts([])],
          [{ count: '2 im Hintergrund', waiting: '1 wartet' }, { count: '1 im Hintergrund', waiting: '' }, { count: '', waiting: '' }],
          'Teile für die Seitenleiste (Farbe nur am Teil „wartet“)');
        eq([backgroundWaitingText([bg('a')]), backgroundWaitingText([bg('a', { state: 'waiting' })]),
          backgroundWaitingText([bg('a', { state: 'waiting' }), bg('b', { state: 'waiting' })]), backgroundWaitingText(null)],
          ['', '1 wartet', '2 warten', ''], 'Wartende (Kopf des Rahmens und Seitenleiste, Nachtrag P22)');
        """);

    [Fact]
    public void Satz_im_Endbereich_nach_bg() => Check("""
        eq(movedText('e111df78'),
          'Die Sitzung läuft als Hintergrund-Sitzung e111df78 weiter. Erreichbar über „Neu starten“ und ← bei leerer Eingabe (Claudes Agentenansicht).',
          'Satz wörtlich (H10)');
        eq(['-x', '', null, undefined, '<b>x</b>', 'a b', 7].map(movedText), ['', '', '', '', '', '', ''], 'ungültige oder leere Kennung: nichts');
        """);

    [Fact]
    public void Texte_des_Dialogs_beim_Schliessen() => Check("""
        eq(closeDialogText(1), '1 Hintergrund-Sitzung aus diesem Cockpit läuft nach dem Schließen weiter.', 'Einzahl (H6)');
        eq(closeDialogText(3), '3 Hintergrund-Sitzungen aus diesem Cockpit laufen nach dem Schließen weiter.', 'Mehrzahl (H6)');
        eq(['working', 'blocked', 'done', 'failed', 'stopped'].map(closeStateText),
          ['arbeitet', 'wartet auf dich', 'fertig', 'fehlgeschlagen', 'gestoppt'], 'Zustände aus claude agents --json');
        eq(['running', 'waiting', 'ready'].map(closeStateText), ['arbeitet', 'wartet auf dich', 'bereit'], 'eigene Zustände');
        eq(['x', null, undefined, 'toString', ''].map(closeStateText), ['läuft', 'läuft', 'läuft', 'läuft', 'läuft'], 'sonst „läuft“');
        """);

    [Fact]
    public void Hintergrund_englisch() => JsModule.LoadWithQuery("?lang=en", "background-format.js", "icons.js").Check("""
        const noGerman = s => !/[äöüÄÖÜß„“]/.test(s);
        const bg = (key, f = {}) => ({ key, jobId: key, state: 'running', agents: 0, ...f });
        eq(BACKGROUND_HINT, "Open in Claude's agent view: ← with empty input", 'Satz der Kachel');
        eq(['running', 'waiting', 'ready', 'x'].map(s => backgroundStateView(s).text), ['running', 'waiting', 'ready', 'unknown'], 'Zustände');
        eq([backgroundTitle(bg('ab12')), backgroundTitle({})], ['Background ab12', 'Background session without short ID'], 'Titel');
        eq([agentsText(0), agentsText(1), agentsText(3), sessionsCountText(1), sessionsCountText(2)], ['', '1 agent', '3 agents', '1 session', '2 sessions'], 'Zähler');
        eq(sidebarLineParts([bg('a'), bg('b', { state: 'waiting' })]), { count: '2 in background', waiting: '1 waiting' }, 'Seitenleiste');
        eq(movedText('ab12'), 'The session keeps running as background session ab12. Reachable via "Restart" and ← with empty input (Claude\'s agent view).', 'Hinweis nach dem Verschieben');
        eq([closeDialogText(1), closeDialogText(2)], ['1 background session from this Cockpit keeps running after closing.',
          '2 background sessions from this Cockpit keep running after closing.'], 'Schließen-Dialog');
        const states = ['working', 'blocked', 'done', 'failed', 'stopped', 'running', 'waiting', 'ready', 'x'].map(closeStateText);
        eq(states, ['working', 'waiting for you', 'done', 'failed', 'stopped', 'working', 'waiting for you', 'ready', 'running'], 'Zustände beim Schließen');
        eq([...states, movedText('ab12'), closeDialogText(2), BACKGROUND_HINT, backgroundTitle({})].every(noGerman), true, 'kein deutsches Zeichen');
        """);
}
