// DetailFormatTests.cs – Tests für detail-format.js (Darstellung von Verlauf und Terminal der Detailansicht)
// Zweck: hält die reine Aufbereitung fest: Schritte des Verlaufs mit Kürzung nur in der
//        Anzeige, Terminal-Darstellung wie Claude, Kopiertexte vollständig, Abgleich der Einträge, Tasten. Seit Plan
//        Schritte tragen die Zeile zum Öffnen, der Abgleich vergleicht sie.
//        ein Text-Schritt mit status 'pending' (so schickt ihn der Host) ohne „läuft …“.
// Stand: 2026-12-06
namespace ClaudeCockpit.App.JsTests;

public sealed class DetailFormatTests
{
    private static void Check(string body) => JsModule.Load("detail-format.js").Check(body);

    private const string Fixture = """
        const d = { summary: { name: 'Explore', kind: 'subagent', state: 'done', description: 'TODO-Suche', model: 'Opus 5.5' },
          briefing: 'Finde TODOs', result: 'Fertig.',
          entries: [
            { seq: 1, kind: 'briefing', text: 'Finde TODOs', status: 'ok' },
            { seq: 2, kind: 'text', text: 'Ich suche zuerst.', status: 'ok' },
            { seq: 3, kind: 'tool', tool: 'Bash', text: 'dotnet test', detail: 'dotnet test', detailStyle: 'command',
              output: 'a\nb\nc\nd\ne', status: 'ok' },
            { seq: 4, kind: 'tool', tool: 'Edit', text: 'src/a.cs', path: 'C:\\p\\src\\a.cs', status: 'ok',
              diff: [{ op: '@', text: '@@ -1,1 +1,1 @@' }, { op: '-', text: 'x' }, { op: '+', text: 'y' }] },
            { seq: 5, kind: 'result', text: 'Fertig.', status: 'ok' } ] };
        const lines = n => Array.from({ length: n }, (_, i) => 'z' + (i + 1)).join('\n');
        """;

    [Fact]
    public void Terminaldarstellung_wie_Claude() => Check(Fixture + """
        eq(terminalLines(d).map((l, i) => i === 0 ? plainWords(l.text) : l.text), [
          'Explore · Subagent', '> Finde TODOs', '⏺ Ich suche zuerst.',
          '⏺ Bash(dotnet test)', '  ⎿  a', '     b', '     c', '     … +2 Zeilen',
          '⏺ Edit(src/a.cs)', '  ⎿  1 Zeile hinzugefügt, 1 entfernt', '      @@ -1,1 +1,1 @@', '      -x', '      +y',
          '⏺ Fertig.'], 'Zeilen');
        eq(terminalLines(d).map(l => l.cls).slice(8, 13), ['tool', 'dim', 'hunk', 'del', 'add'], 'Farben');
        """);

    [Fact]
    public void Nur_geänderte_Einträge_werden_aktualisiert() => Check("""
        const make = n => Array.from({ length: n }, (_, i) => ({ seq: i + 1, kind: 'tool', tool: 'Read', text: 'f' + i, status: 'ok', output: 'x' }));
        const first = diffEntries({}, make(2000));
        eq([first.add.length, first.update.length, first.remove.length], [2000, 0, 0], 'erster Aufruf');
        const next = make(2001).slice(1);                       // Eintrag 1 vorne abgeschnitten (MaxEntries), 2001 neu
        next[1498].status = 'error';                            // seq 1500
        const second = diffEntries(first.next, next);
        eq([second.add, second.update, second.remove], [[2001], [1500], [1]], 'nur Änderungen');
        const third = diffEntries(second.next, make(2001).slice(1).map(e => e.seq === 1500 ? { ...e, status: 'error' } : e));
        eq([third.add, third.update, third.remove], [[], [], []], 'gleiche Werte, andere Objekte');
        const grown = make(2001).slice(1); grown[5].output = 'xy';
        eq(diffEntries(second.next, grown).update.includes(7), true, 'geänderte Ausgabe');
        """);

