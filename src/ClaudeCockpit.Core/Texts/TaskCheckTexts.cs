// TaskCheckTexts.cs – Prüfsätze der Aufgaben (AutoTask.Validate, Regeln, Vorschläge, Namen), je Sprache eine Klasse
// Zweck: Alles, was eine Prüfung von Aufgabendaten sagt, steht hier, damit Oberfläche und
//        Server (cockpit-mcp.exe, NativeAOT, ohne Reflexion) dieselben Sätze zeigen. Muster wie TaskRunTexts. Deutsch
//        wörtlich wie bisher; Zahlen in Deutsch ohne Gruppierung wie heute, in Englisch über UiText.FormatCulture.
//        Die Sätze sind Anzeige, nie Bedeutung: entschieden wird nach dem Feldschlüssel. Spätere Tasks ergänzen
//        den Typ um Takt, Cron und Aufgaben-Datei.
// Stand: 2026-12-18
namespace ClaudeCockpit.Core.Texts;

/// <summary>Prüfsätze der Aufgaben in der aktuellen Sprache.</summary>
public abstract class TaskCheckTexts
{
    /// <summary>Die deutschen Texte (für Zugriffe, die eine Sprache festlegen, und Tests).</summary>
    internal static readonly TaskCheckTexts German = new TaskCheckTextsDe();

    /// <summary>Die englischen Texte.</summary>
    internal static readonly TaskCheckTexts English = new TaskCheckTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static TaskCheckTexts Current => UiText.Pick(German, English);

    // ---- Feld „name“

    /// <summary>Name leer.</summary>
    public abstract string NameMissing { get; }

    /// <summary>Name länger als <paramref name="max"/>.</summary>
    public abstract string NameTooLong(int max);

    /// <summary>Name mit Steuerzeichen.</summary>
    public abstract string NameControl { get; }

    /// <summary>Name mit Steuerzeichen der Schreibrichtung (nur Eingaben von Claude).</summary>
    public abstract string NameBidi { get; }

    /// <summary>Es gibt schon eine Aufgabe mit diesem Namen.</summary>
    public abstract string NameTaken { get; }

    // ---- Feld „prompt“

    /// <summary>Auftrag leer.</summary>
    public abstract string PromptMissing { get; }

    /// <summary>Auftrag länger als <paramref name="max"/>.</summary>
    public abstract string PromptTooLong(int max);

    /// <summary>Auftrag beginnt mit „-“.</summary>
    public abstract string PromptStartsWithDash { get; }

    /// <summary>Auftrag nur ein Wort.</summary>
    public abstract string PromptNeedsTwoWords { get; }

    /// <summary>Auftrag mit Steuerzeichen außer Tab und Zeilenumbruch.</summary>
    public abstract string PromptControl { get; }

    /// <summary>Auftrag mit Steuerzeichen der Schreibrichtung (nur Eingaben von Claude).</summary>
    public abstract string PromptBidi { get; }

    // ---- Feld „folder“

    /// <summary>Ordner leer.</summary>
    public abstract string FolderMissing { get; }

    /// <summary>Ordner mit Steuerzeichen.</summary>
    public abstract string FolderControl { get; }

    /// <summary>Ordner kein lokaler Pfad mit Laufwerksbuchstaben.</summary>
    public abstract string FolderNotLocal { get; }

    // ---- Feld „schedule“

    /// <summary>Kein Takt.</summary>
    public abstract string ScheduleMissing { get; }

    // ---- Feld „model“ und „effort“

    /// <summary>Modell mit unerlaubten Zeichen oder zu lang.</summary>
    public abstract string ModelUnsafe { get; }

    /// <summary>Modell enthält das verbotene Wort <paramref name="word"/>.</summary>
    public abstract string ModelForbidden(string word);

    /// <summary>Effort mit unerlaubten Zeichen oder zu lang.</summary>
    public abstract string EffortUnsafe { get; }

    /// <summary>Effort enthält das verbotene Wort <paramref name="word"/>.</summary>
    public abstract string EffortForbidden(string word);

    /// <summary>Zusatz hinter einem verbotenen Wort („das gibt das Cockpit nie an Claude weiter“).</summary>
    public abstract string NeverPassed { get; }

    // ---- Kosten und Dauer

    /// <summary>Höchstkosten nicht größer als 0.</summary>
    public abstract string BudgetPositive { get; }

    /// <summary>Höchstdauer außerhalb von <paramref name="min"/> bis <paramref name="max"/> Minuten.</summary>
    public abstract string MaxMinutesRange(int min, int max);

    // ---- Erlaubte Werkzeuge (Regeln); <paramref name="rule"/> kommt schon gekürzt (AutoTask.Short)

    /// <summary>Mehr als <paramref name="max"/> Regeln.</summary>
    public abstract string RulesTooMany(int max);

    /// <summary>Regel leer.</summary>
    public abstract string RuleEmpty { get; }

    /// <summary>Regel länger als <paramref name="max"/>.</summary>
    public abstract string RuleTooLong(int max);

    /// <summary>Regel beginnt mit „-“.</summary>
    public abstract string RuleDash(string rule);

