// ArchiveFormatTests.cs – Tests für archive-format.js
// Stand: 2026-12-09
namespace ClaudeCockpit.App.JsTests;

public sealed class ArchiveFormatTests
{
    private const string Fixture = """
        const item = (id, kind, f = {}) => ({ id, kind, time: null, title: '', text: '', detail: null, output: null, isError: false,
          path: null, line: null, diff: null, counterpart: null, counterpartKey: null, added: 0, removed: 0, ...f });
        const pad = n => String(n).padStart(2, '0');
        const local = (y, mo, d, h, mi) => new Date(y, mo - 1, d, h, mi).toISOString();
        const GB = 1024 * 1024 * 1024;
        const headText = (view, it) => view.head.map(s => s.text ?? (s.field ? `[${s.field}]` : `<${s.counterpart}${s.key ? '@' + s.key : ''}>`)).join('');
        """;

    private static void Check(string body) => JsModule.Load("archive-format.js").Check(Fixture + body);

    [Fact]
    public void Workflow_Projekt_und_Branch_kommen_in_Trefferzeile_und_Kopf() => Check("""
        eq([hitRowView({ key: 'k', workflowName: 'review-branch' }).workflow, hitRowView({ key: 'k', workflowName: null }).workflow, hitRowView({ key: 'k' }).workflow],
          ['Workflow review-branch', '', ''], 'Trefferzeile nennt den Workflow (R81, Entwurf 5.2)');
        const a = { key: 's1/a', role: 'subagent', name: 'a', state: 'done', project: 'C:\Projekte\Alpha', branch: 'feat/x' };
        const h = headView({ agent: a, path: [a], children: [] });
        eq([h.project, h.branch], ['C:\Projekte\Alpha', 'feat/x'], 'Kopf: Projekt und Branch (Entwurf 5.4)');
        const bare = headView({ agent: { key: 's1/b', role: 'main', state: 'done', project: null, branch: '' }, path: [], children: [] });
        eq([bare.project, bare.branch], ['', ''], 'ohne Angaben leer');
        eq([phaseText({ phase: 'pack', done: 1, total: 4 }), phaseText({ phase: 'idle' }), phaseText(null)], ['Packen (25 %)', null, null], 'Text der Phase');
        """);

    [Fact]
    public void Ueberlegung_ist_eingeklappt_mit_erster_Zeile() => Check("""
        const v = itemView(item(3, 'thinking', { title: 'Überlegung', text: '\n  Erst prüfen, dann bauen.\nZweite Zeile' }));
        eq([v.collapsed, v.preview, headText(v), v.body, v.icon, v.muted], [true, 'Erst prüfen, dann bauen.', '[title]', ['text'], null, false],
          'eingeklappt, „Überlegung“ und die erste Zeile (AR15)');
        const long = itemView(item(4, 'thinking', { title: 'Überlegung', text: 'x'.repeat(400) }));
        eq(long.preview.length, 161, 'lange erste Zeile gekürzt mit …');
        """);

    [Fact]
    public void Fundstelle_tief_in_grosser_Ausgabe_wird_gezeigt() => Check("""
        const lines = [];
        for (let i = 0; i < 5000; i++) lines.push('Zeile ' + i);
        const text = lines.join('\n');
        const at = text.indexOf('Zeile 4000');
        const w = outputWindow(text, { at }, 200);
        eq([w.firstLine, w.lastLine, w.totalLines, w.before, w.after], [3900, 4100, 5000, 3900, 900], 'Fenster von 200 Zeilen um die Fundstelle');
        const shown = text.slice(w.start, w.end);
        eq([shown.split('\n').length, shown.startsWith('Zeile 3900'), shown.endsWith('Zeile 4099'), w.start <= at && at < w.end],
          [200, true, true, true], 'die Fundstelle liegt im Fenster');
        const end = outputWindow(text, { at: text.length - 3 }, 200);
        eq([end.firstLine, end.lastLine, end.after, end.end], [4800, 5000, 0, text.length], 'am Ende so weit wie möglich');
        const start = outputWindow(text, null, 200);
        eq([start.firstLine, start.lastLine, start.start], [0, 200, 0], 'ohne Fundstelle der Anfang');
        const small = outputWindow('a\nb', { at: 2 }, 200);
        eq([small.start, small.end, small.before, small.after], [0, 3, 0, 0], 'kleine Ausgabe ganz');
        """);