    // Datei-Schritte tragen die Zeile zum Öffnen (AgentEntryDto.Line); ändert sich nur
    // sie (der Patch kam nach), wird der Schritt neu befüllt – sonst öffnete „Im Editor öffnen“ an der alten Zeile.
    [Fact]
    public void Schritt_trägt_die_Zeile() => Check("""
        const edit = { seq: 4, kind: 'tool', tool: 'Edit', text: 'src/a.cs', path: 'C:\\p\\a.cs', line: 12, status: 'ok' };
        eq(stepView(edit).line, 12, 'Zeile aus dem Eintrag');
        eq([stepView({ ...edit, line: undefined }).line, stepView({ ...edit, line: null }).line, stepView({ ...edit, line: 1.5 }).line,
            stepView({ ...edit, line: '12' }).line], [null, null, null, null], 'ohne ganze Zahl: null');
        eq(stepView({ seq: 2, kind: 'text', text: 'Hallo', status: 'ok' }).line, null, 'Textschritt ohne Zeile');
        const first = diffEntries(null, [{ ...edit, line: null }]);
        const second = diffEntries(first.next, [edit]);
        eq([second.add, second.update, second.remove], [[], [4], []], 'nur die Zeile geändert: Eintrag geändert');
        eq(diffEntries(second.next, [{ ...edit }]).update, [], 'gleiche Zeile: unverändert');
        """);

    [Fact]
    public void Auftrag_ab_20_Zeilen_eingeklappt() => Check(Fixture + """
        const v20 = briefingView(lines(20)), v21 = briefingView(lines(21));
        eq([v20.lines.length, v20.collapsible, v20.hidden], [20, false, 0], '20 Zeilen');
        eq([v21.lines.length, v21.collapsible, v21.preview, v21.hidden],
           [21, true, ['z1', 'z2', 'z3', 'z4', 'z5', 'z6', 'z7', 'z8'], 13], '21 Zeilen');
        eq([briefingView(null).lines, briefingView('').lines, briefingView(undefined).collapsible], [[], [], false], 'leer');
        """);

    [Fact]
    public void Bash_Schritt_zeigt_Befehl_und_Ausgabe() => Check("""
        for (const tool of ['Bash', 'PowerShell']) {
          const v = stepView({ seq: 7, kind: 'tool', tool, text: 'dotnet test', detail: 'dotnet test ClaudeCockpit.slnx',
            detailStyle: 'command', output: 'ok\n38 bestanden', status: 'ok' });
          eq([v.title, v.statusIcon, v.statusText, v.seq, v.kind, v.tool], [tool + ' dotnet test', 'check', 'erfolgreich', 7, 'tool', tool], tool);
          eq(v.body, [{ text: '$ dotnet test ClaudeCockpit.slnx', cls: 'cmd' }, { text: 'ok', cls: 'out' }, { text: '38 bestanden', cls: 'out' }], tool + ' Zeilen');
        }
        """);

    [Fact]
    public void Fehlerhafter_Schritt_ist_rot() => Check("""
        const v = stepView({ kind: 'tool', tool: 'Bash', text: 'x', detail: 'x', detailStyle: 'command', output: 'boom\nbumm', status: 'error' });
        eq([v.statusIcon, v.statusText], ['error', 'Fehler'], 'Status');
        eq(v.statusIcon !== stepView({ kind: 'tool', tool: 'Bash', text: 'x', status: 'ok' }).statusIcon, true, 'Fehler und Erfolg tragen verschiedene Symbole');
        eq(v.body.map(l => l.cls), ['cmd', 'err', 'err'], 'Zeilen rot');
        const e = stepView({ kind: 'tool', tool: 'Edit', text: 'a', status: 'error', output: 'nicht gefunden',
          diff: [{ op: '-', text: 'x' }, { op: '+', text: 'y' }] });
        eq(e.body, [{ text: '-x', cls: 'del' }, { text: '+y', cls: 'add' }, { text: 'nicht gefunden', cls: 'err' }], 'Fehlerausgabe nach dem Diff');
        const t = terminalLines({ summary: { name: 'a', kind: 'subagent', state: 'error' }, entries: [
          { seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'error', output: 'nicht gefunden',
            diff: [{ op: '-', text: 'x' }] }] });
        eq(t.map(l => l.text).slice(-3), ['  ⎿  1 Zeile entfernt', '      -x', '     nicht gefunden'], 'Terminal');
        eq(t[t.length - 1].cls, 'err', 'Terminal rot');
        """);

