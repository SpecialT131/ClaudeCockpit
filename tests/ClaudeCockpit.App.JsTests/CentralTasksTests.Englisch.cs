// CentralTasksTests.Englisch.cs – englische Darstellung des Reiters „Aufgaben“ der Zentrale: Fahrplan, Detail, Formular (Teildatei von CentralTasksTests)
// Zweck: Fahrplan mit Einzahl und Mehrzahl („1 run“, „3 runs“, „Next run“,
//        „Next runs“, „and 2 more“), der ganze Reiter (Kopf, Liste, Detail der Aufgabe, Detail eines Laufs mit abgelehntem Werkzeug,
//        Formular, Menü) im englischen Profil ohne deutsche Zeichen und deutsche Wörter, „Show more“ und „data-act“ des Knopfs (Fokus bleibt
//        nach dem Neuaufbau). Deutsch wortgleich steht in CentralTasksPlanTests und CentralTasksTests.Detail. Zeitzone Europe/Berlin,
//        Uhr Mi 2026-10-21 12:10 (Ortszeit).
// Stand: 2026-12-18
namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralTasksTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private static void PlanEn(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-plan.js").Check("""
            const NOW = Date.parse('2026-10-21T10:10:00Z');   // Mittwoch, 12:10 in Berlin
            const W = 960;
            const H = 3600000;
            const at = ms => new Date(ms).toISOString();
            const task = (id, f = {}) => ({ id, name: 'Task ' + id, prompt: 'Do something', folder: 'C:\\Projects\\Alpha', active: true, needsReview: false,
              claudeChangedAt: null, describe: 'daily', nextRuns: [], runs: [], toastOnDone: false, ...f });
            const run = (runId, state, started, f = {}) => ({ runId, state, scheduled: null, started, ended: null, summary: '', seen: true, ...f });

            """ + body);

    private static void CheckEnglish(string body) =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
            "central-areas.js", "central-tasks.js", "texts/task-rules.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + DetailRig + EnglishRig + body);

    /// <summary>Englische Daten (kein deutscher Text in den Daten, damit jeder Fund aus der Oberfläche kommt) und ein Prüfer für den ganzen Reiter.</summary>
    private const string EnglishRig = """
        const german = /[äöüÄÖÜß„“‚‘]/;
        const germanWords = /(?<![\w-])(Aufgabe|Aufgaben|Lauf|Läufe|Speichern|Abbrechen|Ordner|Werkzeuge|Auftrag|Regel|Fahrplan|Termine|Ergebnis|Fehlermeldung|Meldung|Kennzahlen|Zeige|Mehr|Weniger|Startet|jetzt|heute|morgen|gestern|läuft|nächster|Nächste|Löschen|Entf|Strg|Eingabe)(?![\w-])/;
        const ETASKS = () => [
          task('a0000001', { name: 'Nightly build', describe: 'daily at 2:00 AM', nextRuns: [loc(22, '02:00')],
            runs: [run('20261021-0200', 'toolDenied', { summary: 'Build ok', durationMs: 252000 })] }),
          task('a0000002', { name: 'Morning report', prompt: 'Summarize what happened yesterday.', describe: 'daily at 5:00 PM', nextRuns: [loc(21, '17:00')] }),
          task('a0000003', { name: 'Check links', describe: 'manual only', folder: B, runs: [run('20261021-1205', 'running', { started: loc(21, '12:05'), lastTool: 'Bash' })] }),
          task('a0000004', { name: 'Check dependencies', describe: 'weekdays at 6:00 AM', folder: B, active: false, needsReview: true, claudeChangedAt: loc(21, '11:05') }),
        ];
        const STATIC = ['Aufgaben', 'Neue Aufgabe', 'Aufgaben werden gelesen …', 'Aufgaben und Läufe'];   // feste Texte des Schein-DOM (central.html trägt sie über data-t; geprüft in den Markup-Tests)
        const everything = () => {
          const out = [];
          const visit = n => {
            if (n.textContent !== undefined && n.children.length === 0 && typeof n.textContent === 'string' && !STATIC.includes(n.textContent)) out.push(n.textContent);
            for (const attr of ['title', 'aria-label', 'aria-description', 'placeholder']) { const v = n.getAttribute ? n.getAttribute(attr) : null; if (v && !STATIC.includes(v)) out.push(v); }
            for (const c of n.children) visit(c);
          };
          visit(byId('central-panel-tasks'));
          return out.join(' | ');
        };
        const clean = where => {
          const all = everything();
          eq([where, german.test(all), germanWords.test(all)], [where, false, false], where + ': ' + JSON.stringify(all.split(' | ').filter(s => german.test(s) || germanWords.test(s))));
        };

        """;

    [Fact]   // Fahrplan 0, 1 und viele (Läufe, Termine, „und n weitere“)
    public void Fahrplan_englisch_eins_und_viele() => PlanEn("""
        eq(Object.values(PLAN_TEXTS), ['Timetable', 'Lines: runs · Rings: next run per task', 'now',
          'No runs in the last 24 hours and none scheduled in the next 24 hours.'], 'feste Texte');
        eq(planView([], NOW, W).label, 'Timetable. No runs in the last 24 hours and none scheduled in the next 24 hours.', 'leer');
        const one = planView([task('a0000001', { runs: [run('r1', 'done', at(NOW - 2 * H))] })], NOW, W);
        eq(one.label, 'Timetable. Last 24 hours: 1 run. No scheduled times in the next 24 hours.', '1 run');
        const three = planView([task('a0000001', { runs: [run('r1', 'done', at(NOW - 5 * H)), run('r2', 'error', at(NOW - 4 * H)),
          run('r3', 'running', at(NOW - 600000))] })], NOW, W);
        eq(three.label, 'Timetable. Last 24 hours: 3 runs, including 1 error, 1 running. No scheduled times in the next 24 hours.', '3 runs');
        eq(three.running[0].title, 'Task a0000001 – running since 12:00 PM', 'laufender Lauf');
        const next = planView([task('a0000001', { nextRuns: [at(NOW + 5 * H)] })], NOW, W);
        eq(next.label, 'Timetable. Last 24 hours: no runs. Next run: today 5:10 PM Task a0000001.', 'Next run');
        eq(next.future[0].title, 'Task a0000001 – next run today 5:10 PM', 'Titel des Rings');
        const many = planView(Array.from({ length: 5 }, (_, i) => task(`c000000${i}`, { name: `T${i}`, nextRuns: [at(NOW + (i + 1) * H)] })), NOW, W);
        eq(many.label, 'Timetable. Last 24 hours: no runs. Next runs: today 1:10 PM T0, today 2:10 PM T1, today 3:10 PM T2 and 2 more.', 'Next runs, and 2 more');
        const two = planView([task('b0000001', { name: 'A', nextRuns: [at(NOW + H)] }), task('b0000002', { name: 'B', nextRuns: [at(NOW + 2 * H)] })], NOW, W);
        eq(two.label, 'Timetable. Last 24 hours: no runs. Next runs: today 1:10 PM A, today 2:10 PM B.', 'zwei Termine ohne „more“');
        const all = [one.label, three.label, next.label, many.label, two.label, three.running[0].title].join(' ');
        eq(/[äöüÄÖÜß„“]/.test(all), false, 'kein deutsches Zeichen');
        """);

    [Fact]   // Deutsch bleibt zeichengleich (Einzahl, Mehrzahl, Läuft/Laufen)
    public void Fahrplan_deutsch_Einzahl_und_Mehrzahl_wie_bisher() => JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-plan.js").Check("""
        const NOW = Date.parse('2026-10-21T10:10:00Z');
        const H = 3600000;
        const at = ms => new Date(ms).toISOString();
        const task = (id, f = {}) => ({ id, name: 'A' + id, prompt: 'x', folder: 'C:\\P', active: true, needsReview: false, claudeChangedAt: null, describe: 'd',
          nextRuns: [], runs: [], toastOnDone: false, ...f });
        const run = (runId, state, started) => ({ runId, state, scheduled: null, started, ended: null, summary: '', seen: true });
        const one = planView([task('a0000001', { runs: [run('r1', 'done', at(NOW - 2 * H))] })], NOW, 960);
        eq(one.label, 'Fahrplan. Letzte 24 Stunden: 1 Lauf. Keine Termine in den nächsten 24 Stunden.', '1 Lauf');
        const three = planView([task('a0000001', { runs: [run('r1', 'done', at(NOW - 5 * H)), run('r2', 'error', at(NOW - 4 * H)), run('r3', 'running', at(NOW - 600000))] })], NOW, 960);
        eq(three.label, 'Fahrplan. Letzte 24 Stunden: 3 Läufe, davon 1 Fehler, 1 läuft. Keine Termine in den nächsten 24 Stunden.', '3 Läufe');
        const two = planView([task('a0000001', { runs: [run('r1', 'running', at(NOW - 600000)), run('r2', 'running', at(NOW - 500000))] })], NOW, 960);
        eq(two.label.includes('2 laufen'), true, '2 laufen');
        """);

    [Fact]   // der ganze Reiter im englischen Profil – Kopf, Liste, Detail der Aufgabe, Lauf, Formular, Menü
    public void Reiter_Aufgaben_englisch_ohne_deutsche_Zeichen() => CheckEnglish("""
        showTasks();
        tstate(ETASKS());
        clean('Liste');
        eq(byId('central-tasks-new').getAttribute('title'), 'New task – you choose the folder in the form', 'Kopf');
        const names = walk(byId('central-tasks-filter'), n => n.tagName === 'BUTTON').map(b => b.getAttribute('aria-label'));
        eq(names.some(n => /, \d+ tasks?$/.test(n)), true, 'Filter mit „tasks“: ' + names.join(' | '));
        trow('t:a0000002').fire('click', { detail: 1 });
        eq([dlabel('run-now'), dbtn('more').getAttribute('aria-label'), text(tdetail, 'wb-h2')], ['Run now', 'More actions', 'Prompt'], 'Knöpfe und Abschnitt');
        clean('Detail der Aufgabe');
        trow('t:a0000004').fire('click', { detail: 1 });
        clean('Aufgabe mit Vermerk');
        tstate(ETASKS());
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        clean('Lauf lädt');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', {
          denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }],
          resultText: 'Done.', errorText: 'It broke', claudeError: 'No tool', mcpServers: [{ name: 'gh', status: 'connected' }] }));
        eq([dbtn('to-task').getAttribute('aria-label'), dh3(), dbtn('allow') !== null], ['To the task: Nightly build',
          ['Denied tools (1)', 'Error message', 'Message from Claude', 'Result', 'MCP servers'], true], 'Abschnitte des Laufs');
        eq(walk(tdetail, n => n.getAttribute('role') === 'group')[0].getAttribute('aria-label'), 'Figures', 'Kennzahlen');
        clean('Lauf');
        trow('r:a0000003:20261021-1205').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000003', '20261021-1205', 'running', { started: loc(21, '12:05'), ended: null, durationMs: null, lastTool: 'Bash',
          canContinue: false, resultText: '' }));
        clean('laufender Lauf');
        eq(text(tdetail, 'wb-tarea__rstate'), 'No result yet – the run is still going.', 'Satz ohne Ergebnis');
        trow('t:a0000002').fire('click', { detail: 1 });
        dbtn('more').fire('click', { detail: 1 });
        eq(mlabels().map(m => m[0]), ['Delete…'], 'Menü');
        clean('Menü');
        onlyAllowed();
        """);

    [Fact]   // das Formular in der Zentrale: Tasten, Hinweis, Vorschläge, Erlauben mit „from:“
    public void Formular_in_der_Zentrale_englisch() => CheckEnglish("""
        showTasks();
        tstate(ETASKS());
        rowEl(PK).fire('click', { detail: 1 });
        byId('central-tasks-new').fire('click', { detail: 1 });
        const region = fregion();
        eq([text(region, 'wb-tform-fhead__keys'), text(byId('tk-f-folder-chips'), 'wb-tform-fchips__label')],
          ['Ctrl+Enter saves · Esc cancels', 'Suggestions:'], 'Tasten und Vorsatz der Ordner-Chips');
        eq(german.test(region.textContent), false, 'Formular ohne deutsches Zeichen');
        eq(germanWords.test(region.textContent), false, 'Formular ohne deutsches Wort: ' + region.textContent.slice(0, 200));
        press(byId('tk-f-name'), 'Escape');
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied',
          { denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] }));
        dbtn('allow').fire('click', { detail: 1 });
        const allow = fregion();
        eq([text(allow, 'wb-tform-fhead__keys'), byId('tk-a-rule-0-from').textContent, byId('tk-a-add').textContent],
          ['Ctrl+Enter adopts · Esc cancels', 'from: WebFetch', 'Add rule'], 'Erlauben: Tasten, Herkunft, „Add rule“');
        eq(german.test(allow.textContent), false, 'Erlauben ohne deutsches Zeichen');
        eq(allow.textContent.includes("Claude was not allowed to use these tools in this run."), true, 'Einleitung');
        """);

    [Fact]   // „Show more“ trägt data-act; nach dem Neuaufbau des Details bleibt der Fokus auf dem Knopf, nicht an der Beschriftung
    public void Mehr_zeigen_ueber_data_act_erhalten() => CheckEnglish("""
        showTasks();
        const long = 'Line\n'.repeat(20).trim();
        const T = () => ETASKS().map(t => (t.id === 'a0000002' ? { ...t, prompt: long } : t));
        tstate(T());
        trow('t:a0000002').fire('click', { detail: 1 });
        const more = one(tdetail, 'wb-tarea__more');
        eq([more.textContent, more.dataset.act], ['Show more', 'prompt-more'], 'englischer Text, Kennung unabhängig davon');
        more.focus();
        more.fire('click', { detail: 1 });
        eq(one(tdetail, 'wb-tarea__more').textContent, 'Show less', 'an Ort und Stelle');
        tstate(T().map(t => (t.id === 'a0000002' ? { ...t, name: 'Morning report 2' } : t)));
        const again = one(tdetail, 'wb-tarea__more');
        eq([document.activeElement === again, again.dataset.act], [true, 'prompt-more'], 'Fokus nach dem Neuaufbau über data-act');
        """);

    [Fact]   // Deutsch: derselbe Knopf, derselbe Text (Rauchtests lesen ihn), plus Kennung
    public void Mehr_zeigen_deutsch_wie_bisher() => Check("""
        showTasks();
        const long = 'Zeile\n'.repeat(20).trim();
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, prompt: long } : t)));
        trow('t:a0000002').fire('click', { detail: 1 });
        const more = one(tdetail, 'wb-tarea__more');
        eq([more.textContent, more.dataset.act], ['Mehr zeigen', 'prompt-more'], 'Deutsch');
        """);
}