    [Fact]
    public void Zeichen_und_Kopfzeilen_nach_Entwurf() => Check("""
        const v = (kind, f, ctx) => itemView(item(1, kind, f), ctx);
        eq([v('prompt', { title: 'Auftrag', text: 'Mach' }, { caller: 'Hauptsitzung' }).icon, headText(v('prompt', { title: 'Auftrag', text: 'Mach' }, { caller: 'Hauptsitzung' }))],
          ['prompt', '[title] von Hauptsitzung'], 'Symbol und Kopf: Auftrag von ‹Aufrufer›');
        eq(headText(v('prompt', { title: 'Du', text: 'Hallo' }, { main: true })), '[title]:', 'Hauptsitzung: „Du:“');
        const tool = v('tool', { title: 'Bash', text: 'git status', detail: 'git status', output: 'clean', isError: true });
        eq([tool.icon, headText(tool), tool.body, tool.collapsed, tool.error], ['tool', '[title] [text] · Fehler', ['detail', 'output'], true, true],
          'Symbol, ‹Name› ‹Kurzform›, Ergebnis eingeklappt, Fehler mit Text');
        const change = v('fileChange', { title: 'Edit', text: 'C:\\p\\a.cs', path: 'C:\\p\\a.cs', diff: [{ op: '+', text: 'x' }], added: 3, removed: 1 });
        eq([change.icon, headText(change), change.body, change.stats], ['changed', '[text] +3 −1 · [title]', ['diff'], { added: 3, removed: 1 }],
          'Symbol, ‹Datei› +n −m, Diff aufklappbar; der Pfad gleich der Kurzform steht nicht doppelt');
        const read = v('fileRead', { title: 'Read', text: '', path: 'C:\\p\\b.cs', output: 'inhalt' });
        eq([read.icon, headText(read), read.body], ['text', '[title] [path]', ['output']], 'Symbol, Read ‹Datei›');
        const call = v('agentCall', { title: 'Suche', text: 'Finde X', counterpart: 'Explore', counterpartKey: 's1/a2' });
        eq([call.icon, headText(call)], ['send', 'Auftrag an <Explore@s1/a2> · [title]'], 'Symbol, Auftrag an ‹Kind› als Link');
        eq([v('agentReturn', { title: 'Explore', text: 'Fertig', counterpart: 'Explore' }).icon, headText(v('agentReturn', { title: 'Explore', text: 'Fertig', counterpart: 'Explore' }))],
          ['reply', 'Ergebnis von <Explore> · [title]'], 'Symbol, Ergebnis von ‹Kind›');
        eq([v('messageOut', { title: 'Betreff', text: 'Hallo', counterpart: 'lead' }).icon, v('messageOut', { title: 'Betreff', text: 'Hallo' }).collapsed],
          ['send', true], 'Symbol, Nachricht an, Text aufklappbar');
        eq([v('messageIn', { title: 'Betreff', text: 'Hallo', counterpart: 'tm' }).icon, headText(v('messageIn', { title: 'B', text: 'x', counterpart: 'tm' }))],
          ['reply', 'Nachricht von <tm> · [title]'], 'Symbol, Nachricht von ‹Absender›');
        eq([v('result', { title: 'Ergebnis', text: 'ok' }, { caller: 'Hauptsitzung' }).icon, headText(v('result', { title: 'Ergebnis', text: 'ok' }, { caller: 'Hauptsitzung' }))],
          ['flag', '[title] an Hauptsitzung'], 'Symbol, Ergebnis an ‹Aufrufer›');
        eq([v('rejected', { title: 'Bash', text: 'rm', output: 'nein' }).icon, headText(v('rejected', { title: 'Bash', text: 'rm' })), v('rejected', { title: 'Bash' }).error],
          ['lock', 'abgelehnt · [title] [text]', true], 'Symbol, abgelehnt');
        eq([v('interrupted', { title: 'unterbrochen', text: '[Request interrupted]' }).icon, headText(v('interrupted', { title: 'unterbrochen', text: 'x', ownTitle: true }))],
          ['ended', '[title]'], 'Symbol, unterbrochen');
        eq([v('apiError', { title: 'API-Fehler', text: 'Overloaded' }).icon, v('apiError', { title: 'API-Fehler', text: 'Overloaded' }).collapsed],
          ['error', false], 'Symbol, ‹Text›');
        eq([v('workflow', { title: 'review', text: 'Lauf' }).icon, headText(v('workflow', { title: 'review', text: 'Lauf' }))], ['workflow', 'Workflow [title] [text]'], 'Symbol, Workflow');
        eq(new Set(['done', 'error', 'stopped', 'unknown'].map(s => agentStateView(s).icon)).size, 4, 'verschiedene Zustände tragen verschiedene Symbole');
        const att = v('standardAttachment', { title: 'instructions', text: 'CLAUDE.md …' });
        eq([att.muted, att.grouped, att.collapsed, headText(att), att.preview], [true, true, true, 'Standard-Anhang · [title]', 'CLAUDE.md …'], 'Anhang grau, eingeklappt');
        eq([v('other', { title: 'ai-title', text: 'x' }).muted, v('other', { title: 'ai-title', text: 'x' }).collapsed], [true, true], 'Sonstiges grau, eingeklappt');
        const longText = v('text', { title: 'Text', text: Array(40).fill('z').join('\n') });
        eq([longText.collapsed, longText.preview, v('text', { title: 'Text', text: 'kurz' }).collapsed], [true, 'z', false], 'lange Texte eingeklappt');
        """);

    [Fact]
    public void Zeilenarten_tragen_Symbolname_und_Wort_nach_R0_9() => JsModule.Load("archive-format.js", "icons.js").Check(Fixture + """
        // UX Teil 4, Task 4 (R0-9): itemView liefert icon (Name aus ICONS oder null) und word (Wort oder null), kein symbol.
        const v = (kind, f = {}) => itemView(item(1, kind, f));
        const table = {
          prompt: ['prompt', null], tool: ['tool', 'Werkzeug'], toolResult: ['tool', 'Werkzeug'], toolOutput: ['tool', 'Werkzeug'],
          fileRead: ['text', 'gelesen'], fileChange: ['changed', 'geändert'], agentCall: ['send', null], messageOut: ['send', null],
          agentReturn: ['reply', null], messageIn: ['reply', null], workflow: ['workflow', null], result: ['flag', null],
          rejected: ['lock', null], interrupted: ['ended', null], text: ['message', 'Text'], attachment: ['attach', null],
          standardAttachment: ['attach', null], thinking: [null, null], localCommand: [null, null], other: [null, null],
        };
        for (const [kind, [icon, word]] of Object.entries(table)) eq([kind, v(kind).icon, v(kind).word], [kind, icon, word], 'Art ' + kind);
        eq(['symbol' in v('tool'), v('tool').icon !== undefined], [false, true], 'kein Feld symbol');
        eq([v('apiError', { title: 'API-Fehler 529' }).icon, v('apiError', { title: 'API-Fehler 529' }).word, v('apiError', { title: 'Überlastet' }).word], ['error', null, 'Fehler'],
          'apiError: „Fehler“ nur, wenn der Titel das Wort nicht schon sagt');
        eq(Object.values(KIND_VIEWS).every(k => Object.prototype.hasOwnProperty.call(ICONS, k.icon)), true, 'jeder Name ist ein Schlüssel von ICONS');
        eq(['done', 'error', 'stopped', 'unknown'].map(s => AGENT_STATES[s].icon), ['done', 'error', 'ended', 'unknown'], 'Zustände');
        eq(Object.values(AGENT_STATES).every(s => Object.prototype.hasOwnProperty.call(ICONS, s.icon) && !('symbol' in s)), true, 'Zustände: Namen aus ICONS, kein symbol');
        eq(typeof SYMBOLS, 'undefined', 'die Zeichentabelle SYMBOLS entfällt');
        """);

