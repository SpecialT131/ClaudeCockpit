// TaskTexts.cs – Texte der Aufgaben außerhalb der Prüfsätze (Beschreibung des Takts, Freigabe, Ausgabe des Laufs, Entwurf), je Sprache eine Klasse
// Stand: 2026-12-18
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte der Aufgaben in der aktuellen Sprache.</summary>
public abstract class TaskTexts
{
    /// <summary>Die deutschen Texte (für Zugriffe, die eine Sprache festlegen, und Tests).</summary>
    internal static readonly TaskTexts German = new TaskTextsDe();

    /// <summary>Die englischen Texte.</summary>
    internal static readonly TaskTexts English = new TaskTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static TaskTexts Current => UiText.Pick(German, English);

    // ---- Beschreibung des Takts (AutoTaskSchedule.Describe); die Bausteine tragen ihre Leerzeichen selbst

    /// <summary>Die kurzen Wochentage, Montag zuerst (de „Mo“ bis „So“).</summary>
    public abstract IReadOnlyList<string> WeekdaysShort { get; }

    /// <summary>Drei und mehr aufeinanderfolgende Tage als Bereich (de „Mo–Fr“).</summary>
    public abstract string DayRange(string first, string last);

    /// <summary>„jede Stunde“.</summary>
    public abstract string EveryHour { get; }

    /// <summary>„alle n Stunden“.</summary>
    public abstract string EveryHours(int n);

    /// <summary>Startzeit der Stunden-Art (de „ ab 08:00“).</summary>
    public abstract string HourStartSuffix(TimeOnly time);

    /// <summary>Tag, an dem die Stunden-Folge beginnt, wenn 24 nicht durch n aufgeht (de „ am 01.12.2026“).</summary>
    public abstract string HourDaySuffix(DateOnly date);

    /// <summary>„täglich“.</summary>
    public abstract string Daily { get; }

    /// <summary>„alle n Tage“.</summary>
    public abstract string EveryDays(int n);

    /// <summary>„jede Woche“, mit Leerzeichen dahinter (die Wochentage folgen).</summary>
    public abstract string EveryWeek { get; }

    /// <summary>„alle n Wochen“, mit Leerzeichen dahinter (die Wochentage folgen).</summary>
    public abstract string EveryWeeks(int n);

    /// <summary>„monatlich am letzten Tag“.</summary>
    public abstract string MonthlyLastDay { get; }

    /// <summary>„monatlich am 5.“.</summary>
    public abstract string MonthlyOn(int day);

    /// <summary>„monatlich“.</summary>
    public abstract string Monthly { get; }

    /// <summary>„einmalig am 24.12.2026 um 15:30“.</summary>
    public abstract string OnceAt(DateTime at);

    /// <summary>„einmalig“.</summary>
    public abstract string Once { get; }

    /// <summary>„Cron ‹Ausdruck›“; <paramref name="expression"/> kommt schon getrimmt (kann fehlen).</summary>
    public abstract string Cron(string? expression);

    /// <summary>„nur von Hand“.</summary>
    public abstract string Manual { get; }

    /// <summary>„unbekannter Takt“.</summary>
    public abstract string UnknownSchedule { get; }

    /// <summary>Uhrzeiten hinter einem Baustein (de „ um 08:00, 12:00 und 18:00“); <paramref name="times"/> aufsteigend und ohne
    /// doppelte, leer = „“.</summary>
    public abstract string TimesSuffix(IReadOnlyList<TimeOnly> times);

    /// <summary>Startdatum hinter einem Baustein (de „ ab 01.12.2026“).</summary>
    public abstract string StartSuffix(DateOnly date);

    // ---- Freigabemodus „Wie deine Sitzungen“

    /// <summary>Der geerbte Modus ist nicht ermittelt.</summary>
    public abstract string InheritedUnknown { get; }

    /// <summary>Nichts eingetragen (ohne den Zusatz <see cref="InRunSuffix"/>).</summary>
    public abstract string InheritedNotSet { get; }

    /// <summary>Zusatz hinter „Nachfragen“: Im Lauf mit -p fragt Claude nie, es lehnt ab.</summary>
    public abstract string InRunSuffix { get; }

    /// <summary>Der eingetragene Wert <paramref name="configured"/> wirkt nicht; <paramref name="why"/> ist
    /// <see cref="NotEffectiveInProject"/> oder <see cref="LockedByManagement"/>.</summary>
    public abstract string InheritedIneffective(string word, string configured, string why);

    /// <summary>Wort und Modus, dazu die Ebene, wenn eine bekannt ist.</summary>
    public abstract string InheritedWithMode(string word, string mode, string? source);

    /// <summary>Unbekannter Modus: er erscheint, wie er ist (bereinigt), dazu die Ebene.</summary>
    public abstract string InheritedOther(string mode, string? source);

    /// <summary>„wirkt im Projekt nicht“ (Ebene lokal oder Projekt).</summary>
    public abstract string NotEffectiveInProject { get; }

    /// <summary>„von der Verwaltung gesperrt“.</summary>
    public abstract string LockedByManagement { get; }

    /// <summary>Wort für die Ebene (Verwaltung, lokal, Projekt); null für jede andere.</summary>
    public abstract string? SourceLabel(string? source);

    /// <summary>Wort für einen dokumentierten Modus; null für jeden anderen Wert.</summary>
    public abstract string? ModeWord(string mode);

    // ---- Ausgabe eines Laufs (AutoTaskOutputReader.Read); beim Lesen gebildet, also in der Sprache des Lesers

    /// <summary>Claude endete ohne Ergebnisnachricht, der Exit-Code ist bekannt.</summary>
    public abstract string EndedWithoutResult(int exitCode);

