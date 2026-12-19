// TasksFormatTests.Englisch.cs – englische Wörter der gemeinsamen Aufgaben-Regeln (tasks-format.js, Modul texts/tasks)
// Zweck: Zustände, whenParts und formatWhen im 12-Stunden-Profil, Kosten mit Dollarzeichen
//        vorn, Einzahl und Mehrzahl bei „weitere Läufe“, Ausführer, Löschfrage und die Titel der Aktionen ohne deutsche Zeichen.
//        Deutsch wortgleich steht in TasksFormatTests. Zeitzone Europe/Berlin, „jetzt“ ist Di 2026-11-17 10:00 (Ortszeit).
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed class TasksFormatEnglishTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string Prelude = "const now = Date.parse('2026-11-17T10:00:00+01:00');\nconst german = /[äöüÄÖÜß„“]/;\n";

    private static JsModule En() =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "tasks-format.js", "texts/tasks.js");

    [Fact]
    public void Zustaende_englisch() => En().Check(Prelude + """
        const all = ['waiting', 'running', 'done', 'toolDenied', 'quotaExhausted', 'error', 'budgetLimit', 'timeLimit', 'stopped', 'aborted'];
        eq(all.map(stateLabel), ['waiting', 'running', 'done', 'tool denied', 'usage limit reached', 'error', 'budget limit', 'time limit',
          'stopped', 'aborted'], 'Texte');
        eq([stateLabel('x1'), stateLabel(null)], ['unknown (x1)', 'unknown'], 'unbekannt');
        eq(all.map(stateTone), ['waiting', 'running', 'done', 'warn', 'warn', 'error', 'warn', 'warn', 'stopped', 'error'], 'Farben bleiben');
        eq([approvalLabel('inherit'), approvalLabel('default'), approvalLabel('acceptEdits'), approvalLabel('auto')],
          ['Like your sessions', 'Allowed tools only', 'Edits allowed', 'Auto'], 'Freigabewörter');
        eq(permissionLabel('acceptEdits'), 'Edits allowed (acceptEdits)', 'Modus des Laufs');
        eq(mcpStatusView('needs-auth').text, 'sign-in needed', 'MCP');
        eq(mcpSummary([{ status: 'connected' }, { status: 'connected' }, { status: 'needs-auth' }]), '3 MCP servers · 2 connected · 1 sign-in needed', 'Zusammenfassung');
        eq(mcpSummary([{ status: 'connected' }]), '1 MCP server · 1 connected', 'eine Zeile');
        """);

    [Fact]
    public void whenParts_Arten() => En().Check(Prelude + """
        const rel = { relative: true };
        const kinds = iso => whenParts(iso, now, rel);
        eq(kinds('2026-11-17T22:00:00+01:00'), { kind: 'today', clock: '10:00 PM', date: 'Tue 11/17' }, 'heute');
        eq(kinds('2026-11-16T02:00:00+01:00').kind, 'yesterday', 'gestern');
        eq(kinds('2026-11-18T07:30:00+01:00').kind, 'tomorrow', 'morgen');
        eq(kinds('2026-11-20T08:00:00+01:00'), { kind: 'date', clock: '8:00 AM', date: 'Fri 11/20' }, 'Datum');
        eq(kinds('2025-11-17T09:00:00+01:00'), { kind: 'year', clock: '9:00 AM', date: 'Mon 11/17/2025' }, 'anderes Jahr');
        eq(whenParts('2026-11-16T02:00:00+01:00', now).kind, 'date', 'gestern nur mit relative');
        eq(whenParts('2026-11-17T22:00:00+01:00', undefined).kind, 'year', 'ohne nowMs mit Jahr');
        eq([whenParts('', now), whenParts('kein Datum', now), whenParts(null, now)], [null, null, null], 'ungültig');
        eq(whenParts('2026-12-31T23:00:00+01:00', Date.parse('2027-01-01T10:00:00+01:00'), rel).kind, 'yesterday', 'Jahreswechsel');
        """);

    [Fact]
    public void formatWhen_englisch_gestern_morgen() => En().Check(Prelude + """
        const rel = { relative: true };
        eq(formatWhen('2026-11-16T02:00:00+01:00', now, rel), 'yesterday 2:00 AM', 'gestern');
        eq(formatWhen('2026-11-18T07:30:00+01:00', now, rel), 'tomorrow 7:30 AM', 'morgen');
        eq(formatWhen('2026-11-17T22:00:00+01:00', now, rel), '10:00 PM', 'heute: nur die Uhrzeit');
        eq(formatWhen('2026-11-18T08:00:00+01:00', now), 'Wed 11/18 8:00 AM', 'sonst Datum');
        eq(formatWhen('2025-11-17T09:00:00+01:00', now), 'Mon 11/17/2025 9:00 AM', 'anderes Jahr');
        eq(formatWhen('2026-11-18T08:00:00+01:00'), 'Wed 11/18/2026 8:00 AM', 'ohne nowMs');
        eq(formatWhen('kaputt', now), '', 'ungültig');
        eq(german.test(formatWhen('2026-11-16T02:00:00+01:00', now, rel)), false, 'kein deutsches Zeichen');
        """);

    [Fact]
    public void Kosten_englisch_Dollar_vorn() => En().Check(Prelude + """
        eq([formatCost(0.21), formatCost(0.001), formatCost(1234.5), formatCost(0), formatCost(null), formatCost(-1)],
          ['≈ $0.21', '< $0.01', '≈ $1,234.50', '≈ $0.00', '', ''], 'Kosten');
        eq([formatBudget(1.5), formatBudget(0), formatBudget('x')], ['$1.50', '$0.00', ''], 'Höchstkosten');
        eq(formatDuration(252000), '4:12', 'Dauer bleibt');
        """);

    [Fact]
    public void Mehr_Laeufe_englisch_eins_und_viele() => En().Check(Prelude + """
        eq([moreLabel({ count: 1 }), moreLabel({ count: 3 }), moreLabel({ count: 0 }), moreLabel(null)],
          ['Show 1 more run', 'Show 3 more runs', 'Show fewer runs', 'Show fewer runs'], 'Zeile weitere Läufe');
        """);

    [Fact]
    public void Ausfuehrer_englisch() => En().Check(Prelude + """
        eq(runnerLine({ runner: 'self', nextRun: '2026-11-17T22:00:00+01:00' }, now), 'Runner: this Cockpit · next run 10:00 PM', 'dieses Cockpit');
        eq(runnerLine({ runner: 'other' }, now), 'Runner: another Cockpit', 'anderes Cockpit');
        eq(runnerLine({ runner: 'none' }, now), 'No Cockpit is running tasks', 'keiner');
        eq(runnerLine({ runner: 'off' }, now), 'Automated tasks are turned off in this Cockpit', 'aus');
        eq([runnerLine({}, now), runnerLine({ runner: 'x\u0007y' }, now)], ['Runner: unknown', 'Runner: unknown (x y)'], 'unbekannt');
        eq([runnerNote('self'), german.test(runnerNote('none')), german.test(runnerNote('off'))], [null, false, false], 'Hinweise ohne Deutsch');
        const line = runLine({ state: 'running', started: '2026-11-17T09:57:46+01:00', lastTool: 'Bash' }, now);
        eq([line.label, line.text], ['running', 'running for 2:14 · Bash'], 'läuft seit');
        const waiting = runLine({ state: 'waiting', manual: true, scheduled: '2026-11-17T22:00:00+01:00' }, now);
        eq(waiting.text, 'waiting · manual', 'von Hand');
        const task = taskLine({ name: 'A', active: false }, now);
        eq(task.next, 'paused', 'pausiert');
        eq(taskLine({ name: 'A', nextRuns: ['2026-11-17T22:00:00+01:00', '2026-11-18T08:00:00+01:00'] }, now).title,
          'Next scheduled times: 10:00 PM, Wed 11/18 8:00 AM', 'nächste Termine');
        const head = detailHead({ state: 'done', durationMs: 252000, costUsd: 0.21, model: 'm', scheduled: '2026-11-17T08:00:00+01:00',
          started: '2026-11-17T08:00:05+01:00', ended: '2026-11-17T08:04:17+01:00', permissionMode: 'default' }, now);
        eq(head.meta, [['Scheduled', '8:00 AM'], ['Start', '8:00 AM'], ['End', '8:04 AM'], ['Permission', 'Allowed tools only (default)']], 'Angaben');
        eq(head.facts.map(f => f.title), ['Duration', 'Cost: estimate by Claude', 'Model'], 'Zahlen');
        """);

    [Fact]
    public void Loeschfrage_englisch() => En().Check(Prelude + """
        eq(deleteQuestion({ name: 'Nightly', runs: [] }), { title: 'Delete task "Nightly"?', text: 'The task and its saved runs will be deleted.' }, 'ohne laufenden Lauf');
        eq(deleteQuestion({ name: 'Nightly', runs: [{ state: 'running' }] }).text,
          'The task and its saved runs will be deleted. The current run will be stopped first.', 'mit laufendem Lauf');
        eq([REVIEW_NOTE, reviewNote({ needsReview: true }), claudeNote({ claudeChangedAt: '2026-11-17T09:05:00+01:00' }, now)],
          ['Changed by Claude – needs review', 'Changed by Claude – needs review', 'by Claude · 9:05 AM'], 'Vermerke');
        eq(taskFlag({ needsReview: true, claudeChangedAt: '2026-11-17T09:05:00+01:00' }, now).text, 'needs review · 9:05 AM', 'Abzeichen');
        """);

    [Fact]
    public void Aktionen_englisch_ohne_deutsche_Zeichen() => En().Check(Prelude + """
        const values = [...Object.values(TASK_ACTION_TEXTS), ...Object.values(HINT_TEXTS)];
        eq(values.filter(v => german.test(v)), [], 'kein deutsches Zeichen');
        eq([TASK_ACTION_TEXTS.runNow, TASK_ACTION_TEXTS.remove], ['Queue a run now (Ctrl+Enter)', 'Delete the task with its runs (Del), with confirmation'], 'Tasten');
        eq(Object.keys(HINT_TEXTS), ['one', 'many', 'rest', 'title', 'copy', 'copied', 'show'], 'gleiche Schlüssel');
        eq(HINT_TEXTS.copy, 'Copy hint', 'Hinweis kopieren');
        const a = taskActions({ id: 'a', runs: [] }, { selectionKind: 'task', runner: 'none', hasForm: true });
        eq(german.test(a.stop.title + a.runNow.title + a.edit.title + a.pause.title), false, 'Titel der Aktionen');
        """);
}