    [Fact]
    public void Edit_mit_Diff() => Check(Fixture + """
        const edit = d.entries[3];
        const v = stepView(edit);
        eq(v.body, [{ text: '@@ -1,1 +1,1 @@', cls: 'hunk' }, { text: '-x', cls: 'del' }, { text: '+y', cls: 'add' }], 'Diff');
        eq([v.path, v.title], ['C:\\p\\src\\a.cs', 'Edit src/a.cs'], 'Pfad');
        eq(diffStats(edit.diff), { added: 1, removed: 1 }, 'Zählung');
        eq(stepView({ ...edit, diff: [{ op: ' ', text: 'k' }] }).body, [{ text: ' k', cls: 'ctx' }], 'Kontext');
        const cut = [{ op: '@', text: '@@ -1 +1 @@' }, { op: '+', text: 'n' }, { op: '@', text: '… 7 weitere Zeilen' }];
        eq(stepView({ ...edit, diff: cut }).body.map(l => l.cls), ['hunk', 'add', 'dim'], 'Kürzungshinweis');
        eq(diffStats(cut), { added: 1, removed: 0 }, 'Hinweis zählt nicht');
        const alt = stepView({ kind: 'tool', tool: 'Edit', text: 'a', detail: 'alt\nneu', detailStyle: 'content', status: 'ok' });
        eq(alt.body, [{ text: 'alt', cls: 'out' }, { text: 'neu', cls: 'out' }], 'ohne Diff alt/neu');
        eq(diffStats(null), { added: 0, removed: 0 }, 'ohne Diff');
        """);

    [Fact]
    public void Write_ohne_Diff_zeigt_Inhalt() => Check("""
        const v = stepView({ kind: 'tool', tool: 'Write', text: 'a.txt', detail: 'a\nb', detailStyle: 'content', status: 'ok' });
        eq(v.body, [{ text: 'a', cls: 'out' }, { text: 'b', cls: 'out' }], 'Inhalt');
        """);

    [Fact]
    public void Read_zeigt_Ausschnitt() => Check(Fixture + """
        const v = stepView({ kind: 'tool', tool: 'Read', text: 'a.cs', path: 'C:\\a.cs', output: lines(100), status: 'ok' });
        eq(v.body.length, 41, 'Zeilen');
        eq([v.body[0], v.body[39], v.body[40]], [{ text: 'z1', cls: 'out' }, { text: 'z40', cls: 'out' }, { text: '… 60 weitere Zeilen', cls: 'dim' }], 'Ränder');
        """);

    [Fact]
    public void Lange_Ausgaben_werden_gekürzt() => Check(Fixture + """
        const entry = { kind: 'tool', tool: 'Bash', text: 'x', detail: 'x', detailStyle: 'command', output: lines(250), status: 'ok' };
        const v = stepView(entry);
        eq([v.body.length, v.body[200], v.body[201]], [202, { text: 'z200', cls: 'out' }, { text: '… 50 weitere Zeilen', cls: 'dim' }], '200 + Hinweis');
        eq(copyStepText(entry).split('\n').length, 251, 'Kopie vollständig');
        const wide = { kind: 'tool', tool: 'Bash', text: 'x', detail: 'x', detailStyle: 'command', output: 'y'.repeat(5000), status: 'ok' };
        const w = stepView(wide).body[1].text;
        eq([w.length, w.endsWith('…')], [2001, true], '2000 Zeichen + …');
        eq(copyStepText(wide).length, '$ x\n'.length + 5000, 'Kopie ungekürzt');
        """);

    [Fact]
    public void Sonstige_Werkzeuge_zeigen_Parameter() => Check("""
        const g = stepView({ kind: 'tool', tool: 'Grep', text: 'TODO', detailStyle: 'content', detail: 'pattern: "TODO"\npath: "src"', status: 'ok' });
        eq(g.body, [{ text: 'pattern: "TODO"', cls: 'out' }, { text: 'path: "src"', cls: 'out' }], 'Parameter');
        eq(stepView({ kind: 'tool', tool: 'Glob', text: '*.cs', detailStyle: 'none', status: 'ok' }).body, [], 'nichts');
        eq(stepView({ kind: 'tool', tool: 'Glob', text: '*.cs', detailStyle: 'none', output: 'a.cs', status: 'ok' }).body,
           [{ text: 'a.cs', cls: 'out' }], 'nur Ausgabe');
        """);