    /// <summary>Die Ergebnisnachricht nennt kein <c>subtype</c>.</summary>
    public abstract string SubtypeMissing { get; }

    // ---- Entwurf aus Claudes Planung (AutoTaskDrafts); Sprache des Schreibers

    /// <summary>Name, wenn vom Prompt nach dem Bereinigen nichts bleibt.</summary>
    public abstract string FallbackName { get; }

    /// <summary>Warnung im Formular, wenn Claudes Planung öfter als stündlich läuft.</summary>
    public abstract string TooFrequent { get; }


    /// <summary>task-save, Feld „_“: Der Mutex der Aufgaben-Datei war belegt (de „Aufgaben-Datei gerade belegt oder nicht lesbar …“).</summary>
    public abstract string FileBusy { get; }

    /// <summary>Pausieren, Aktivieren oder Löschen: Aufgaben-Datei belegt.</summary>
    public abstract string FileBusyAction { get; }

    /// <summary>Die Aufgaben-Datei ist als Ganzes unlesbar (sie bleibt unverändert).</summary>
    public abstract string FileUnreadable { get; }

    /// <summary>„Im Gespräch fortsetzen“ trifft ein Gespräch, das in einem anderen Programm offen ist (Zentrale).</summary>
    public abstract string Elsewhere { get; }

    /// <summary>Der Lauf steht nicht mehr unter den Laufordnern der Aufgabe.</summary>
    public abstract string RunGone { get; }

    /// <summary>„Im Gespräch fortsetzen“ ohne beendeten Lauf mit einer Sitzung in GUID-Form.</summary>
    public abstract string NotResumable { get; }

    /// <summary>Der Ordner der Aufgabe fehlt; <paramref name="folder"/> kommt schon geglättet und gekürzt (das geschieht
    /// einmal in der Fassade <c>HostTexts.TaskFolderMissing</c>, nicht je Sprache).</summary>
    public abstract string FolderMissing(string folder);

    /// <summary>Eine Anfrage lag nach 10 s noch da: kein Cockpit führt Aufgaben aus.</summary>
    public abstract string NotPickedUp { get; }

    /// <summary>Ein Ausführer ist da, holte die Anfrage aber in 2 min nicht ab.</summary>
    public abstract string NotPickedUpByRunner { get; }

    /// <summary>Die Anfrage an den Ausführer ließ sich nicht schreiben.</summary>
    public abstract string RequestFailed { get; }

    /// <summary>„Im Gespräch fortsetzen“: Das neue Cockpit startete nicht.</summary>
    public abstract string ContinueFailed { get; }

    /// <summary>Speichern, Pausieren, Aktivieren, Löschen oder Lesen scheiterte an etwas anderem als dem Mutex.</summary>
    public abstract string ChangeFailed { get; }


    /// <summary>Kopf mit Aufgabe: Name, Kennung, Ordner (alle schon bereinigt) und <paramref name="when"/> (<see cref="HintRunAt"/> oder <see cref="HintNoStart"/>).</summary>
    public abstract string HintHead(string name, string id, string folder, string when);

    /// <summary>Kopf ohne Aufgabe (gelöscht oder Datei unlesbar).</summary>
    public abstract string HintHeadNoTask(string id, string when);

    /// <summary>„Lauf vom 02.12.2026, 08:15“ (Zeit in der Zone des Aufrufers, Format je Sprache).</summary>
    public abstract string HintRunAt(DateTime start);

    /// <summary>„Lauf ohne Startzeit“.</summary>
    public abstract string HintNoStart { get; }

    /// <summary>Einleitung der Befehlsliste.</summary>
    public abstract string HintIntro { get; }

    /// <summary>„… und n weitere“ als ganzer Satz mit Zahl (ohne führenden „- “).</summary>
    public abstract string HintMore(int n);

    /// <summary>Warum keine Regel hilft.</summary>
    public abstract string HintWhy { get; }

    /// <summary>Bitte an die Sitzung, den Auftrag anzupassen, samt der Anweisung in Anführungszeichen.</summary>
    public abstract string HintPleaseChange { get; }

    /// <summary>„Dazu:“ vor den Stichpunkten.</summary>
    public abstract string HintAlso { get; }

    /// <summary>Stichpunkt: Rechte ändert nur der Nutzer.</summary>
    public abstract string HintAllowedByUser { get; }

    /// <summary>Stichpunkt: Arbeit in einem anderen Ordner; <paramref name="folder"/> ist der Ordner oder <see cref="HintTaskFolder"/>.</summary>
    public abstract string HintOtherFolder(string folder);

    /// <summary>„dem Ordner der Aufgabe“ (wenn die Aufgabe fehlt), passend in <see cref="HintOtherFolder"/>.</summary>
    public abstract string HintTaskFolder { get; }

    /// <summary>Stichpunkt: Ziele außerhalb; <paramref name="list"/> sind die mit „; “ verbundenen Ziele.</summary>
    public abstract string HintOutside(string folder, string list);

    /// <summary>Ziel mit Leseregel: „‹Ziel› (zum Lesen: ‹Regel›)“.</summary>
    public abstract string HintReadRule(string target, string rule);

    /// <summary>Stichpunkt: Die Aufgabe hat Rechte, das Cockpit pausiert sie.</summary>
    public abstract string HintRights { get; }


    /// <summary>Wort vor dem Namen im Titel („Aufgabe“).</summary>
    public abstract string ToastTaskWord { get; }

    /// <summary>Zustandswort im Titel; ein unbekannter Wert als Zahl.</summary>
    public abstract string ToastState(AutoTaskRunState state);

    /// <summary>Text des Kontingent-Toasts („Läufe laufen weiter“).</summary>
    public abstract string QuotaToastBody { get; }
}
