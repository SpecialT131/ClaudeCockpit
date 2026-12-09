// CentralTasksPlanTests.cs – Tests des Fahrplans im Bereich „Aufgaben“ der Zentrale
// Zweck: prüft die reine Rechnung planView(tasks, nowMs, widthPx) – 48 Stunden mit „jetzt“ in der Mitte, Achse alle 6 h in Ortszeit
//        (Mitternacht mit Wochentag), Striche der Läufe mit Symbol bei Problemen (überdeckte entfallen von links nach rechts),
//        laufender Lauf als Balken bis „jetzt“, nur der nächste Termin je aktiver Aufgabe in den nächsten 24 h, Beschriftung nur der
//        nächsten drei linksbündig ohne Überdeckung, Ringe enger als 12 px als Zahl, der Satz für Bildschirmleser und der leere
//        Fahrplan – und den Fahrplan im Bereich über central-page.js im Schein-DOM: dieselben Aufgaben wie die Liste (Umfang,
//        Filter, Suche), Klick wählt und klappt auf (Fokus in die Liste; ein Doppelklick fordert das Detail einmal an), kein
//        Tab-Halt (role="img" mit dem Satz), der Minutentakt nur gezeigt, bei aktiver und nicht minimierter Zentrale, ohne Wirkung
//        bei offenem Formular und offener Rückfrage, leere Karte beim Laden, verborgen mit dem leeren Zustand über die ganze
//        Breite. Die Containerabfrage unter 640 px prüft PageMarkupTests.Central.cs. Zeitzone der Engine Europe/Berlin; die Uhr
//        steht am Mittwoch, 21.10.2026, 12:10 Ortszeit.
//        kurzer Lauf in der laufenden Minute bei „jetzt“, Achse bei Zeitumstellung um Mitternacht, Ringe mit Zahl ohne Überdeckung, „+‹n›“,
//        rechtsbündige Beschriftung am Rand, jüngstes Symbol bleibt, Balken bis „jetzt“ mindestens 8 px,
//        „und ‹n› weitere“, Takt ruht ohne Breite, shownTasks() als Quelle des Fahrplans, Regeln an einer Stelle.
// Stand: 2026-11-23
namespace ClaudeCockpit.App.JsTests;

public sealed class CentralTasksPlanTests
{
    private static void Pure(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks-plan.js").Check(Data + body);

    private static void Check(string body) =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-page.js", "central-detail.js", "bridge.js", "central-areas.js",
            "central-tasks.js")
            .Check(AgentWindowDom.FakeDom + CentralDom.Build + CentralDom.Rig + CentralTasksTests.Rig + PlanRig + body);

    /// <summary>Uhr und Daten wie vom Host; W = 960 px heißt 20 px je Stunde, „jetzt“ bei 480.</summary>
    private const string Data = """
        const NOW = Date.parse('2026-10-21T10:10:00Z');   // Mittwoch, 12:10 in Berlin
        const W = 960;
        const H = 3600000;
        const loc = (day, hm) => `2026-10-${day}T${hm}:00+02:00`;
        const at = ms => new Date(ms).toISOString();
        const X = iso => Math.round(((Date.parse(iso) - NOW) / H * 20 + 480) * 10) / 10;
        const task = (id, f = {}) => ({ id, name: 'Aufgabe ' + id, prompt: 'Tu etwas', folder: 'C:\\Projekte\\Alpha', active: true, needsReview: false,
          claudeChangedAt: null, describe: 'täglich', nextRuns: [], runs: [], toastOnDone: false, ...f });
        const run = (runId, state, started, f = {}) => ({ runId, state, scheduled: null, started, ended: null, summary: '', seen: true, ...f });

        """;

    /// <summary>Fahrplan im Bereich (nach CentralTasksTests.Rig): Karte, Marken, Aufgaben im Fahrplan und in der Liste.</summary>
    private const string PlanRig = """
        const plan = () => byId('central-tasks-plan');
        const pslot = byId('central-tasks-plan-slot');
        const pmarks = cls => (plan() ? walk(plan(), n => n.className.split(' ').includes(cls)) : []);
        const ptasks = () => [...new Set(walk(plan(), n => n.dataset.task !== undefined).map(n => n.dataset.task))].sort();
        const listTasks = () => keys().filter(k => k.startsWith('t:')).map(k => k.slice(2)).sort();
        const left = node => node.style.getPropertyValue('left');
        const showPlan = () => {
          showTasks();
          plan().clientWidth = 992;   // Innenabstand 2 × 16 px: 960 px für die Achse
        };

        """;

    // ---------- Rechnung (rein) ----------

