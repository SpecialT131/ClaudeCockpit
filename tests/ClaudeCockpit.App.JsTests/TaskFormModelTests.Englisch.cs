// TaskFormModelTests.Englisch.cs – englische Texte des Formular-Modells (task-form-model.js, Modul texts/task-form)
// Zweck: Takt-Arten, Freigabehinweise, Wochentage aus format.js, Prüfsätze ohne deutsche
//        Zeichen, Vorschau „today“/„tomorrow“ im 12-Stunden-Profil und die Ordnungszahl des Tags im Monat in beiden
//        Sprachen. Deutsch wortgleich steht in TaskFormModelTests. Zeitzone Europe/Berlin, „jetzt“ ist Di 2026-11-17 10:00 (Ortszeit).
// Stand: 2026-12-19
namespace ClaudeCockpit.App.JsTests;

public sealed class TaskFormModelEnglishTests
{
    private const string EnglishQuery = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string Prelude = "const now = Date.parse('2026-11-17T10:00:00+01:00');\nconst german = /[äöüÄÖÜß„“]/;\n";

    private static JsModule En() =>
        JsModule.LoadWithQuery(EnglishQuery, TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"),
            "task-form-model.js", "texts/task-form.js", "format.js");

    private static JsModule De() =>
        JsModule.Load(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), "task-form-model.js", "texts/task-form.js", "format.js");

    [Fact]
    public void Taktarten_englisch() => En().Check(Prelude + """
        eq(SCHEDULE_KINDS.map(k => k.value), ['everyHours', 'daily', 'everyDays', 'weekdays', 'everyWeeks', 'monthly', 'once', 'cron', 'manual'], 'Schlüssel');
        eq(SCHEDULE_KINDS.map(k => k.label), ['every n hours', 'daily', 'every n days', 'on weekdays', 'every n weeks', 'monthly', 'once',
          'custom cron expression', 'manual only'], 'Takt-Arten');
        eq(APPROVAL_CHOICES.map(a => [a.value, a.label]), [['inherit', 'Like your sessions'], ['default', 'Allowed tools only'],
          ['acceptEdits', 'Edits allowed'], ['auto', 'Auto']], 'Freigabewörter');
        eq(APPROVAL_CHOICES.some(a => german.test(a.hint)), false, 'Hinweise ohne deutsches Zeichen');
        eq(intervalOf('everyDays').label, 'Interval in days (2–365)', 'Abstand');
        """);

    [Fact]
    public void Taktarten_deutsch_wie_bisher() => De().Check("""
        eq(SCHEDULE_KINDS.map(k => k.label), ['alle n Stunden', 'täglich', 'alle n Tage', 'an Wochentagen', 'alle n Wochen', 'monatlich',
          'einmalig', 'eigener Cron-Ausdruck', 'nur von Hand'], 'Takt-Arten');
        eq(APPROVAL_CHOICES.map(a => a.label), ['Wie deine Sitzungen', 'Nur erlaubte Werkzeuge', 'Dateien ändern erlaubt', 'Auto'], 'Freigabewörter');
        eq(APPROVAL_CHOICES[0].hint, 'Kein eigener Modus: es gilt der Standard aus deinen Einstellungen.', 'Hinweis');
        """);

    [Fact]
    public void Wochentage_aus_format_deutsch() => De().Check("""
        eq(WEEKDAY_CHOICES.map(d => d.value), [1, 2, 3, 4, 5, 6, 0], 'Montag zuerst, 0 = Sonntag');
        eq(WEEKDAY_CHOICES.map(d => d.short), ['Mo', 'Di', 'Mi', 'Do', 'Fr', 'Sa', 'So'], 'kurz');
        eq(WEEKDAY_CHOICES.map(d => d.label), ['Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag', 'Samstag', 'Sonntag'], 'lang');
        """);

    [Fact]
    public void Wochentage_aus_format() => En().Check("""
        eq(WEEKDAY_CHOICES.map(d => d.value), [1, 2, 3, 4, 5, 6, 0], 'Montag zuerst, 0 = Sonntag');
        eq(WEEKDAY_CHOICES.map(d => d.short), ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'], 'kurz');
        eq(WEEKDAY_CHOICES.map(d => d.label), ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'], 'lang');
        eq(WEEKDAY_CHOICES.every((d, i) => d.short === weekdayShortOf(d.value) && d.label === weekdayLongOf(d.value)), true, 'dieselben Wörter wie format.js');
        """);

    [Fact]
    public void Pruefsaetze_englisch_ohne_deutsche_Zeichen() => En().Check(Prelude + """
        const empty = emptyDraft('');
        const errors = validateLocal({ ...empty, name: '', prompt: 'x', folder: 'relativ', model: '-x', effort: 'a b', maxMinutes: '1',
          maxBudgetUsd: 'abc', allowedTools: 'Read Bash', approval: 'x' });
        eq(errors.name, 'The name is missing.', 'Name');
        eq(errors.prompt, 'The prompt needs at least two words (a single word could be taken by Claude as a command of its own).', 'Auftrag');
        eq(errors.folder, 'The folder must be a local path with a drive letter (e.g. C:\\Projects\\Example).', 'Ordner');
        eq(errors.maxMinutes, 'The time limit must be between 5 and 240 minutes.', 'Höchstdauer');
        eq(errors.maxBudgetUsd, 'Budget limit as an amount in dollars, e.g. 1.50 (empty = no limit).', 'Höchstkosten');
        eq(errors.allowedTools, 'The rule "Read Bash" contains whitespace outside parentheses – Claude would turn it into several rules, so this does not work.', 'Regel');
        eq(errors.approval, 'Unknown permission mode.', 'Modus');
        eq(Object.values(errors).some(t => german.test(t)), false, 'validateLocal ohne deutsche Zeichen');

        const problems = [
          scheduleProblem({ kind: 'everyHours', interval: '99', startTime: '08:00' }),
          scheduleProblem({ kind: 'everyHours', interval: '4', startTime: '' }),
          scheduleProblem({ kind: 'everyHours', interval: '4', startTime: 'abc' }),
          scheduleProblem({ kind: 'daily', times: '' }),
          scheduleProblem({ kind: 'daily', times: '25:00' }),
          scheduleProblem({ kind: 'weekdays', times: '09:00', days: [] }),
          scheduleProblem({ kind: 'monthly', times: '09:00', dayOfMonth: '40' }),
          scheduleProblem({ kind: 'once', onceDate: '', onceTime: '' }),
          scheduleProblem({ kind: 'once', onceDate: '2026-02-30', onceTime: '09:00' }),
          scheduleProblem({ kind: 'cron', cron: '' }),
          scheduleProblem({ kind: 'everyDays', interval: '2', times: '09:00', startDate: 'x' }),
          scheduleProblem({ kind: 'nope' }),
          scheduleProblem({ kind: 'daily', times: Array.from({ length: 25 }, (_, i) => `${String(i % 24).padStart(2, '0')}:${String(i).padStart(2, '0')}`).join(', ') }),
        ];
        eq(problems, [
          'With "every n hours", n must be between 1 and 24.',
          'The start time is missing.',
          '"abc" is not a time (24-hour, e.g. 09:00).',
          'A time is missing.',
          '"25:00" is not a time (24-hour, e.g. 09:00).',
          'No weekday is selected.',
          'The day of the month must be between 1 and 31 or "last day".',
          'Date and time are missing.',
          'The date is invalid.',
          'The cron expression is missing.',
          'The start date is invalid.',
          'Unknown schedule type.',
          'At most 24 times – there must be at least 1 hour between two scheduled times.',
        ], 'scheduleProblem');
        eq(problems.some(t => german.test(t)), false, 'scheduleProblem ohne deutsche Zeichen');

        const rules = ['', '-x', 'a,b', 'Read Bash', 'x'.repeat(501), 'a\u0001b'].map(validateRule);
        eq(rules, [
          'A rule under "Allowed tools" is empty.',
          'The rule "-x" must not start with "-" – Claude would take it for an option.',
          'The rule "a,b" contains a comma – all rules are passed to Claude separated by commas, so this does not work.',
          'The rule "Read Bash" contains whitespace outside parentheses – Claude would turn it into several rules, so this does not work.',
          'A rule can have at most 500 characters.',
          'A rule under "Allowed tools" contains control characters.',
        ], 'validateRule');
        eq(rules.some(t => german.test(t)), false, 'validateRule ohne deutsche Zeichen');
        eq(ruleCheckList('Read\nBash(git log *)\n-x\nRead\n\n  Edit  '), ['Read', 'Bash(git log *)', 'Edit'], 'ruleCheckList: Auswahl bleibt');
        eq(parseTimes('9:00 and 15:30').times, ['09:00', '15:30'], 'Uhrzeiten mit „and“');
        """);

    [Fact]
    public void Pruefsaetze_deutsch_wie_bisher() => De().Check("""
        eq(validateRule('Read Bash'), 'Die Regel „Read Bash“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.', 'Regel');
        eq(scheduleProblem({ kind: 'daily', times: 'abc' }), '„abc“ ist keine Uhrzeit (hh:mm, z. B. 09:00).', 'Uhrzeit');
        eq(validateLocal({ ...emptyDraft('x'), maxMinutes: '1' }).maxMinutes, 'Die Höchstdauer muss zwischen 5 und 240 Minuten liegen.', 'Höchstdauer');
        eq(parseTimes('9:00 und 15:30').times, ['09:00', '15:30'], 'Uhrzeiten mit „und“');
        """);

    [Fact]
    public void parseTimes_nimmt_and_auch_im_deutschen_Profil() => De().Check("""
        const a = parseTimes('9:00 and 15:30');
        const b = parseTimes('9:00 und 15:30');
        eq([a.times, a.error], [['09:00', '15:30'], null], 'and');
        eq([b.times, b.error], [['09:00', '15:30'], null], 'und');
        eq(a, b, 'gleiche Liste');
        """);

    [Fact]
    public void Vorschau_heute_morgen_englisch() => En().Check(Prelude + """
        const view = previewView({ error: null, describe: 'daily at 10:00 PM', next: ['2026-11-17T22:00:00+01:00', '2026-11-18T07:30:00+01:00',
          '2026-11-20T08:00:00+01:00', '2025-11-17T09:00:00+01:00', 'kaputt'] }, now, 'daily');
        eq(view.next, ['today 10:00 PM', 'tomorrow 7:30 AM', 'Fri 11/20 8:00 AM', 'Mon 11/17/2025 9:00 AM'], 'heute und morgen bleiben im 12-Stunden-Profil');
        eq(previewView({ next: [] }, now, 'manual').note, 'No scheduled times – runs only via "Run now".', 'von Hand');
        eq(previewView({ next: [] }, now, 'once').note, 'The time is in the past – the task would never run.', 'einmalig');
        eq(previewView({ next: [] }, now, 'daily').note, 'No scheduled time in the next 400 days.', 'kein Termin');
        eq([view.next, previewView({ next: [] }, now, 'daily').note].flat().some(t => german.test(t)), false, 'ohne deutsche Zeichen');
        eq(previewView({ error: 'bad' }, now, 'daily').error, 'bad', 'Fehler des Hosts unverändert');
        """);

    [Fact]
    public void Vorschau_heute_morgen_deutsch() => De().Check(Prelude + """
        const view = previewView({ next: ['2026-11-17T22:00:00+01:00', '2026-11-18T07:30:00+01:00', '2026-11-20T08:00:00+01:00'] }, now, 'daily');
        eq(view.next, ['heute 22:00', 'morgen 07:30', 'Fr 20.11. 08:00'], 'wie bisher');
        eq(previewView({ next: [] }, now, 'manual').note, 'Keine Termine – Läufe nur über „Jetzt starten“.', 'von Hand');
        """);

    [Fact]
    public void Tag_im_Monat_Ordnungszahl_in_beiden_Sprachen()
    {
        En().Check("""
            const cases = { 1: '1st', 2: '2nd', 3: '3rd', 4: '4th', 10: '10th', 11: '11th', 12: '12th', 13: '13th', 14: '14th', 20: '20th',
              21: '21st', 22: '22nd', 23: '23rd', 24: '24th', 30: '30th', 31: '31st' };
            eq(Object.keys(cases).map(n => taskFormTexts.ordinalDay({ n: Number(n) })), Object.values(cases), 'Endungen');
            """);
        De().Check("""
            eq([1, 2, 11, 21, 31].map(n => taskFormTexts.ordinalDay({ n })), ['1.', '2.', '11.', '21.', '31.'], 'de');
            """);
    }
}