    // Symbolname je Art eines Schritts – Werkzeug, gelesen, geändert, Agent, Nachricht; Text eines Agenten.
    [Fact]
    public void Symbol_je_Art_eines_Schritts() => Check("""
        const kind = (tool, extra = {}) => stepKindIcon({ kind: 'tool', tool, ...extra });
        eq(['Bash', 'PowerShell', 'Grep', 'Glob', 'WebFetch', 'Unbekannt'].map(t => kind(t)), ['tool', 'tool', 'tool', 'tool', 'tool', 'tool'], 'Werkzeug');
        eq(['Read', 'NotebookRead'].map(t => kind(t)), ['text', 'text'], 'gelesen');
        eq(['Edit', 'Write', 'MultiEdit', 'NotebookEdit'].map(t => kind(t)), ['changed', 'changed', 'changed', 'changed'], 'geändert');
        eq(kind('Bash', { diff: [{ op: '+', text: 'y' }] }), 'changed', 'ein Diff macht jedes Werkzeug zu „geändert“');
        eq([kind('Agent'), kind('Task'), kind('Bash', { spawnedId: 'b' })], ['send', 'send', 'send'], 'Agent gestartet');
        eq(kind('SendMessage'), 'mail', 'Nachricht');
        eq([stepKindIcon({ kind: 'text', text: 'Hallo' }), stepKindIcon(null), stepKindIcon({ kind: 'tool' })], ['message', 'tool', 'tool'], 'Text, ohne Eintrag, ohne Namen');
        eq(stepView({ kind: 'tool', tool: 'Read', text: 'a', status: 'ok' }).kindIcon, 'text', 'stepView trägt den Namen');
        """);

    [Fact]
    public void Laufender_Schritt() => Check("""
        const v = stepView({ kind: 'tool', tool: 'Bash', text: 'x', detail: 'x', detailStyle: 'command', status: 'pending' });
        eq([v.statusIcon, v.statusText], ['running', 'läuft'], 'Status');
        eq(v.body[v.body.length - 1], { text: 'läuft …', cls: 'dim' }, 'letzte Zeile');
        const t = terminalLines({ entries: [{ seq: 1, kind: 'tool', tool: 'Bash', text: 'x', status: 'pending' }] });
        eq(t.map(l => l.text), ['⏺ Bash(x)', '  ⎿  läuft …'], 'Terminal');
        eq(copyStepText({ kind: 'tool', tool: 'Bash', detail: 'x', detailStyle: 'command', status: 'pending' }), '$ x', 'Kopie ohne Hinweis');
        """);

    [Fact]
    public void Textschritt_vom_Host_ohne_laeuft() => Check("""
        // Der Host schickt Text-Einträge mit status 'pending' (nur Werkzeuge bekommen einen Status; Rauchtest 3c, K1).
        const v = stepView({ seq: 2, kind: 'text', text: 'Fertig.', status: 'pending' });
        eq(v.body, [{ text: 'Fertig.', cls: 'text' }], 'ein Text läuft nie: kein „läuft …“');
        """);

    [Fact]
    public void Textschritt() => Check("""
        const v = stepView({ seq: 2, kind: 'text', text: 'Zeile 1\nZeile 2', status: 'ok' });
        eq(v.title, 'Zeile 1', 'Titel');
        eq(v.body, [{ text: 'Zeile 1', cls: 'text' }, { text: 'Zeile 2', cls: 'text' }], 'Zeilen');
        const all = [{ kind: 'briefing' }, { kind: 'text', seq: 2 }, { kind: 'tool', seq: 3 }, { kind: 'result' }];
        eq(workSteps(all).map(e => e.seq), [2, 3], 'ARBEIT ohne Auftrag und Ergebnis');
        eq(workSteps(null), [], 'leer');
        """);