    [Fact]   // 4.4: Achse von jetzt − 24 h bis jetzt + 24 h, „jetzt“ in der Mitte, alle 6 h die Uhrzeit (Ortszeit), Mitternacht mit Wochentag
    public void planView_48_Stunden_jetzt_in_der_Mitte_Achse_alle_6h_Mitternacht_mit_Wochentag() => Pure("""
        const v = planView([], NOW, W);
        eq(v.ticks, [{ x: 116.7, label: '18:00' }, { x: 236.7, label: 'Mi 00:00' }, { x: 356.7, label: '06:00' }, { x: 596.7, label: '18:00' },
          { x: 716.7, label: 'Do 00:00' }, { x: 836.7, label: '06:00' }],
          'alle 6 h zur vollen Ortsstunde; Mi 12:00 neben „jetzt“ und Do 12:00 über dem rechten Rand entfallen');
        const edges = planView([task('a0000001', { runs: [run('r1', 'done', at(NOW - 24 * H)), run('r2', 'done', at(NOW - 24 * H - 60000)),
          run('r3', 'done', at(NOW))], nextRuns: [at(NOW + 24 * H)] })], NOW, W);
        eq([edges.past.map(p => [p.runId, p.x]), edges.future.map(f => f.x)], [[['r1', 0], ['r3', 480]], [960]],
          'links genau jetzt − 24 h, „jetzt“ bei der halben Breite, rechts genau jetzt + 24 h; älter als 24 h fällt weg');
        eq(planView([], NOW, 1440).ticks.map(t => [t.x, t.label]).slice(0, 2), [[175, '18:00'], [355, 'Mi 00:00']], 'die Breite in px ist ein Parameter');
        // Zur Winterzeit (So 25.10.2026, 03:00 → 02:00): die Achse bleibt in Ortszeit, die Stunden rechnen echt.
        const autumn = Date.parse('2026-10-25T10:00:00Z');   // So 11:00 MEZ
        eq(planView([], autumn, W).ticks.map(t => t.label), ['18:00', 'So 00:00', '06:00', '18:00', 'Mo 00:00', '06:00'],
          'Mitternacht mit Wochentag auch über die Zeitumstellung');
        eq(planView([], autumn, W).ticks.map(t => t.x).slice(0, 3), [120, 240, 380],
          'So 00:00 MESZ liegt 12 echte Stunden vor 11:00 MEZ (die Nacht hat eine Stunde mehr), 06:00 MEZ 5 Stunden');
        """);

