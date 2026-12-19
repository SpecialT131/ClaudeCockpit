// TaskCheckTexts.De.cs – deutsche Prüfsätze der Aufgaben
// Stand: 2026-12-18
using System.Globalization;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskCheckTextsDe : TaskCheckTexts
{
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);

    public override string NameMissing => "Der Name fehlt.";

    public override string NameTooLong(int max) => $"Der Name darf höchstens {N(max)} Zeichen haben.";

    public override string NameControl => "Der Name darf keine Steuerzeichen enthalten.";

    public override string NameBidi => "Der Name enthält Steuerzeichen der Schreibrichtung.";

    public override string NameTaken => "Eine Aufgabe mit diesem Namen gibt es schon.";

    public override string PromptMissing => "Der Auftrag fehlt.";

    public override string PromptTooLong(int max) => $"Der Auftrag darf höchstens {N(max)} Zeichen haben.";

    public override string PromptStartsWithDash => "Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.";

    public override string PromptNeedsTwoWords =>
        "Der Auftrag braucht mindestens zwei Wörter (ein einzelnes Wort könnte Claude als eigenen Befehl verstehen).";

    public override string PromptControl => "Der Auftrag darf außer Tabulator und Zeilenumbruch keine Steuerzeichen enthalten.";

    public override string PromptBidi => "Der Auftrag enthält Steuerzeichen der Schreibrichtung.";

    public override string FolderMissing => "Der Ordner fehlt.";

    public override string FolderControl => "Der Ordner darf keine Steuerzeichen enthalten.";

    public override string FolderNotLocal => @"Der Ordner muss ein lokaler Pfad mit Laufwerksbuchstaben sein (z. B. C:\Projekte\Beispiel).";

    public override string ScheduleMissing => "Der Takt fehlt.";

    public override string ModelUnsafe =>
        "Das Modell darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).";

    public override string ModelForbidden(string word) => $"Das Modell darf „{word}“ nicht enthalten – {NeverPassed}.";

    public override string EffortUnsafe =>
        "Der Effort darf nur Buchstaben, Ziffern und . _ : [ ] - enthalten (höchstens 64 Zeichen, nicht mit „-“ beginnen).";

    public override string EffortForbidden(string word) => $"Der Effort darf „{word}“ nicht enthalten – {NeverPassed}.";

    public override string NeverPassed => "das gibt das Cockpit nie an Claude weiter";

    public override string BudgetPositive => "Die Höchstkosten müssen größer als 0 sein (leer = keine Grenze).";

    public override string MaxMinutesRange(int min, int max) => $"Die Höchstdauer muss zwischen {N(min)} und {N(max)} Minuten liegen.";

    public override string RulesTooMany(int max) => $"Höchstens {N(max)} Regeln.";

    public override string RuleEmpty => "Eine Regel bei „Erlaubte Werkzeuge“ ist leer.";

    public override string RuleTooLong(int max) => $"Eine Regel darf höchstens {N(max)} Zeichen haben.";

    public override string RuleDash(string rule) => $"Die Regel „{rule}“ darf nicht mit „-“ beginnen – Claude hielte sie sonst für eine Option.";

    public override string RuleControl => "Eine Regel bei „Erlaubte Werkzeuge“ enthält Steuerzeichen.";

    public override string RuleComma(string rule) =>
        $"Die Regel „{rule}“ enthält ein Komma – alle Regeln gehen durch Kommas getrennt an Claude, deshalb geht das nicht.";

    public override string RuleSpace(string rule) =>
        $"Die Regel „{rule}“ enthält Leerraum außerhalb von Klammern – Claude machte daraus mehrere Regeln, deshalb geht das nicht.";

    public override string RuleForbidden(string rule, string word) => $"Die Regel „{rule}“ enthält „{word}“ – {NeverPassed}.";

    public override string ProposedRuleBidi => "Eine vorgeschlagene Regel enthält Steuerzeichen der Schreibrichtung.";

    public override string ProposedRuleEmpty => "Eine vorgeschlagene Regel ist leer.";

    public override string ProposedRulesTooMany(int max) => $"Höchstens {N(max)} Regeln zusammen mit den schon erlaubten.";

    public override string TaskGone => "Die Aufgabe gibt es nicht mehr.";

    // ---- Takt

    public override string EveryHoursRange => "Bei „alle n Stunden“ muss n zwischen 1 und 24 liegen.";

    public override string StartTimeMissing => "Die Startzeit fehlt.";

    public override string WholeMinute => "Uhrzeiten gelten nur auf die volle Minute (ohne Sekunden).";

    public override string TimeMissing => "Es fehlt eine Uhrzeit.";

    public override string EveryDaysRange => "Bei „alle n Tage“ muss n zwischen 2 und 365 liegen.";

    public override string StartDateMissing => "Das Startdatum fehlt.";

    public override string EveryWeeksRange => "Bei „alle n Wochen“ muss n zwischen 1 und 52 liegen.";

    public override string DayOfMonthMissing => "Der Tag im Monat fehlt.";

    public override string DayOfMonthRange => "Der Tag im Monat muss zwischen 1 und 31 liegen oder „letzter Tag“ sein.";

    public override string OnceMissing => "Datum und Uhrzeit fehlen.";

    public override string UnknownKind => "Unbekannte Takt-Art.";

    public override string NoWeekday => "Es ist kein Wochentag gewählt.";

    public override string UnknownWeekday => "Unbekannter Wochentag.";

    public override string CronMissing => "Der Cron-Ausdruck fehlt.";

    public override string CronNever => "Der Cron-Ausdruck trifft innerhalb eines Jahres nie zu.";

    public override string GapTooSmall(DateTime first, DateTime second) =>
        $"Zwischen zwei Terminen muss mindestens 1 Stunde liegen ({Clock(first)} und {Clock(second)}).";

    public override string ScheduleInvalid(string problem) => "Takt ungültig: " + problem;

    private static string Clock(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    // ---- Cron-Ausdruck

    public override string CronEmpty => "Der Cron-Ausdruck ist leer.";

    public override string CronFieldCount(int count) =>
        $"Ein Cron-Ausdruck hat genau 5 Felder ({CronFieldName(0)}, {CronFieldName(1)}, {CronFieldName(2)}, {CronFieldName(3)}, {CronFieldName(4)}), "
        + $"dieser hat {N(count)}.";

    public override string CronFieldName(int index) => index switch
    {
        0 => "Minute",
        1 => "Stunde",
        2 => "Tag im Monat",
        3 => "Monat",
        _ => "Wochentag",
    };

    public override string CronEmptyItem(string field, string text) => $"Feld „{field}“: leerer Eintrag in „{text}“.";

    public override string CronStepNeedsRange(string field, string item) =>
        $"Feld „{field}“: Ein Schritt braucht „*“ oder einen Bereich davor („{item}“).";

    public override string CronRangeBackwards(string field, string range) => $"Feld „{field}“: Der Bereich „{range}“ läuft rückwärts.";

    public override string CronStepRange(string field, string step, int widest) =>
        $"Feld „{field}“: Der Schritt „{step}“ muss eine Zahl von 1 bis {N(widest)} sein.";

    public override string CronNumberMissing(string field) => $"Feld „{field}“: Es fehlt eine Zahl.";

    public override string CronNamesNotAllowed(string field, string text) =>
        $"Feld „{field}“: Namen wie „{text}“ sind nicht erlaubt, nur Zahlen.";

    public override string CronNotNumber(string field, string text) => $"Feld „{field}“: „{text}“ ist keine Zahl.";

    public override string CronOutOfRange(string field, string text, int min, int max) =>
        $"Feld „{field}“: {text} liegt außerhalb von {N(min)} bis {N(max)}.";

    // ---- Aufgaben-Datei

    public override string FileTooLarge => "Die Aufgaben-Datei ist größer als 1 MiB; sie wird nicht verändert.";

    public override string FileUnreadable => "Die Aufgaben-Datei lässt sich nicht lesen (gesperrt oder kein Zugriff); sie wird nicht verändert.";

    public override string FileNotUtf8 => "Die Aufgaben-Datei ist kein gültiges UTF-8; sie wird nicht verändert.";

    public override string FileNotJson => "Die Aufgaben-Datei ist kein gültiges JSON; sie wird nicht verändert.";

    public override string FileUnknownForm => "Die Aufgaben-Datei hat eine unbekannte Form; sie wird nicht verändert.";

    public override string FileUnknownVersion => "Die Aufgaben-Datei hat eine unbekannte Version; sie wird nicht verändert.";

    public override string EntryUnreadable(int index, string reason) =>
        $"Eintrag {N(index)} der Aufgaben-Datei ist unlesbar und bleibt unverändert: {reason}";

    public override string EntryReviewDropped(int index) =>
        $"Eintrag {N(index)} der Aufgaben-Datei: Der gemerkte Stand vor Claudes Änderung wurde übergangen (unlesbar oder ohne „bitte prüfen“).";

    public override string EntryProposalDropped(int index) =>
        $"Eintrag {N(index)} der Aufgaben-Datei: Die von Claude vorgeschlagenen Werkzeuge wurden übergangen (unlesbar oder ohne „bitte prüfen“).";

    public override string TextInvalid => "Ein Text ist ungültig.";

    public override string EntryNotObject => "Der Eintrag ist kein Objekt.";

    public override string IdInvalid => "„id“ ist keine Kennung aus 8 Hex-Zeichen.";

    public override string IdDuplicate => "Die Kennung kommt doppelt vor.";

    public override string AllowedToolsNotList => "„allowedTools“ ist keine Liste.";

    public override string ScheduleNotObject => "„schedule“ ist kein Objekt.";

    public override string ScheduleKindUnknown => "„schedule.kind“ ist keine bekannte Takt-Art.";

    public override string KeyMissing(string key) => $"„{key}“ fehlt.";

    public override string KeyIs(string key, string what) => $"„{key}“ ist {what}.";

    public override string ChangedByWithoutAt => "„changedBy“ ohne „changedAt“.";

    public override string ChangedAtWithoutBy => "„changedAt“ ohne „changedBy“.";

    public override string NeedsReviewWithoutBy => "„needsReview“ ohne „changedBy“.";

    public override string IsNotClaude => "nicht „claude“";

    public override string IsNotText => "kein Text";

    public override string IsNotInteger => "keine ganze Zahl";

    public override string IsNotNumber => "keine Zahl";

    public override string IsNotBoolean => "weder true noch false";

    public override string IsNotList => "keine Liste";

    public override string IsNotWeekday => "kein Wochentag 0–6";

    public override string IsNotApproval => "kein bekannter Freigabemodus";

    public override string IsNotTimestamp => "kein Zeitpunkt mit Offset";

    public override string IsOutsideYears => "außerhalb der Jahre 2000–9000";

    public override string IsNotDate => "kein Datum JJJJ-MM-TT";

    public override string IsNotClock => "keine Uhrzeit hh:mm";

    public override string IsNotLocalTime => "kein Zeitpunkt JJJJ-MM-TTThh:mm";

    // ---- Entwurf

    public override string DraftTimesTooMany(int max) => $"Höchstens {N(max)} Uhrzeiten – zwischen zwei Terminen liegt mindestens 1 Stunde.";

    public override string DraftDaysTooMany(int max) => $"Höchstens {N(max)} Wochentage.";
}