    [Fact]
    public void Trefferzeile_zeigt_erst_Ereigniszahl_dann_Fundstellen() => Check("""
        const hit = { key: 's1/a1', events: 3, kinds: ['changed', 'message', 'unbekannt'], newest: local(2026, 11, 4, 13, 18), name: 'code-reviewer',
          description: 'Task 7: Lage merken', project: 'C:\\Mein Projekt', olderVersion: true };
        const before = hitRowView(hit);
        eq([before.kinds, before.kindsText, before.count, before.exact, before.name, before.description, before.when, before.project, before.older, before.snippet],
          [[{ icon: 'changed', label: 'geändert' }, { icon: 'mail', label: 'Nachricht' }], 'geändert, Nachricht', '≥ 3', false, 'code-reviewer', 'Task 7: Lage merken', '04.11. 13:18', 'C:\\Mein Projekt', true, null], 'vor der Zählung: ≥ n (P3)');
        const after = hitRowView({ ...hit, count: 12, snippet: '…ein Placement hier…' });
        eq([after.count, after.exact, after.countTitle, after.snippet], ['12', true, '12 Fundstellen', '…ein Placement hier…'], 'nach archive-counts-result');
        eq(hitRowView({ key: 'k' }).name, 'Agent', 'ohne Namen');
        const s = sessionRowView({ sessionId: 's1', key: 's1/main', project: 'C:\\p', started: local(2026, 11, 3, 9, 0), last: local(2026, 11, 3, 10, 5), title: null, agents: 1 });
        eq([s.key, s.title, s.when, s.agents], ['s1/main', 'Sitzung ohne Titel', '03.11. 10:05', '1 Agent'], 'Sitzungszeile');
        """);

    [Fact]
    public void Fundstellen_der_Trefferzeile_tragen_Symbolname_und_Wort() => JsModule.Load("archive-format.js", "icons.js").Check(Fixture + """
        // UX Teil 4, Task 3 (R0-9): Art der Fundstelle = Name aus ICONS + Wort; kein Zeichen mehr in der Tabelle.
        const v = hitRowView({ key: 'k', kinds: ['changed', 'read', 'message', 'text', 'error', 'tool', 'attachment'] });
        eq(v.kinds.map(k => k.icon), ['changed', 'text', 'mail', 'message', 'error', 'tool', 'attach'], 'Namen nach R0-9 in der Folge der Eingabe');
        eq(v.kinds.map(k => k.label), ['geändert', 'gelesen', 'Nachricht', 'Text', 'Fehler', 'Werkzeug', 'Anhang'], 'Wörter');
        eq(v.kinds.every(k => Object.prototype.hasOwnProperty.call(ICONS, k.icon)), true, 'jeder Name ist ein Schlüssel von ICONS');
        eq(Object.values(HIT_KINDS).every(k => !('symbol' in k) && typeof k.icon === 'string' && typeof k.label === 'string'), true, 'HIT_KINDS: { icon, label }');
        eq(['symbols' in v, v.kindsText], [false, 'geändert, gelesen, Nachricht, Text, Fehler, Werkzeug, Anhang'], 'kein Feld symbols, kindsText wie bisher');
        eq(hitRowView({ key: 'k', kinds: ['unbekannt'] }).kinds, [], 'unbekannte Arten fallen weg');
        """);

    [Fact]
    public void Kopf_mit_Familie_und_Aufrufer() => Check("""
        const a = (key, f = {}) => ({ key, sessionId: 's1', role: 'subagent', name: key, agentType: 'general-purpose', description: '', callerKey: null,
          callerHint: null, teamName: null, runId: null, workflowName: null, phase: null, model: 'opus', started: local(2026, 11, 4, 13, 18),
          ended: local(2026, 11, 4, 13, 25), state: 'done', olderVersion: false, ...f });
        const main = a('s1/main', { role: 'main', name: 'Hauptsitzung', agentType: null });
        const h = headView({ agent: a('s1/b', { workflowName: 'review', phase: 'Sammeln', state: 'stopped' }), path: [main, a('s1/a'), a('s1/b')],
          children: [a('s1/c'), a('s1/d')] });
        eq(h.family.map(f => `${f.name}${f.current ? '*' : ''}`), ['Hauptsitzung', 's1/a', 's1/b*'], 'Pfad der Familie');
        eq([h.childrenLabel, h.startedBy, h.group, h.period, h.state, h.role],
          ['2 Unteragenten', { key: 's1/a', name: 's1/a' }, 'Workflow review · Phase Sammeln', '04.11. 13:18 – 13:25',
           { icon: 'ended', text: 'abgebrochen', cls: 'stopped' }, 'Subagent'], 'Kopf');
        const lone = headView({ agent: a('s1/x', { callerHint: 'toolu_9', teamName: 'team-a', state: 'weird' }), path: [], children: [] });
        eq([lone.startedBy, lone.group, lone.state.text, lone.family.length], [{ key: null, name: 'unbekannter Aufruf toolu_9' }, 'Team team-a', 'unbekannt', 1], 'ohne Pfad');
        eq([headView({ agent: main, path: [main], children: [] }).startedBy, headView({ agent: null })], [null, null], 'Hauptsitzung, ohne Agent');
        """);