    [Fact]   // fällt eine Stunde der Achse aus (Umstellung um Mitternacht, America/Santiago), verschiebt das die folgenden nicht
    public void planView_Achse_bei_Zeitumstellung_um_Mitternacht() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("America/Santiago"), "central-tasks-plan.js").Check(Data + """
        eq(new Date(2026, 8, 6, 0).getHours() !== 0, true, 'Vorbedingung: So 06.09.2026 00:00 gibt es in Santiago nicht (Jint löst die Lücke auf 23:00 des Vortags auf, Browser auf 01:00)');
        const now = new Date(2026, 8, 6, 12).getTime();
        const ticks = planView([], now, W).ticks;
        eq(ticks.every(t => /^(\d\d|[A-Z][a-z] \d\d):00$/.test(t.label) && ['00', '06', '12', '18'].includes(t.label.slice(-5, -3))), true,
          'nur volle Stunden 00, 06, 12, 18 (Ortszeit): ' + ticks.map(t => t.label).join(' | '));
        eq(ticks.every(t => { const d = new Date(now - 24 * H + t.x / W * 48 * H); return t.label.endsWith(`${String(d.getHours()).padStart(2, '0')}:00`); }), true,
          'jede Uhrzeit steht an ihrer Stelle der Achse');
        eq(ticks.some(t => t.label === 'Mo 00:00'), true, 'die Mitternacht danach mit Wochentag');
        """);

    [Fact]   // ein kurzer Lauf, der nach der vollen Minute startete und schon endete, steht bei „jetzt“
    public void planView_kurzer_Lauf_in_der_laufenden_Minute_bei_jetzt() => Pure("""
        const v = planView([task('a0000001', { name: 'Kurz', runs: [run('r1', 'toolDenied', at(NOW + 30000)), run('r0', 'done', at(NOW - 24 * H - 1000))] })],
          NOW, W);
        eq([v.past.map(p => [p.runId, p.x, p.icon]), v.empty, v.label],
          [[['r1', 480, '\uE72E']], false, 'Fahrplan. Letzte 24 Stunden: 1 Lauf, davon 1 Werkzeug abgelehnt. Keine Termine in den nächsten 24 Stunden.'],
          'Start 30 s nach der gezeichneten Minute: Strich bei „jetzt“; nur älter als 24 h fällt weg');
        """);

    [Fact]   // Strich je Lauf in der Farbe seines Zustands; Symbol nur bei Problemen; überdeckte Symbole entfallen von links – das jüngste bleibt
    public void planView_Symbole_die_sich_ueberdecken_fallen_von_links() => Pure("""
        const t = task('a0000001', { name: 'Nachtbuild', runs: [
          run('r6', 'error', loc(21, '02:50')),
          run('r5', 'quotaExhausted', loc(21, '02:45')),
          run('r4', 'done', loc(21, '02:40')),
          run('r3', 'timeLimit', loc(21, '02:30')),
          run('r2', 'toolDenied', loc(21, '02:00')),
          run('r1', 'neuerZustand', loc(21, '06:00')),
          run('r0', 'stopped', loc(21, '08:00')),
          run('w1', 'waiting', null),
          run('x1', 'done', null),
          run('old', 'error', loc(20, '11:00')),
        ] });
        const v = planView([t], NOW, W);
        eq(v.past.map(p => [p.runId, p.x, p.tone, p.icon]), [
          ['r2', X(loc(21, '02:00')), 'warn', '\uE72E'],
          ['r3', X(loc(21, '02:30')), 'warn', null],
          ['r4', X(loc(21, '02:40')), 'done', null],
          ['r5', X(loc(21, '02:45')), 'warn', null],
          ['r6', X(loc(21, '02:50')), 'error', '\uEA39'],
          ['r1', X(loc(21, '06:00')), 'unknown', '\uE9CE'],
          ['r0', X(loc(21, '08:00')), 'ended', null]],
          'von rechts (R9-4): 02:50 (jüngstes der Gruppe) bleibt, 02:45 und 02:30 (näher als 14 px) entfallen, 02:00 (16,7 px) bleibt; fertig und gestoppt ohne Symbol');
        eq([v.past[0].title, v.past[1].title, v.past[5].title], ['Nachtbuild – Werkzeug abgelehnt – heute 02:00', 'Nachtbuild – Zeitlimit – heute 02:30',
          'Nachtbuild – unbekannt (neuerZustand) – heute 06:00'], 'der Strich bleibt; Tooltip nennt Zustand und Zeit');
        eq(v.past.every(p => p.taskId === 'a0000001'), true, 'Aufgabe am Strich');
        """);

    [Fact]   // 4.4: ein laufender Lauf ist ein Balken vom Start bis „jetzt“ (kein Strich, kein Drehen)
    public void planView_laufender_Lauf_als_Balken_bis_jetzt() => Pure("""
        const v = planView([task('a0000003', { name: 'Links prüfen', runs: [run('r9', 'running', loc(21, '11:10')), run('r8', 'done', loc(21, '10:00'))] }),
          task('a0000004', { name: 'Lang', runs: [run('r7', 'running', loc(19, '23:50'))] }),
          task('a0000005', { name: 'Uhr vor', runs: [run('r6', 'running', at(NOW + 5 * 60000))] })], NOW, W);
        eq(v.running, [
          { x0: 460, x1: 480, title: 'Links prüfen – läuft seit 11:10', taskId: 'a0000003', runId: 'r9' },
          { x0: 0, x1: 480, title: 'Lang – läuft seit Mo 19.10. 23:50', taskId: 'a0000004', runId: 'r7' },
          { x0: 472, x1: 480, title: 'Uhr vor – läuft seit 12:15', taskId: 'a0000005', runId: 'r6' }],
          'Start bis jetzt; älter als 24 h am linken Rand; mindestens 8 px lang, nach links (UX K4): ein Start nach „jetzt“ (Uhren) endet an „jetzt“');
        eq(planView([task('a0000006', { runs: [run('r5', 'running', at(NOW - 5 * 60000))] })], NOW, W).running[0].x0, 472, 'eben gestartet: 8 px bis „jetzt“');
        eq(v.past.map(p => p.runId), ['r8'], 'der laufende Lauf ist kein Strich');
        """);

    [Fact]   // 4.4: je gezeigter aktiver Aufgabe nur ihr nächster Termin (nextRuns[0]), nur in den nächsten 24 h
    public void planView_nur_naechster_Termin_je_aktiver_Aufgabe_in_24h() => Pure("""
        const v = planView([
          task('a0000001', { name: 'Stündlich', nextRuns: [loc(21, '13:00'), loc(21, '14:00'), loc(21, '15:00')] }),
          task('a0000002', { name: 'Pausiert', active: false, nextRuns: [loc(21, '16:00')] }),
          task('a0000003', { name: 'Prüfen', active: false, needsReview: true, nextRuns: [loc(21, '16:30')] }),
          task('a0000004', { name: 'Übermorgen', nextRuns: [loc(22, '13:00')] }),
          task('a0000005', { name: 'Unlesbar zuerst', nextRuns: ['bald', loc(21, '20:00')] }),
          task('a0000006', { name: 'Gerade fällig', nextRuns: [at(NOW - 30000)] }),
          task('a0000007', { name: 'Längst vorbei', nextRuns: [loc(21, '11:00')] }),
          task('a0000008', { name: 'Von Hand', nextRuns: [] }),
        ], NOW, W);
        eq(v.future.map(f => [f.taskId, f.x]), [['a0000006', 480], ['a0000001', X(loc(21, '13:00'))], ['a0000005', X(loc(21, '20:00'))]],
          'stündlich nur ein Ring; pausiert, „bitte prüfen“, über 24 h und von Hand ohne Ring; unlesbare übergangen; eben fällig bei „jetzt“, länger vorbei nicht');
        eq(v.future.map(f => [f.title, f.count]), [['Gerade fällig – nächster Lauf heute 12:09', 1], ['Stündlich – nächster Lauf heute 13:00', 1],
          ['Unlesbar zuerst – nächster Lauf heute 20:00', 1]], 'Tooltip „‹Aufgabe› – nächster Lauf ‹Zeit›“');
        """);

    [Fact]   // 4.4: Uhrzeit und Name nur für die nächsten drei, linksbündig am Ring, wenn sie sich nicht überdecken (10 px), sonst nur der Ring
    public void planView_Beschriftung_nur_die_naechsten_drei_linksbuendig_ohne_Ueberdeckung() => Pure("""
        const v = planView([
          task('a0000001', { name: 'Bericht', nextRuns: [loc(21, '13:00')] }),
          task('a0000002', { name: 'Gleich danach', nextRuns: [loc(21, '14:00')] }),
          task('a0000003', { name: 'Wochenrückblick schreiben', nextRuns: [loc(21, '20:00')] }),
          task('a0000004', { name: 'Vierter', nextRuns: [loc(22, '01:00')] }),
        ], NOW, W);
        eq(v.future.map(f => [f.taskId, f.label, f.name, f.align]), [['a0000001', '13:00', 'Bericht', 'start'], ['a0000002', null, null, null],
          ['a0000003', '20:00', 'Wochenrückblick s…', 'start'], ['a0000004', null, null, null]],
          'die zweite überdeckte die erste (sie beginnt 5 px links am Ring), die vierte zählt nicht mehr; Name höchstens 18 Zeichen mit „…“');
        eq(v.future[2].name.length, 18, 'höchstens 18 Zeichen');
        const edge = planView([task('a0000005', { name: 'Nachtbuild und Tests', nextRuns: [loc(22, '11:30')] })], NOW, W);
        eq([edge.future[0].label, edge.future[0].name, edge.future[0].align], ['11:30', 'Nachtbuild und Te…', 'end'],
          'UX K2: passt sie nicht vor den rechten Rand, endet sie rechtsbündig 5 px rechts vom Ring');
        const near = planView([task('a0000006', { name: 'Kurz', nextRuns: [loc(22, '09:00')] })], NOW, W);
        eq([near.future[0].label, near.future[0].name, near.future[0].align], ['09:00', 'Kurz', 'start'], 'kurz genug, um linksbündig zu passen');
        const narrow = planView([task('a0000005', { name: 'Nachtbuild und Tests', nextRuns: [loc(22, '11:30')] })], NOW, 300);
        eq([narrow.future[0].label, narrow.future[0].align], [null, null], 'rechtsbündig nur, wenn sie rechts von „jetzt“ (10 px nach dem Wort) beginnt');
        const after = planView([task('a0000001', { name: 'Wochenrückblick schreiben', nextRuns: [loc(22, '02:00')] }),
          task('a0000002', { name: 'Nachtbuild und Tests', nextRuns: [loc(22, '11:30')] })], NOW, W);
        eq(after.future.map(f => [f.label, f.align]), [['02:00', 'start'], [null, null]], 'auch rechtsbündig nie über die vorige Beschriftung');
        const icon = planView([task('a0000007', { name: 'Fehler eben', runs: [run('r1', 'error', loc(21, '12:08'))], nextRuns: [loc(21, '12:20')] })], NOW, W);
        eq([icon.past[0].icon, icon.future[0].label], ['\uEA39', null], 'ein Symbol links an „jetzt“ ist ein Hindernis für die Beschriftung');
        """);

    [Fact]   // 4.4: liegen Ringe enger als 12 px, wird daraus ein Ring mit der Zahl
    public void planView_Ringe_enger_als_12px_als_Zahl() => Pure("""
        const v = planView([
          task('a0000004', { name: 'D', nextRuns: [loc(21, '18:00')] }),
          task('a0000002', { name: 'B', nextRuns: [loc(21, '17:15')] }),
          task('a0000001', { name: 'A', nextRuns: [loc(21, '17:00')] }),
          task('a0000003', { name: 'C', nextRuns: [loc(21, '17:30')] }),
          task('a0000006', { name: 'F', nextRuns: [loc(21, '21:00')] }),
          task('a0000005', { name: 'E', nextRuns: [loc(21, '21:00')] }),
        ], NOW, W);
        eq(v.future.map(f => [f.taskId, f.count, f.x]), [['a0000001', 3, X(loc(21, '17:00'))], ['a0000004', 1, X(loc(21, '18:00'))],
          ['a0000005', 2, X(loc(21, '21:00'))]],
          'enger als 12 px zum Ring der Gruppe: 17:00, 17:15 (5 px), 17:30 (10 px) ein Ring; 18:00 (20 px vom Ring) eigener Ring; 21:00 zweimal');
        eq(v.future[0].title, 'A – nächster Lauf heute 17:00\nB – nächster Lauf heute 17:15\nC – nächster Lauf heute 17:30', 'Tooltip nennt alle');
        const half = f => (f.count === 1 ? 5 : Math.max(16, String(f.count).length * 6 + 10) / 2);
        const apart = list => list.every((f, i) => i === 0 || f.x - list[i - 1].x >= Math.max(12, half(list[i - 1]) + half(f) + 2));
        eq(apart(v.future), true, 'gezeigte Ringe liegen nie enger als 12 px und überdecken sich nie (mit Zahl 16 px breit)');
        eq([v.future[0].label, v.future[0].name, v.future[0].more, v.future[1].label, v.future[2].label, v.future[2].name, v.future[2].more],
          ['17:00', 'A', '+2', null, '21:00', 'E', '+1'], 'beschriftet mit dem ersten und „+‹n›“ für die übrigen (UX K1); 18:00 überdeckte die erste Beschriftung');
        eq(v.future[1].more, null, 'ein Ring ohne Zahl ohne Zusatz');
        const chain = planView(Array.from({ length: 8 }, (_, i) => task(`b000000${i}`, { name: `K${i}`, nextRuns: [at(NOW + (5 + i * 30) * 60000)] })), NOW, W);
        eq(chain.future.map(f => f.count), [2, 2, 2, 2], 'alle 10 px ein Termin: Paare statt einer wandernden Kette');
        // Code K-3: Ringe mit Zahl sind 16 px breit – eine neue Gruppe, die den vorigen Ring berührte, geht in ihm auf.
        const k3 = planView([task('c0000001', { name: 'A', nextRuns: [loc(21, '17:00')] }), task('c0000002', { name: 'B', nextRuns: [loc(21, '17:35')] }),
          task('c0000003', { name: 'C', nextRuns: [loc(21, '17:36')] }), task('c0000004', { name: 'D', nextRuns: [loc(21, '18:11')] })], NOW, W);
        eq([k3.future.map(f => [f.taskId, f.count, f.x]), apart(k3.future)], [[['c0000001', 3, X(loc(21, '17:00'))], ['c0000004', 1, X(loc(21, '18:11'))]], true],
          'Beispiel des Reviews: statt zweier Ringe „2“ im Abstand 12 px ein Ring „3“, der nächste ohne Überdeckung');
        const many = planView([...Array.from({ length: 12 }, (_, i) => task(`d00000${String(i).padStart(2, '0')}`, { name: `M${i}`, nextRuns: [loc(21, '17:00')] })),
          task('d0000099', { name: 'Z', nextRuns: [loc(21, '17:45')] })], NOW, W);
        eq([many.future.map(f => f.count), apart(many.future)], [[13], true], 'zweistellige Zahl (Pille, UX K5): breiter, der Termin 15 px weiter geht darin auf');
        """);

    [Fact]   // 4.4: role="img" mit einem Satz als aria-label (kein Live-Bereich)
    public void planView_Satz_fuer_Bildschirmleser_nach_4_4() => Pure("""
        const v = planView([
          task('a0000001', { name: 'Nachtbuild und Tests', runs: [run('r1', 'toolDenied', loc(21, '02:00'))], nextRuns: [loc(22, '02:00')] }),
          task('a0000002', { name: 'Morgendlicher Bericht', runs: [run('r2', 'done', loc(21, '07:30')), run('r3', 'done', loc(20, '18:00'))],
            nextRuns: [loc(22, '13:00')] }),
          task('a0000003', { name: 'Kontingent', runs: [run('r4', 'quotaExhausted', loc(21, '09:00')), run('r5', 'done', loc(21, '11:00'))] }),
          task('a0000004', { name: 'Links der Homepage prüfen', runs: [run('r6', 'running', loc(21, '12:05'))], nextRuns: [loc(21, '18:00')] }),
          task('a0000005', { name: 'Wochenrückblick schreiben', nextRuns: [loc(21, '17:00')] }),
        ], NOW, W);
        eq(v.label, 'Fahrplan. Letzte 24 Stunden: 6 Läufe, davon 1 Werkzeug abgelehnt, 1 Kontingent erschöpft, 1 läuft. Nächste Läufe: heute 17:00 '
          + 'Wochenrückblick schreiben, heute 18:00 Links der Homepage prüfen, morgen 02:00 Nachtbuild und Tests.', 'Satz wie in 4.4');
        const one = planView([task('a0000001', { name: 'A', runs: [run('r1', 'done', loc(21, '02:00'))], nextRuns: [loc(21, '17:00')] })], NOW, W);
        eq(one.label, 'Fahrplan. Letzte 24 Stunden: 1 Lauf. Nächster Lauf: heute 17:00 A.', 'Einzahl, ohne „davon“');
        const errors = planView([task('a0000001', { name: 'A', runs: [run('r1', 'error', loc(21, '02:00')), run('r2', 'error', loc(21, '03:00')),
          run('r3', 'neu', loc(21, '04:00'))] })], NOW, W);
        eq(errors.label, 'Fahrplan. Letzte 24 Stunden: 3 Läufe, davon 2 Fehler, 1 unbekannt (neu). Keine Termine in den nächsten 24 Stunden.',
          'gleiche Zustände gezählt, Folge der Zustände nach 4.12, Unbekanntes zuletzt; ohne Termine');
        const future = planView([task('a0000001', { name: 'B', nextRuns: [loc(22, '07:00')] })], NOW, W);
        eq(future.label, 'Fahrplan. Letzte 24 Stunden: keine Läufe. Nächster Lauf: morgen 07:00 B.', 'ohne Läufe');
        const more = planView(Array.from({ length: 5 }, (_, i) => task(`c000000${i}`, { name: `T${i}`, nextRuns: [at(NOW + (i + 1) * H)] })), NOW, W);
        eq(more.label, 'Fahrplan. Letzte 24 Stunden: keine Läufe. Nächste Läufe: heute 13:10 T0, heute 14:10 T1, heute 15:10 T2 und 2 weitere.',
          'UX K6: weitere Termine als „und ‹n› weitere“ (wie die Leiste in 4.3)');
        """);

    [Fact]   // 4.4: leer – Satz in der Mitte, Achse bleibt
    public void planView_leer() => Pure("""
        const empty = 'Fahrplan. Keine Läufe in den letzten 24 Stunden und keine Termine in den nächsten 24 Stunden.';
        const v = planView([], NOW, W);
        eq([v.empty, v.label, v.past, v.running, v.future, v.ticks.length], [true, empty, [], [], [], 6], 'leer: Satz, Achse bleibt');
        const quiet = planView([task('a0000001', { active: false, nextRuns: [loc(21, '17:00')], runs: [run('r1', 'done', loc(19, '02:00'))] })], NOW, W);
        eq([quiet.empty, quiet.label], [true, empty], 'pausiert und alte Läufe: leer');
        eq([planView(null, NOW, W).empty, planView([null, { id: '' }, 7], NOW, W).empty, planView(undefined, NOW, 0).ticks], [true, true, []],
          'unbrauchbare Eingaben; ohne Breite keine Achse');
        eq(Object.keys(PLAN_TEXTS), ['title', 'legend', 'now', 'empty'], 'feste Texte');
        eq([PLAN_TEXTS.title, PLAN_TEXTS.legend, PLAN_TEXTS.now, PLAN_TEXTS.empty], ['Fahrplan', 'Striche: Läufe · Ringe: nächster Lauf je Aufgabe', 'jetzt',
          'Keine Läufe in den letzten 24 Stunden und keine Termine in den nächsten 24 Stunden.'], 'Wortlaut aus 9');
        """);

    // ---------- Im Bereich (Schein-DOM über central-page.js) ----------

    [Fact]   // 4.4: dieselben Aufgaben wie die Liste (Umfang, Filter, Suche); jeder tasks-state zeichnet neu
    public void Fahrplan_zeigt_dieselben_Aufgaben_wie_die_Liste() => Check("""
        showPlan();
        tstate(TASKS());
        eq([ptasks(), ptasks().every(id => listTasks().includes(id))], [['a0000001', 'a0000002', 'a0000003'], true],
          'Alle Projekte: Nachtbuild (Strich und Ring), Bericht (Ring), Links prüfen (Balken); nur Aufgaben der Liste');
        eq([pmarks('wb-plan__run').map(left), pmarks('wb-plan__bar').map(left), pmarks('wb-plan__ring').map(left)],
          [['276.7px'], ['472px'], ['576.7px', '756.7px']], 'Lagen in px (der eben gestartete Lauf mindestens 8 px bis „jetzt“, UX K4)');
        eq([pmarks('wb-plan__bar')[0].style.getPropertyValue('width'), pmarks('wb-plan__lab').map(n => n.className)], ['8px', ['wb-plan__lab', 'wb-plan__lab']],
          'Balken endet an „jetzt“; beide Beschriftungen linksbündig');
        rowEl(BK).fire('click', { detail: 1 });
        eq([ptasks(), listTasks()], [['a0000003'], ['a0000003', 'a0000004']], 'Projekt Beta: nur seine Aufgaben');
        rowEl('all').fire('click', { detail: 1 });
        opt('paused').fire('click', { detail: 1 });
        eq([ptasks(), listTasks(), one(plan(), 'wb-plan__empty').hidden], [[], ['a0000004', 'a0000005'], false],
          'Filter „Pausiert“: keine Marken, leerer Fahrplan mit Satz');
        opt('all').fire('click', { detail: 1 });
        tsearch.value = 'bericht';
        tsearch.fire('input');
        eq([ptasks(), listTasks()], [['a0000002'], ['a0000002']], 'Suche: dieselbe Aufgabe');
        tsearch.value = '';
        tsearch.fire('input');
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, nextRuns: [loc(21, '15:00')] } : t)));
        eq(pmarks('wb-plan__ring').map(left), ['536.7px', '756.7px'], 'jeder tasks-state zeichnet neu');
        const nodes = walk(plan(), () => true);
        tstate(TASKS().map(t => (t.id === 'a0000002' ? { ...t, nextRuns: [loc(21, '15:00')] } : t)));
        const again = walk(plan(), () => true);
        eq([again.length, again.every((n, i) => n === nodes[i])], [nodes.length, true], 'gleicher Stand in derselben Minute: der Fahrplan baut nicht neu');
        onlyAllowed();
        """);

    [Fact]   // 4.4, 8: Klick wählt den Lauf bzw. die Aufgabe, klappt sie auf, Fokus in die Liste; Doppelklick wirkt einmal
    public void Fahrplan_Klick_waehlt_und_klappt_auf() => Check("""
        showPlan();
        tstate(TASKS());
        const RUN1 = 'r:a0000001:20261021-0200';
        eq([trow('t:a0000001').getAttribute('aria-expanded'), keys().includes(RUN1)], ['false', false], 'Nachtbuild zugeklappt');
        const ring = pmarks('wb-plan__ring').find(n => n.dataset.task === 'a0000001');
        ring.fire('click', { detail: 1 });
        eq([trow('t:a0000001').getAttribute('aria-selected'), trow('t:a0000001').getAttribute('aria-expanded'), document.activeElement === trow('t:a0000001'),
            keys().includes(RUN1)], ['true', 'true', true, true], 'Ring: Aufgabe gewählt und aufgeklappt, Fokus in der Liste');
        trow('t:a0000001').fire('click', { detail: 1 });
        press(trow('t:a0000001'), 'ArrowLeft');
        eq(trow('t:a0000001').getAttribute('aria-expanded'), 'false', 'zugeklappt von Hand');
        const tick = pmarks('wb-plan__run').find(n => n.dataset.run === '20261021-0200');
        const before = count('task-detail');
        pointerClick(tick, 1);
        pointerClick(tick, 2);
        eq([trow(RUN1) && trow(RUN1).getAttribute('aria-selected'), document.activeElement === trow(RUN1), count('task-detail') - before, last('task-detail')],
          ['true', true, 1, { type: 'task-detail', taskId: 'a0000001', runId: '20261021-0200' }],
          'Strich: der Lauf ist gewählt (die Aufgabe dazu aufgeklappt); ein Doppelklick fordert das Detail nur einmal an');
        pmarks('wb-plan__bar')[0].fire('click', { detail: 1 });
        eq(trow('r:a0000003:20261021-1205').getAttribute('aria-selected'), 'true', 'Balken: der laufende Lauf');
        const lab = pmarks('wb-plan__lab').find(n => n.dataset.task === 'a0000002');
        lab.fire('click', { detail: 1 });
        eq([trow('t:a0000002').getAttribute('aria-selected'), document.activeElement === trow('t:a0000002')], ['true', true], 'auch die Beschriftung wählt');
        eq(types().filter(t => t.startsWith('task-') && t !== 'task-detail'), [], 'ein Klick im Fahrplan startet und ändert nichts');
        onlyAllowed();
        """);

    [Fact]   // 4.4, 8: kein Tab-Halt – die Karte ist role="img" mit dem Satz, ohne fokussierbare Teile
    public void Fahrplan_ohne_Tab_Halt_als_Bild_mit_Satz() => Check("""
        showPlan();
        tstate(TASKS());
        eq([plan().getAttribute('role'), plan().getAttribute('aria-label').startsWith('Fahrplan. Letzte 24 Stunden: 2 Läufe, davon 1 läuft. Nächste Läufe: heute 17:00'),
            plan().getAttribute('aria-live'), pslot.hidden], ['img', true, null, false], 'role="img" mit Satz, kein Live-Bereich');
        eq(walk(plan(), n => n.getAttribute('tabindex') !== null || ['BUTTON', 'A', 'INPUT'].includes(n.tagName)).length, 0, 'keine Tab-Halte');
        eq([text(plan(), 'wb-plan__h'), text(plan(), 'wb-plan__legend'), text(plan(), 'wb-plan__nowl')],
          ['Fahrplan', 'Striche: Läufe · Ringe: nächster Lauf je Aufgabe', 'jetzt'], 'Kopf, Legende, „jetzt“');
        eq([pmarks('wb-plan__run')[0].getAttribute('title'), pmarks('wb-plan__ring')[0].getAttribute('title')],
          ['Nachtbuild und Tests – fertig – heute 02:00', 'Morgendlicher Bericht – nächster Lauf heute 17:00'], 'Tooltips');
        const seen = [];
        byId('central-search').focus();
        for (let i = 0; i < 5; i++) { docKey('F6', 117); seen.push(plan().contains(document.activeElement)); }
        eq(seen, [false, false, false, false, false], 'F6 hält im Fahrplan nicht');
        """);

    [Fact]   // der Fahrplan rückt zur vollen Minute vor – nur gezeigt, bei aktiver und nicht minimierter Zentrale
    public void Fahrplan_Minutentakt_nur_gezeigt_aktiv_und_nicht_minimiert() => Check("""
        open();
        config();
        projects();
        tstate(TASKS());
        eq(pmarks('wb-plan__run').length, 0, 'versteckt: der Fahrplan zeichnet nichts');
        advance(3 * 60000);
        tabT.fire('click', { detail: 1 });
        plan().clientWidth = 992;
        tstate(TASKS());
        const tick = () => left(pmarks('wb-plan__run')[0]);
        eq(tick(), '275.7px', 'gezeigt um 12:13');
        advance(60000);
        eq(tick(), '275.3px', 'zur vollen Minute vorgerückt (12:14)');
        win.fire('blur');
        advance(5 * 60000);
        eq(tick(), '275.3px', 'Zentrale nicht aktiv: steht');
        win.fire('focus');
        eq(tick(), '273.7px', 'zurück: sofort aufgefrischt (12:19)');
        document.visibilityState = 'hidden';
        document.fire('visibilitychange');
        advance(3 * 60000);
        eq(tick(), '273.7px', 'minimiert: steht');
        document.visibilityState = 'visible';
        document.fire('visibilitychange');
        eq(tick(), '272.7px', 'wiederhergestellt: sofort (12:22)');
        tabS.fire('click', { detail: 1 });
        const shown = tick();
        advance(10 * 60000);
        eq(tick(), shown, 'anderer Bereich: steht');
        tabT.fire('click', { detail: 1 });
        eq(tick(), '269.3px', 'wieder gezeigt: aufgefrischt (12:32)');
        """);

    [Fact]   // bei offenem Formular und offener Rückfrage ändert ein Klick im Fahrplan die Wahl nicht (der Kopf ist inert)
    public void Fahrplan_bei_offenem_Formular_und_Rueckfrage_ohne_Wirkung() => Check("""
        showPlan();
        tstate(TASKS());
        trow('t:a0000002').fire('click', { detail: 1 });
        byId('central-tasks-new').fire('click', { detail: 1 });
        eq([byId('central-tasks-split').dataset.form, byId('central-tasks-top').getAttribute('inert')], ['open', ''], 'Formular offen, Kopf samt Fahrplan inert');
        pmarks('wb-plan__ring').find(n => n.dataset.task === 'a0000001').fire('click', { detail: 1 });
        eq([trow('t:a0000001').getAttribute('aria-selected'), byId('central-tasks-split').dataset.form], ['false', 'open'], 'Formular: still verworfen');
        press(byId('tk-f-name'), 'Escape');
        eq([trow('t:a0000002').getAttribute('aria-selected'), trow('t:a0000001').getAttribute('aria-selected')], ['true', 'false'],
          'nach dem Schließen holt nichts die Wahl nach');
        trow('t:a0000002').focus();
        press(trow('t:a0000002'), 'Delete');
        eq(byId('central-tasks-confirm').hidden, false, 'Rückfrage offen');
        pmarks('wb-plan__ring').find(n => n.dataset.task === 'a0000001').fire('click', { detail: 1 });
        eq([trow('t:a0000001').getAttribute('aria-selected'), document.activeElement === byId('central-tasks-confirm-no')], ['false', true],
          'Rückfrage: nichts gewählt, der Fokus bleibt in der Rückfrage');
        onlyAllowed();
        """);

    [Fact]   // 4.11: beim Laden eine leere Karte ohne Satz; mit dem leeren Zustand über die ganze Breite kein Fahrplan
    public void Fahrplan_beim_Laden_und_im_leeren_Zustand() => Check("""
        showPlan();
        eq([pslot.hidden, plan().getAttribute('aria-label'), one(plan(), 'wb-plan__empty').hidden, pmarks('wb-plan__run').length + pmarks('wb-plan__ring').length],
          [false, 'Fahrplan', true, 0], 'lädt: leere Karte ohne Satz');
        tstate([]);
        eq([byId('central-tasks-wide').hidden, pslot.hidden], [false, true], 'keine Aufgaben: leerer Zustand über die ganze Breite, kein Fahrplan');
        tstate(TASKS());
        rowEl('s:' + G(3)).fire('click', { detail: 1 });
        eq([byId('central-tasks-wide').hidden, pslot.hidden], [false, true], 'Sitzung ohne Ordner: kein Fahrplan');
        rowEl('all').fire('click', { detail: 1 });
        eq(pslot.hidden, false, 'wieder da');
        """);

    [Fact]   // ein Stand um 12:10:46 mit einem Lauf von 12:10:01 bis 12:10:45 zeigt den Strich bei „jetzt“
    public void Fahrplan_zeigt_einen_eben_beendeten_Lauf() => Check("""
        showPlan();
        clock = NOW + 46000;
        tstate([task('a0000009', { name: 'Kurz', nextRuns: [], runs: [run('20261021-1210', 'toolDenied',
          { started: '2026-10-21T12:10:01+02:00', ended: '2026-10-21T12:10:45+02:00', seen: false })] })]);
        eq([pmarks('wb-plan__run').map(left), pmarks('wb-plan__sym').length, one(plan(), 'wb-plan__empty').hidden,
            plan().getAttribute('aria-label').startsWith('Fahrplan. Letzte 24 Stunden: 1 Lauf, davon 1 Werkzeug abgelehnt.')],
          [['480px'], 1, true, true], 'Strich mit Symbol bei „jetzt“, kein Leer-Satz');
        """);

    [Fact]   // ohne Breite (unter 640 px blendet die Containerabfrage den Fahrplan aus) ruht der Minutentakt
    public void Fahrplan_Minutentakt_ruht_ohne_Breite() => Check("""
        showPlan();
        tstate(TASKS());
        advance(1000);
        const due = () => [...timers.values()].filter(t => !t.repeat && t.ms > 1000 && t.at - clock > 0 && t.at - clock <= 60000).length;
        eq(due(), 1, 'gezeigt mit Breite: ein Zeitgeber zur nächsten vollen Minute');
        plan().clientWidth = 0;
        resize();
        eq(due(), 0, 'ohne Breite: kein Zeitgeber');
        advance(3 * 60000);
        plan().clientWidth = 992;
        resize();
        eq([due(), left(pmarks('wb-plan__run')[0])], [1, '275.7px'], 'wieder breit: der Takt läuft, sofort zur jetzigen Minute (12:13)');
        win.fire('blur');
        eq(due(), 0, 'Zentrale nicht aktiv: kein Zeitgeber');
        """);

    [Fact]   // der Fahrplan nimmt seine Aufgaben über shownTasks() – dieselben wie die Liste, in ihrer Folge
    public void shownTasks_gibt_Liste_und_Fahrplan_dieselben_Aufgaben() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "central-tasks.js", "bridge.js").Check(AgentWindowDom.FakeDom + CentralDom.Build + """
        const bridge = createBridge(() => {});
        const host = (type, fields = {}) => bridge.receive(JSON.stringify({ type, ...fields }));
        const t = createCentralTasks(byId('central-panel-tasks'), { bridge, byId, doc: document, win: null, now: () => Date.now(),
          notices: { show() {}, notice() {} }, send: (type, f) => bridge.send(type, f) });
        t.start();
        byId('central-tasks-plan').clientWidth = 992;
        eq(t.shownTasks(), [], 'vor dem ersten Stand leer');
        const ALPHA = { key: 'p:c:\projekte\alpha', cwd: 'C:\Projekte\Alpha', name: 'Alpha' };
        t.update({ shown: true, active: true, minimized: false, selection: 'all', sessions: [], projects: [ALPHA], frame: null });
        const task = (id, name, f = {}) => ({ id, name, prompt: '', folder: 'C:\Projekte\Alpha', active: true, describe: '', nextRuns: [], runs: [], ...f });
        host('tasks-state', { runner: 'self', warnings: [], tasks: [
          task('e0000001', 'Bericht', { nextRuns: ['2026-10-21T17:00:00+02:00'] }),
          task('e0000002', 'Beta', { folder: 'D:\Beta', nextRuns: ['2026-10-21T18:00:00+02:00'] }),
          task('e0000003', 'Lauf', { runs: [{ runId: 'r1', state: 'error', started: '2026-10-21T02:00:00+02:00', seen: false }] }),
          task('e0000004', 'Ruhig', { active: false }),
        ] });
        const ids = () => t.shownTasks().map(x => x.id);
        const tree = () => walk(byId('central-tasks-tree'), n => n.getAttribute('role') === 'treeitem' && n.dataset.key.startsWith('t:')).map(n => n.dataset.key.slice(2));
        const inPlan = () => [...new Set(walk(byId('central-tasks-plan'), n => n.dataset.task !== undefined).map(n => n.dataset.task))].sort();
        eq([ids(), tree(), inPlan()], [['e0000003', 'e0000001', 'e0000002', 'e0000004'], ['e0000003', 'e0000001', 'e0000002', 'e0000004'],
          ['e0000001', 'e0000002', 'e0000003']], 'dieselbe Menge und Folge wie die Liste; im Fahrplan die mit Marke');
        const field = byId('central-tasks-search');
        field.value = 'beta';
        field.fire('input');
        eq([ids(), tree(), inPlan()], [['e0000002'], ['e0000002'], ['e0000002']], 'Suche: dieselbe Aufgabe überall');
        t.shownTasks().push({ id: 'fremd' });
        eq(ids(), ['e0000002'], 'eine Kopie: der Aufrufer ändert die Liste nicht');
        """);

    [Fact]   // der Fahrplan nimmt shownTasks(); die Regeln „Problem eines Laufs“ und „erster lesbarer Termin“ stehen nur in central-tasks-format.js
    public void Quelltext_Fahrplan_ohne_eigene_Regeln()
    {
        static string Code(string file) => System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(JsModule.Root, file)),
            @"^\s*//[^\n]*", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        var tasks = Code("central-tasks.js");
        Assert.Contains("plan.draw(isLoading ? null : shownTasks(), now())", tasks, StringComparison.Ordinal);
        Assert.Contains("shownTasks,", tasks, StringComparison.Ordinal);   // dieselbe Funktion in der Rückgabe
        var plan = Code("central-tasks-plan.js");
        Assert.DoesNotContain("nextRuns.find", plan, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"const isProblem\b|state !== 'done' && state !== 'stopped'", plan);
        Assert.Contains("nextRunOf", plan, StringComparison.Ordinal);
        Assert.Contains("isProblemState", plan, StringComparison.Ordinal);
        var format = Code("central-tasks-format.js");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(format, @"nextRuns\.find\("));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(format, @"state !== 'done' && state !== 'stopped'"));
    }
}
