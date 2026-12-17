// CentralTasksTests.Detail.cs – Tests des Bereichs „Aufgaben“ der Zentrale, Teil Detail, Formular, Rückfragen und Kontextmenü
// Zweck: prüft im Schein-DOM über central-page.js (wie der Host den Bereich bedient): Detail einer Aufgabe (Kopf, Chips,
//        Kasten, Hauptaktion je Zustand mit „Aktivieren“/„Geprüft, aktivieren“, Auftrag offen bei „bitte prüfen“, „Mehr
//        zeigen“, Fakten, Handlungen und ihre Nachrichten samt changedAt), Detail eines Laufs (Zurück, Kästen, Kennzahlen,
//        Abschnitte, Ergebnis nur über markdown-dom.js, Datei-Link als Hinweis, Web-Link über open-link, task-seen nur gezeigt
//        und bei aktiver Zentrale), „Im Gespräch fortsetzen“ mit „Startet …“, das Formular im Bereich, „Erlauben und erneut starten“, die Rückfrage vor dem Löschen
//        (Fokus auf „Abbrechen“), das Kontextmenü (Einträge, „Auftrag prüfen“, Halten der Folge), den Wechsel des Umfangs unter
//        der Maus und den Quelltext. Zeitzone Europe/Berlin; die Uhr steht am Mittwoch, 21.10.2026, 12:10.
//        „Pausieren“/„Aktivieren“ aus dem Menü nur mit changedAt, wenn die Aufgabe vorher
//        gewählt und gezeigt war; Ablauf der Frist einer Wahl im Menü mit Hinweis; open-link
//        nur aus der Seite und nur für http(s), Datei- und Mail-Links ohne Nachricht; Name des Zurück-Knopfs;
//        Auftrag in einer benannten Gruppe als Fokusziel; keine eigenen Schlüssel der Zeilen;
//        „Vorschläge:“ und der gewählte Ordner-Chip, Fehler vor dem Hinweis, Einleitung von „Erlauben …“,
//        „Auftrag prüfen“ im Kasten eines Laufs, „Im Explorer zeigen“ und „Weitere Aktionen“ zusammen.
//        Auftrag mit Vermerk „von Claude“ nie gekürzt; ein Wechsel der
//        Wahl verwirft eine wartende Wahl im Menü (kein später Hinweis, kein später Start); Datei- und Mail-Links nicht trivial geprüft.
//        „Erlauben …“ in der Fläche der Zentrale mit „Vorschläge“, „Breiter erlauben“ und Hinweisen.
// Stand: 2026-12-17
using System.Text.RegularExpressions;

namespace ClaudeCockpit.App.JsTests;

public sealed partial class CentralTasksTests
{
    private static readonly string MarkdownItPath =
        Path.Combine(AppContext.BaseDirectory, "vendor", "markdown-it", "markdown-it.umd.min.js");