    /// <summary>Regel mit Steuerzeichen.</summary>
    public abstract string RuleControl { get; }

    /// <summary>Regel mit Komma.</summary>
    public abstract string RuleComma(string rule);

    /// <summary>Regel mit Leerraum außerhalb von Klammern.</summary>
    public abstract string RuleSpace(string rule);

    /// <summary>Regel enthält das verbotene Wort <paramref name="word"/>.</summary>
    public abstract string RuleForbidden(string rule, string word);

    // ---- Vorgeschlagene Regeln (nur Eingaben von Claude)

    /// <summary>Vorgeschlagene Regel mit Steuerzeichen der Schreibrichtung.</summary>
    public abstract string ProposedRuleBidi { get; }

    /// <summary>Vorgeschlagene Regel leer.</summary>
    public abstract string ProposedRuleEmpty { get; }

    /// <summary>Mehr als <paramref name="max"/> Regeln zusammen mit den schon erlaubten.</summary>
    public abstract string ProposedRulesTooMany(int max);

    // ---- Aufgabe nicht (mehr) da

    /// <summary>Die Aufgabe steht nicht mehr in der Aufgaben-Datei.</summary>
    public abstract string TaskGone { get; }

    // ---- Takt (AutoTaskSchedule.Validate)

    /// <summary>„alle n Stunden“: n nicht zwischen 1 und 24.</summary>
    public abstract string EveryHoursRange { get; }

    /// <summary>Startzeit fehlt.</summary>
    public abstract string StartTimeMissing { get; }

    /// <summary>Uhrzeiten nur auf die volle Minute.</summary>
    public abstract string WholeMinute { get; }

    /// <summary>Es fehlt eine Uhrzeit.</summary>
    public abstract string TimeMissing { get; }

    /// <summary>„alle n Tage“: n nicht zwischen 2 und 365.</summary>
    public abstract string EveryDaysRange { get; }

    /// <summary>Startdatum fehlt.</summary>
    public abstract string StartDateMissing { get; }

    /// <summary>„alle n Wochen“: n nicht zwischen 1 und 52.</summary>
    public abstract string EveryWeeksRange { get; }

    /// <summary>Tag im Monat fehlt.</summary>
    public abstract string DayOfMonthMissing { get; }

    /// <summary>Tag im Monat nicht zwischen 1 und 31 und nicht „letzter Tag“.</summary>
    public abstract string DayOfMonthRange { get; }

    /// <summary>Einmalig ohne Datum und Uhrzeit.</summary>
    public abstract string OnceMissing { get; }

    /// <summary>Unbekannte Takt-Art.</summary>
    public abstract string UnknownKind { get; }

    /// <summary>Kein Wochentag gewählt.</summary>
    public abstract string NoWeekday { get; }

    /// <summary>Unbekannter Wochentag.</summary>
    public abstract string UnknownWeekday { get; }

    /// <summary>Cron-Ausdruck fehlt.</summary>
    public abstract string CronMissing { get; }

    /// <summary>Cron-Ausdruck trifft innerhalb eines Jahres nie zu.</summary>
    public abstract string CronNever { get; }

    /// <summary>Zwei Termine liegen weniger als eine Stunde auseinander; die Uhrzeiten folgen dem Profil der Sprache.</summary>
    public abstract string GapTooSmall(DateTime first, DateTime second);

    /// <summary>Ein Takt in der Aufgaben-Datei ist ungültig; <paramref name="problem"/> ist der Satz des Takts.</summary>
    public abstract string ScheduleInvalid(string problem);

    // ---- Cron-Ausdruck (CronExpression.TryParse)

    /// <summary>Cron-Ausdruck leer.</summary>
    public abstract string CronEmpty { get; }

    /// <summary>Cron-Ausdruck mit <paramref name="count"/> statt 5 Feldern.</summary>
    public abstract string CronFieldCount(int count);

    /// <summary>Name des Cron-Felds 0 bis 4 (Minute, Stunde, Tag im Monat, Monat, Wochentag).</summary>
    public abstract string CronFieldName(int index);

    /// <summary>Leerer Eintrag in einer Liste des Felds.</summary>
    public abstract string CronEmptyItem(string field, string text);

    /// <summary>Ein Schritt ohne „*“ oder Bereich davor.</summary>
    public abstract string CronStepNeedsRange(string field, string item);

    /// <summary>Bereich läuft rückwärts.</summary>
    public abstract string CronRangeBackwards(string field, string range);

    /// <summary>Schritt keine Zahl von 1 bis <paramref name="widest"/>.</summary>
    public abstract string CronStepRange(string field, string step, int widest);

    /// <summary>Eine Zahl fehlt.</summary>
    public abstract string CronNumberMissing(string field);

    /// <summary>Namen wie MON sind nicht erlaubt.</summary>
    public abstract string CronNamesNotAllowed(string field, string text);

    /// <summary>Keine Zahl.</summary>
    public abstract string CronNotNumber(string field, string text);

