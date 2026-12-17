// TaskFormModelTests.cs – Tests für task-form-model.js
// Zweck: Die reinen Regeln des Formulars ohne Fenster: leerer Entwurf mit Ordner und Standards,
//        Entwurf aus einer Aufgabe aus tasks-state und zurück in die Form von tasks.json (task-save), der Takt aus den
//        Formfeldern je Art, mehrere Uhrzeiten, die
//        Kurzwahl „werktags“, der Wechsel der Takt-Art mit Standards, die lokale Prüfung der Pflichtfelder und Formate mit
//        den Sätzen des Hosts, die Regeln aus
//        Ablehnungen, Vorschläge aus den anderen Aufgaben, der geerbte Freigabemodus je Ordner und
//        die Vorschau in Worten. Zeitzone der Engine Europe/Berlin, „jetzt“ ist Di 2026-11-17 10:00 (Ortszeit).
//        Steuerzeichen der Schreibrichtung in Name und Auftrag bleiben im Formular gültig.
//        breite Vorschläge aus Ablehnungen (broadFromDenials, nie vorgewählt, ohne die engen),
//        Regelhinweise je Regeltext (hintsFromDenials) und ihre Texte in der Folge der Codes (hintTexts, Unbekanntes übergangen).
//        needsConfirm (breit oder Auto → true, fehlender Eintrag → null, sonst false).
// Stand: 2026-12-16
namespace ClaudeCockpit.App.JsTests;