    [Fact]
    public void Fusszeile_mit_Stand_Phase_und_Warnungen() => Check("""
        const now = new Date(2026, 10, 5, 15, 0).getTime();
        const base = { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: local(2026, 11, 5, 13, 32), sessions: 1136, bytes: Math.round(3.45 * GB),
          packedCount: 2, packedBytes: Math.round(1.15 * GB), space: 'ok', freeBytes: 50 * GB, drive: 'F:', room: null, unreachable: [],
          skippedFiles: 0, invalidSource: null, leftovers: 0, busy: [] };
        eq(footerText(base, now), 'Stand: 13:32 · 1136 Sitzungen · 3,4 GB · gepackt: 2 Archive, 1,1 GB', 'Entwurf 5.1');
        eq(footerText({ ...base, lastSync: local(2026, 11, 4, 9, 5), packedCount: 0, sessions: 1, bytes: 2048 }, now), 'Stand: 04.11. 09:05 · 1 Sitzung · 2 KB', 'anderer Tag, ohne Gepacktes');
        eq(footerText({ ...base, lastSync: null, phase: 'index', done: 63, total: 100, packedCount: 0 }, now),
          'Stand: noch keine Übernahme · 1136 Sitzungen · 3,4 GB · Index im Aufbau (63 %)', 'Phase mit Fortschritt');
        eq(footerParts({ ...base, phase: 'off' }, now).slice(-1)[0], { text: 'Übernahme aus', level: 'info' }, 'aus');
        eq(footerText({ ...base, lastSync: null }, now, { readOnly: true }), '1136 Sitzungen · 3,4 GB · gepackt: 2 Archive, 1,1 GB', 'nur lesen (Zentrale, 7c-2): ohne „Stand“');
        eq(footerText({ ...base, lastSync: null }, now, { readOnly: false }), footerText({ ...base, lastSync: null }, now), 'readOnly: false wie ohne Option');
        const warns = footerParts({ ...base, space: 'low', freeBytes: Math.round(8.56 * GB), room: { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB },
          invalidSource: 'D:\\x', skippedFiles: 2, leftovers: 1, busy: ['E:\\a'], unreachable: ['G:\\b'] }, now).filter(p => p.level === 'warn').map(p => p.text);
        eq(warns.map(plainWords), ['Wenig Platz für das Archiv: 8,5 GB frei auf F: – Zeitraum packen oder Ablageort ändern',
          'Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen',
          'Archiv: Quelle D:\\x fehlt oder ist ungültig', '2 Dateien konnten nicht übernommen werden', '1 Rohkopie gepackter Sitzungen ließ sich nicht löschen',
          'Ein anderes Cockpit schreibt: E:\\a', 'Nicht erreichbar: G:\\b'], 'Warnungen (AR23, AS5, R15, R19, R48)');
        eq(footerParts({ ...base, space: 'paused', freeBytes: GB, drive: 'C:' }, now).filter(p => p.level === 'warn').map(p => p.text),
          ['Übernahme angehalten, zu wenig Platz: 1 GB frei auf C: – Zeitraum packen oder Ablageort ändern'], 'angehalten unter 2 GB');
        eq([formatBytes(0), formatBytes(1023), formatBytes(5 * 1024 * 1024 + 1), formatBytes(GB), formatBytes(10.99 * GB)], ['0 B', '1023 B', '5 MB', '1 GB', '10,9 GB'], 'Größen');
        """);

    // dieselben Zahlen wie ArchiveScheduleTests.RoomText_wie_AS5 (Core) ergeben
    // denselben Text; endet das Laufwerk auf „:“, steht kein zweiter Doppelpunkt dahinter.
    [Fact]
    public void RoomText_wie_Host() => Check("""
        eq(roomText({ drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB }),
          'Zu wenig Platz für das Archiv auf C: 6,2 GB frei, etwa 17 GB nötig – anderen Ordner wählen', 'wie ArchiveSchedule.RoomText (C:, 6,25 GiB frei, 7 + 10 GiB nötig)');
        eq(roomText({ drive: 'F:', freeBytes: 0, neededBytes: 17 * GB + 1 }),
          'Zu wenig Platz für das Archiv auf F: 0 GB frei, etwa 18 GB nötig – anderen Ordner wählen', '‹m› aufgerundet auf ganze GiB');
        eq(roomText({ drive: 'archiv', freeBytes: 0, neededBytes: 10 * GB }),
          'Zu wenig Platz für das Archiv auf archiv: 0 GB frei, etwa 10 GB nötig – anderen Ordner wählen', 'ohne Laufwerksbuchstaben trennt ein Doppelpunkt');
        eq(roomText({ drive: 'D:', freeBytes: Math.round(8.56 * GB), neededBytes: 20 * GB }),
          'Zu wenig Platz für das Archiv auf D: 8,5 GB frei, etwa 20 GB nötig – anderen Ordner wählen', '‹n› abgerundet mit einer Stelle');
        """);

    [Fact]
    public void RoomText_ohne_room_leer() => Check("""
        eq([roomText(null), roomText(undefined), roomText({}), roomText('C:'), roomText({ drive: 'C:', freeBytes: null, neededBytes: GB }),
            roomText({ drive: '', freeBytes: 0, neededBytes: GB }), roomText({ drive: 'C:', freeBytes: 0 })], ['', '', '', '', '', '', ''], 'ohne gültiges room leer');
        """);