    /// <summary>Zahl außerhalb von <paramref name="min"/> bis <paramref name="max"/>.</summary>
    public abstract string CronOutOfRange(string field, string text, int min, int max);

    // ---- Aufgaben-Datei (AutoTaskStore): Warnungen der ganzen Datei

    /// <summary>Datei größer als 1 MiB.</summary>
    public abstract string FileTooLarge { get; }

    /// <summary>Datei nicht lesbar (gesperrt oder kein Zugriff).</summary>
    public abstract string FileUnreadable { get; }

    /// <summary>Datei kein gültiges UTF-8.</summary>
    public abstract string FileNotUtf8 { get; }

    /// <summary>Datei kein gültiges JSON.</summary>
    public abstract string FileNotJson { get; }

    /// <summary>Datei hat eine unbekannte Form.</summary>
    public abstract string FileUnknownForm { get; }

    /// <summary>Datei hat eine unbekannte Version.</summary>
    public abstract string FileUnknownVersion { get; }

    // ---- Aufgaben-Datei: Warnungen je Eintrag

    /// <summary>Eintrag <paramref name="index"/> ist unlesbar und bleibt unverändert; <paramref name="reason"/> kommt schon gekürzt.</summary>
    public abstract string EntryUnreadable(int index, string reason);

    /// <summary>Der gemerkte Stand vor Claudes Änderung wurde übergangen.</summary>
    public abstract string EntryReviewDropped(int index);

    /// <summary>Die von Claude vorgeschlagenen Werkzeuge wurden übergangen.</summary>
    public abstract string EntryProposalDropped(int index);

    /// <summary>Ein Text ist ungültig (z. B. ein einzelnes Ersatzzeichen).</summary>
    public abstract string TextInvalid { get; }

    // ---- Gründe eines unlesbaren Eintrags (EntryException)

    /// <summary>Der Eintrag ist kein Objekt.</summary>
    public abstract string EntryNotObject { get; }

    /// <summary>„id“ ist keine Kennung aus 8 Hex-Zeichen.</summary>
    public abstract string IdInvalid { get; }

    /// <summary>Die Kennung kommt doppelt vor.</summary>
    public abstract string IdDuplicate { get; }

    /// <summary>„allowedTools“ ist keine Liste.</summary>
    public abstract string AllowedToolsNotList { get; }

    /// <summary>„schedule“ ist kein Objekt.</summary>
    public abstract string ScheduleNotObject { get; }

    /// <summary>„schedule.kind“ ist keine bekannte Takt-Art.</summary>
    public abstract string ScheduleKindUnknown { get; }

    /// <summary>Der Schlüssel <paramref name="key"/> fehlt.</summary>
    public abstract string KeyMissing(string key);

    /// <summary>Der Schlüssel <paramref name="key"/> ist <paramref name="what"/> (eines der Mitglieder <c>Is…</c>).</summary>
    public abstract string KeyIs(string key, string what);

    /// <summary>„changedBy“ ohne „changedAt“.</summary>
    public abstract string ChangedByWithoutAt { get; }

    /// <summary>„changedAt“ ohne „changedBy“.</summary>
    public abstract string ChangedAtWithoutBy { get; }

    /// <summary>„needsReview“ ohne „changedBy“.</summary>
    public abstract string NeedsReviewWithoutBy { get; }

    /// <summary>„nicht „claude““.</summary>
    public abstract string IsNotClaude { get; }

    /// <summary>„kein Text“.</summary>
    public abstract string IsNotText { get; }

    /// <summary>„keine ganze Zahl“.</summary>
    public abstract string IsNotInteger { get; }

    /// <summary>„keine Zahl“.</summary>
    public abstract string IsNotNumber { get; }

    /// <summary>„weder true noch false“.</summary>
    public abstract string IsNotBoolean { get; }

    /// <summary>„keine Liste“.</summary>
    public abstract string IsNotList { get; }

    /// <summary>„kein Wochentag 0–6“.</summary>
    public abstract string IsNotWeekday { get; }

    /// <summary>„kein bekannter Freigabemodus“.</summary>
    public abstract string IsNotApproval { get; }

    /// <summary>„kein Zeitpunkt mit Offset“.</summary>
    public abstract string IsNotTimestamp { get; }

    /// <summary>„außerhalb der Jahre 2000–9000“.</summary>
    public abstract string IsOutsideYears { get; }

    /// <summary>„kein Datum JJJJ-MM-TT“.</summary>
    public abstract string IsNotDate { get; }

    /// <summary>„keine Uhrzeit hh:mm“.</summary>
    public abstract string IsNotClock { get; }

    /// <summary>„kein Zeitpunkt JJJJ-MM-TTThh:mm“.</summary>
    public abstract string IsNotLocalTime { get; }

    // ---- Entwurf aus dem Fenster (AutoTaskStore.Draft)

    /// <summary>Mehr als <paramref name="max"/> Uhrzeiten im Entwurf.</summary>
    public abstract string DraftTimesTooMany(int max);

    /// <summary>Mehr als <paramref name="max"/> Wochentage im Entwurf.</summary>
    public abstract string DraftDaysTooMany(int max);
}