    [Fact]
    public void Terminal_ohne_Ausgabe_und_ohne_Text() => Check(Fixture + """
        const tl = entries => terminalLines({ entries }).map(l => l.text);
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Read', status: 'ok' }]), ['⏺ Read', '  ⎿  (keine Ausgabe)'], 'ohne Text und Ausgabe');
        const diff = (a, r) => [...Array.from({ length: a }, () => ({ op: '+', text: 'n' })), ...Array.from({ length: r }, () => ({ op: '-', text: 'o' }))];
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(12, 3) }])[1], '  ⎿  12 Zeilen hinzugefügt, 3 entfernt', 'Zählung');
        const big = tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(30, 0) }]);
        eq([big.length, big[2], big[21], big[22]], [23, '      +n', '      +n', '      … +10 Zeilen'], '20 Diff-Zeilen');
        const brief = terminalLines({ briefing: lines(25), entries: [] }).map(l => l.text);
        eq([brief[0], brief[1], brief[19], brief[20]], ['> z1', '  z2', '  z20', '  … 5 weitere Zeilen'], 'Auftrag');
        eq(brief.length, 21, 'Auftrag: 20 Zeilen + Hinweis');
        eq(terminalLines({ briefing: 'B', result: 'R', entries: [] }).map(l => l.text), ['> B', '⏺ R'], 'Rückfall auf detail');
        eq(terminalLines(null), [], 'null');
        eq(tl([{ seq: 1, kind: 'text', text: 'a\nb', status: 'ok' }]), ['⏺ a', '  b'], 'mehrzeiliger Text');
        """);

    [Fact]
    public void Kopiertexte() => Check(Fixture + """
        eq(copyStepText({ tool: 'Bash', kind: 'tool', detail: 'dotnet test ClaudeCockpit.slnx', detailStyle: 'command', output: 'ok\n38 bestanden', status: 'ok' }),
           '$ dotnet test ClaudeCockpit.slnx\nok\n38 bestanden', 'Bash');
        eq(copyStepText(d.entries[3]), 'C:\\p\\src\\a.cs\n@@ -1,1 +1,1 @@\n-x\n+y', 'Edit');
        eq(copyStepText({ kind: 'text', text: 'Hallo\nWelt' }), 'Hallo\nWelt', 'Text');
        eq(transcriptText(d),
           'Explore · TODO-Suche\nSubagent · Opus 5.5 · fertig\n\nAuftrag\nFinde TODOs\n\nArbeit\nIch suche zuerst.\nBash dotnet test\n  $ dotnet test\n  a\n  b\n  c\n  d\n  e\nEdit src/a.cs\n  C:\\p\\src\\a.cs\n  @@ -1,1 +1,1 @@\n  -x\n  +y\n\nErgebnis\nFertig.',
           'Protokoll in Normalschreibung, ohne Zeichen vor den Werkzeugen');
        eq(transcriptText({ summary: { name: 'Explore', kind: 'subagent', state: 'running' }, entries: [] }),
           'Explore\nSubagent · läuft', 'fehlende Abschnitte');
        eq(transcriptText(null), '', 'null');
        eq(transcriptText({ summary: { name: 'zaehler', description: ' zaehler', kind: 'subagent', state: 'done' }, entries: [] }),
           'zaehler\nSubagent · fertig', 'Name gleich Beschreibung: einmal');
        """);

    [Fact]
    public void Wartehinweis() => Check("""
        eq(waitingNotice({ kind: 'permission', tool: 'Bash', summary: 'dotnet test' }), 'Wartet auf deine Freigabe im Terminal: Bash „dotnet test“', 'Freigabe');
        eq(waitingNotice({ kind: 'permission', tool: 'Bash', summary: '' }), 'Wartet auf deine Freigabe im Terminal: Bash', 'ohne Eingabe');
        eq(waitingNotice({ kind: 'question', tool: 'AskUserQuestion', summary: 'Welche Variante?' }), 'Wartet auf deine Antwort im Terminal: Welche Variante?', 'Frage');
        eq([waitingNotice(null), waitingNotice(undefined)], ['', ''], 'nichts');
        """);

    [Fact]
    public void Tasten_der_Detailansicht() => Check("""
        eq(detailKeyAction({ key: 'Escape' }), 'close', 'Esc');
        for (const m of ['isComposing', 'ctrlKey', 'altKey', 'shiftKey', 'metaKey'])
          eq(detailKeyAction({ key: 'Escape', [m]: true }), null, m);
        eq([detailKeyAction({ key: 'Enter' }), detailKeyAction({})], [null, null], 'andere');
        const t = key => tabKeyAction({ key });
        eq(['ArrowRight', 'ArrowLeft', 'Home', 'End', 'ArrowDown', 'a'].map(t), ['next', 'previous', 'first', 'last', null, null], 'Reiter');
        eq(tabKeyAction({ key: 'Home', ctrlKey: true }), null, 'mit Strg');
        """);