public sealed class TaskFormModelTests
{
    private static JsModule Berlin() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "task-form-model.js");

    private const string Now = "const now = Date.parse('2026-11-17T10:00:00+01:00');\n";

    [Fact]
    public void Leerer_Entwurf_mit_Ordner_und_Standards() => Berlin().Check("""
        const d = emptyDraft('C:\\Projekte\\Cockpit');
        eq(d.id, null, 'neu: ohne Kennung');
        eq([d.name, d.prompt, d.folder], ['', '', 'C:\\Projekte\\Cockpit'], 'Ordner als Vorschlag');
        eq(d.approval, 'inherit', 'Freigabemodus „Wie deine Sitzungen“');
        eq(d.maxMinutes, '30', 'Höchstdauer 30');
        eq([d.active, d.toastOnDone], [true, false], 'aktiv, kein Toast bei „fertig“');
        eq([d.model, d.effort, d.allowedTools, d.maxBudgetUsd], ['', '', '', ''], 'leer = Standard');
        eq([d.schedule.kind, d.schedule.times], ['daily', '09:00'], 'täglich um 09:00');
        eq(emptyDraft(undefined).folder, '', 'ohne Ordner leer');
        eq(emptyDraft('C:\\a') !== emptyDraft('C:\\a') && emptyDraft('C:\\a').schedule !== emptyDraft('C:\\a').schedule, true, 'je Aufruf neu');
        """);

    [Fact]
    public void Takt_aus_Feldern_je_Art() => Berlin().Check("""
        const f = (kind, extra = {}) => scheduleFromFields({ ...emptyDraft('C:\\a').schedule, kind, ...extra }, '2026-11-17');
        eq(f('everyHours', { interval: '4', startTime: '08:00', startDate: '' }),
           { kind: 'everyHours', interval: 4, startDate: '2026-11-17', startTime: '08:00' }, 'alle n Stunden: ohne Datum ab heute (R1-2)');
        eq(f('everyHours', { interval: '4', startTime: '8:00', startDate: '2026-11-20' }),
           { kind: 'everyHours', interval: 4, startDate: '2026-11-20', startTime: '08:00' }, 'alle n Stunden mit Datum');
        eq(f('daily', { times: '15:00', interval: '7' }), { kind: 'daily', interval: 1, times: ['15:00'] }, 'täglich, Abstand übergangen');
        eq(f('everyDays', { interval: '2', times: '15:00', startDate: '2026-11-17' }),
           { kind: 'everyDays', interval: 2, times: ['15:00'], startDate: '2026-11-17' }, 'alle n Tage');
        eq(f('weekdays', { days: [5, 1, 3], times: '15:00' }), { kind: 'weekdays', interval: 1, times: ['15:00'], days: [1, 3, 5] },
           'an Wochentagen (Tage aufsteigend)');
        eq(f('everyWeeks', { interval: '2', days: [1], times: '09:00', startDate: '' }),
           { kind: 'everyWeeks', interval: 2, times: ['09:00'], startDate: '2026-11-17', days: [1] }, 'alle n Wochen');
        eq(f('monthly', { dayOfMonth: '1', times: '09:00' }), { kind: 'monthly', interval: 1, times: ['09:00'], dayOfMonth: 1 }, 'monatlich am 1.');
        eq(f('monthly', { dayOfMonth: 'last', times: '18:00' }), { kind: 'monthly', interval: 1, times: ['18:00'], dayOfMonth: 0 }, 'letzter Tag');
        eq(f('once', { onceDate: '2026-11-20', onceTime: '15:00' }), { kind: 'once', interval: 1, onceAt: '2026-11-20T15:00' }, 'einmalig');
        eq(f('cron', { cron: '  0 15 * * 1-5 ' }), { kind: 'cron', interval: 1, cron: '0 15 * * 1-5' }, 'eigener Cron-Ausdruck');
        eq(f('manual'), { kind: 'manual', interval: 1 }, 'nur von Hand');
        eq(SCHEDULE_KINDS.map(k => k.value), ['everyHours', 'daily', 'everyDays', 'weekdays', 'everyWeeks', 'monthly', 'once', 'cron', 'manual'],
           'alle neun Arten aus Entwurf 5.2');
        eq(SCHEDULE_KINDS.map(k => k.label), ['alle n Stunden', 'täglich', 'alle n Tage', 'an Wochentagen', 'alle n Wochen', 'monatlich',
           'einmalig', 'eigener Cron-Ausdruck', 'nur von Hand'], 'Namen der Arten');
        eq(f('once', { onceDate: '2026-11-20', onceTime: '' }), { kind: 'once', interval: 1 }, 'Unvollständiges fehlt (der Host meldet es)');
        """);

    [Fact]
    public void Zeiten_mehrfach() => Berlin().Check("""
        eq(parseTimes('09:00, 15:00'), { times: ['09:00', '15:00'], error: null }, 'zwei Uhrzeiten');
        eq(parseTimes('15:00; 9 und 12.30 Uhr'), { times: ['09:00', '12:30', '15:00'], error: null }, 'aufsteigend, Kurzformen');
        eq(parseTimes('9:00 09:00').times, ['09:00'], 'doppelte einmal');
        eq(parseTimes('9:7x').error, '„9:7x“ ist keine Uhrzeit (hh:mm, z. B. 09:00).', 'ungültig');
        eq(parseTimes('24:00').error, '„24:00“ ist keine Uhrzeit (hh:mm, z. B. 09:00).', 'Stunde 0–23');
        eq(parseTimes('  ').error, 'Es fehlt eine Uhrzeit.', 'leer');
        const many = Array.from({ length: 25 }, (_, i) => `${i % 24}:${i < 24 ? '00' : '30'}`).join(', ');
        eq(parseTimes(many).error, 'Höchstens 24 Uhrzeiten – zwischen zwei Terminen liegt mindestens 1 Stunde.', 'höchstens 24');
        eq([parseTime('8'), parseTime('08:00:00'), parseTime('08:00:30'), parseTime('7.5')], ['08:00', '08:00', null, null], 'eine Uhrzeit');
        eq(scheduleFromFields({ ...emptyDraft('').schedule, times: '15:00, 09:00' }, '2026-11-17').times, ['09:00', '15:00'], 'im Takt');
        """);

    [Fact]
    public void Wochentage_Kurzwahl_werktags() => Berlin().Check("""
        eq(daysShortcut('werktags'), [1, 2, 3, 4, 5], 'Mo–Fr');
        eq(daysShortcut('unbekannt'), [], 'unbekannte Kurzwahl');
        eq(WEEKDAY_CHOICES.map(d => d.short), ['Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa', 'So'], 'Montag zuerst');
        eq(WEEKDAY_CHOICES.map(d => d.value), [1, 2, 3, 4, 5, 6, 0], 'Werte wie tasks.json (0 = Sonntag)');
        const s = scheduleFromFields({ ...emptyDraft('').schedule, kind: 'weekdays', days: daysShortcut('werktags'), times: '08:00' }, '2026-11-17');
        eq(s, { kind: 'weekdays', interval: 1, times: ['08:00'], days: [1, 2, 3, 4, 5] }, 'Mo–Fr um 08:00');
        eq(scheduleFromFields({ ...emptyDraft('').schedule, kind: 'weekdays', days: [0, 6, 6, 9, 'x'], times: '08:00' }, '2026-11-17').days, [0, 6],
           'nur 0–6, einmal');
        """);

    [Fact]
    public void Takt_Art_wechseln_setzt_Standards() => Berlin().Check("""
        const base = emptyDraft('').schedule;
        const hours = switchKind(base, 'everyHours', '2026-11-17');
        eq([hours.kind, hours.interval, hours.startTime, hours.startDate], ['everyHours', '4', '08:00', '2026-11-17'], 'alle n Stunden');
        eq(switchKind({ ...hours, interval: '4' }, 'everyDays', '2026-11-17').interval, '4', 'gültiger Abstand bleibt');
        eq(switchKind({ ...hours, interval: '1' }, 'everyDays', '2026-11-17').interval, '2', 'ungültiger Abstand → Standard');
        eq(switchKind(base, 'weekdays', '2026-11-17').days, [1, 2, 3, 4, 5], 'Wochentage: werktags');
        eq(switchKind(base, 'everyWeeks', '2026-11-17').days, [1], 'alle n Wochen: Montag');
        eq(switchKind({ ...base, days: [3] }, 'weekdays', '2026-11-17').days, [3], 'gewählte Tage bleiben');
        const once = switchKind(base, 'once', '2026-11-17');
        eq([once.onceDate, once.onceTime], ['2026-11-17', ''], 'einmalig: Datum heute, Uhrzeit wählt der Owner');
        eq(switchKind({ ...base, times: '' }, 'monthly', '2026-11-17').times, '09:00', 'Uhrzeit vorbelegt');
        eq(base.kind, 'daily', 'Eingabe bleibt unverändert');
        eq(kindFields('everyWeeks'), ['interval', 'days', 'times', 'startDate'], 'Felder je Art');
        eq(kindFields('manual'), [], 'nur von Hand ohne Felder');
        eq(intervalOf('everyDays'), { min: 2, max: 365, fallback: '2', label: 'Abstand in Tagen (2–365)' }, 'Bereich je Art');
        """);

    [Fact]
    public void Lokale_Pruefung_Pflichtfelder() => Berlin().Check("""
        const empty = emptyDraft('');
        eq(validateLocal(empty), { name: 'Der Name fehlt.', prompt: 'Der Auftrag fehlt.', folder: 'Der Ordner fehlt.' }, 'Pflichtfelder');
        const ok = { ...empty, name: 'Prüfung', prompt: 'Prüfe die Lage.', folder: 'C:\\p' };
        eq(validateLocal(ok), {}, 'gültig');
        const v = changes => validateLocal({ ...ok, ...changes });
        eq(v({ name: 'x'.repeat(81) }).name, 'Der Name darf höchstens 80 Zeichen haben.', 'Name zu lang');
        eq(v({ name: 'a\u0007b' }).name, 'Der Name darf keine Steuerzeichen enthalten.', 'Name mit Steuerzeichen');
        eq(v({ prompt: 'hallo' }).prompt, 'Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).', 'R3-6');
        eq(v({ prompt: '-p mach was' }).prompt, 'Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.', 'PA5');
        eq(v({ prompt: 'zwei Zeilen\n\tmit Tab' }).prompt, undefined, 'Tab und Zeilenumbruch erlaubt');
        eq(v({ prompt: 'a b\u0000' }).prompt, 'Der Auftrag darf außer Tabulator und Zeilenumbruch keine Steuerzeichen enthalten.', 'R2-6');
        // Ruling R-RB1: Steuerzeichen der Schreibrichtung in Name und Auftrag bleiben gültig (nur Claudes Eingaben am Server werden geprüft).
        for (const mark of ['\u202a', '\u202b', '\u202c', '\u202d', '\u202e', '\u2066', '\u2067', '\u2068', '\u2069']) {
          eq(v({ name: `Bericht ${mark}x` }).name, undefined, 'Name mit ' + mark.codePointAt(0).toString(16));
          eq(v({ prompt: `Fasse ${mark}zusammen` }).prompt, undefined, 'Auftrag mit ' + mark.codePointAt(0).toString(16));
        }
        eq(v({ name: 'Bericht\u200e', prompt: 'Fasse \u200ezusammen\u200f und \u200bprüfe' }), {}, 'andere Formatzeichen bleiben');
        eq(v({ prompt: 'x '.repeat(4001) }).prompt, 'Der Auftrag darf höchstens 8000 Zeichen haben.', 'Auftrag zu lang');
        eq(v({ folder: '\\\\server\\freigabe' }).folder, 'Der Ordner muss ein lokaler Pfad mit Laufwerksbuchstaben sein (z. B. C:\\Projekte\\Beispiel).', 'Ordner lokal');
        eq(v({ folder: 'C:/p' }).folder, undefined, 'Schrägstrich geht (die volle Prüfung macht der Host)');
        eq(v({ model: '-x' }).model, 'Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).', 'R2-6 Modell');
        eq(v({ model: ' irgendein-modell[1m] ', effort: 'neu.wert' }), {}, 'Werte der CLI nicht fest verdrahtet');
        eq(v({ effort: 'a b' }).effort, 'Der Effort darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).', 'Effort');
        eq(v({ maxMinutes: '4' }).maxMinutes, 'Die Höchstdauer muss zwischen 5 und 240 Minuten liegen.', 'Höchstdauer');
        eq(v({ maxMinutes: '' }).maxMinutes, 'Die Höchstdauer muss zwischen 5 und 240 Minuten liegen.', 'Höchstdauer Pflicht');
        eq(v({ maxBudgetUsd: '0' }).maxBudgetUsd, 'Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).', 'Höchstkosten > 0');
        eq(v({ maxBudgetUsd: 'zwei' }).maxBudgetUsd, 'Höchstkosten als Betrag in Dollar, z. B. 1,50 (leer = keine Grenze).', 'Betrag');
        eq([v({ maxBudgetUsd: '1,50' }).maxBudgetUsd, v({ maxBudgetUsd: '2.5' }).maxBudgetUsd], [undefined, undefined], 'Komma oder Punkt');
        eq(v({ allowedTools: 'WebSearch\n\nBash(git log *)\n' }), {}, 'Regeln je Zeile, Leerzeilen zählen nicht');
        eq(v({ allowedTools: 'Read, Write' }).allowedTools,
           'Die Regel „Read, Write“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.', 'PA5 Komma');
        eq(v({ allowedTools: 'Read Write' }).allowedTools,
           'Die Regel „Read Write“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.', 'R3-10');
        eq(v({ allowedTools: '-x' }).allowedTools, 'Die Regel „-x“ darf nicht mit „-“ beginnen – Claude hielte sie sonst für eine Option.', 'Regel mit -');
        eq(v({ approval: 'bypassPermissions' }).approval, 'Unbekannter Freigabemodus.', 'nie bypassPermissions');
        const s = changes => validateLocal({ ...ok, schedule: { ...ok.schedule, ...changes } }).schedule;
        eq(s({ times: '' }), 'Es fehlt eine Uhrzeit.', 'Uhrzeit fehlt');
        eq(s({ kind: 'everyHours', interval: '25', startTime: '08:00' }), 'Bei „alle n Stunden“ muss n zwischen 1 und 24 liegen.', 'n Stunden');
        eq(s({ kind: 'everyHours', interval: '4', startTime: '' }), 'Die Startzeit fehlt.', 'Startzeit');
        eq(s({ kind: 'everyDays', interval: '1' }), 'Bei „alle n Tage“ muss n zwischen 2 und 365 liegen.', 'n Tage');
        eq(s({ kind: 'everyWeeks', interval: '53', days: [1] }), 'Bei „alle n Wochen“ muss n zwischen 1 und 52 liegen.', 'n Wochen');
        eq(s({ kind: 'weekdays', days: [] }), 'Es ist kein Wochentag gewählt.', 'Wochentag');
        eq(s({ kind: 'monthly', dayOfMonth: '32' }), 'Der Tag im Monat muss zwischen 1 und 31 liegen oder „letzter Tag“ sein.', 'Tag im Monat');
        eq(s({ kind: 'once', onceDate: '2026-11-20', onceTime: '' }), 'Datum und Uhrzeit fehlen.', 'einmalig');
        eq(s({ kind: 'cron', cron: ' ' }), 'Der Cron-Ausdruck fehlt.', 'Cron');
        eq(s({ kind: 'cron', cron: '* * *' }), undefined, 'Cron-Inhalt und Mindestabstand prüft der Host (Vorschau)');
        eq(s({ kind: 'manual' }), undefined, 'nur von Hand');
        eq(s({ kind: 'everyDays', interval: '2', startDate: '2026-02-30' }), 'Das Startdatum ist ungültig.', 'Datum');
        const c = changes => scheduleCheck({ ...ok.schedule, ...changes });
        eq([c({ kind: 'everyHours', interval: '25', startTime: '08:00' }).field, c({ kind: 'everyHours', interval: '4', startTime: '' }).field,
            c({ times: 'x' }).field, c({ kind: 'weekdays', days: [] }).field, c({ kind: 'monthly', dayOfMonth: '0' }).field,
            c({ kind: 'once', onceDate: '', onceTime: '09:00' }).field, c({ kind: 'once', onceDate: '2026-11-20', onceTime: '' }).field,
            c({ kind: 'cron', cron: '' }).field, c({ kind: 'everyDays', interval: '2', startDate: '2026-02-30' }).field, c({ kind: 'nix' }).field],
           ['interval', 'startTime', 'times', 'days', 'dayOfMonth', 'onceDate', 'onceTime', 'cron', 'startDate', null], 'Feld des Fehlers im Takt');
        eq(c({}), null, 'gültig');
        """);

    [Fact]
    public void Entwurf_aus_Aufgabe_und_zurueck_in_die_Form_von_tasks_json() => Berlin().Check("""
        const task = { id: '0000000a', name: 'Outlook prüfen', prompt: 'Prüfe mein Postfach.', folder: 'C:\\p',
          schedule: { kind: 'weekdays', interval: 1, times: ['08:00', '15:00'], startDate: null, startTime: null, days: [1, 2, 3, 4, 5],
            dayOfMonth: null, onceAt: null, cron: null },
          model: 'opus-x', effort: null, approval: 'acceptEdits', allowedTools: ['WebSearch', 'mcp__outlook__read'], maxBudgetUsd: 1.5,
          maxMinutes: 45, toastOnDone: true, active: false, describe: 'Mo–Fr um 08:00 und 15:00', inheritedMode: null, runs: [] };
        const d = draftFromTask(task);
        eq([d.id, d.name, d.schedule.kind, d.schedule.times, d.schedule.days], ['0000000a', 'Outlook prüfen', 'weekdays', '08:00, 15:00', [1, 2, 3, 4, 5]], 'Felder');
        eq([d.model, d.effort, d.approval, d.allowedTools, d.maxBudgetUsd, d.maxMinutes, d.toastOnDone, d.active],
           ['opus-x', '', 'acceptEdits', 'WebSearch\nmcp__outlook__read', '1,5', '45', true, false], 'übrige Felder als Text');
        eq(taskFromDraft(d, '2026-11-17'), { id: '0000000a', name: 'Outlook prüfen', prompt: 'Prüfe mein Postfach.', folder: 'C:\\p',
          schedule: { kind: 'weekdays', interval: 1, times: ['08:00', '15:00'], days: [1, 2, 3, 4, 5] }, model: 'opus-x', effort: null,
          approval: 'acceptEdits', allowedTools: ['WebSearch', 'mcp__outlook__read'], maxBudgetUsd: 1.5, maxMinutes: 45, toastOnDone: true,
          active: false }, 'zurück wie tasks.json');
        eq(draftKey(draftFromTask(task)) === draftKey(d), true, 'gleicher Entwurf, gleicher Schlüssel');
        eq(draftKey({ ...d, name: 'x' }) === draftKey(d), false, 'Änderung erkannt');
        const monthly = draftFromTask({ ...task, schedule: { kind: 'monthly', interval: 1, times: ['18:00'], dayOfMonth: 0 } });
        eq(monthly.schedule.dayOfMonth, 'last', 'letzter Tag');
        const once = draftFromTask({ ...task, schedule: { kind: 'once', interval: 1, onceAt: '2026-11-20T15:00' } });
        eq([once.schedule.onceDate, once.schedule.onceTime], ['2026-11-20', '15:00'], 'einmalig');
        const hours = draftFromTask({ ...task, schedule: { kind: 'everyHours', interval: 4, startDate: '2026-11-17', startTime: '08:00' } });
        eq([hours.schedule.interval, hours.schedule.startTime, hours.schedule.startDate], ['4', '08:00', '2026-11-17'], 'alle n Stunden');
        const neu = taskFromDraft({ ...emptyDraft('C:\\p '), name: ' Neu ', prompt: ' Tu etwas. ' }, '2026-11-17');
        eq([neu.id, neu.name, neu.prompt, neu.folder, neu.model, neu.maxBudgetUsd, neu.maxMinutes, neu.allowedTools],
           [null, 'Neu', 'Tu etwas.', 'C:\\p', null, null, 30, []], 'neu: ohne Kennung, Ränder ohne Leerraum, leer = null');
        eq(draftFromTask({ ...task, approval: 'bypassPermissions' }).approval, 'inherit', 'unbekannter Modus → Wie deine Sitzungen');
        """);

    [Fact]
    public void Regeln_aus_Ablehnungen() => Berlin().Check("""
        const denials = [
          { tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' },
          { tool: 'Bash', detail: 'git', suggestion: 'Bash(git *)' },
          { tool: 'Bash', detail: 'git', suggestion: 'Bash(git *)' },
          { tool: 'mcp__claude_ai_Gmail__search', detail: null, suggestion: 'mcp__claude_ai_Gmail__search' },
          { tool: 'WebSearch', detail: null, suggestion: null },
          null, 'x', { tool: '', suggestion: '' },
        ];
        eq(rulesFromDenials(denials), [
          { rule: 'WebFetch(domain:example.com)', from: ['WebFetch · example.com'], known: false, take: true },
          { rule: 'Bash(git *)', from: ['Bash · git'], known: false, take: true },
          { rule: 'mcp__claude_ai_Gmail__search', from: ['mcp__claude_ai_Gmail__search'], known: false, take: true },
          { rule: 'WebSearch', from: ['WebSearch'], known: false, take: true },
        ], 'Vorschläge einmal je Regel, ohne Vorschlag der Werkzeugname');
        const known = rulesFromDenials([{ tool: 'WebSearch', detail: null, suggestion: 'WebSearch' }], ['WebSearch']);
        eq(known, [{ rule: 'WebSearch', from: ['WebSearch'], known: true, take: false }], 'schon erlaubt: nicht vorgewählt');
        eq(rulesFromDenials(null), [], 'ohne Liste');
        eq(validateRule('Bash(git log *)'), null, 'Leerraum in Klammern erlaubt');
        eq(validateRule('Bash(git *), Read'), 'Die Regel „Bash(git *), Read“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.', 'Komma');
        eq(validateRule(' '), 'Eine Regel bei „Erlaubte Werkzeuge“ ist leer.', 'leer');
        eq(validateRule('x'.repeat(501)), 'Eine Regel darf höchstens 500 Zeichen haben.', 'zu lang');
        eq(validateRule('a\u0001'), 'Eine Regel bei „Erlaubte Werkzeuge“ enthält Steuerzeichen.', 'Steuerzeichen');
        eq(validateRule('Bash(' + 'x'.repeat(70) + ')(a b), c').includes('…'), true, 'lange Regel im Satz gekürzt');
        eq(rulesOf(' WebSearch \n\n Read\n'), ['WebSearch', 'Read'], 'Regeln aus dem Textfeld');
        """);

    [Fact]
    public void Vorschlaege_und_geerbter_Modus_je_Ordner() => Berlin().Check("""
        const tasks = [
          { id: 'a', folder: 'C:\\Projekte\\A', model: 'm-1', effort: 'hoch', inheritedMode: 'bei dir: volle Rechte ohne Rückfrage (bypassPermissions)' },
          { id: 'b', folder: 'c:/projekte/a/', model: ' m-1 ', effort: null, inheritedMode: null },
          { id: 'c', folder: 'D:\\B', model: 'm-2', effort: '', inheritedMode: 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“' },
          null,
        ];
        eq(valueSuggestions(tasks, 'model'), ['m-1', 'm-2'], 'Modelle aus den Aufgaben, je einmal');
        eq(valueSuggestions(tasks, 'effort'), ['hoch'], 'Effort');
        eq(valueSuggestions(tasks, 'folder', 2), ['C:\\Projekte\\A', 'c:/projekte/a/'], 'Ordner, höchstens n');
        eq(valueSuggestions(null, 'model'), [], 'ohne Stand');
        eq(valueSuggestions(tasks, 'model', 20, ['haiku', ' m-2 ', 5, '']), ['haiku', 'm-2', 'm-1'], 'Vorschläge des Hosts zuerst, ohne Doppel');
        eq(valueSuggestions(null, 'effort', 20, ['low']), ['low'], 'nur Vorschläge des Hosts');
        eq(inheritedFor(tasks, 'C:\\PROJEKTE\\A\\'), 'bei dir: volle Rechte ohne Rückfrage (bypassPermissions)', 'gleicher Ordner (Schreibweise egal)');
        eq(inheritedFor(tasks, 'D:\\B'), 'bei dir: Nachfragen (nichts eingetragen); im Lauf wie „Nur erlaubte Werkzeuge“', 'anderer Ordner');
        eq(inheritedFor(tasks, 'E:\\neu'), null, 'unbekannt');
        eq(inheritedFor(tasks, ''), null, 'ohne Ordner');
        eq(APPROVAL_CHOICES.map(a => a.value), ['inherit', 'default', 'acceptEdits', 'auto'], 'nie bypassPermissions');
        eq(APPROVAL_CHOICES.map(a => a.label), ['Wie deine Sitzungen', 'Nur erlaubte Werkzeuge', 'Dateien ändern erlaubt', 'Auto'], 'Wortlaut Entwurf 5.1');
        """);

    [Fact]
    public void Vorschau_in_Worten() => Berlin().Check(Now + """
        const view = previewView({ next: ['2026-11-17T15:00:00+01:00', '2026-11-18T09:00:00+01:00', '2026-11-20T09:00:00+01:00'],
          describe: 'täglich um 09:00 und 15:00', error: null }, now, 'daily');
        eq(view, { error: null, describe: 'täglich um 09:00 und 15:00', next: ['heute 15:00', 'morgen 09:00', 'Fr 20.11. 09:00'], note: null }, 'Termine');
        eq(previewView({ next: [], describe: null, error: 'Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).' }, now, 'daily').error,
           'Zwischen zwei Terminen muss mindestens 1 Stunde liegen (09:00 und 09:30).', 'Fehler des Hosts');
        eq(previewView({ next: [], describe: 'einmalig am 01.11.2026 um 15:00', error: null }, now, 'once').note,
           'Der Zeitpunkt liegt in der Vergangenheit – die Aufgabe liefe nie.', 'einmalig vorbei');
        eq(previewView({ next: [], describe: 'nur von Hand', error: null }, now, 'manual').note, 'Keine Termine – Läufe nur über „Jetzt starten“.', 'von Hand');
        eq(previewView({ next: ['2027-01-04T09:00:00+01:00'], describe: 'x', error: null }, now, 'daily').next, ['Mo 04.01.2027 09:00'], 'anderes Jahr');
        eq(previewView(null, now, 'daily').note, 'Kein Termin in den nächsten 400 Tagen.', 'ohne Antwort');
        eq(todayText(now), '2026-11-17', 'heute in Ortszeit');
        eq(todayText(Date.parse('2026-11-17T23:30:00Z')), '2026-11-18', 'nach Mitternacht Ortszeit');
        """);

    [Fact]
    public void RulesFromDenials_nimmt_rules() => Berlin().Check("""
        const out = rulesFromDenials([
          { tool: 'Bash', detail: 'npm run build && npx tsc', suggestion: 'Bash(npm *)', rules: ['Bash(npm *)', 'Bash(npx *)'] },
          { tool: 'Bash', detail: 'npm test', suggestion: 'Bash(npm *)', rules: ['Bash(npm *)'] },
        ]);
        eq(out.map(x => x.rule), ['Bash(npm *)', 'Bash(npx *)'], 'jede Regel einmal');
        eq(out[0].from, ['Bash · npm run build && npx tsc', 'Bash · npm test'], 'from aus Werkzeug und detail');
        eq(out[1].take, true, 'vorgewählt');
        """);

    [Fact]
    public void RulesFromDenials_leere_rules_kein_Werkzeugname() => Berlin().Check("""
        eq(rulesFromDenials([{ tool: 'Bash', detail: 'cd x && pwd', suggestion: null, rules: [] }]), [], 'leer = nichts');
        eq(rulesFromDenials([{ tool: 'Bash', detail: 'cd x', suggestion: 'Bash', rules: [] }]).length, 0, 'auch mit suggestion');
        """);

    [Fact]
    public void RulesFromDenials_alte_Form() => Berlin().Check("""
        eq(rulesFromDenials([{ tool: 'WebSearch', detail: null, suggestion: null }]).map(x => x.rule), ['WebSearch'], 'Werkzeugname');
        eq(rulesFromDenials([{ tool: 'Bash', detail: 'git log', suggestion: 'Bash(git *)', rules: null }]).map(x => x.rule), ['Bash(git *)'], 'rules keine Liste');
        """);

    // ---------- breite Vorschläge und Regelhinweise ----------

    private static JsModule WithRuleTexts(string query = "") =>
        JsModule.LoadWithQuery(query, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "task-form-model.js", "texts/task-rules.js");

    [Fact]
    public void Breite_Vorschlaege_aus_Ablehnungen() => Berlin().Check("""
        const npm = { tool: 'Bash', detail: 'npm run build', rules: ['Bash(npm *)'], broadRules: ['Bash'] };
        const cd = { tool: 'Bash', detail: 'cd x && pwd', rules: [], broadRules: ['Bash'], folderChange: true };
        eq(broadFromDenials([npm, cd], [], []), [{ rule: 'Bash', from: ['Bash · npm run build', 'Bash · cd x && pwd'], known: false, take: false }],
          'zwei Ablehnungen, eine Zeile mit beiden Herkünften, nie vorgewählt');
        eq(broadFromDenials([npm], ['Bash'], []), [{ rule: 'Bash', from: ['Bash · npm run build'], known: true, take: false }], 'schon erlaubt: known');
        eq(broadFromDenials([npm, { tool: 'Bash', detail: 'ls', rules: ['Bash'], broadRules: [] }], [], ['Bash(npm *)', 'Bash']), [],
          'schon unter den engen (einer anderen Ablehnung): keine Zeile');
        const narrow = rulesFromDenials([npm, cd], []);
        eq(broadFromDenials([npm, cd], [], narrow).map(x => x.rule), ['Bash'], 'narrow auch als Zeilen aus rulesFromDenials');
        eq(broadFromDenials([{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }], [], []), [],
          'alte Form ohne broadRules: keine Zeile');
        eq(broadFromDenials([{ tool: 'mcp__s__t', broadRules: [' mcp__s__* ', '', '  ', 7, null] }, null, 'x', { tool: 'B', broadRules: 'Bash' }], null, null),
          [{ rule: 'mcp__s__*', from: ['mcp__s__t'], known: false, take: false }], 'getrimmt, nur Texte; kaputte Einträge übergangen');
        eq(broadFromDenials(null), [], 'ohne Liste');
        eq(broadFromDenials([{ tool: '', detail: null, broadRules: ['WebFetch'] }]), [{ rule: 'WebFetch', from: [], known: false, take: false }], 'ohne Herkunft');
        """);

    [Fact]
    public void Hinweise_aus_Ablehnungen() => Berlin().Check("""
        const m = hintsFromDenials([
          { tool: 'Bash', hints: [{ rule: 'Bash(npm *)', codes: [], broad: false }, { rule: 'Bash', codes: ['broadShell'], broad: true }] },
          { tool: 'mcp__claude_ai_Gmail__search', hints: [{ rule: 'mcp__claude_ai_Gmail__search', codes: ['connector'], broad: false },
            { rule: 'mcp__claude_ai_Gmail__*', codes: ['broadMcp', 'connector'], broad: true }] },
          { tool: 'Bash', hints: [{ rule: 'Bash', codes: ['broadShell'], broad: true }] },
          { tool: 'X', hints: [{ rule: 7, codes: ['broadShell'], broad: true }, { rule: 'Y', codes: 'broadShell', broad: true }, null, 'z',
            { rule: '  ', codes: [], broad: false }, { rule: ' Z ', codes: ['neu', 7, null], broad: 'ja' }] },
          { tool: 'alt', suggestion: 'alt' }, { tool: 'kaputt', hints: 'Bash' }, null,
        ]);
        eq(m instanceof Map, true, 'Map je Regeltext');
        eq([...m.entries()], [
          ['Bash(npm *)', { codes: [], broad: false }],
          ['Bash', { codes: ['broadShell'], broad: true }],
          ['mcp__claude_ai_Gmail__search', { codes: ['connector'], broad: false }],
          ['mcp__claude_ai_Gmail__*', { codes: ['broadMcp', 'connector'], broad: true }],
          ['Z', { codes: ['neu'], broad: false }],
        ], 'je Regel einmal; codes keine Liste oder rule kein Text übergangen; nur Texte als Codes; broad nur bei true');
        eq(hintsFromDenials(null).size, 0, 'ohne Liste');
        eq(hintsFromDenials([{ tool: 'WebFetch', detail: 'example.com', suggestion: 'WebFetch(domain:example.com)' }]).size, 0, 'alte Form ohne hints');
        """);

    [Fact]
    public void hintTexts_folgen_den_Codes() => WithRuleTexts().Check("""
        const T = taskRulesTexts;
        eq(hintTexts(['broadMcp', 'connector'], T), [T.hints.broadMcp, T.hints.connector], 'zwei Texte in der Folge der Codes');
        eq(hintTexts(['connector', 'broadMcp'], T), [T.hints.connector, T.hints.broadMcp], 'andere Folge');
        eq(hintTexts(['neu'], T), [], 'unbekannter Code: nichts (nie geraten)');
        eq(hintTexts(['neu', 'connector', 'connector', 7, null, 'toString', '__proto__', 'constructor'], T), [T.hints.connector],
          'nur eigene Texte, je Code einmal');
        eq([hintTexts(null, T), hintTexts('broadShell', T), hintTexts(['broadShell'], null), hintTexts(['broadShell'], {})], [[], [], [], []],
          'ohne Liste oder ohne Texte nichts');
        eq(hintTexts(['broadShell'], T)[0].startsWith('Breit: '), true, 'Deutsch');
        """);

    [Fact]
    public void hintTexts_auf_Englisch() => WithRuleTexts("?lang=en").Check("""
        eq(hintTexts(['broadShell', 'connector'], taskRulesTexts), [taskRulesTexts.hints.broadShell, taskRulesTexts.hints.connector], 'Folge');
        eq(hintTexts(['broadShell'], taskRulesTexts)[0].startsWith('Broad: '), true, 'Englisch aus dem Textmodul');
        """);

    // ---------- Bestätigung nötig? ----------

    [Fact]
    public void Bestaetigung_noetig() => Berlin().Check("""
        const H = new Map([
          ['Bash(npm *)', { codes: [], broad: false }],
          ['mcp__claude_ai_Gmail__search', { codes: ['connector'], broad: false }],
          ['Bash', { codes: ['broadShell'], broad: true }],
          ['WebFetch', { codes: ['broadWeb'], broad: true }],
          ['Kaputt', { codes: [], broad: 'ja' }],
        ]);
        eq(needsConfirm(['Bash(npm *)', 'mcp__claude_ai_Gmail__search'], H, false), false, 'nur nicht breite Regeln');
        eq(needsConfirm(['Bash(npm *)', 'Bash'], H, false), true, 'eine breite');
        eq(needsConfirm(['WebFetch'], H, false), true, 'enger Vorschlag mit Breit-Code (F2) zählt wie breit');
        eq(needsConfirm(['Bash(npm *)'], H, true), true, 'Auto');
        eq(needsConfirm([], H, true), true, 'Auto ohne Regel');
        eq(needsConfirm(['Edit'], H, false), null, 'Regel ohne Eintrag: null (P3)');
        eq(needsConfirm(['Bash', 'Edit'], H, true), null, 'ein fehlender Eintrag geht vor – erst alle Hinweise, dann entscheiden');
        eq(needsConfirm(['Kaputt'], H, false), null, 'Eintrag ohne broad als Wahrheitswert gilt als fehlend (nie „frei“)');
        eq(needsConfirm([], H, false), false, 'leere Wahl ohne Auto');
        eq(needsConfirm([' Bash ', ' Bash(npm *)'], H, false), true, 'Regeln getrimmt');
        eq(needsConfirm(['', '   ', 7, null], H, false), false, 'leere und Nicht-Texte zählen nicht');
        eq(needsConfirm(['Bash(npm *)'], H, 'ja'), false, 'Auto nur bei true');
        eq([needsConfirm(['Bash(npm *)'], new Map(), false), needsConfirm(['Bash(npm *)'], null, false), needsConfirm(['Bash(npm *)'], undefined, true)],
          [null, null, null], 'alte Form oder ohne Map: nichts bekannt');
        eq([needsConfirm(null, H, false), needsConfirm('Bash', H, false), needsConfirm(null, null, true)], [false, false, true], 'ohne Liste: wie leer');
        """);

    [Fact]
    public void ruleCheckList_nur_gueltige_Zeilen() => Berlin().Check("""
        eq(ruleCheckList('Read(*)\n\nBash\n-x\na,b\nBash'), ['Read(*)', 'Bash'], 'leer, ungültig und doppelt übergangen');
        eq(ruleCheckList('  Read(*)  \r\n Edit '), ['Read(*)', 'Edit'], 'getrimmt, auch mit CRLF');
        eq(ruleCheckList('Read Bash\nWebFetch(domain:example.com)'), ['WebFetch(domain:example.com)'], 'Leerraum außerhalb von Klammern ungültig');
        const many = Array.from({ length: 101 }, (_, i) => `Tool${i}`).join('\n');
        eq(ruleCheckList(many).length, 100, 'höchstens 100 (Grenze des Hosts)');
        eq(ruleCheckList(many)[99], 'Tool99', 'die ersten 100');
        eq(ruleCheckList(`${'x'.repeat(501)}\nRead`), ['Read'], 'Zeile mit 501 Zeichen übergangen');
        eq(ruleCheckList(`${'x'.repeat(500)}\nRead`).length, 2, '500 Zeichen sind erlaubt');
        eq([ruleCheckList(''), ruleCheckList(null), ruleCheckList(undefined), ruleCheckList(7)], [[], [], [], []], 'kein Text: leer');
        """);
}