    [Theory]
    [InlineData("running", "check", "läuft", false)]
    [InlineData("paused", "warn", "angehalten: wenig Platz", true)]
    [InlineData("noRoom", "warn", "nicht eingerichtet: zu wenig Platz", true)]
    [InlineData("off", "pause", "ausgeschaltet", false)]
    [InlineData("pending", "pending", "wird eingerichtet", false)]
    [InlineData("former", "info", "nur lesend", false)]
    [InlineData("invalid", "warn", "ungültiger Ordner – bitte neu wählen", true)]
    [InlineData("notSetUp", "info", "nicht eingerichtet", false)]   // Fix, Klein 1
    public void LocationStateView_je_Zustand(string state, string icon, string text, bool warn) =>
        JsModule.Load("archive-format.js", "icons.js").Check(Fixture + $$"""
            // AS10 und Ruling des Leads nach Task 4 (Zustand invalid): Symbolname aus ICONS, Wort, Warnung.
            const v = locationStateView({ state: '{{state}}', folder: 'D:\\x' });
            eq(v, { icon: '{{icon}}', text: '{{text}}', warn: {{(warn ? "true" : "false")}} }, 'Zustand {{state}}');
            eq(Object.prototype.hasOwnProperty.call(ICONS, v.icon), true, 'Name aus ICONS');
            eq(LOCATION_TEXTS.states['{{state}}'], v, 'derselbe Eintrag in LOCATION_TEXTS');
            eq([locationStateView({ state: 'unbekannt' }), locationStateView({}), locationStateView(null)], [null, null, null], 'unbekannt: kein Zustand');
            """);

    [Fact]
    public void Zeile_eines_Orts_mit_Groesse_Sitzungen_und_Platz() => Check("""
        // AS10: ‹Größe› · ‹n› Sitzungen · ‹n› frei auf ‹Laufwerk›; Größe und Sitzungen nur mit Archiv, „1 Sitzung“ in der Einzahl.
        const row = f => ({ project: null, folder: 'C:\\a', hasArchive: true, bytes: Math.round(3.45 * GB), sessions: 412, freeBytes: 61 * GB, drive: 'C:', state: 'running', ...f });
        eq(locationFacts(row()), ['3,4 GB', '412 Sitzungen', '61 GB frei auf C:'], 'mit Archiv');
        eq(locationFacts(row({ sessions: 1 })), ['3,4 GB', '1 Sitzung', '61 GB frei auf C:'], 'Einzahl');
        eq(locationFacts(row({ sessions: null })), ['3,4 GB', '61 GB frei auf C:'], 'Sitzungen unbekannt');
        eq(locationFacts(row({ freeBytes: null })), ['3,4 GB', '412 Sitzungen', 'freier Platz unbekannt'], 'Platz unbekannt');
        eq(locationFacts(row({ drive: null })), ['3,4 GB', '412 Sitzungen', '61 GB frei'], 'ohne Laufwerk');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null })), ['noch kein Archiv', '61 GB frei auf C:'], 'Ort ohne Archiv');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null, state: 'pending' })), ['61 GB frei auf C:'], 'wird eingerichtet: ohne „noch kein Archiv“');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null, state: 'noRoom', freeBytes: 6.25 * GB })), ['6,2 GB frei auf C:'], 'zu wenig Platz');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null, state: 'notSetUp' })), ['61 GB frei auf C:'], 'nicht eingerichtet: ohne „noch kein Archiv“');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null, state: 'notSetUp', freeBytes: null })), ['freier Platz unbekannt'], 'nicht eingerichtet, Platz unbekannt');
        eq(locationFacts(row({ hasArchive: false, bytes: 0, sessions: null, state: 'former' })), ['kein Archiv mehr', '61 GB frei auf C:'], 'früherer Ort ohne Archiv');
        eq(locationFacts({ folder: '\\\\server\\x', hasArchive: false, bytes: null, sessions: null, freeBytes: null, drive: null, state: 'invalid' }), [],
          'ungültiger Ordner: ohne Größe, frei und Laufwerk (Ruling nach Task 4)');
        eq(locationFacts(null), [], 'ohne Zeile');
        """);

    [Fact]
    public void Footer_room_statt_needsFolder() => Check("""
        const now = new Date(2026, 10, 5, 15, 0).getTime();
        const base = { phase: 'idle', done: 0, total: 0, completeness: 1, lastSync: null, sessions: 3, bytes: 2048, space: 'ok', freeBytes: null, drive: null,
          room: null, unreachable: [], skippedFiles: 0, invalidSource: null, leftovers: 0, busy: [] };
        const warns = s => footerParts(s, now).filter(p => p.level === 'warn').map(p => p.text);
        const room = { drive: 'C:', freeBytes: 6.25 * GB, neededBytes: 17 * GB };
        eq(warns({ ...base, room }), [roomText(room)], 'room → Warnung = roomText (AS5)');
        eq(warns({ ...base, needsFolder: true }), [], 'needsFolder allein → keine Warnung (AS9)');
        eq(warns(base), [], 'ohne room keine Warnung');
        eq(footerText({ ...base, room }, now).includes('Kein Ablageort gewählt'), false, 'der alte Satz entfällt');
        """);

    [Fact]
    public void Hinweis_bei_unvollstaendigem_Index() => Check("""
        eq(indexHint({ phase: 'index', done: 63, total: 100, completeness: 0.4 }), 'Index im Aufbau (63 %) – Treffer können fehlen', 'Index läuft (AR14)');
        eq(indexHint({ phase: 'rebuild', done: 1, total: 3, completeness: 0 }), 'Index im Aufbau (33 %) – Treffer können fehlen', 'Neuaufbau');
        eq(indexHint({ phase: 'copy', done: 1, total: 3, completeness: 1 }), 'Übernahme läuft – Treffer können fehlen', 'Übernahme läuft');
        eq(indexHint({ phase: 'idle', completeness: 0.5 }), 'Index im Aufbau (50 %) – Treffer können fehlen', 'unvollständig ohne Lauf');
        eq([indexHint({ phase: 'idle', completeness: 1 }), indexHint({ phase: 'off', completeness: 1 }), indexHint(null)], [null, null, null], 'fertig: kein Hinweis');
        eq([isIndexRunning({ phase: 'index' }), isIndexRunning({ phase: 'pack' })], [true, false], 'läuft');
        """);

