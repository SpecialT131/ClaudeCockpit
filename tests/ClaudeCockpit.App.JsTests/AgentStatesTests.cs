// AgentStatesTests.cs – Tests für agent-states.js (Zustandsanzeige, Zeit- und Zahlenformate, Wartegrund)
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class AgentStatesTests
{
    private static void Check(string body) => JsModule.Load("agent-states.js").Check(body);

    [Fact]
    public void Titel_eines_Gates() => Check("""
        // Eine Quelle für Kachel und Agentenfenster.
        eq(gateTitle({ index: 2, title: 'Prüfen' }), 'Prüfen', 'eigener Titel');
        eq(gateTitle({ index: 2, title: '' }), 'Gate 3', 'Ersatz aus dem Index');
        eq(gateTitle({ title: null }, 4), 'Gate 5', 'ohne Index: Position');
        eq(gateTitle({ index: -1, title: 'X' }), 'Ohne Gate', 'Agenten ohne Gate');
        eq([gateTitle(undefined), gateTitle(null, 1)], ['Gate 1', 'Gate 2'], 'ohne Daten');
        """);

    [Fact]
    public void Name_und_Beschreibung_nur_einmal_wenn_gleich() => Check("""
        // Claude Code 2.1.310 gibt einem Subagenten Namen und Beschreibung gleich („zaehler: Dateien im Ordner zählen“).
        eq(agentTitle('Explore', 'TODO-Suche'), 'Explore · TODO-Suche', 'verschieden: beide');
        eq(agentTitle('zaehler: Dateien zählen', 'zaehler: Dateien zählen'), 'zaehler: Dateien zählen', 'gleich: einmal');
        eq(agentTitle('zaehler ', ' zaehler'), 'zaehler ', 'gleich nach Trim: einmal (der Name, wie er kommt)');
        eq(agentTitle('Zaehler', 'zaehler'), 'Zaehler · zaehler', 'Groß- und Kleinschreibung zählt');
        eq([agentTitle('Explore', null), agentTitle('Explore', ''), agentTitle('Explore', '  ')], ['Explore', 'Explore', 'Explore'], 'ohne Beschreibung');
        eq([agentTitle(null, 'TODO-Suche'), agentTitle(undefined, undefined)], [' · TODO-Suche', ''], 'ohne Namen wie bisher');
        """);

    [Fact]
    public void Zustände_mit_Symbol_Text_und_Klasse() => JsModule.Load("agent-states.js", "icons.js").Check("""
        const v = s => { const x = stateView(s); return [x.label, x.className, x.symbol.length > 0]; };
        eq(v('running'), ['läuft', 'state-running', true], 'läuft');
        eq(v('waiting'), ['wartet', 'state-waiting', true], 'wartet');
        eq(v('idle'), ['untätig', 'state-idle', true], 'untätig');
        eq(v('done'), ['fertig', 'state-done', true], 'fertig');
        eq(v('error'), ['Fehler', 'state-error', true], 'Fehler');
        eq(v('stopped'), ['gestoppt', 'state-stopped', true], 'gestoppt');
        eq(v('ended'), ['beendet', 'state-ended', true], 'beendet');
        eq(new Set(['running', 'waiting', 'idle', 'done', 'error', 'stopped'].map(s => stateView(s).symbol)).size, 6, 'Symbole der Zustände unterscheiden sich');
        eq(new Set(['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'seltsam'].map(s => stateView(s).symbol)).size, 7, 'Symbol des unbekannten Zustands unterscheidet sich von allen');
        eq(stateView('run').symbol, stateView(undefined).symbol, 'unbekannt: immer dasselbe Symbol');
        // Teil 2, Task 2: icon = Name in ICONS (Symbol im eigenen Element), symbol bleibt für Fenstertitel und Ausgabe.
        eq(['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended'].map(s => stateView(s).icon),
           ['running', 'waiting', 'idle', 'done', 'error', 'ended', 'ended'], 'Symbolnamen');
        eq(stateView(undefined).icon, 'unknown', 'unbekannt');
        for (const s of ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended', 'x']) {
          eq(Object.hasOwn(ICONS, stateView(s).icon), true, 'Name in ICONS: ' + s);
        }
        eq([v('run'), v(undefined)], [['unbekannt', 'state-unknown', true], ['unbekannt', 'state-unknown', true]], 'unbekannt neutral');
        """);

    [Fact]
    public void Laufzeit_im_Format_von_Claude() => Check("""
        eq([formatDuration(42000), formatDuration(725000), formatDuration(3723000)], ['0:42', '12:05', '1:02:03'], 'Beispiele');
        eq([formatDuration(59999), formatDuration(3600000)], ['0:59', '1:00:00'], 'Grenzen');
        eq([formatDuration(-5), formatDuration(NaN), formatDuration(null)], ['0:00', '0:00', '0:00'], 'ungültig');
        """);

    [Fact]
    public void Tokens_kurz() => Check("""
        const t = [0, 850, 1000, 1500, 9949, 9950, 42000, 999499, 999500, 1200000, 12345678, -5, NaN, null];
        eq(t.map(formatTokens),
           ['0', '850', '1k', '1,5k', '9,9k', '10k', '42k', '999k', '1M', '1,2M', '12M', '0', '0', '0'], 'Kurzform');
        eq([formatInteger(42130), formatInteger(1234567), formatInteger(999), formatInteger(NaN)],
           ['42.130', '1.234.567', '999', '0'], 'Gruppierung');
        """);

    [Fact]
    public void Zeitstempel_im_NET_Format_werden_gelesen() => Check("""
        eq(parseTime('2026-10-21T10:00:00+02:00'), Date.UTC(2026, 9, 21, 8, 0, 0), 'Versatz');
        eq(parseTime('2026-10-21T08:00:00.1234567Z'), Date.UTC(2026, 9, 21, 8, 0, 0) + 123, 'sieben Stellen');
        eq(parseTime('2026-10-21T08:00:00.5-01:30'), Date.UTC(2026, 9, 21, 9, 30, 0) + 500, 'minus und Bruchteil');
        eq([parseTime(5), parseTime(null), parseTime(''), parseTime('gestern')], [5, null, null, null], 'Sonderfälle');
        eq(elapsedMs('2026-10-21T10:00:00Z', '2026-10-21T10:01:12Z', 0), 72000, 'mit Ende');
        eq(elapsedMs('2026-10-21T10:00:00Z', null, Date.UTC(2026, 9, 21, 10, 0, 5)), 5000, 'ohne Ende');
        eq(elapsedMs('gestern', null, 99), 0, 'ungültig');
        """);

    [Fact]
    public void Art_und_Wartegrund() => Check("""
        eq(['subagent', 'teammate', 'workflow-agent', 'x', null].map(kindLabel),
           ['Subagent', 'Teammate', 'Workflow-Agent', 'Agent', 'Agent'], 'Art');
        eq(attentionText({ kind: 'permission', tool: 'Bash', summary: 'dotnet test' }), 'Freigabe: Bash „dotnet test“', 'Freigabe');
        eq(attentionText({ kind: 'permission', tool: 'Bash', summary: '' }), 'Freigabe: Bash', 'ohne Eingabe');
        eq(attentionText({ kind: 'question', tool: 'AskUserQuestion', summary: 'Welche Variante?' }), 'Frage: Welche Variante?', 'Frage');
        eq([attentionText(null), attentionText(undefined)], ['', ''], 'nichts');
        const all = ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended'];
        eq(all.map(isActiveState), [true, true, true, false, false, false, false], 'aktiv');
        eq(all.map(isFinalState), [false, false, false, true, true, true, true], 'Ende');
        eq([isActiveState('x'), isFinalState('x'), isActiveState(undefined), isFinalState(undefined)],
           [false, false, false, false], 'unbekannt: beides falsch');
        """);

    [Fact]
    public void Aktive_Zustände_laufen_gleich_mit_der_Seitenleiste() =>
        JsModule.Load("sidebar-policy.js", "agent-states.js").Check("""
        const all = ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended'];
        const agents = all.map(s => ({ id: s, state: s, workflowKey: null, currentSession: true }));
        const tiles = topLevelTiles({ agents, workflows: [] });
        eq(tiles.map(t => t.active), all.map(isActiveState), 'Agenten-Kacheln');
        const runs = ['running', 'done', 'error', 'stopped'].map(s => ({ key: s, state: s, currentSession: true }));
        const runTiles = topLevelTiles({ agents: [], workflows: runs });
        eq(runTiles.map(t => t.active), runs.map(r => isActiveState(r.state)), 'Lauf-Kacheln');
        """);

    [Fact]
    public void Werkzeugzahl_im_Singular_und_Plural() => Check("""
        eq([toolsText(1), toolsText(0), toolsText(7), toolsText(NaN), toolsText(undefined)],
           ['1 Tool', '0 Tools', '7 Tools', '0 Tools', '0 Tools'], 'Tools');
        """);

    [Fact]
    public void Kennzahlenzeile_mit_und_ohne_Laufzeit() => Check("""
        const a = { kind: 'subagent', model: 'Opus 5.5', contextTokens: 42000, outputTokens: 1500, tools: 3 };
        const tile = metricsLine(a);
        eq(tile.text, 'Subagent · Opus 5.5 · 42k Kontext · ↓ 1,5k · 3 Tools', 'Kachel');
        eq(tile.title, 'Kontext 42.000 Tokens · Ausgabe 1.500 Tokens · 3 Tools', 'Hinweis');
        eq(metricsLine(a, 725000).text, 'Subagent · Opus 5.5 · 12:05 · 42k Kontext · ↓ 1,5k · 3 Tools', 'Detail mit Laufzeit');
        eq(metricsLine({}).text, 'Agent · – · 0 Kontext · ↓ 0 · 0 Tools', 'leer');
        """);

    [Fact]
    public void Kennzahlen_mit_geänderten_Dateien() => Check("""
        // Plan Stufe 2b, Task 10: „✎ n“ am Ende der Kennzahlen, der Tooltip nennt geänderte und gelesene Dateien.
        const a = { kind: 'subagent', model: 'Opus 5.5', contextTokens: 42130, outputTokens: 3100, tools: 18 };
        const m = metricsLine({ ...a, changedFiles: 2, readFiles: 5 });
        eq(m.text, 'Subagent · Opus 5.5 · 42k Kontext · ↓ 3,1k · 18 Tools', 'Text ohne Marke (die zeichnet die Kachel)');
        eq(metricCounts({ ...a, changedFiles: 2, readFiles: 5 }), { files: 2, messages: 0 }, 'Zahl der Dateien');
        eq(m.title.endsWith(' · 2 Dateien geändert, 5 gelesen'), true, 'Titel');
        eq(m.title, 'Kontext 42.130 Tokens · Ausgabe 3.100 Tokens · 18 Tools · 2 Dateien geändert, 5 gelesen', 'Titel ganz');
        eq(metricsLine({ ...a, changedFiles: 1 }).title.endsWith(' · 18 Tools · 1 Datei geändert'), true, 'Einzahl');
        eq(metricsLine({ ...a, changedFiles: 1, readFiles: 1 }).title.endsWith(' · 1 Datei geändert, 1 gelesen'), true, 'Einzahl beider');
        const plain = metricsLine(a);
        for (const x of [{ changedFiles: 0, readFiles: 0 }, {}, { changedFiles: null, readFiles: undefined }]) {
          eq(metricsLine({ ...a, ...x }), plain, 'ohne Dateien wie bisher');
        }
        const read = metricsLine({ ...a, changedFiles: 0, readFiles: 3 });
        eq([read.text, read.title], [plain.text, plain.title + ' · 3 Dateien gelesen'], 'nur gelesen: Text wie bisher, Titel ergänzt');
        eq(metricsLine({ ...a, changedFiles: 2 }, 725000).text, 'Subagent · Opus 5.5 · 12:05 · 42k Kontext · ↓ 3,1k · 18 Tools',
          'mit Laufzeit (Detailkopf)');
        """);

    [Fact]
    public void Worktree_Branch_als_Zeile() => Check("""
        eq(worktreeLine({ worktreeBranch: 'worktree-agent-a1' }), 'worktree-agent-a1', 'mit Branch (das Symbol setzt die Darstellung davor)');
        eq([worktreeLine({ worktreeBranch: null }), worktreeLine({ worktreeBranch: '' }), worktreeLine({ worktreeBranch: '  ' }),
            worktreeLine({}), worktreeLine(null), worktreeLine({ worktreeBranch: 7 })], ['', '', '', '', '', ''], 'ohne Branch leer');
        """);

    [Fact]
    public void Laufzeit_eines_laufenden_Laufs_zählt_weiter() => Check("""
        const start = '2026-10-21T10:00:00Z';
        const now = Date.parse(start) + 62000;
        eq(formatDuration(runDurationMs({ state: 'running', started: start, durationMs: 5000 }, now)), '1:02', 'läuft: veralteter Wert ignoriert');
        eq(formatDuration(runDurationMs({ state: 'done', started: start, finished: '2026-10-21T10:12:05Z', durationMs: 754000 }, now)), '12:34', 'Ende: Endzahl');
        eq(formatDuration(runDurationMs({ state: 'done', started: start, finished: '2026-10-21T10:12:05Z' }, now)), '12:05', 'Ende ohne Zahl: finished');
        eq(runDurationMs({ state: 'stopped', started: start }, now), 62000, 'ohne Ende und Zahl: bis jetzt');
        eq(runDurationMs(null, now), 0, 'ohne Lauf');
        """);

    [Fact]
    public void Letzte_Aktion_nach_der_Regel_der_Kachel() => Check("""
        eq(activityLine({ state: 'running', recent: ['Read a.txt', 'Bash ls'], lastTool: 'Edit' }), 'Bash ls', 'letzter recent-Eintrag');
        eq(activityLine({ state: 'running', recent: [], lastTool: 'Edit b.cs', lastText: 'x' }), 'Edit b.cs', 'Rückfall lastTool');
        eq(activityLine({ state: 'running', lastTool: '  \nGrep\nzweite', lastText: 'x' }), 'Grep', 'lastTool: erste Zeile');
        eq(activityLine({ state: 'running', lastText: 'Text\nmehr', task: 't' }), 'Text', 'Rückfall lastText: erste Zeile');
        eq(activityLine({ state: 'running', task: 'Aufgabe\nzwei' }), 'Aufgabe', 'Rückfall task');
        eq(activityLine({ state: 'running' }), '', 'nichts');
        eq(activityLine({ state: 'done', recent: ['Bash ls'], lastText: '\nErgebnis eins\nzwei' }), 'Ergebnis eins', 'final: erste Zeile des Ergebnisses');
        eq(activityLine({ state: 'error', recent: ['Bash ls'] }), '', 'final ohne Ergebnis');
        eq(activityLine(null), '', 'ohne Agent');
        """);

    [Fact]
    public void Wortformen_der_Zähler_je_Zustand() => Check("""
        const c = s => [countText(s, 1), countText(s, 3)];
        eq(c('running'), ['1 läuft', '3 laufen'], 'läuft');
        eq(c('waiting'), ['1 wartet', '3 warten'], 'wartet');
        eq(c('idle'), ['1 untätig', '3 untätig'], 'untätig');
        eq(c('done'), ['1 fertig', '3 fertig'], 'fertig');
        eq(c('error'), ['1 Fehler', '3 Fehler'], 'Fehler');
        eq(c('stopped'), ['1 gestoppt', '3 gestoppt'], 'gestoppt');
        eq(c('ended'), ['1 beendet', '3 beendet'], 'beendet');
        eq(countText('foo', 2), '2 unbekannt', 'unbekannter Zustand');
        """);

    [Fact]
    public void Wort_zum_Zähler() => Check("""
        // UX Teil 3, Task 4: das Wort von countText ohne Zahl (Chips im Kopf des Agentenfensters).
        eq([countWord('waiting', 1), countWord('waiting', 12)], ['wartet', 'warten'], 'wartet / warten');
        eq([countWord('running', 1), countWord('running', 3)], ['läuft', 'laufen'], 'läuft / laufen');
        eq(countWord('idle', 2), 'untätig', 'untätig');
        eq([countWord('error', 1), countWord('error', 3)], ['Fehler', 'Fehler'], 'Fehler: Einzahl gleich Mehrzahl');
        for (const s of ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended']) {
          for (const n of [1, 2]) eq(`${n} ${countWord(s, n)}`, countText(s, n), `Gleichung für ${s} ${n}`);
        }
        """);

    [Fact]
    public void metricsLine_mit_Nachrichten() => Check("""
        // Plan Stufe 3a, Task 5 (P5, L-B10): der Hinweis endet auf „· n Nachrichten“; seit UX Teil 2, Task 5 steht die Zahl nicht mehr im Text.
        const a = { kind: 'subagent', model: 'Opus 5.5', contextTokens: 42000, outputTokens: 1500, tools: 3 };
        const m = metricsLine({ ...a, messageCount: 3 });
        eq(m.text, 'Subagent · Opus 5.5 · 42k Kontext · ↓ 1,5k · 3 Tools', 'Text ohne Nachrichtenzahl');
        eq([metricCounts({ ...a, messageCount: 3 }).messages, metricCountText('messages', 1), metricCountText('messages', 2), metricCountText('files', 1), metricCountText('files', 1200)],
          [3, '1 Nachricht', '2 Nachrichten', '1 Datei', '1.200 Dateien'], 'Zahlen und Wörter der Marken');
        eq([m.title.includes('3 Nachrichten'), m.title], [true, 'Kontext 42.000 Tokens · Ausgabe 1.500 Tokens · 3 Tools · 3 Nachrichten'], 'Hinweis');
        eq(metricsLine({ ...a, messageCount: 1 }).title.endsWith(' · 3 Tools · 1 Nachricht'), true, 'Einzahl');
        const both = metricsLine({ ...a, changedFiles: 2, readFiles: 5, messageCount: 1200 }, 725000);
        eq(both.text, 'Subagent · Opus 5.5 · 12:05 · 42k Kontext · ↓ 1,5k · 3 Tools', 'mit Laufzeit (Detailkopf), ohne Marken');
        eq(both.title.endsWith(' · 2 Dateien geändert, 5 gelesen · 1.200 Nachrichten'), true, 'Hinweis nach den Dateien');
        const plain = metricsLine(a);
        eq(plain.text.split(' · ').length, 5, 'fünf Teile des Textes');
        for (const x of [{ messageCount: 0 }, { messageCount: null }, { messageCount: -2 }, { messageCount: NaN }]) {
          eq(metricsLine({ ...a, ...x }), plain, 'ohne Nachrichten wie bisher');
        }
        """);

    [Fact]
    public void Aufrufer_statt_der_Art_in_der_Kennzeile() => Check("""
        // Plan Stufe 3a, Task 5 (L-B9): „Subagent von ‹Name›“ ersetzt die Art; ohne Namen bleibt die Art.
        const a = { kind: 'subagent', model: 'Haiku 4.5', contextTokens: 1000, outputTokens: 100, tools: 1 };
        eq(metricsLine(a, undefined, { callerName: 'alpha' }).text, 'Subagent von alpha · Haiku 4.5 · 1k Kontext · ↓ 100 · 1 Tool', 'Kachel');
        eq(metricsLine(a, 5000, { callerName: 'alpha' }).text.startsWith('Subagent von alpha · Haiku 4.5 · 0:05 · '), true, 'mit Laufzeit');
        for (const callerName of [null, undefined, '', 7]) {
          eq(metricsLine(a, undefined, { callerName }), metricsLine(a), 'ohne Namen wie bisher');
        }
        eq(metricsLine(a, undefined, { callerName: 'alpha' }).title, metricsLine(a).title, 'Hinweis unverändert');
        """);

    [Fact]
    public void summaryCountsText() => Check("""
        // Plan Stufe 3a, Task 5 (P7): nur die aktuelle Sitzung, Reihenfolge stateCounts, Wortform countText, Symbol aus stateView.
        const ag = (state, currentSession = true) => ({ state, currentSession });
        const list = [ag('done'), ag('running'), ag('waiting'), ag('running'), ag('done'), ag('done'), ag('running'), ag('done'),
          ag('done'), ag('running')];
        eq(summaryCountsText(list), '1 wartet · 4 laufen · 5 fertig', 'Zähler je Zustand, nur Wörter');
        eq(summaryCountsText([...list, ag('waiting', false), ag('error', false)]), '1 wartet · 4 laufen · 5 fertig',
          'frühere Sitzung zählt nicht');
        eq(summaryCountsText([ag('idle'), { state: 'stopped' }, ag('running')]), '1 läuft · 1 untätig · 1 gestoppt',
          'ohne currentSession zählt wie aktuell');
        eq(summaryCountsText([ag('foo'), ag('error'), ag('foo')]), '1 Fehler · 2 unbekannt', 'unbekannte danach');
        eq([summaryCountsText([]), summaryCountsText([ag('done', false)]), summaryCountsText(undefined)], ['', '', ''], 'ohne Agenten leer');
        eq(stateCounts([ag('done'), ag('waiting')]), [{ state: 'waiting', count: 1 }, { state: 'done', count: 1 }], 'stateCounts liegt hier');
        """);

    [Fact]
    public void Zustand_seit() => Check("""
        // Teil 2, Task 2: Zustandswort mit Uhrzeit (Start bzw. Ende), Zeiten lokal wie bei der Uhrzeit.
        const at = (h, m) => new Date(2026, 10, 29, h, m, 0).getTime();
        eq(stateSinceText({ state: 'running', started: at(14, 2) }), 'läuft seit 14:02', 'läuft');
        eq(stateSinceText({ state: 'running', started: at(14, 2) }, { capital: true }), 'Läuft seit 14:02', 'groß');
        // Befund 3: „wartet seit“ = Beginn des Wartens (attention.since), nie der Start des Agenten; „untätig“ kennt
        // der Snapshot nicht (idleSince ist Sache der Seite) und zeigt nur das Wort.
        eq(stateSinceText({ state: 'waiting', started: at(14, 2), attention: { since: at(14, 35) } }), 'wartet seit 14:35', 'wartet');
        eq(stateSinceText({ state: 'waiting', started: at(14, 2) }), 'wartet', 'wartet ohne attention.since: nur das Wort, nicht der Start');
        eq(stateSinceText({ state: 'waiting', started: at(14, 2), attention: { since: 'gestern' } }), 'wartet', 'ungültiges since');
        eq(stateSinceText({ state: 'idle', started: at(14, 2) }), 'untätig', 'untätig: nie die Startzeit');
        eq(stateSinceText({ state: 'done', started: at(14, 0), finished: at(14, 5) }), 'fertig um 14:05', 'fertig');
        eq(stateSinceText({ state: 'error', started: at(14, 0), finished: at(14, 5) }, { capital: true }), 'Fehler um 14:05', 'Fehler');
        eq(stateSinceText({ state: 'waiting' }), 'wartet', 'ohne Start nur das Wort');
        eq(stateSinceText({ state: 'done', started: at(14, 0) }), 'fertig', 'ohne Ende nur das Wort');
        eq(stateSinceText({ state: 'waiting' }, { capital: true }), 'Wartet', 'Wort groß');
        eq(stateSinceText(undefined), 'unbekannt', 'ohne Agent');
        """);

    [Fact]
    public void Uhrzeit_in_Ortszeit() => Check("""
        // Plan Stufe 3a, Task 7 (L-B19): „HH:MM“ in Ortszeit für die Laufzeile; Zeiten lokal wie AgentDetailTests (L).
        const L = (h, m) => new Date(2026, 9, 21, h, m).toISOString();
        eq([clockText(L(14, 2)), clockText(L(9, 5)), clockText(L(0, 0)), clockText(L(23, 59))], ['14:02', '09:05', '00:00', '23:59'], 'HH:MM');
        eq(clockText(new Date(2026, 9, 21, 7, 30).getTime()), '07:30', 'Millisekunden');
        eq([clockText(null), clockText(undefined), clockText(''), clockText('gestern'), clockText(4.25e21)], ['', '', '', '', ''], 'ungültig');
        """);

    private const string NoGerman = "const noGerman = s => !/[äöüÄÖÜß„“]/.test(s);\n";

    [Fact]
    public void Zustaende_englisch() => JsModule.LoadWithQuery("?lang=en", "agent-states.js", "icons.js").Check(NoGerman + """
        const labels = ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended', 'x'].map(s => stateView(s).label);
        eq(labels, ['running', 'waiting', 'idle', 'done', 'error', 'stopped', 'ended', 'unknown'], 'Zustandsnamen je Code');
        eq([countText('waiting', 1), countText('waiting', 3), countText('running', 2), countText('error', 1), countText('error', 2), countText('done', 5)],
          ['1 waiting', '3 waiting', '2 running', '1 error', '2 errors', '5 done'], 'Zähler mit Wort');
        eq([toolsText(1), toolsText(3), toolsText(0)], ['1 tool', '3 tools', '0 tools'], 'Tools');
        eq([kindLabel('subagent'), kindLabel('teammate'), kindLabel('workflow-agent'), kindLabel('x')], ['Subagent', 'Teammate', 'Workflow agent', 'Agent'], 'Art');
        eq([attentionText({ kind: 'permission', tool: 'Bash', summary: 'dotnet test' }), attentionText({ kind: 'permission' }),
          attentionText({ kind: 'question', summary: 'Go on?' }), attentionText({ kind: 'question' })],
          ['Permission: Bash "dotnet test"', 'Permission', 'Question: Go on?', 'Question'], 'Wartegrund');
        eq([gateTitle({ index: -1 }), gateTitle({ index: 2, title: '' }), gateTitle({ title: null }, 4)], ['No gate', 'Gate 3', 'Gate 5'], 'Gate');
        const m = metricsLine({ kind: 'subagent', model: 'opus', contextTokens: 850, outputTokens: 200, tools: 3, changedFiles: 2, readFiles: 5, messageCount: 1 }, undefined, { callerName: 'main' });
        eq(m.text, 'Subagent of main · opus · 850 context · ↓ 200 · 3 tools', 'Kennzeile');
        eq(m.title, 'Context 850 tokens · Output 200 tokens · 3 tools · 2 files changed, 5 read · 1 message', 'Hinweis');
        eq([metricCountText('files', 1), metricCountText('files', 3), metricCountText('messages', 1), metricCountText('messages', 2)],
          ['1 file', '3 files', '1 message', '2 messages'], 'Marken');
        eq(metricsLine({ readFiles: 1 }).title.endsWith('1 file read'), true, 'nur gelesen');
        const since = stateSinceText({ state: 'running', started: '2026-10-21T10:05:00Z' });
        eq(since.startsWith('running since '), true, 'läuft seit');
        eq(stateSinceText({ state: 'done', finished: '2026-10-21T10:05:00Z' }, { capital: true }).startsWith('Done at '), true, 'fertig um');
        eq(stateSinceText({ state: 'idle' }), 'idle', 'untätig: nur das Wort');
        const all = [...labels, m.text, m.title, since, summaryCountsText([{ state: 'waiting' }, { state: 'running' }, { state: 'running' }])];
        eq(summaryCountsText([{ state: 'waiting' }, { state: 'running' }, { state: 'running' }]), '1 waiting · 2 running', 'Zählerzeile');
        eq(all.every(noGerman), true, 'kein deutsches Zeichen');
        """);
}