    [Fact]
    public void Ganz_unten_folgt_live() => Check("""
        eq([isAtBottom(992, 1800, 800), isAtBottom(900, 1800, 800), isAtBottom(1000, 1800, 800)], [true, false, true], 'Rest 8 px');
        """);

    [Fact]
    public void Abschnittstext_aus_Eintrag_sonst_Rückfall() => Check(Fixture + """
        eq(sectionText(d, 'briefing', 'x'), 'Finde TODOs', 'Eintrag');
        eq(sectionText({ entries: [] }, 'result', 'Rück'), 'Rück', 'Rückfall');
        eq([sectionText({}, 'result', undefined), sectionText({ entries: 5 }, 'result', 'r')], ['', 'r'], 'ohne Einträge');
        """);

    // Schritte, Terminal-Darstellung, Kopiertexte und Wartehinweis mit ?lang=en.
    [Fact]
    public void Detail_Format_englisch() => JsModule.LoadWithQuery("?lang=en", "detail-format.js").Check(Fixture + """
        const v = stepView({ kind: 'tool', tool: 'Bash', text: 'x', detail: 'x', detailStyle: 'command', status: 'pending' });
        eq([v.statusText, v.body[v.body.length - 1]], ['running', { text: 'running …', cls: 'dim' }], 'laufender Schritt');
        eq(stepView({ kind: 'tool', tool: 'Bash', text: 'x', status: 'ok' }).statusText, 'succeeded', 'erfolgreich');
        eq(stepView({ kind: 'tool', tool: 'Bash', text: 'x', status: 'error' }).statusText, 'error', 'Fehler');
        eq(stepView({ kind: 'tool', text: 'x', status: 'ok' }).title.startsWith('Tool'), true, 'Werkzeug ohne Namen');
        const tl = entries => terminalLines({ entries }).map(l => l.text);
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Read', status: 'ok' }]), ['⏺ Read', '  ⎿  (no output)'], 'ohne Ausgabe');
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Bash', status: 'error' }])[1], '  ⎿  Error', 'Fehler ohne Ausgabe');
        const diff = (a, r) => [...Array.from({ length: a }, () => ({ op: '+', text: 'n' })), ...Array.from({ length: r }, () => ({ op: '-', text: 'o' }))];
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(12, 3) }])[1], '  ⎿  12 lines added, 3 removed', 'Zählung');
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(1, 0) }])[1], '  ⎿  1 line added', 'eine Zeile');
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(0, 2) }])[1], '  ⎿  2 lines removed', 'entfernt');
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Edit', text: 'a', status: 'ok', diff: diff(30, 0) }])[22], '      … +10 lines', 'Diff gekürzt');
        eq(terminalLines(d).map(l => l.text).includes('     … +2 lines'), true, 'Ausgabe gekürzt');
        eq(terminalLines({ briefing: lines(25), entries: [] }).map(l => l.text)[20], '  … 5 more lines', 'Auftrag gekürzt');
        eq(tl([{ seq: 1, kind: 'tool', tool: 'Bash', status: 'pending' }])[1], '  ⎿  running …', 'läuft im Terminal');
        eq(transcriptText(d).split('\n\n').slice(1).map(s => s.split('\n')[0]), ['Prompt', 'Work', 'Result'], 'Protokoll');
        eq(transcriptText({ summary: { name: 'Explore', kind: 'subagent', state: 'running' }, entries: [] }), 'Explore\nSubagent · running', 'Zustand');
        eq(waitingNotice({ kind: 'permission', tool: 'Bash', summary: 'dotnet test' }), 'Waiting for your permission in the terminal: Bash "dotnet test"', 'Freigabe');
        eq(waitingNotice({ kind: 'permission', tool: 'Bash', summary: '' }), 'Waiting for your permission in the terminal: Bash', 'ohne Eingabe');
        eq(waitingNotice({ kind: 'question', tool: 'AskUserQuestion', summary: 'Which?' }), 'Waiting for your answer in the terminal: Which?', 'Frage');
        eq(waitingNotice({ kind: 'other' }), 'Waiting for your input in the terminal', 'Eingabe');
        eq(waitingNotice(null), '', 'nichts');
        """);
}