    [Fact]
    public void Markierungen_als_Stuecke() => Check("""
        eq(rangeSegments('abcdefghij', [{ at: 6, length: 2, occ: 1 }, { at: 1, length: 2, occ: 0 }, { at: 2, length: 3, occ: 9 }, { at: 9, length: 5, occ: 4 }]),
          [{ text: 'a', occ: null }, { text: 'bc', occ: 0 }, { text: 'def', occ: null }, { text: 'gh', occ: 1 }, { text: 'ij', occ: null }],
          'geordnet, überlappende und überstehende fallen weg');
        eq(rangeSegments('', []), [{ text: '', occ: null }], 'leer');
        eq(queryTerms('Placement  "zwei Wörter" ab C:\\Src\\X "offen'), ['placement', 'zwei wörter', 'c:/src/x', 'offen'], 'Begriffe wie ArchiveQuery.Parse');
        eq(markSegments('Im AgentWindowPLACEMENT und C:\\src\\x.', queryTerms('placement c:/src')),
          [{ text: 'Im AgentWindow', mark: false }, { text: 'PLACEMENT', mark: true }, { text: ' und ', mark: false }, { text: 'C:\\src', mark: true }, { text: '\\x.', mark: false }],
          'Ausschnitt: Groß/klein egal, \\ gleich /');
        """);

    [Fact]
    public void Zeitraeume_und_Leiste_gepackt() => Check("""
        const now = new Date(2026, 10, 6, 12, 0).getTime();
        eq([rangeDates('all', now), rangeDates('today', now), rangeDates('7', now), rangeDates('30', now)],
          [{ from: null, to: null }, { from: '2026-11-06', to: '2026-11-06' }, { from: '2026-10-31', to: '2026-11-06' }, { from: '2026-10-08', to: '2026-11-06' }], 'Auswahl');
        eq([rangeDates('custom', now, { from: '2026-11-05', to: '2026-11-01' }), rangeDates('custom', now, { from: '', to: '2026-11-01' })],
          [{ from: '2026-11-01', to: '2026-11-05' }, { from: null, to: '2026-11-01' }], 'eigener Zeitraum, vertauscht und offen');
        eq([packedText({ name: 'archiv-2026-10-01_2026-10-31.zip', from: '2026-10-01', to: '2026-10-31' }, now),
            packedText({ name: 'x.zip', from: '2025-10-01', to: '2025-10-31' }, now), packedText(null, now)],
          ['Gepackt: 01.10.–31.10.', 'Gepackt: 01.10.2025–31.10.2025', ''], 'Leiste (AR9)');
        """);

