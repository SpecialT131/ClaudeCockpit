// CentralTasksFormatTests.Englisch.cs – englische Darstellung des Reiters „Aufgaben“ der Zentrale (central-tasks-format.js)
// Zweck: „heute“ im 12-Stunden-Profil über die Art (whenParts),
//        Zustandswörter der Läufe (auch im Reiter Sitzungen über den echten runLook), Ordner-Sätze für 1, 2, 3 und n Ordner, Beschriftung
//        des Reiters, Lauf-Detail ohne deutsche Zeichen. Deutsch wortgleich steht in CentralTasksFormatTests. Zeitzone Europe/Berlin,
//        Uhr Mi 2026-10-21 12:10 (Ortszeit).
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralTasksFormatEnglishTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string Data = """
        const NOW = Date.parse('2026-10-21T10:10:00Z');   // Mittwoch, 12:10 in Berlin
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const task = (id, f = {}) => ({ id, name: 'Task ' + id, prompt: 'Do something', folder: 'C:\\Projects\\Alpha', active: true,
          needsReview: false, claudeChangedAt: null, describe: 'daily at 2:00 AM', nextRuns: [], runs: [], toastOnDone: false, ...f });
        const run = (runId, state, f = {}) => ({ runId, state, scheduled: null, started: loc(21, '02:00'), ended: null, summary: '',
          costUsd: null, durationMs: null, catchUp: false, manual: false, seen: true, lastTool: null, detail: null, ...f });
        const german = /[äöüÄÖÜß„“‚‘]/;

        """;

    private static void CheckEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-format.js").Check(Data + body);

    private static void CheckDe(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-format.js").Check(Data + body);

    [Fact]   // „heute“ an der Art, nicht an der Form des Textes
    public void dayTime_heute_im_12_Stunden_Profil() => CheckEn("""
        eq(dayTime(loc(21, '17:00'), NOW), 'today 5:00 PM', 'heute');
        eq(dayTime(loc(22, '07:30'), NOW), 'tomorrow 7:30 AM', 'morgen');
        eq(dayTime(loc(20, '02:00'), NOW), 'yesterday 2:00 AM', 'gestern');
        eq(dayTime('kaputt', NOW), '', 'ungültig');
        """);

    [Fact]   // Deutsch bleibt zeichengleich
    public void dayTime_deutsch_wie_bisher() => CheckDe("""
        eq([dayTime(loc(21, '17:00'), NOW), dayTime(loc(22, '07:30'), NOW), dayTime(loc(20, '02:00'), NOW)],
           ['heute 17:00', 'morgen 07:30', 'gestern 02:00'], 'Deutsch');
        """);

    [Fact]   // Glossar: eingereiht = queued
    public void Laufwoerter_englisch() => CheckEn("""
        eq(Object.values(TASK_RUN_LOOK).map(l => l.word), ['queued', 'running', 'done', 'tool denied', 'usage limit reached', 'error',
          'budget limit', 'time limit', 'stopped', 'aborted'], 'Wörter');
        eq(runLook('weird').word, 'unknown (weird)', 'unbekannt');
        """);

    [Fact]   // Reiter „Sitzungen“ der Zentrale: das Zustandswort kommt aus dem echten runLook
    public void Reiter_Sitzungen_zeigt_done_statt_fertig()
    {
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-runs.js").Check("""
            const run = { sessionId: 'aaaaaaaa', taskId: 't1', runId: 'r1', name: 'Report', folder: 'C:\\P', started: '2026-11-19T02:00:00+01:00',
              ended: '2026-11-19T02:05:00+01:00', state: 'done', costUsd: 0.12, seen: true };
            const m = mergeTaskRuns({ sessions: [], runs: [run], tasks: null });
            eq(m.runs[0].look.word, 'done', 'Wort');
            """);
    }

    [Fact]   // Einzahl und Mehrzahl der Ordner
    public void Ordner_Satz_englisch_eins_bis_viele() => CheckEn("""
        eq(subfolderText(1, { folders: 1 }), '1 task is in a subfolder of this folder.', '1 Ordner, 1');
        eq(subfolderText(3, { folders: 1 }), '3 tasks are in subfolders of this folder.', '1 Ordner, 3');
        eq(subfolderText(2, { folders: 2 }), '2 tasks are in subfolders of these two folders.', '2 Ordner');
        eq(subfolderText(2, { folders: 3 }), '2 tasks are in subfolders of these three folders.', '3 Ordner');
        eq(subfolderText(1, { folders: 5 }), '1 task is in a subfolder of these 5 folders.', '5 Ordner');
        eq(TASKS_TEXTS.side(1), 'Side by side, 1 folder', 'Nebeneinander 1');
        eq(TASKS_TEXTS.side(2), 'Side by side, 2 folders', 'Nebeneinander 2');
        """);

    [Fact]   // Glossar: „Tasks, 3, there is something new“
    public void Reiter_Beschriftung_englisch() => CheckEn("""
        const state = { tasks: [task('a', { needsReview: true }), task('b'), task('c')] };
        const badge = tabBadge(state, { kind: 'all', folders: [], count: 0 });
        eq(badge.label, 'Tasks, 3, there is something new', 'Beschriftung');
        eq(tabBadge({ tasks: [] }, { kind: 'all', folders: [] }).label, 'Tasks', 'ohne Aufgaben');
        """);

    [Fact]   // Detail eines Laufs und einer Aufgabe ohne deutsche Zeichen
    public void Lauf_Detail_englisch_ohne_deutsche_Zeichen() => CheckEn("""
        const t = task('a', { approval: 'auto', maxMinutes: 5, maxBudgetUsd: 1.5, claudeChangedAt: loc(20, '09:00'), nextRuns: [loc(21, '17:00')] });
        const words = v => JSON.stringify(v);
        for (const state of ['waiting', 'running', 'done', 'toolDenied', 'quotaExhausted', 'error', 'budgetLimit', 'timeLimit', 'stopped', 'aborted']) {
          const d = run('r-' + state, state, { ended: loc(21, '02:05'), durationMs: 305000, costUsd: 0.21, denials: [{ tool: 'Bash', rules: [] }] });
          const view = state === 'waiting' ? waitingDetailView(t, d, NOW) : runDetailView({ task: t, run: d, detail: d, nowMs: NOW });
          eq(german.test(words(view)), false, 'Lauf ' + state + ': ' + words(view));
        }
        const tv = words(taskDetailView(t, { nowMs: NOW }));
        eq(german.test(tv), false, 'Aufgabe: ' + tv);
        eq(tv.includes('Active, next run today 5:00 PM'), true, 'Chip');
        const d = run('r-x', 'toolDenied', { denials: [{ tool: 'Bash', rules: ['Bash(ls)'] }] });
        eq(runDetailView({ task: t, run: d, detail: d, nowMs: NOW }).callout.text.startsWith('Claude was not allowed to use a tool in this run.'), true, 'Kasten');
        eq(waitingDetailView(t, run('w', 'waiting', { scheduled: loc(21, '17:00') }), NOW).title, 'Queued · today 5:00 PM', 'eingereiht');
        eq(tasksDigest({ tasks: [t] }, { kind: 'all', folders: [] }, NOW).rows.map(r => r.text), ['Next run today 5:00 PM: Task a'], 'Kurzform');
        eq(runnerView({ runner: 'self' }, [t], NOW).text, 'The Hub is running the tasks. Next run today 5:00 PM.', 'Ausführerzeile');
        """);
}