    /// <summary>Wie Check, dazu markdown-it 15.0.3 in der Engine (global markdownit) für das Ergebnis eines Laufs.</summary>
    private static void CheckWithMarkdown(string body)
    {
        var js = JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js",
            "central-areas.js", "central-tasks.js");
        js.Engine.Evaluate(File.ReadAllText(MarkdownItPath));
        js.Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + DetailRig + body);
    }

    private static void CheckDetail(string body) => Check(DetailRig + body);

    /// <summary>Wie CheckDetail, dazu texts/task-rules.js.</summary>
    private static void CheckDetailWithRules(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-areas.js",
            "central-tasks.js", "texts/task-rules.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + Rig + DetailRig + body);

    /// <summary>Detail eines Laufs wie vom Host und Helfer für Detail und Menü.</summary>
    private const string DetailRig = """
        const SID = '11111111-2222-3333-4444-555555555555';
        const det = (taskId, runId, st, f = {}) => ({ taskId, runId, state: st, scheduled: loc(21, '02:00'), started: loc(21, '02:00'),
          ended: loc(21, '02:04'), durationMs: 252000, costUsd: 0.21, model: 'claude-x', permissionMode: 'default', catchUp: false, manual: false,
          lastTool: null, detail: null, resultText: 'Fertig.', errorText: null, claudeError: null, denials: [], mcpServers: [], canContinue: true,
          sessionId: SID, ...f });
        const dbuttons = () => walk(tdetail, n => n.tagName === 'BUTTON' && !!n.dataset.act && n.closest('.wb-actions') !== null);
        const dacts = () => dbuttons().map(b => b.dataset.act);
        const dbtn = a => walk(tdetail, n => n.tagName === 'BUTTON' && n.dataset.act === a)[0] ?? null;
        const dlabel = a => { const b = dbtn(a); return b ? text(b, 'wb-btn__label') : null; };
        const dchips = () => walk(tdetail, n => n.className.split(' ').includes('wb-chip')).map(c => text(c, 'wb-chip__text'));
        const dregion = () => walk(tdetail, n => n.getAttribute('role') === 'region')[0] ?? null;
        const dfacts = () => { const dl = one(tdetail, 'wb-facts'); return dl ? dl.children.filter(c => c.tagName === 'DT').map(c => c.textContent) : null; };
        const dh3 = () => walk(tdetail, n => n.tagName === 'H3').map(n => n.textContent);
        const menuEl = () => byId('central-tasks-menu');
        const mitems = () => walk(menuEl(), n => (n.getAttribute('role') ?? '').startsWith('menuitem'));
        const mlabels = () => mitems().map(n => [text(n, 'context-menu__label'), n.getAttribute('aria-disabled') === 'true']);
        const mchoose = l => mitems().find(n => text(n, 'context-menu__label') === l).fire('click', { detail: 1 });
        const fregion = () => walk(byId('central-tasks-form'), n => n.getAttribute('role') === 'region' && !n.hidden)[0] ?? null;
        const toastTexts = () => walk(toasts, n => n.className === 'banner__text').map(n => n.textContent);
        const setVal = (id, value) => { const n = byId(id); n.value = value; n.fire('input'); };
        const reviewShown = () => { const start = byId('tk-r-panel'); if (!start) return false; for (let n = start; n && n !== document.body; n = n.parentNode) if (n.hidden) return false; return byId('central-tasks-form').hidden === false; };

        """;

    [Fact]   // Detail einer Aufgabe – Kopf, Chips, Kasten, Hauptaktion je Zustand, Auftrag, Fakten, Handlungen
    public void Detail_der_Aufgabe_nach_4_6() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, approval: 'default', allowedTools: ['WebSearch'], maxMinutes: 30 } : t)));
        trow('t:a0000002').fire('click', { detail: 1 });
        eq([dregion().getAttribute('aria-label'), text(tdetail, 'wb-d__title'), dchips(), dacts(), dbtn('run-now').className, dlabel('run-now'),
            dbtn('more').getAttribute('aria-label'), dbtn('more').getAttribute('aria-haspopup')],
          ['Aufgabe: Morgendlicher Bericht', 'Morgendlicher Bericht', ['Aktiv, nächster Lauf heute 17:00', 'täglich um 02:00', 'Alpha'],
            ['run-now', 'edit', 'pause', 'reveal', 'more'], 'wb-btn wb-btn--primary', 'Jetzt starten', 'Weitere Aktionen', 'menu'],
          'Kopf, Chips (Projekt unter „Alle Projekte“), Hauptaktion „Jetzt starten“');
        const prompt = one(tdetail, 'wb-tarea__prompt');
        const pbox = one(tdetail, 'wb-tarea__promptbox');
        eq([text(tdetail, 'wb-h2'), prompt.textContent, prompt.getAttribute('tabindex'), prompt.getAttribute('aria-labelledby'), prompt.className, dfacts()],
          ['Auftrag', 'Fasse zusammen, was gestern lief.', null, null, 'wb-tarea__prompt',
            ['Takt', 'Nächste Termine', 'Ordner', 'Freigabe', 'Erlaubte Werkzeuge', 'Modell', 'Effort', 'Höchstkosten', 'Höchstdauer', 'Hinweis bei „fertig“']],
          'Auftrag als Text, Fakten nach 4.6');
        eq([pbox.getAttribute('role'), pbox.getAttribute('tabindex'), pbox.getAttribute('aria-labelledby'), byId(pbox.getAttribute('aria-labelledby')).textContent,
            prompt.parentNode === pbox], ['group', '-1', 'central-tasks-prompt-title', 'Auftrag', true], 'der Auftrag in einer Gruppe mit Namen (Code K-5, UX K12)');
        const grp = dbtn('more').parentNode;
        eq([grp.className, grp.children.map(b => b.dataset.act), grp.parentNode.className], ['wb-tarea__actgroup', ['reveal', 'more'], 'wb-actions'],
          '„Im Explorer zeigen“ und „Weitere Aktionen“ brechen nur zusammen um (UX K6)');
        dbtn('run-now').fire('click', { detail: 1 });
        eq([last('task-run-now'), toastTexts().includes('Lauf von „Morgendlicher Bericht“ angefordert.')], [{ type: 'task-run-now', taskId: 'a0000002' }, true],
          '„Jetzt starten“ mit Hinweis');
        dbtn('pause').fire('click', { detail: 1 });
        eq(last('task-set-active'), { type: 'task-set-active', taskId: 'a0000002', active: false }, '„Pausieren“ (ohne Vermerk kein changedAt)');
        dbtn('reveal').fire('click', { detail: 1 });
        eq(last('task-open-folder'), { type: 'task-open-folder', taskId: 'a0000002' }, '„Im Explorer zeigen“');
        trow('t:a0000004').fire('click', { detail: 1 });
        eq([dacts(), dlabel('review'), dbtn('review').className, dbtn('run-now').getAttribute('aria-disabled'), dbtn('run-now').getAttribute('title'),
            text(tdetail, 'wb-callout__title'), one(tdetail, 'wb-tarea__prompt').className, dchips()[0]],
          [['review', 'edit', 'run-now', 'reveal', 'more'], 'Auftrag prüfen …', 'wb-btn wb-btn--primary', 'true',
            'Erst „Auftrag prüfen …“ – Claude hat den Auftrag geändert.', 'Von Claude geändert – bitte prüfen', 'wb-tarea__prompt wb-tarea__prompt--review',
            'Bitte prüfen'], 'bitte prüfen: „Auftrag prüfen …“, „Jetzt starten“ gesperrt, Auftrag offen mit Strich');
        const runs = count('task-run-now');
        dbtn('run-now').fire('click', { detail: 1 });
        eq(count('task-run-now'), runs, 'gesperrt: nichts');
        // Task 11B: „Auftrag prüfen …“ öffnet den Prüf-Dialog im Formularbereich der Zentrale und sendet nichts.
        const sets = count('task-set-active');
        dbtn('review').fire('click', { detail: 1 });
        eq([count('task-set-active'), reviewShown()], [sets, true], 'pausiert + Vermerk: „Auftrag prüfen …“ öffnet den Dialog, kein task-set-active');
        trow('t:a0000003').fire('click', { detail: 1 });
        eq([dacts(), walk(one(tdetail, 'wb-actions'), n => n.className.includes('wb-btn--primary')).length, dbtn('run-now').getAttribute('title')],
          [['stop', 'run-now', 'edit', 'pause', 'reveal', 'more'], 0, 'Reiht einen weiteren Lauf ein – er startet nach dem laufenden'],
          'ein Lauf läuft: keine gefüllte Hauptaktion, „Stoppen“ zuerst');
        dbtn('stop').fire('click', { detail: 1 });
        eq(last('task-stop'), { type: 'task-stop', taskId: 'a0000003', runId: '20261021-1205' }, '„Stoppen“');
        trow('t:a0000005').fire('click', { detail: 1 });
        eq([dacts(), dlabel('activate'), text(tdetail, 'wb-callout__title')], [['activate', 'run-now', 'edit', 'reveal', 'more'], 'Aktivieren', 'Pausiert'],
          'pausiert: „Aktivieren“ (G5 a)');
        const long = 'Zeile\n'.repeat(20).trim();
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, prompt: long } : t)));
        trow('t:a0000002').fire('click', { detail: 1 });
        const more = one(tdetail, 'wb-tarea__more');
        eq([one(tdetail, 'wb-tarea__prompt').className, more.textContent, more.getAttribute('aria-expanded')],
          ['wb-tarea__prompt wb-tarea__prompt--clamped', 'Mehr zeigen', 'false'], 'über 16 Zeilen zugeklappt');
        more.fire('click', { detail: 1 });
        eq([one(tdetail, 'wb-tarea__prompt').className, more.textContent, more.getAttribute('aria-expanded'), one(tdetail, 'wb-tarea__more') === more],
          ['wb-tarea__prompt', 'Weniger zeigen', 'true', true], '„Mehr zeigen“ klappt an Ort und Stelle auf');
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, prompt: long } : t)), { runner: 'none' });
        eq(dbtn('run-now').getAttribute('title').startsWith('Gerade führt nichts die Aufgaben aus.'), true, 'ohne Ausführer: Tooltip mit dem Satz der Leiste');
        onlyAllowed();
        """);

    [Fact]   // 4.7, 4.13: Detail eines Laufs – Laden, Zurück, Kästen, Kennzahlen, Abschnitte; Ergebnis über markdown-dom.js; Links; task-seen
    public void Detail_eines_Laufs_nach_4_7() => CheckWithMarkdown("""
        open({ markdownit });
        config();
        projects();
        tabT.fire('click', { detail: 1 });
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { summary: 'abgelehnt', seen: false })] } : t)));
        const key = 'r:a0000001:20261021-0200';
        trow(key).fire('click', { detail: 1 });
        eq([last('task-detail'), text(tdetail, 'wb-tarea__dnote'), text(tdetail, 'wb-d__title')],
          [{ type: 'task-detail', taskId: 'a0000001', runId: '20261021-0200' }, 'Lade den Lauf …', 'Lauf heute 02:00'], 'lädt: Kopf aus der Liste');
        eq(count('task-seen'), 0, 'gesehen erst mit dem Detail');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', {
          denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }],
          resultText: 'Siehe [die Doku](https://example.com/doku) und [die Notiz](notes.md).',
          mcpServers: [{ name: 'gh', status: 'connected' }, { name: 'drive', status: 'needs-auth' }] }));
        const back = dbtn('to-task');
        eq(back.getAttribute('aria-label'), 'Zur Aufgabe: Nachtbuild und Tests', 'Name des Zurück-Knopfs nennt das Ziel (Code K-4)');
        eq([back.getAttribute('title'), back.textContent.endsWith('Nachtbuild und Tests'), dregion().getAttribute('aria-label'), dchips(),
            text(tdetail, 'wb-callout__title'), dacts(), dbtn('allow').className, dh3()],
          ['Zur Aufgabe', true, 'Lauf: Nachtbuild und Tests, heute 02:00', ['Werkzeug abgelehnt um 02:04', 'Termin heute 02:00'], 'Werkzeug abgelehnt',
            ['allow', 'continue', 'reveal'], 'wb-btn wb-btn--primary', ['Abgelehnte Werkzeuge (1)', 'Ergebnis', 'MCP-Server']],
          'Zurück, Kopf, Kasten, „Erlauben …“ gefüllt, Abschnitte');
        const figs = walk(tdetail, n => n.getAttribute('role') === 'group')[0];
        eq([figs.getAttribute('aria-label'), walk(figs, n => n.className.split(' ').includes('wb-fig__v')).map(n => n.textContent)], ['Kennzahlen', ['4:12', '≈ 0,21 $', 'claude-x']],
          'Kennzahlen');
        eq(last('task-seen'), { type: 'task-seen', taskId: 'a0000001', runId: '20261021-0200' }, 'gezeigt und aktiv: gesehen');
        const links = walk(tdetail, n => n.className && n.className.split(' ').includes('md-link'));
        eq([links.length, walk(tdetail, n => n.className === 'md').length > 0], [2, true], 'Ergebnis als Markdown (markdown-dom.js)');
        links[1].fire('click', { detail: 1 });
        eq([count('open-file'), count('reveal-file'), toastTexts().includes('Datei-Links aus dem Ergebnis öffnet die Zentrale nicht; „Im Explorer zeigen“ zeigt den Ordner der Aufgabe.')],
          [0, 0, true], 'Datei-Link: nur der Hinweis');
        links[0].fire('click', { detail: 1 });
        eq(last('open-link'), { type: 'open-link', uri: 'https://example.com/doku' }, 'Web-Link über open-link (UrlPolicy beim Host)');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', {
          denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }],
          resultText: 'Siehe [Datei](file:///C:/x/notes.txt), [Mail](mailto:a@example.com) und [Pfad](C:\\x\\y.txt).' }));
        const odd = walk(tdetail, n => n.className && n.className.split(' ').includes('md-link'));
        const nolink = walk(tdetail, n => n.className && n.className.split(' ').includes('md-nolink'));
        eq([odd.map(l => l.textContent), nolink.map(n => n.textContent), text(tdetail, 'wb-tarea__result').includes('[Datei](file:///C:/x/notes.txt)')],
          [[], ['Mail', 'Pfad'], true], 'mailto und Laufwerkspfad als Text ohne Link (nur http(s) sind Links), file: lehnt markdown-it ab (bleibt Text)');
        for (const l of [...odd, ...nolink]) l.fire('click', { detail: 1 });
        eq([count('open-link'), count('open-file'), count('reveal-file')], [1, 0, 0], 'Datei-, Mail- und Pfad-Links: kein open-link, kein open-file (Code K-3)');
        back.fire('click', { detail: 1 });
        eq([dregion().getAttribute('aria-label'), trow('t:a0000001').getAttribute('aria-selected')], ['Aufgabe: Nachtbuild und Tests', 'true'], 'Zurück wählt die Aufgabe');
        const rkey = 'r:a0000003:20261021-1205';
        trow(rkey).fire('click', { detail: 1 });
        host('task-run-detail', det('a0000003', '20261021-1205', 'running', { started: loc(21, '12:05'), ended: null, durationMs: null, lastTool: 'Bash',
          canContinue: false, resultText: '' }));
        eq([dacts(), dbtn('continue').getAttribute('aria-disabled'), dbtn('continue').getAttribute('title'), dchips()[0], text(tdetail, 'wb-tarea__rstate')],
          [['stop', 'continue'], 'true', 'Erst nach dem Ende des Laufs möglich.', 'Läuft seit 5:00', 'Noch kein Ergebnis – der Lauf läuft.'],
          'läuft: Stoppen, Fortsetzen gesperrt mit Grund');
        advance(2000);
        eq([dchips()[0], walk(tdetail, n => n.className === 'wb-fig__v')[0].textContent], ['Läuft seit 5:02', '5:02'], 'zählt je Sekunde, ohne Neubau');
        onlyAllowed();
        """);

    [Fact]   // „Im Gespräch fortsetzen“ → central-task-continue, „Startet …“ bis Zeile, Hinweis oder 30 s; zweiter Druck still
    public void Im_Gespraech_fortsetzen_mit_Startet() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'error', { seen: false })] } : t)));
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'error', { errorText: 'kaputt' }));
        const cont = () => dbtn('continue');
        eq([dlabel('continue'), cont().className, cont().getAttribute('aria-busy'), dh3()], ['Im Gespräch fortsetzen', 'wb-btn wb-btn--primary', null,
          ['Fehlermeldung', 'Ergebnis']], 'beendet mit Kennung: Hauptaktion');
        cont().fire('click', { detail: 1 });
        eq([last('central-task-continue'), dlabel('continue'), cont().getAttribute('aria-busy')],
          [{ type: 'central-task-continue', taskId: 'a0000001', runId: '20261021-0200' }, 'Startet …', 'true'], 'gedrückt: „Startet …“ mit aria-busy');
        cont().fire('click', { detail: 1 });
        press(cont(), 'Enter');
        eq(count('central-task-continue'), 1, 'zweiter Druck während „Startet …“: nichts');
        state([row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: B, title: 'In Beta' }), row(G(3), { cwd: null, title: 'Ohne Ordner' }), row(SID, { cwd: P, title: 'Gespräch des Laufs' })],
          { folders: [folder(P), folder(B)] });
        eq(dlabel('continue'), 'Startet …', 'Zeile ohne lebendes Cockpit: weiter „Startet …“');
        state([row(RUN, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4711, title: 'Läuft in Alpha' }),
          row(G(2), { cwd: B, title: 'In Beta' }), row(G(3), { cwd: null, title: 'Ohne Ordner' }),
          row(SID, { cwd: P, source: 'cockpit', open: 'inCockpit', state: 'idle', pid: 5000, title: 'Gespräch des Laufs' })], { folders: [folder(P), folder(B)] });
        eq([dlabel('continue'), cont().getAttribute('aria-busy')], ['Im Gespräch fortsetzen', null], 'Zeile mit lebendem Cockpit: fertig');
        cont().fire('click', { detail: 1 });
        eq([count('central-task-continue'), dlabel('continue')], [2, 'Startet …'], 'wieder bedienbar');
        host('banner', { level: 'info', text: 'Dieses Gespräch ist schon in einem anderen Programm offen – die Zentrale setzt es nicht ein zweites Mal fort.' });
        eq(dlabel('continue'), 'Im Gespräch fortsetzen', 'ein Hinweis des Hosts beendet „Startet …“');
        cont().fire('click', { detail: 1 });
        advance(29000);
        eq(dlabel('continue'), 'Startet …', 'vor 30 s');
        advance(1000);
        eq(dlabel('continue'), 'Im Gespräch fortsetzen', 'nach 30 s');
        trow('r:a0000003:20261021-1205').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000003', '20261021-1205', 'running', { ended: null, canContinue: false }));
        const n = count('central-task-continue');
        cont().fire('click', { detail: 1 });
        eq(count('central-task-continue'), n, 'gesperrt (läuft): nichts');
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'aborted', { seen: true })] } : t)));
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'aborted', { canContinue: false, sessionId: null }));
        cont().fire('click', { detail: 1 });
        eq([count('central-task-continue'), cont().getAttribute('title')], [n, 'Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.'],
          'gesperrt (ohne Kennung): nichts, Grund im Tooltip');
        onlyAllowed();
        """);

    [Fact]   // 4.7 Punkt 11: task-seen erst, wenn das Detail da ist und die Zentrale aktiv ist (höchstens einmal je Lauf)
    public void task_seen_nur_gezeigt_und_aktiv() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, runs: [run('r7', 'error', { seen: false })] } : t)));
        win.fire('blur');
        trow('r:a0000002:r7').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000002', 'r7', 'error'));
        eq(count('task-seen'), 0, 'Zentrale nicht aktiv: nicht gesehen');
        win.fire('focus');
        eq([count('task-seen'), last('task-seen')], [1, { type: 'task-seen', taskId: 'a0000002', runId: 'r7' }], 'aktiv: gesehen');
        win.fire('blur');
        win.fire('focus');
        eq(count('task-seen'), 1, 'höchstens einmal je Lauf');
        onlyAllowed();
        """);

    [Fact]   // Formular im Bereich – Fläche, Gruppen, Ordner aus dem Umfang, Chips, inert und gedimmt, Esc, Strg+Eingabe, Tasten gesperrt
    public void Formular_im_Bereich_nach_4_8() => CheckDetail("""
        showTasks();
        const T2 = () => TASKS().map(t => (t.id === 'a0000002' ? { ...t, schedule: { kind: 'daily', interval: 1, times: ['17:00'] }, maxMinutes: 30,
          approval: 'default' } : t));
        tstate(T2());
        rowEl(PK).fire('click', { detail: 1 });
        const neu = byId('central-tasks-new');
        eq([neu.getAttribute('aria-disabled'), neu.getAttribute('title')], [null, 'Neue Aufgabe im Ordner Alpha'], '„Neue Aufgabe“ frei mit Ordner');
        neu.focus();
        neu.fire('click', { detail: 1 });
        const region = fregion();
        eq([region.getAttribute('role'), region.getAttribute('aria-modal'), text(region, 'wb-tform-fhead__title'), text(region, 'wb-tform-fhead__keys'),
            byId('tk-f-folder').value, byId('central-tasks-split').dataset.form, document.activeElement === byId('tk-f-name')],
          ['region', null, 'Neue Aufgabe', 'Strg+Eingabe speichert · Esc bricht ab', P, 'open', true], 'Fläche statt Dialog, Ordner aus dem Umfang');
        eq(walk(region, n => n.className === 'wb-tform-fgroup__title').map(n => n.textContent), ['Aufgabe', 'Takt', 'Claude', 'Grenzen und Meldungen'], 'Gruppen');
        const fchips = () => walk(byId('tk-f-folder-chips'), n => n.tagName === 'BUTTON').map(b => [b.textContent, b.className, b.getAttribute('aria-pressed')]);
        eq([text(byId('tk-f-folder-chips'), 'wb-tform-fchips__label'), fchips()],
          ['Vorschläge:', [['Alpha', 'wb-chip wb-tform-fchip', 'true'], ['Beta', 'wb-chip wb-tform-fchip', 'false'], ['Fremd', 'wb-chip wb-tform-fchip', 'false']]],
          'Ordner-Chips: „Vorschläge:“, Projekte zuerst, der eingetragene Ordner gewählt (UX K3)');
        eq(walk(byId('tk-f-folder-chips'), n => n.tagName === 'BUTTON')[1].getAttribute('title'), '„D:\\Beta“ übernehmen', 'voller Pfad im Tooltip');
        setVal('tk-f-folder', 'd:\\beta\\');
        eq(fchips().map(c => c[2]), ['false', 'true', 'false'], 'ein anderer Ordner im Feld: sein Chip ist gewählt (ohne Groß-/Kleinschreibung und Schlusstrenner)');
        walk(byId('tk-f-folder-chips'), n => n.tagName === 'BUTTON')[0].fire('click', { detail: 1 });
        eq([byId('tk-f-folder').value, fchips().map(c => c[2])], [P, ['true', 'false', 'false']], 'Chip übernimmt und ist gewählt');
        const promptKids = byId('tk-f-prompt').parentNode.children.map(n => n.id || n.tagName);
        eq(promptKids.indexOf('tk-f-prompt-error') === promptKids.indexOf('tk-f-prompt') + 1, true, 'der Fehler steht direkt unter dem Feld (UX K2)');
        byId('tk-f-name').focus();
        eq(walk(one(region, 'wb-tform-ffoot'), n => n.tagName === 'BUTTON').map(b => [b.id, b.className]),
          [['tk-f-cancel', 'wb-btn'], ['tk-f-save', 'wb-btn wb-btn--primary']], 'Fuß: „Abbrechen“, dann „Speichern“ (Hauptaktion rechts)');
        const locked = ['central-head', 'central-prereq', 'central-areas', 'central-band', 'central-tasks-top', 'central-tasks-list-scroll'];
        eq(locked.map(id => [byId(id).getAttribute('inert'), byId(id).dataset.formDim]), locked.map(() => ['', 'true']),
          'Kopfzeile, Reiter, Band, der ganze Kopf des Bereichs und die Liste inert und gedimmt (K-7)');
        eq([byId('central-toasts').getAttribute('inert'), byId('central-tasks-form').getAttribute('inert')], [null, null], 'Hinweise und Formular bleiben bedienbar');
        const areasBefore = count('central-area');
        docKey('Tab', 9, { ctrlKey: true });
        docKey('F6', 117);
        docKey('f', 70, { ctrlKey: true });
        docKey('F5', 116);
        eq([count('central-area'), count('central-refresh'), document.activeElement === byId('tk-f-name')], [areasBefore, 0, true],
          'Tasten der Seite gesperrt (Q-16): kein Bereichswechsel, kein F6, kein Strg+F, kein F5');
        docKey('F4', 115, { altKey: true });
        eq(last('command'), { type: 'command', name: 'close' }, 'Alt+F4 bleibt');
        press(byId('tk-f-name'), 'Escape');
        eq([fregion(), byId('central-tasks-split').dataset.form, byId('central-band').getAttribute('inert'), byId('central-tasks-top').dataset.formDim,
            document.activeElement === neu], [null, 'closed', null, undefined, true], 'Esc ohne Änderung: zu, frei, Fokus zurück an den Auslöser');
        neu.fire('click', { detail: 1 });
        setVal('tk-f-name', 'Wochenbericht');
        press(byId('tk-f-name'), 'Escape');
        const discard = byId('tk-f-discard');
        eq([discard.hidden, discard.getAttribute('role'), one(discard, 'wb-tform-confirm__box').className, document.activeElement === byId('tk-f-discard-no')],
          [false, 'alertdialog', 'wb-tform-confirm__box wb-dialog wb-glass', true], 'Esc mit Änderungen: Rückfrage als Glas, Fokus auf „Weiter bearbeiten“');
        press(byId('tk-f-discard-no'), 'Escape');
        eq([discard.hidden, fregion() !== null], [true, true], 'Esc in der Rückfrage: weiter bearbeiten');
        press(byId('tk-f-name'), 'Enter', { ctrlKey: true });
        eq([count('task-save'), byId('tk-f-prompt').getAttribute('aria-invalid'), document.activeElement === byId('tk-f-prompt')], [0, 'true', true],
          'Strg+Eingabe prüft zuerst: Fehler am Feld, Fokus dorthin');
        setVal('tk-f-prompt', 'Fasse die Woche zusammen');
        byId('tk-f-kind').value = 'manual';
        byId('tk-f-kind').fire('change');
        press(byId('tk-f-prompt'), 'Enter', { ctrlKey: true });
        eq([count('task-save'), last('task-save').task.name, last('task-save').task.folder], [1, 'Wochenbericht', P], 'Strg+Eingabe speichert');
        host('task-saved', { taskId: 'a0000009' });
        eq([fregion(), byId('central-tasks-split').dataset.form, toastTexts().includes('Aufgabe „Wochenbericht“ gespeichert.')], [null, 'closed', true],
          'gespeichert: zu, Hinweis');
        tstate([...T2(), task('a0000009', { name: 'Wochenbericht', folder: P })]);
        eq([trow('t:a0000009').getAttribute('aria-selected'), document.activeElement === trow('t:a0000009')], ['true', true], 'die neue Aufgabe ist gewählt');
        trow('t:a0000002').fire('click', { detail: 1 });
        dbtn('edit').focus();
        dbtn('edit').fire('click', { detail: 1 });
        eq([text(fregion(), 'wb-tform-fhead__title'), byId('tk-f-name').value], ['Aufgabe „Morgendlicher Bericht“ bearbeiten', 'Morgendlicher Bericht'], 'Bearbeiten');
        press(byId('tk-f-name'), 'Enter', { ctrlKey: true });
        host('task-save-errors', { errors: { name: 'Den Namen gibt es schon.' } });
        eq([byId('tk-f-name').getAttribute('aria-invalid'), text(byId('tk-f-name-error'), 'wb-icon'), byId('tk-f-name-error').textContent.endsWith('Den Namen gibt es schon.')],
          ['true', '\uEA39', true], 'Fehler des Hosts am Feld mit Symbol EA39');
        byId('tk-f-cancel').fire('click', { detail: 1 });
        eq([fregion(), document.activeElement === dbtn('edit')], [null, true], 'Abbrechen: Fokus zurück auf „Bearbeiten“ im Detail');
        onlyAllowed();
        """);

    [Fact]   // task-select (Toast) bei offenem Formular – das Formular bleibt offen, gewählt wird erst nach dem Schließen
    public void task_select_bei_offenem_Formular_erst_nach_dem_Schliessen() => CheckDetail("""
        showTasks();
        tstate(TASKS());
        byId('central-tasks-new').fire('click', { detail: 1 });
        host('task-select', { taskId: 'a0000003', runId: '20261021-1205' });
        eq([fregion() !== null, trow('r:a0000003:20261021-1205').getAttribute('aria-selected'), count('task-detail')], [true, 'false', 0],
          'Formular bleibt offen, noch nichts gewählt');
        press(byId('tk-f-name'), 'Escape');
        advance(0);
        eq([fregion(), trow('r:a0000003:20261021-1205').getAttribute('aria-selected'), last('task-detail')],
          [null, 'true', { type: 'task-detail', taskId: 'a0000003', runId: '20261021-1205' }], 'nach dem Schließen: der Lauf ist gewählt');
        onlyAllowed();
        """);

    [Fact]   // task-select bei offener Rückfrage „Löschen …“ – die Wahl dahinter bleibt, gewählt wird nach dem Schließen
    public void task_select_bei_offener_Loeschrueckfrage_erst_nach_dem_Schliessen() => CheckDetail("""
        showTasks();
        tstate(TASKS());
        trow('t:a0000002').fire('click', { detail: 1 });
        press(trow('t:a0000002'), 'Delete');
        const conf = byId('central-tasks-confirm');
        const before = count('task-detail');
        host('task-select', { taskId: 'a0000003', runId: '20261021-1205' });
        eq([conf.hidden, trow('t:a0000002').getAttribute('aria-selected'), trow('r:a0000003:20261021-1205').getAttribute('aria-selected'),
            count('task-detail'), count('task-seen')], [false, 'true', 'false', before, 0], 'Rückfrage offen: die Wahl dahinter bleibt');
        docKey('Escape', 27);
        advance(0);
        eq([conf.hidden, trow('r:a0000003:20261021-1205').getAttribute('aria-selected'), last('task-detail')],
          [true, 'true', { type: 'task-detail', taskId: 'a0000003', runId: '20261021-1205' }], 'nach dem Schließen: der Lauf ist gewählt');
        onlyAllowed();
        """);

    [Fact]   // Laufzeilen gelöschter Aufgaben bleiben nicht in runEntries (und „alle gezeigt“ nicht in showAllOf)
    public void Laufzeilen_gelöschter_Aufgaben_werden_vergessen()
    {
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-view.js", "tasks-format.js")
            .Check(AgentWindowDom.FakeDom + """
            const mk = id => ({ id, name: 'Aufgabe ' + id, prompt: 'x', folder: 'C:\\P', active: true, needsReview: false, claudeChangedAt: null,
              describe: 'täglich', nextRuns: [], toastOnDone: false,
              runs: [1, 2, 3, 4, 5].map(n => ({ runId: `r${n}`, state: 'done', scheduled: null, started: '2026-10-21T02:00:00+02:00',
                ended: '2026-10-21T02:01:00+02:00', summary: '', costUsd: null, durationMs: 1000, catchUp: false, manual: false, seen: true, lastTool: null, detail: null })) });
            let positions = new Map([['a1', 1], ['a2', 2]]);
            const rows = createTaskRows({ context: () => ({ needle: '', showProject: false, projectOf: () => null, positions }) });
            const ctx = { now: () => Date.parse('2026-10-21T12:10:00+02:00'), hiddenUnseen: () => false, toggle: () => {} };
            const draw = () => {
              for (const row of taskRows({ tasks: [mk('a1'), mk('a2')].filter(t => positions.has(t.id)) })) {
                const entry = rows.create(row, ctx);
                rows.update(entry, row, ctx);
              }
            };
            draw();
            const before = rows.tracked();
            positions = new Map([['a1', 1]]);
            draw();
            eq([before, rows.tracked()], [{ tasks: 2, runs: 6 }, { tasks: 1, runs: 3 }], 'die Läufe der verschwundenen Aufgabe sind vergessen');
            """);
    }

    [Fact]   // 4.8: „Erlauben und erneut starten“ in derselben Fläche; Regeln „aus: ‹Werkzeug›“; Strg+Eingabe übernimmt
    public void Erlauben_und_erneut_starten_im_Bereich() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: true })] } : t)));
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied',
          { denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] }));
        dbtn('allow').fire('click', { detail: 1 });
        const region = fregion();
        eq([region.id, text(region, 'wb-tform-fhead__title'), text(region, 'wb-tform-fhead__keys'), byId('tk-a-rule-0').value, byId('tk-a-rule-0-from').textContent,
            byId('tk-a-add').textContent, byId('tk-a-add').className],
          ['tk-a-panel', 'Erlauben und erneut starten', 'Strg+Eingabe übernimmt · Esc bricht ab', 'WebFetch(domain:example.com)', 'aus: WebFetch', 'Weitere Regel',
            'wb-linkbtn wb-tform-fsmall'], 'Fläche „Erlauben …“ mit dem Wortlaut der Zentrale');
        eq(text(region, 'wb-tform-fintro'), 'In diesem Lauf durfte Claude diese Werkzeuge nicht benutzen. Prüfe die vorgeschlagenen Regeln und passe sie an – '
          + 'erst „Übernehmen und erneut starten“ trägt die gewählten unter „Erlaubte Werkzeuge“ der Aufgabe ein und reiht einen neuen Lauf ein.', 'Einleitung (UX K4)');
        press(byId('tk-a-rule-0'), 'Enter', { ctrlKey: true });
        // Aufgaben-Freigaben, Task 12B (Ruling P3): Detail ohne hints – erst task-rule-check, task-allow nach der Antwort.
        eq([count('task-allow'), last('task-rule-check')], [0, { type: 'task-rule-check', rules: ['WebFetch(domain:example.com)'] }], 'erst die Regelhinweise');
        host('task-rule-hints', { hints: [{ rule: 'WebFetch(domain:example.com)', codes: [], broad: false }] });
        eq([last('task-allow'), fregion()], [{ type: 'task-allow', taskId: 'a0000001', rules: ['WebFetch(domain:example.com)'], runId: '20261021-0200' }, null],
          'Strg+Eingabe übernimmt');
        onlyAllowed();
        """);

    [Fact]   // Abschnitte und Hinweise in der Fläche der Zentrale (Klassen wb-tform-…)
    public void Erlauben_in_der_Zentrale_mit_breitem_Abschnitt() => CheckDetailWithRules("""
        const R = taskRulesTexts;
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: true })] } : t)));
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ tool: 'Bash', detail: 'npm', command: 'npm run build',
          suggestion: 'Bash(npm *)', rules: ['Bash(npm *)'], broadRules: ['Bash'], folderChange: false,
          hints: [{ rule: 'Bash(npm *)', codes: [], broad: false }, { rule: 'Bash', codes: ['broadShell'], broad: true }] }] }));
        dbtn('allow').fire('click', { detail: 1 });
        const region = fregion();
        eq(region.id, 'tk-a-panel', 'Fläche „Erlauben …“');
        eq(walk(region, n => n.tagName === 'H3' && !n.hidden).map(n => [n.id, n.className, n.textContent]),
          [['tk-a-suggestions', 'wb-tform-asection', R.allow.suggestions], ['tk-a-broader', 'wb-tform-asection', R.allow.broader]], 'zwei Überschriften');
        eq([byId('tk-a-rules').className, byId('tk-a-broad').className, byId('tk-a-own').className],
          ['wb-tform-arules', 'wb-tform-arules wb-tform-arules--broad', 'wb-tform-arules wb-tform-arules--own'], 'Listen mit dem Präfix der Zentrale');
        eq([0, 1].map(i => [byId('tk-a-rule-' + i).value, byId('tk-a-take-' + i).checked, byId('tk-a-rule-' + i + '-from').textContent,
            byId('tk-a-rule-' + i).parentNode.dataset.kind]),
          [['Bash(npm *)', true, 'aus: Bash', 'suggestion'], ['Bash', false, 'aus: Bash', 'broad']], 'Vorschlag gewählt, breite Zeile nicht');
        const hints = byId('tk-a-rule-1-hints');
        eq([hints.className, hints.hidden, hints.children.map(n => [n.className, n.dataset.tone, plainWords(n.textContent)])],
          ['wb-tform-arule__hints', false, [['wb-tform-ffield__hint wb-tform-arule__hint', 'warn', R.hints.broadShell]]], 'Hinweis mit Klassen der Zentrale');
        eq(byId('tk-a-rule-0-hints').hidden, true, 'ohne Code kein Hinweis');
        press(byId('tk-a-rule-0'), 'Enter', { ctrlKey: true });
        eq([last('task-allow'), fregion()], [{ type: 'task-allow', taskId: 'a0000001', rules: ['Bash(npm *)'], runId: '20261021-0200' }, null],
          'Strg+Eingabe übernimmt nur die gewählte enge Regel');
        onlyAllowed();
        """);

    [Fact]   // Zeile „Auto“, Haken und Sperre in der Fläche der Zentrale
    public void Erlauben_in_der_Zentrale_nur_nach_Haken() => CheckDetailWithRules("""
        const R = taskRulesTexts;
        const tick = (id, on) => { byId(id).checked = on; byId(id).fire('change'); };
        const locked = () => [byId('tk-a-apply').getAttribute('aria-disabled'), byId('tk-a-apply').getAttribute('title')];
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: true })] } : t)));
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ tool: 'Bash', detail: 'npm', command: 'npm run build',
          suggestion: 'Bash(npm *)', rules: ['Bash(npm *)'], broadRules: ['Bash'], folderChange: false,
          hints: [{ rule: 'Bash(npm *)', codes: [], broad: false }, { rule: 'Bash', codes: ['broadShell'], broad: true }] }] }));
        dbtn('allow').fire('click', { detail: 1 });
        eq([byId('tk-a-auto-row').className, byId('tk-a-auto-row').hidden, byId('tk-a-auto').parentNode.className, byId('tk-a-auto-warn').className],
          ['wb-tform-aauto', false, 'wb-tform-fcheck wb-tform-aauto__take', 'wb-tform-ffield__hint wb-tform-aauto__warn'], 'Zeile „Auto“ mit den Klassen der Zentrale');
        eq([byId('tk-a-confirm-row').className, byId('tk-a-confirm-row').hidden, locked()], ['wb-tform-aconfirm', true, [null, null]], 'ohne Breites kein Haken');
        tick('tk-a-take-1', true);
        eq([byId('tk-a-confirm-row').hidden, locked(), byId('tk-a-lock').className], [false, ['true', R.allow.confirmLock], 'wb-tform-fnotice'],
          '„Bash“ gewählt: Haken sichtbar, gesperrt mit Grund');
        press(byId('tk-a-rule-0'), 'Enter', { ctrlKey: true });
        eq([count('task-allow'), fregion() !== null], [0, true], 'Strg+Eingabe sendet nichts');
        tick('tk-a-confirm', true);
        tick('tk-a-auto', true);
        eq([byId('tk-a-confirm').checked, locked()], [false, ['true', R.allow.confirmLock]], '„Auto“ neu: Haken wieder leer');
        tick('tk-a-confirm', true);
        press(byId('tk-a-rule-0'), 'Enter', { ctrlKey: true });
        eq([last('task-allow'), fregion(), count('task-rule-check')],
          [{ type: 'task-allow', taskId: 'a0000001', rules: ['Bash(npm *)', 'Bash'], runId: '20261021-0200', approval: 'auto' }, null, 0], 'mit Haken: Regeln und „Auto“');
        eq(toastTexts().includes(R.allow.requestedAuto({ name: 'Nachtbuild und Tests' })), true, 'Hinweis allow.requestedAuto');
        onlyAllowed();
        """);

    [Fact]   // 4.9: Rückfrage vor dem Löschen – Glas über --wb-scrim, alertdialog, Fokus auf „Abbrechen“, Esc bricht ab, Tasten der Seite gesperrt
    public void Rueckfrage_Loeschen_mit_Fokus_auf_Abbrechen() => CheckDetail("""
        showTasks();
        tstate(TASKS());
        const conf = byId('central-tasks-confirm');
        const box = conf.children[0];
        eq([conf.hidden, conf.className, box.className, box.getAttribute('role'), box.getAttribute('aria-modal'), box.getAttribute('aria-labelledby'),
            box.getAttribute('aria-describedby')], [true, 'wb-scrim wb-tarea__confirm', 'wb-dialog wb-glass wb-tarea__dialog', 'alertdialog', 'true',
            'central-tasks-confirm-title', 'central-tasks-confirm-text'], 'Gerüst der Rückfrage');
        trow('t:a0000002').fire('click', { detail: 1 });
        press(trow('t:a0000002'), 'Delete');
        eq([conf.hidden, byId('central-tasks-confirm-title').textContent, byId('central-tasks-confirm-text').textContent,
            document.activeElement === byId('central-tasks-confirm-no')],
          [false, 'Aufgabe „Morgendlicher Bericht“ löschen?', 'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht.', true], 'Entf: Rückfrage, Fokus auf „Abbrechen“');
        const areasBefore = count('central-area');
        docKey('Tab', 9, { ctrlKey: true });
        docKey('F6', 117);
        eq([count('central-area'), document.activeElement === byId('central-tasks-confirm-no')], [areasBefore, true], 'Tasten der Seite gesperrt');
        docKey('Escape', 27);
        eq([conf.hidden, count('task-delete'), document.activeElement === trow('t:a0000002')], [true, 0, true], 'Esc: abgebrochen, Fokus zurück');
        press(trow('t:a0000002'), 'Delete');
        byId('central-tasks-confirm-yes').fire('click', { detail: 1 });
        eq([conf.hidden, last('task-delete'), trow('t:a0000001').getAttribute('aria-selected')], [true, { type: 'task-delete', taskId: 'a0000002' }, 'true'],
          'Löschen: Nachricht, die nächste Aufgabe ist gewählt');
        trow('t:a0000003').fire('click', { detail: 1 });
        dbtn('more').fire('click', { detail: 1 });
        eq(mlabels(), [['Löschen …', false]], '„Weitere Aktionen“: „Löschen …“');
        mchoose('Löschen …');
        eq([conf.hidden, byId('central-tasks-confirm-text').textContent], [false, 'Die Aufgabe und ihre gespeicherten Läufe werden gelöscht. Der laufende Lauf wird vorher gestoppt.'],
          'über das Menü; laufender Lauf im Text');
        conf.fire('click', { detail: 1 });
        eq(conf.hidden, true, 'Klick auf den Grund bricht ab');
        onlyAllowed();
        """);

    [Fact]   // 4.10: Kontextmenü an Aufgabe, Lauf und eingereihtem Lauf; „Auftrag prüfen“ statt „Aktivieren“; die Folge hält, solange es offen ist
    public void Kontextmenue_nach_4_10() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000003' ? { ...t, runs: [run(null, 'waiting', { started: null, manual: true }), ...t.runs] } : t)));
        press(trow('t:a0000002'), 'ContextMenu');
        eq([menuEl().hidden, menuEl().className, mlabels(), walk(menuEl(), n => n.className === 'context-menu__key').map(n => n.textContent),
            trow('t:a0000002').getAttribute('aria-selected')],
          [false, 'context-menu wb-glass wb-menu', [['Jetzt starten', false], ['Bearbeiten', false], ['Pausieren', false], ['Im Explorer zeigen', false], ['Löschen …', false]],
            ['Strg+Eingabe', 'Entf'], 'false'], 'Aufgabe: Einträge mit Tastenhinweisen, Öffnen wählt nicht');
        mchoose('Jetzt starten');
        eq([last('task-run-now'), trow('t:a0000002').getAttribute('aria-selected')], [{ type: 'task-run-now', taskId: 'a0000002' }, 'true'],
          'eine Wahl handelt für die Zeile des Menüs');
        press(trow('t:a0000004'), 'ContextMenu');
        eq(mlabels(), [['Jetzt starten', true], ['Bearbeiten', false], ['Auftrag prüfen …', false], ['Im Explorer zeigen', false], ['Löschen …', false]],
          'bitte prüfen: „Jetzt starten“ gesperrt, „Auftrag prüfen …“');
        const before = sent().length;
        const selBefore = trow('t:a0000002').getAttribute('aria-selected');
        mchoose('Auftrag prüfen …');
        eq([trow('t:a0000002').getAttribute('aria-selected'), selBefore, reviewShown(), sent().slice(before).filter(m => m.type !== 'log').map(m => m.type)], ['true', 'true', true, []],
          '„Auftrag prüfen …“ an einer nicht gewählten Aufgabe: Dialog offen, Wahl unverändert, schickt nichts');
        byId('tk-r-cancel').fire('click', { detail: 1 }); // der Dialog belegt den Formularbereich; für die folgenden Wahlen schließen
        press(trow('r:a0000003:20261021-1205'), 'ContextMenu');
        eq(mlabels(), [['Im Gespräch fortsetzen', true], ['Stoppen', false], ['Zur Aufgabe', false]], 'laufender Lauf');
        mchoose('Stoppen');
        eq(last('task-stop'), { type: 'task-stop', taskId: 'a0000003', runId: '20261021-1205' }, '„Stoppen“');
        press(trow('w:a0000003:0'), 'ContextMenu');
        eq(mlabels(), [['Zur Aufgabe', false]], 'eingereiht: nur „Zur Aufgabe“');
        mchoose('Zur Aufgabe');
        eq([trow('t:a0000003').getAttribute('aria-selected'), document.activeElement === trow('t:a0000003')], ['true', true], '„Zur Aufgabe“');
        const taskKeys = () => keys().filter(k => k.startsWith('t:'));
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000005'], 'Ausgang');
        press(trow('t:a0000001'), 'ContextMenu');
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('r9', 'error', { seen: false }), ...t.runs] } : t)));
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001', 't:a0000005'], 'Menü offen: die Folge hält (4.5)');
        press(document.activeElement, 'Escape');
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000001', 't:a0000002', 't:a0000005'], 'Menü zu: G4 a');
        onlyAllowed();
        """);

    [Fact]   // 4.10: „Im Gespräch fortsetzen“ und „Erlauben …“ im Menü eines nicht gewählten Laufs – wählen ihn, laden sein Detail und handeln
             // dann nach dessen Regel; geht es nicht, sagt ein Hinweis warum (nie still)
    public void Menue_am_Lauf_handelt_nach_dem_Laden() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: false })] }
          : t.id === 'a0000002' ? { ...t, runs: [run('r5', 'aborted', { seen: false })] } : t)));
        const key = 'r:a0000001:20261021-0200';
        press(trow(key), 'ContextMenu');
        mchoose('Im Gespräch fortsetzen');
        eq([trow(key).getAttribute('aria-selected'), last('task-detail'), count('central-task-continue')],
          ['true', { type: 'task-detail', taskId: 'a0000001', runId: '20261021-0200' }, 0], 'wählt den Lauf und lädt sein Detail, noch kein Start');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ tool: 'WebFetch', suggestion: 'WebFetch(domain:x.de)' }] }));
        eq([last('central-task-continue'), dlabel('continue')], [{ type: 'central-task-continue', taskId: 'a0000001', runId: '20261021-0200' }, 'Startet …'],
          'nach dem Laden: fortgesetzt, „Startet …“');
        press(trow('r:a0000002:r5'), 'ContextMenu');
        mchoose('Im Gespräch fortsetzen');
        host('task-run-detail', det('a0000002', 'r5', 'aborted', { canContinue: false, sessionId: null }));
        eq([count('central-task-continue'), toastTexts().includes('Ohne Sitzungskennung (Lauf ohne Ergebnis) lässt sich der Lauf nicht fortsetzen.')], [1, true],
          'geht es nicht: Hinweis mit dem Grund');
        press(trow(key), 'ContextMenu');
        mchoose('Erlauben und erneut starten …');
        eq(fregion(), null, 'wieder gewählt: wartet auf das frische Detail (ein älteres gilt nicht)');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ tool: 'WebFetch', suggestion: 'WebFetch(domain:x.de)' }] }));
        eq([fregion() !== null && fregion().id, byId('tk-a-rule-0').value], ['tk-a-panel', 'WebFetch(domain:x.de)'], '„Erlauben …“ mit dem geladenen Detail');
        press(byId('tk-a-rule-0'), 'Escape');
        press(trow(key), 'ContextMenu');
        mchoose('Erlauben und erneut starten …');
        eq(fregion() !== null && fregion().id, 'tk-a-panel', 'schon gewählt mit Detail: sofort');
        onlyAllowed();
        """);

    [Fact]   // „Pausieren“/„Aktivieren“ aus dem Menü entfernen „von Claude“ nur, wenn der Auftrag zu sehen war
    public void Menue_Pausieren_nur_mit_gezeigtem_Auftrag_mit_changedAt() => CheckDetail("""
        showTasks();
        const NOTE = loc(21, '11:05');
        tstate(TASKS().map(t => (t.id === 'a0000002' || t.id === 'a0000005' ? { ...t, claudeChangedAt: NOTE } : t)));
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000002'), 'ContextMenu');
        mchoose('Pausieren');
        eq([last('task-set-active'), trow('t:a0000002').getAttribute('aria-selected')], [{ type: 'task-set-active', taskId: 'a0000002', active: false }, 'true'],
          'nicht gewählt vor dem Menü: wählt und schickt ohne changedAt (der Vermerk bleibt)');
        press(trow('t:a0000002'), 'ContextMenu');
        mchoose('Pausieren');
        eq(last('task-set-active'), { type: 'task-set-active', taskId: 'a0000002', active: false, changedAt: NOTE },
          'gewählt und gezeigt vor dem Menü: mit dem Stand „von Claude“');
        press(trow('t:a0000005'), 'ContextMenu');
        mchoose('Aktivieren');
        eq(last('task-set-active'), { type: 'task-set-active', taskId: 'a0000005', active: true }, '„Aktivieren“ an einer nicht gewählten Aufgabe: ohne changedAt');
        trow('t:a0000001').fire('click', { detail: 1 });
        trow('t:a0000005').fire('click', { detail: 1 });
        press(trow('t:a0000005'), 'ContextMenu');
        mchoose('Aktivieren');
        eq(last('task-set-active'), { type: 'task-set-active', taskId: 'a0000005', active: true, changedAt: NOTE },
          'mit der Maus gewählt, Detail gezeigt: mit changedAt');
        onlyAllowed();
        """);

    [Fact]   // läuft die Frist einer Wahl im Menü eines Laufs ab, ohne dass sein Detail kam, sagt ein Hinweis warum
    public void Menue_am_Lauf_Frist_abgelaufen_mit_Hinweis() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'error', { seen: false })] } : t)));
        const key = 'r:a0000001:20261021-0200';
        press(trow(key), 'ContextMenu');
        mchoose('Im Gespräch fortsetzen');
        advance(9000);
        eq(toastTexts().includes('Erst möglich, wenn der Lauf geladen ist.'), false, 'vor der Frist kein Hinweis');
        advance(1500);
        eq([toastTexts().includes('Erst möglich, wenn der Lauf geladen ist.'), count('central-task-continue')], [true, 0], 'nach 10 s: Hinweis, kein Start');
        host('task-run-detail', det('a0000001', '20261021-0200', 'error'));
        eq(count('central-task-continue'), 0, 'ein spätes Detail startet nichts mehr');
        onlyAllowed();
        """);

    [Fact]   // Lauf einer Aufgabe „bitte prüfen“ – „Auftrag prüfen“ im Kasten führt zum Auftrag; keine gefüllte Hauptaktion
    public void Lauf_bei_bitte_pruefen_fuehrt_zum_Auftrag() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000004' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: true })] } : t)));
        trow('t:a0000004').fire('click', { detail: 1 });
        press(trow('t:a0000004'), 'ArrowRight');
        trow('r:a0000004:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000004', '20261021-0200', 'toolDenied', { denials: [{ tool: 'WebFetch', suggestion: 'WebFetch(domain:x.de)' }] }));
        const review = walk(one(tdetail, 'wb-callout'), n => n.tagName === 'BUTTON' && n.dataset.act === 'review')[0] ?? null;
        eq([review !== null && review.textContent, review !== null && review.className, dacts(), walk(one(tdetail, 'wb-actions'), n => n.className.includes('wb-btn--primary')).length],
          ['Auftrag prüfen …', 'wb-linkbtn wb-tarea__review', ['continue', 'reveal'], 0], 'Kasten mit „Auftrag prüfen …“, keine gefüllte Hauptaktion');
        const before = sent().length;
        review.fire('click', { detail: 1 });
        eq([trow('r:a0000004:20261021-0200').getAttribute('aria-selected'), reviewShown(), sent().slice(before).filter(m => m.type !== 'log').map(m => m.type)],
          ['true', true, []], 'öffnet den Dialog, die Wahl (der Lauf) bleibt, schickt nichts');
        onlyAllowed();
        """);

    [Fact]   // Menü, Knopf im Detail und Textknopf im Kasten (Lauf, eingereihter Lauf) öffnen den Dialog; die Wahl bleibt, nichts wird gesendet
    public void Menue_Kasten_und_Knopf_oeffnen_den_Dialog() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000004' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: true }), run(null, 'waiting', { started: null, manual: true })] } : t)));
        const closeDialog = () => { byId('tk-r-cancel').fire('click', { detail: 1 }); };
        const quiet = fn => { const n = sent().length; fn(); return sent().slice(n).filter(m => m.type !== 'log').map(m => m.type); };
        trow('t:a0000002').fire('click', { detail: 1 });
        eq(quiet(() => { press(trow('t:a0000004'), 'ContextMenu'); mchoose('Auftrag prüfen …'); }), [], 'Menü: nichts gesendet');
        eq([reviewShown(), trow('t:a0000002').getAttribute('aria-selected'), trow('t:a0000004').getAttribute('aria-selected')], [true, 'true', 'false'],
          'Menü an einer nicht gewählten Aufgabe: Dialog in #central-tasks-form, Wahl unverändert');
        closeDialog();
        eq(reviewShown(), false, 'Abbrechen schließt');
        trow('t:a0000004').fire('click', { detail: 1 });
        eq(quiet(() => dbtn('review').fire('click', { detail: 1 })), [], 'Knopf im Detail: nichts gesendet');
        eq([reviewShown(), trow('t:a0000004').getAttribute('aria-selected')], [true, 'true'], 'Knopf im Detail der Aufgabe');
        closeDialog();
        press(trow('t:a0000004'), 'ArrowRight');
        trow('r:a0000004:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000004', '20261021-0200', 'toolDenied', { denials: [{ tool: 'WebFetch', suggestion: 'WebFetch(domain:x.de)' }] }));
        const inRun = () => walk(one(tdetail, 'wb-callout'), n => n.tagName === 'BUTTON' && n.dataset.act === 'review')[0];
        eq(quiet(() => inRun().fire('click', { detail: 1 })), [], 'Kasten des Laufs: nichts gesendet');
        eq([reviewShown(), trow('r:a0000004:20261021-0200').getAttribute('aria-selected')], [true, 'true'], 'Kasten des Laufs: Dialog, der Lauf bleibt gewählt');
        closeDialog();
        trow('w:a0000004:0').fire('click', { detail: 1 });
        const inWaiting = walk(one(tdetail, 'wb-callout'), n => n.tagName === 'BUTTON' && n.dataset.act === 'review')[0];
        eq([inWaiting.textContent, text(tdetail, 'wb-callout__title')], ['Auftrag prüfen …', 'Von Claude geändert – bitte prüfen'], 'eingereihter Lauf: Kasten mit Textknopf');
        eq(quiet(() => inWaiting.fire('click', { detail: 1 })), [], 'Kasten des eingereihten Laufs: nichts gesendet');
        eq([reviewShown(), trow('w:a0000004:0').getAttribute('aria-selected'), count('task-set-active')], [true, 'true', 0], 'eingereihter Lauf: Dialog, Wahl bleibt, nie task-set-active');
        onlyAllowed();
        """);

    [Fact]   // Detail eines eingereihten Laufs offen, der Vermerk kommt bzw. geht – der Kasten folgt (Zentrale)
    public void Eingereihter_Lauf_offen_Vermerk_kommt_und_geht() => CheckDetail("""
        showTasks();
        const waitList = (f = {}) => TASKS().map(t => (t.id === 'a0000004' ? { ...t, ...f, runs: [run(null, 'waiting', { started: null, manual: true })] } : t));
        const entryBtn = () => walk(tdetail, n => n.tagName === 'BUTTON' && n.dataset.act === 'review')[0] ?? null;
        tstate(waitList({ needsReview: false }));
        trow('w:a0000004:0').fire('click', { detail: 1 });
        eq([entryBtn(), text(tdetail, 'wb-callout__title')], [null, null], 'ohne Vermerk: kein Kasten');
        tstate(waitList());
        eq([entryBtn() !== null, text(tdetail, 'wb-callout__title'), text(tdetail, 'wb-callout__text').includes('deshalb ist die Aufgabe pausiert')],
          [true, 'Von Claude geändert – bitte prüfen', true], 'Vermerk kommt bei offenem Detail: Kasten und Knopf erscheinen');
        tstate(waitList({ active: true }));
        eq([entryBtn() !== null, text(tdetail, 'wb-callout__text').includes('deshalb ist die Aufgabe pausiert')], [true, false], 'aktiv + Vermerk: Wortlaut ohne Pause');
        tstate(waitList({ needsReview: false }));
        eq([entryBtn(), text(tdetail, 'wb-callout__title')], [null, null], 'Vermerk geht: Kasten und toter Knopf verschwinden');
        onlyAllowed();
        """);

    [Fact]   // Detail eines eingereihten Laufs offen, Claude ersetzt den Vorschlag – der Kasten folgt (detailKey)
    public void Eingereihter_Lauf_offen_Vorschlag_wechselt() => CheckDetail("""
        showTasks();
        const pr = (n, p = 'R') => Array.from({ length: n }, (_, i) => ({ rule: p + i, codes: [], broad: false }));
        const waitList = f => TASKS().map(t => (t.id === 'a0000004' ? { ...t, needsReview: true, ...f, runs: [run(null, 'waiting', { started: null, manual: true })] } : t));
        const callout = () => text(tdetail, 'wb-callout__text');
        tstate(waitList({ proposal: pr(2) }));
        trow('w:a0000004:0').fire('click', { detail: 1 });
        eq(callout().includes('Claude schlägt 2 Werkzeuge vor.'), true, 'Kasten nennt 2: ' + callout());
        tstate(waitList({ proposal: pr(3) }));
        eq(callout().includes('Claude schlägt 3 Werkzeuge vor.'), true, 'Kasten nennt jetzt 3: ' + callout());
        const textNode = walk(tdetail, n => n.className === 'wb-callout__text')[0];
        tstate(waitList({ proposal: pr(3, 'S') }));
        eq(walk(tdetail, n => n.className === 'wb-callout__text')[0] !== textNode, true, 'gleiche Zahl, andere Regeln: Detail neu gebaut');
        tstate(waitList({ proposal: null }));
        eq(callout().includes('Claude schlägt 3 Werkzeuge vor.'), false, 'Vorschlag weg: Kasten ohne Satz');
        onlyAllowed();
        """);

    [Fact]   // Kastentitel aus dem Textmodul, Symbole der Notizen aus icons.js, Kommentar am Kasten nachgeführt
    public void Quelltext_Kastentitel_Symbole_und_Kommentar()
    {
        var format = File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-format.js"));
        Assert.DoesNotContain("'Von Claude geändert – bitte prüfen'", format);
        Assert.Equal(2, Regex.Matches(format, @"title: taskReviewTexts\.callout\.title").Count);
        var view = File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-view.js"));
        Assert.DoesNotMatch("NOTE_ICON = \\{[^}]*\\\\u[Ee]", view);
        Assert.Contains("ICONS.warn", view);
        Assert.DoesNotContain("schickt nichts)", view.Split('\n').First(l => l.Contains("Textknopf im Kasten")));
        var css = File.ReadAllText(Path.Combine(JsModule.Root, "..", "css", "central-tasks.css"));
        Assert.Single(Regex.Matches(css, @"^\.wb-tarea__dnote \{", RegexOptions.Multiline));
        Assert.Contains(".wb-tarea__dnoteline {", css);
    }

    [Fact]
    public void Aktiv_mit_Vermerk_pausiert_sofort_ohne_Dialog() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000004' ? { ...t, active: true } : t)));
        trow('t:a0000004').fire('click', { detail: 1 });
        eq([dacts(), dlabel('review'), dbtn('review').className, dlabel('pause')], [['review', 'edit', 'pause', 'run-now', 'reveal', 'more'], 'Auftrag prüfen …',
          'wb-btn wb-btn--primary', 'Pausieren'], 'aktiv + Vermerk: Einstieg primär, „Pausieren“ bleibt');
        eq(text(tdetail, 'wb-callout__text').includes('deshalb ist die Aufgabe pausiert'), false, 'der Kasten behauptet keine Pause');
        press(trow('t:a0000004'), 'ContextMenu');
        eq(mlabels().map(m => m[0]), ['Jetzt starten', 'Bearbeiten', 'Auftrag prüfen …', 'Pausieren', 'Im Explorer zeigen', 'Löschen …'], 'Menü: „Auftrag prüfen …“ und „Pausieren“');
        press(menuEl(), 'Escape');
        const sets = count('task-set-active');
        dbtn('pause').fire('click', { detail: 1 });
        const m = last('task-set-active');
        eq([count('task-set-active'), m.taskId, m.active, reviewShown()], [sets + 1, 'a0000004', false, false], '„Pausieren“ sendet genau ein task-set-active { active: false }, kein Dialog');
        onlyAllowed();
        """);

    [Fact]   // mit Vermerk „von Claude“ zeigt das Detail den ganzen Auftrag – kein „Mehr zeigen“
    public void Auftrag_mit_Vermerk_ganz_gezeigt() => CheckDetail("""
        showTasks();
        const long = Array.from({ length: 20 }, (_, i) => `Schritt ${i + 1}`).join('\n');
        const NOTE = loc(21, '11:05');
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, prompt: long, claudeChangedAt: NOTE } : t.id === 'a0000001' ? { ...t, prompt: long } : t)));
        trow('t:a0000002').fire('click', { detail: 1 });
        eq([one(tdetail, 'wb-tarea__prompt').className, !one(tdetail, 'wb-tarea__more'), one(tdetail, 'wb-tarea__prompt').textContent === long],
          ['wb-tarea__prompt', true, true], 'Vermerk ohne „bitte prüfen“: ganz, ohne „Mehr zeigen“');
        dbtn('pause').fire('click', { detail: 1 });
        eq(last('task-set-active'), { type: 'task-set-active', taskId: 'a0000002', active: false, changedAt: NOTE }, '„Pausieren“ deckt den ganzen gezeigten Auftrag');
        trow('t:a0000001').fire('click', { detail: 1 });
        eq([one(tdetail, 'wb-tarea__prompt').className, !!one(tdetail, 'wb-tarea__more')],
          ['wb-tarea__prompt wb-tarea__prompt--clamped', true], 'ohne Vermerk: weiter gekürzt mit „Mehr zeigen“');
        onlyAllowed();
        """);

    [Fact]   // ein Wechsel der Wahl verwirft eine wartende Wahl im Menü – kein später Hinweis, kein später Start
    public void Menue_am_Lauf_Wahlwechsel_verwirft_die_Wahl() => CheckDetail("""
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'error', { seen: false })] }
          : t.id === 'a0000002' ? { ...t, runs: [run('r5', 'error', { seen: false })] } : t)));
        const key = 'r:a0000001:20261021-0200';
        press(trow(key), 'ContextMenu');
        mchoose('Im Gespräch fortsetzen');
        advance(50);
        trow('r:a0000002:r5').fire('click', { detail: 1 });
        advance(10500);
        eq([toastTexts().includes('Erst möglich, wenn der Lauf geladen ist.'), count('central-task-continue')], [false, 0],
          'Wahl nach 50 ms gewechselt: nach 10 s kein Hinweis, kein Start');
        trow(key).fire('click', { detail: 1 });
        advance(200);
        host('task-run-detail', det('a0000001', '20261021-0200', 'error'));
        eq(count('central-task-continue'), 0, 'zurück zum Lauf: die verworfene Wahl handelt nicht mehr');
        onlyAllowed();
        """);

    [Fact]   // jeder Wechsel des Umfangs – auch der Menge der Ordner bei gleichem Schlüssel – gilt unter der Maus sofort
    public void Unter_der_Maus_gilt_ein_neuer_Ordner_im_Nebeneinander_sofort() => CheckDetail("""
        open();
        config();
        const framed = (id, cwd, column, pid) => row(id, { cwd, source: 'cockpit', open: 'inCockpit', state: 'working', pid, title: 'Spalte ' + column,
          frame: 'framed', column });
        state([framed(RUN, P, 1, 4711), framed(G(4), P, 2, 4712), row(G(2), { cwd: B, source: 'cockpit', open: 'inCockpit', state: 'working', pid: 4713 })],
          { folders: [folder(P), folder(B)], frame: { maxColumns: 3, columns: [RUN, G(4)] } });
        tabT.fire('click', { detail: 1 });
        tstate(TASKS());
        rowEl('side').fire('click', { detail: 1 });
        const taskKeys = () => keys().filter(k => k.startsWith('t:'));
        eq(taskKeys(), ['t:a0000002', 't:a0000001'], 'Nebeneinander mit einem Ordner');
        byId('central-tasks-list-scroll').fire('pointerenter');
        state([framed(RUN, P, 1, 4711), framed(G(4), P, 2, 4712), framed(G(2), B, 3, 4713)],
          { folders: [folder(P), folder(B)], frame: { maxColumns: 3, columns: [RUN, G(4), G(2)] } });
        eq([chipTexts(), taskKeys()], [['Nebeneinander, 2 Ordner'], ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001']],
          'Spalte dazu (Schlüssel bleibt „side“): sofort G4 a, nicht hinten angehängt');
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('r9', 'error', { seen: false }), ...t.runs] } : t)));
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000002', 't:a0000001'], 'neue Daten bei gleichem Umfang: gehalten');
        byId('central-tasks-list-scroll').fire('pointerleave');
        eq(taskKeys(), ['t:a0000004', 't:a0000003', 't:a0000001', 't:a0000002'], 'nach dem Verlassen: G4 a');
        onlyAllowed();
        """);

    [Fact]   // kein open-file/reveal-file aus dem Bereich, open-link nur für http(s); Claudes Texte nur als Text bzw. über markdown-dom.js
    public void Quelltext_des_Bereichs_ohne_Dateien_und_ohne_HTML()
    {
        foreach (var path in Directory.GetFiles(JsModule.Root, "central-tasks*.js"))
        {
            var raw = File.ReadAllText(path);
            var code = System.Text.RegularExpressions.Regex.Replace(raw, @"^\s*//[^\n]*", "", System.Text.RegularExpressions.RegexOptions.Multiline);
            code = System.Text.RegularExpressions.Regex.Replace(code, @"/\*.*?\*/", "", System.Text.RegularExpressions.RegexOptions.Singleline);
            var name = Path.GetFileName(path);
            // Der Bereich schickt open-link nie selbst: Links aus Claudes Ergebnis gehen über den Baustein der Seite
            // (createDetailMarkdownDom → openLink in tasks-page.js), der unten geprüft wird. Eigene Schlüssel der Zeilen gibt es nicht.
            foreach (var bad in new[] { "'open-file'", "'reveal-file'", "\"open-file\"", "\"reveal-file\"", "'open-link'", "\"open-link\"", "innerHTML",
                                        "outerHTML", "insertAdjacentHTML", "document.write", "DOMParser", "createContextualFragment", "srcdoc", "scrollIntoView",
                                        "[trwm]" })
                Assert.False(code.Contains(bad, StringComparison.Ordinal), $"{name}: „{bad}“");
        }
        // Die einzige Stelle, die open-link schickt (tasks-page.js, openLink): nur nach dem Test auf http(s), sonst der Hinweis.
        var page = File.ReadAllText(Path.Combine(JsModule.Root, "tasks-page.js"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(page, "'open-link'"));
        var start = page.IndexOf("function openLink(info) {", StringComparison.Ordinal);
        Assert.True(start >= 0, "openLink in tasks-page.js");
        var body = page[start..page.IndexOf("\n  }\n", start, StringComparison.Ordinal)];
        Assert.Matches(@"if \(info\.kind === 'web' && /\^https\?:/i\.test\(info\.target\)\) \{\s*send\('open-link', \{ uri: info\.target \}\);\s*return;\s*\}\s*notify\.notice\(say\.fileLink\);", body);
        Assert.Contains("createDetailMarkdownDom(markdownit, { prism, onLink: info => openLink(info), log, webSchemes: ['http', 'https'] })", page, StringComparison.Ordinal);
        var view = File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks-view.js"));
        Assert.Contains("ctx.markdown.prepare(", view, StringComparison.Ordinal);   // das Ergebnis nur über markdown-dom.js (createDetailMarkdownDom)
        Assert.DoesNotMatch("[\uE000-\uF8FF]", view + File.ReadAllText(Path.Combine(JsModule.Root, "central-tasks.js")));
    }

    [Fact]   // Artefakt-Link im Ergebnis eines Laufs – auch bei eingeschalteter Anzeige immer open-link, kein Satz, kein Knopf
    public void Artefakt_Link_im_Ergebnis_eines_Laufs_geht_immer_als_open_link() => CheckWithMarkdown("""
        open({ markdownit });
        config({}, { sidebar: { artifactsInApp: true, tasksMcp: false } });
        projects();
        host('central-artifacts', { entries: [{ key: 'k-1', url: 'https://claude.ai/artifact/k-1', title: 'Bericht', kind: 'page', typeTitle: null, version: null,
          deleted: false, first: null, last: null, refCount: 1, aliases: [], refs: [{ at: loc(21, '02:03'), change: 'created', cwd: P, session: RUN, agent: false,
          version: null }] }], sessions: [{ id: RUN, title: 'Läuft in Alpha', cwd: P }], failed: false, truncated: false });
        tabT.fire('click', { detail: 1 });
        tstate(TASKS());
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowRight');
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        host('task-run-detail', det('a0000001', '20261021-0200', 'done', {
          resultText: 'Siehe [Bericht](https://claude.ai/artifact/k-1) und [Neu](https://claude.ai/artifact/neu).' }));
        const links = walk(tdetail, n => n.className && n.className.split(' ').includes('md-link'));
        let before = sent().length;
        links[0].fire('click', { detail: 1 });
        links[1].fire('click', { detail: 1 });
        eq([sent().slice(before), toastTexts().length, byClass(toasts, 'banner__action').length],
          [[{ type: 'open-link', uri: 'https://claude.ai/artifact/k-1' }, { type: 'open-link', uri: 'https://claude.ai/artifact/neu' }], 0, 0],
          'bekannt wie unbekannt: open-link an den Host (er öffnet in der Anzeige), kein Hinweis');
        onlyAllowed();
        """);

    private const string DenialPage = """
        showTasks();
        tstate(TASKS().map(t => (t.id === 'a0000001' ? { ...t, runs: [run('20261021-0200', 'toolDenied', { seen: false })] } : t)));
        trow('r:a0000001:20261021-0200').fire('click', { detail: 1 });
        const CD = { tool: 'Bash', detail: 'cd x', command: 'cd "C:/x/sub" && pwd\nls', rules: [], folderChange: true, suggestion: null };
        const NPM = { tool: 'Bash', detail: 'npm', command: 'npm run build && npx tsc', rules: ['Bash(npm *)', 'Bash(npx *)'], folderChange: false, suggestion: 'Bash(npm *)' };
        const cls = (root, c) => walk(root, n => n.className.split(' ').includes(c));
        const hintBox = () => cls(tdetail, 'wb-tarea__hint')[0] ?? null;

        """;

    [Fact]
    public void Detail_zeigt_Hinweis_und_kopiert() => CheckDetail(DenialPage + """
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [CD, NPM], folderHint: 'Bitte den Auftrag anpassen.\nZweite Zeile.' }));
        eq(cls(tdetail, 'wb-tarea__dcmd').map(n => [n.tagName, n.textContent]), [['PRE', 'cd "C:/x/sub" && pwd\nls'], ['PRE', 'npm run build && npx tsc']], 'ganzer Befehl als Text im pre');
        eq(cls(tdetail, 'wb-tarea__ddetail').length, 0, 'mit Befehl kein Zielwort');
        eq(cls(tdetail, 'wb-tarea__drule').map(n => [n.textContent, cls(n, 'wb-tarea__code').map(c => c.textContent), n.className.includes('--none')]),
          [[taskRulesTexts.denial.folderNone, [], true], ['Vorschläge: Bash(npm *), Bash(npx *)', ['Bash(npm *)', 'Bash(npx *)'], false]],
          'Regeln je Teil; ohne Regel „Kein enger Vorschlag“ (Task 14, P4) ohne code');
        const box = hintBox();
        eq([box.getAttribute('role'), text(box, 'wb-tarea__hinttitle'), text(box, 'wb-tarea__hinttext')],
          ['note', 'Auftrag anpassen statt erlauben', taskRulesTexts.denial.hintBody],
          'Kasten mit dem Satz denial.hintBody (Task 14)');
        eq(walk(box, n => n.tagName === 'PRE').map(n => n.textContent), ['Bitte den Auftrag anpassen.\nZweite Zeile.'], 'Hinweis ansehen: der Text im pre');
        const copy = walk(box, n => n.tagName === 'BUTTON')[0];
        eq(copy.textContent, 'Hinweis kopieren', 'Knopf');
        copy.fire('click', { detail: 1 });
        eq([last('clipboard-write'), copy.textContent], [{ type: 'clipboard-write', text: 'Bitte den Auftrag anpassen.\nZweite Zeile.' }, 'Kopiert'], 'sendet den Hinweis, „Kopiert“');
        advance(1999);
        eq(copy.textContent, 'Kopiert', 'vor 2000 ms');
        advance(1);
        eq(copy.textContent, 'Hinweis kopieren', 'nach 2000 ms zurück');
        eq(count('clipboard-write'), 1, 'genau eine Nachricht');
        onlyAllowed();
        """);

    [Fact]   // Zeilen der Ablehnung im Knoten .wb-tarea__denial (breiter, trotz Regel, Begründung als Text, lang=en)
    public void Detail_zeigt_Konnektor_und_Begruendung() => CheckDetail(DenialPage + """
        const D = taskRulesTexts.denial;
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ ...NPM, broadRules: ['Bash'], coveredBy: 'Bash(*)', connector: true, reason: '<b>x</b>', reasonType: 'rule' }] }));
        const li = cls(tdetail, 'wb-tarea__denial')[0];
        const lines = cls(li, 'wb-tarea__dnoteline');
        eq(lines.map(n => n.className.split(' ').filter(c => c.startsWith('wb-tarea__dnoteline--'))), [['wb-tarea__dnoteline--broader'], ['wb-tarea__dnoteline--covered'], ['wb-tarea__dnoteline--reason']], 'Klassen in fester Folge');
        eq(lines.map(n => n.textContent.replace(/[\uE000-\uF8FF]/g, '')), [D.broader + 'Bash', D.covered({ rule: 'Bash(*)' }) + ' ' + D.coveredConnector, D.reason + '<b>x</b>'], 'Texte');
        eq(cls(lines[0], 'wb-tarea__code').map(n => n.textContent), ['Bash'], 'Regel in code');
        const why = cls(li, 'wb-tarea__dreason')[0];
        eq([why.textContent, why.getAttribute('lang'), walk(li, n => n.tagName === 'B').length], ['<b>x</b>', 'en', 0], 'Begründung nur Text, lang=en');
        eq(cls(lines[1], 'wb-icon').length, 1, 'Symbol vorweg');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ ...NPM, connector: true }] }));
        eq(cls(tdetail, 'wb-tarea__dnoteline').map(n => [n.className.includes('--connector'), n.textContent.replace(/[\uE000-\uF8FF]/g, '')]), [[true, D.connector]], 'Konnektor allein');
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [NPM, CD] }));
        eq(cls(tdetail, 'wb-tarea__dnoteline').length, 0, 'alte Form: keine Zeilen');
        """);

    [Fact]
    public void Detail_ohne_Hinweis_kein_Kasten() => CheckDetail(DenialPage + """
        host('task-run-detail', det('a0000001', '20261021-0200', 'toolDenied', { denials: [{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }] }));
        eq([hintBox(), cls(tdetail, 'wb-tarea__dcmd').length, text(tdetail, 'wb-tarea__ddetail'), text(tdetail, 'wb-tarea__drule')],
          [null, 0, 'example.com', 'Vorschlag: WebFetch(domain:example.com)'], 'alte Form: Ziel, ein Vorschlag, kein Kasten');
        eq(count('clipboard-write'), 0, 'nichts gesendet');
        """);
}