    // „letzte n Tage“ in Kalendertagen der Ortszeit, nicht in n × 24 h. Europe/Berlin:
    // Ende der Sommerzeit am 2026-10-25, Beginn am 2027-03-28.
    [Fact]
    public void Letzte_n_Tage_zaehlen_Kalendertage_auch_ueber_die_Zeitumstellung() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "archive-format.js").Check("""
            const autumn = new Date(2026, 9, 30, 23, 30).getTime();   // 30.10. 23:30 MEZ; 6 × 24 h zurück wäre 25.10. 00:30 MESZ
            eq(new Date(autumn).getTimezoneOffset(), -60, 'die Engine rechnet in Europe/Berlin');
            eq([rangeDates('7', autumn), rangeDates('30', autumn), rangeDates('365', autumn)],
              [{ from: '2026-10-24', to: '2026-10-30' }, { from: '2026-10-01', to: '2026-10-30' }, { from: '2025-10-31', to: '2026-10-30' }],
              'Herbst: 7, 30 und 365 Kalendertage');
            const spring = new Date(2027, 3, 2, 0, 30).getTime();     // 02.04. 00:30 MESZ; 6 × 24 h zurück wäre 26.03. 23:30 MEZ
            eq([rangeDates('7', spring), rangeDates('30', spring), rangeDates('today', spring)],
              [{ from: '2027-03-27', to: '2027-04-02' }, { from: '2027-03-04', to: '2027-04-02' }, { from: '2027-04-02', to: '2027-04-02' }],
              'Frühjahr: 7 und 30 Kalendertage, heute');
            """);

    // ---------- Texte aus texts/archive.js; Entscheidungen nach Art, Rolle und ownTitle, nie nach dem Wortlaut ----------

    private const string EnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnUs, "archive-format.js", "archive-filter.js", "archive-hits.js", "archive-keys.js", "texts/archive.js").Check(Fixture + body);

    [Fact]   // das Wort der Art entfällt nur, wenn der Titel es schon enthält; Deutsch wie bisher
    public void wordOf_unabhaengig_vom_Wortlaut()
    {
        const string body = """
            const w = f => itemView(item(1, 'apiError', f)).word;
            return [w({ title: 'API error', text: 'x' }), w({ title: 'Overloaded' }), w({ title: '' }), w({ title: 'API-Fehler' }), w({ title: 'Überlastet' }), w({ title: 'Netzfehler' })];
            """;
        Check("eq((() => {" + body + "})(), ['Fehler', 'Fehler', 'Fehler', null, 'Fehler', null], 'de');");
        CheckEn("eq((() => {" + body + "})(), [null, 'Error', 'Error', 'Error', 'Error', 'Error'], 'en');");
    }

    [Fact]   // ownTitle entscheidet, nie der Wortlaut des Titels
    public void Abgelehnt_unterbrochen_nach_Code()
    {
        const string body = """
            const h = (kind, f) => headText(itemView(item(1, kind, f)));
            return [h('interrupted', { title: 'x', text: 'y', ownTitle: true }), h('rejected', { title: 'Bash', text: 'rm' }), h('interrupted', { title: 'Bash', text: 'rm' }),
              h('rejected', { title: 'x', text: 'y', ownTitle: true })];
            """;
        Check("eq((() => {" + body + "})(), ['[title]', 'abgelehnt · [title] [text]', 'unterbrochen · [title] [text]', '[title]'], 'de');");
        CheckEn("eq((() => {" + body + "})(), ['[title]', 'rejected · [title] [text]', 'interrupted · [title] [text]', '[title]'], 'en');");
    }

    [Fact]   // die Hauptsitzung heißt nach Rolle bzw. Schlüssel, nie nach dem gespeicherten Namen
    public void Hauptsitzung_nach_Rolle_nicht_nach_Namen()
    {
        const string body = """
            const main = { role: 'main', name: 'Hauptsitzung', key: 's1/main' };
            const hit = (key, name) => hitRowView({ key, name }).name;
            const head = headView({ agent: { key: 's1/a1b2', role: 'subagent', name: 'a1b2', callerKey: 's1/main', state: 'done' }, path: [], children: [main] });
            return [agentName(main), agentName({ role: 'main', name: 'irgendwas' }), hit('s1/main', 'Hauptsitzung'), hit('s1/main#1700000000', 'Hauptsitzung'), hit('s1/a1b2', 'a1b2'),
              head.startedBy.name, head.children[0].name, hitRowView({ key: 's1/a1b2' }).name];
            """;
        Check("eq((() => {" + body + "})(), ['Hauptsitzung', 'Hauptsitzung', 'Hauptsitzung', 'Hauptsitzung', 'a1b2', 'Hauptsitzung', 'Hauptsitzung', 'Agent'], 'de');");
        CheckEn("eq((() => {" + body + "})(), ['Main session', 'Main session', 'Main session', 'Main session', 'a1b2', 'Main session', 'Main session', 'Agent'], 'en');");
    }

    [Fact]
    public void Fundstellen_englisch_eins_und_viele() => CheckEn("""
        const row = f => hitRowView({ key: 'k', events: 7, kinds: ['changed', 'read', 'message', 'text', 'error', 'tool', 'attachment'], ...f });
        eq([row({ count: 1 }).countTitle, row({ count: 5 }).countTitle, row({}).countTitle, row({ events: 1 }).countTitle],
          ['1 match', '5 matches', 'at least 7 matching events; the number of matches follows', 'at least 1 matching event; the number of matches follows'], 'Titel der Zahl');
        eq(row({}).kindsText, 'changed, read, Message, Text, Error, Tool, Attachment', 'Arten');
        eq([sessionRowView({ key: 'k', agents: 1 }).agents, sessionRowView({ key: 'k', agents: 3 }).agents, sessionRowView({ key: 'k' }).title], ['1 agent', '3 agents', 'Session without a title'], 'Sitzungszeile');
        const cursor = createHitCursor([{ item: 0 }, { item: 1 }, { item: 2 }]);
        eq(cursor.label(), '3 matches', 'vor der ersten Fundstelle');
        cursor.next(); cursor.next();
        eq(cursor.label(), '2 of 3', 'Stelle');
        eq(createHitCursor([{ item: 0 }]).label(), '1 match', 'eine');
        eq([groupLabel([{ kind: 'attachment' }, { kind: 'attachment' }]), groupLabel([{ kind: 'other' }, { kind: 'other' }]), groupLabel([{ kind: 'attachment' }, { kind: 'other' }])],
          ['2 attachments', '2 × Other', '2 attachments and other'], 'Gruppen');
        eq(FILTERS.map(x => x.label), ['All', 'Messages', 'Files', 'Tools', 'Text'], 'Filter');
        eq(KEY_HINT.startsWith('Ctrl+F search box'), true, 'Kurzhilfe');
        """);

    [Fact]
    public void Gruppe_mit_einem_Anhang_Einzahl_englisch_Deutsch_wortgleich()
    {
        const string body = "return groupLabel([{ kind: 'attachment' }]);";
        CheckEn("eq((() => {" + body + "})(), '1 attachment', 'en');");
        JsModule.Load("archive-filter.js").Check("eq((() => {" + body + "})(), '1 Anhänge', 'de');");
    }

    [Fact]
    public void Kopf_Fuss_und_Frage_englisch() => CheckEn("""
        const GIB = 1024 * 1024 * 1024;
        eq(['pack', 'move', 'off'].map(p => phaseText({ phase: p, done: 1, total: 4 })), ['Packing (25%)', 'Moving (25%)', 'Saving is off'], 'Phasen');
        eq([phaseText({ phase: 'index' }), phaseText({ phase: 'scan' })], ['Building the index…', 'Saving: checking files…'], 'ohne Zahl');
        eq([indexHint({ phase: 'index', done: 1, total: 2 }), indexHint({ phase: 'copy' }), indexHint({ completeness: 0.5 }), indexHint({})],
          ['Building the index (50%) – hits may be missing', 'Saving to the archive – hits may be missing', 'Building the index (50%) – hits may be missing', null], 'Hinweis');
        const parts = footerParts({ lastSync: null, sessions: 1, bytes: 0, packedCount: 2, packedBytes: 5 * 1024 * 1024, phase: 'pack', done: 1, total: 4, space: 'low',
          freeBytes: 4 * GIB, drive: 'D:', skippedFiles: 1, leftovers: 2, busy: ['A'], unreachable: ['B'], invalidSource: 'Q' }, Date.now()).map(p => p.text);
        eq(parts, ['Nothing saved yet', '1 session', '0 B', 'packed: 2 archives, 5 MB', 'Packing (25%)', 'Low space for the archive: 4 GB free on D: – pack a period or change the storage location',
          'Archive: source Q is missing or invalid', '1 file could not be saved', '2 raw copies of packed sessions could not be deleted', 'Another Cockpit is writing: A', 'Not reachable: B'], 'Fußzeile');
        eq(footerParts({ sessions: 2, space: 'paused', drive: 'E:' }, Date.now(), { readOnly: true }).map(p => p.text),
          ['2 sessions', '0 B', 'Saving paused, not enough space on E: – pack a period or change the storage location'], 'angehalten, nur lesen');
        eq(roomText({ drive: 'C:', freeBytes: 2 * GIB, neededBytes: 5 * GIB }), 'Not enough space for the archive on C: (2 GB free, about 5 GB needed) – choose another folder', 'roomText');
        eq(locationFacts({ hasArchive: true, bytes: GIB, sessions: 1, freeBytes: 4 * GIB, drive: 'D:' }), ['1 GB', '1 session', '4 GB free on D:'], 'Zeile eines Orts');
        eq([locationFacts({ state: 'former', freeBytes: null }), locationFacts({ state: 'running', freeBytes: null })], [['no archive any more', 'free space unknown'], ['no archive yet', 'free space unknown']], 'ohne Archiv');
        const ask = folderAskView({ bytes: 2 * GIB, freeBytes: 1 * GIB, canMove: false });
        eq([ask.title, ask.text, ask.canMove], ['Take the previous archive (2 GB) along to the new folder?',
          'Only 1 GB free at the target; taking the archive along needs about 4 GB. With "No", the previous archive stays searchable as a former location.', false], 'Frage: zu wenig Platz');
        eq([folderAskView({ freeBytes: 3 * GIB }).title, folderAskView({ freeBytes: 3 * GIB }).text, folderAskView({}).text],
          ['Take the previous archive along to the new folder?', '3 GB free at the target. It is copied, checked, and only then removed from the old location.',
            'The free space at the target is unknown. It is copied, checked, and only then removed from the old location.'], 'Frage');
        eq(packedText({ name: 'x.zip', from: '2025-10-01', to: '2025-10-31' }, new Date(2026, 5, 1).getTime()), 'Packed: 10/1/2025–10/31/2025', 'Leiste');
        const a = { key: 's1/a1', role: 'workflowAgent', name: 'a1', callerHint: 'toolu_1', workflowName: 'review', phase: '2', state: 'stopped', started: null };
        const h = headView({ agent: a, path: [], children: [{ key: 's1/c1', name: 'c1' }, { key: 's1/c2', name: 'c2' }] });
        eq([h.role, h.startedBy.name, h.group, h.state.text, h.childrenLabel, headView({ agent: { ...a, role: 'teammate', teamName: 'T', workflowName: null } }).group],
          ['Workflow agent', 'unknown call toolu_1', 'Workflow review · Phase 2', 'aborted', '2 subagents', 'Team T'], 'Kopf');
        eq([headView({ agent: { key: 'k', role: 'subagent', state: 'x' } }).role, headView({ agent: { key: 'k', role: 'workflowAgent', state: 'x' } }).role, headView({ agent: { key: 'k', role: 'main', state: 'x' } }).role],
          ['Subagent', 'Workflow agent', 'Main session'], 'Rollen');
        eq(Object.values(FIELD_LABELS).filter(Boolean), ['Input', 'Result', 'Change', 'File'], 'Felder');
        const v = (kind, f = {}) => headText(itemView(item(1, kind, f), { caller: 'Lead' }));
        eq([v('agentCall', { title: 'T', text: 'x', counterpart: 'E' }), v('agentReturn', { title: 'T', counterpart: 'E', text: 'x' }), v('messageOut', { title: 'T', text: 'x' }), v('messageIn', { title: 'T', text: 'x', counterpart: 'tm' }),
            v('result', { title: 'Result', text: 'x' }), v('prompt', { title: 'Prompt', text: 'x' }), v('attachment', { title: 'a', text: 'x' }), v('standardAttachment', { title: 'a', text: 'x' })],
          ['Prompt to <E> · [title]', 'Result from <E> · [title]', 'Message to <unknown> · [title]', 'Message from <tm> · [title]', '[title] to Lead', '[title] from Lead', 'Attachment · [title]', 'Standard attachment · [title]'], 'Köpfe');
        eq(headText(itemView(item(1, 'tool', { title: 'Bash', text: 'ls', isError: true }))), '[title] [text] · Error', 'Fehler im Kopf');
        """);

    [Fact]
    public void Archivseite_englisch_ohne_deutsche_Zeichen() => CheckEn("""
        const german = /[äöüÄÖÜß„“]|\b(Sitzung|Sitzungen|Archiv|Fundstelle|Fundstellen|Treffer|Zeitraum|Datei|Dateien|Ordner|Fehler|Nachricht|Nachrichten|Werkzeug|Werkzeuge|Auftrag|Ergebnis|Strang|Zurück|Weitere|Alle|Platz|Ablageort|Übernahme|Packen|Rohdaten|Zeile|Zeilen|davor|danach|weiter|nicht|oder|und|ist|für|wird|werden)\b/i;
        const bad = [];
        const visit = (path, v) => {
          if (typeof v === 'string') { if (german.test(v)) bad.push(path + ': ' + v); return; }
          if (typeof v === 'function') {
            for (const arg of [new Proxy({}, { get: () => 'x' }), new Proxy({}, { get: () => 1 })]) {
              const out = v(arg);
              if (typeof out === 'string' && german.test(out)) bad.push(path + '(): ' + out);
            }
            return;
          }
          if (v && typeof v === 'object') for (const [k, x] of Object.entries(v)) visit(path + '.' + k, x);
        };
        visit('archive', archiveTexts);
        eq(bad, [], 'kein Deutsch in archive.en.js');
        const groups = Object.keys(archiveTexts);
        for (const g of ['page', 'menu', 'filters', 'kinds', 'keys', 'list', 'hits', 'strand', 'roles', 'states', 'fields', 'phases', 'words']) eq(groups.includes(g), true, 'Gruppe ' + g);
        eq([KIND_VIEWS.tool.word, KIND_VIEWS.fileRead.word, KIND_VIEWS.fileChange.word, AGENT_STATES.done.text, AGENT_STATES.unknown.text, HIT_KINDS.attachment.label],
          ['Tool', 'read', 'changed', 'done', 'unknown', 'Attachment'], 'Tabellen');
        """);
}
