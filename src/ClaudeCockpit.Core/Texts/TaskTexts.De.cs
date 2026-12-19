// TaskTexts.De.cs – deutsche Texte der Aufgaben
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskTextsDe : TaskTexts
{
    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Clock(DateTime time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public override IReadOnlyList<string> WeekdaysShort => ["Mo", "Di", "Mi", "Do", "Fr", "Sa", "So"];

    public override string DayRange(string first, string last) => first + "–" + last;

    public override string EveryHour => "jede Stunde";

    public override string EveryHours(int n) => $"alle {n.ToString(CultureInfo.InvariantCulture)} Stunden";

    public override string HourStartSuffix(TimeOnly time) => " ab " + Clock(time);

    public override string HourDaySuffix(DateOnly date) => " am " + Date(date);

    public override string Daily => "täglich";

    public override string EveryDays(int n) => $"alle {n.ToString(CultureInfo.InvariantCulture)} Tage";

    public override string EveryWeek => "jede Woche ";

    public override string EveryWeeks(int n) => $"alle {n.ToString(CultureInfo.InvariantCulture)} Wochen ";

    public override string MonthlyLastDay => "monatlich am letzten Tag";

    public override string MonthlyOn(int day) => $"monatlich am {day.ToString(CultureInfo.InvariantCulture)}.";

    public override string Monthly => "monatlich";

    public override string OnceAt(DateTime at) =>
        $"einmalig am {Date(DateOnly.FromDateTime(at))} um {Clock(at)}";

    public override string Once => "einmalig";

    public override string Cron(string? expression) => "Cron " + expression;

    public override string Manual => "nur von Hand";

    public override string UnknownSchedule => "unbekannter Takt";

    public override string TimesSuffix(IReadOnlyList<TimeOnly> times) => times.Count switch
    {
        0 => "",
        1 => " um " + Clock(times[0]),
        _ => " um " + string.Join(", ", times.Take(times.Count - 1).Select(Clock)) + " und " + Clock(times[^1]),
    };

    public override string StartSuffix(DateOnly date) => " ab " + Date(date);

    public override string InheritedUnknown => "bei dir: unbekannt";

    public override string InheritedNotSet => "bei dir: Nachfragen (nichts eingetragen)";

    public override string InRunSuffix => "; im Lauf wie „Nur erlaubte Werkzeuge“";

    public override string InheritedIneffective(string word, string configured, string why) =>
        $"bei dir: {word} (eingetragen ist {configured}, {why})";

    public override string InheritedWithMode(string word, string mode, string? source) =>
        source is null ? $"bei dir: {word} ({mode})" : $"bei dir: {word} ({mode}, {source})";

    public override string InheritedOther(string mode, string? source) =>
        source is null ? $"bei dir: {mode}" : $"bei dir: {mode} ({source})";

    public override string NotEffectiveInProject => "wirkt im Projekt nicht";

    public override string LockedByManagement => "von der Verwaltung gesperrt";

    public override string? SourceLabel(string? source) => source switch
    {
        PermissionDefaults.SourceManaged => "von der Verwaltung vorgegeben",
        PermissionDefaults.SourceLocal => "im Projekt lokal eingetragen",
        PermissionDefaults.SourceProject => "im Projekt eingetragen",
        _ => null,
    };

    public override string? ModeWord(string mode) => mode switch
    {
        "default" or "manual" => "Nachfragen",   // manual: Alias für default (https://code.claude.com/docs/en/permission-modes)
        "acceptEdits" => "Dateien ändern erlaubt",
        "plan" => "nur planen",
        "auto" => "Auto mit Claudes Prüfer",
        "dontAsk" => "nur erlaubte Werkzeuge",
        "bypassPermissions" => "volle Rechte ohne Rückfrage",
        _ => null,
    };

    public override string EndedWithoutResult(int exitCode) =>
        $"Claude endete ohne Ergebnis (Exit-Code {exitCode.ToString(CultureInfo.InvariantCulture)}).";

    public override string SubtypeMissing => "subtype fehlt";

    public override string FallbackName => "Claudes Planung";

    public override string TooFrequent =>
        "Claudes Planung läuft öfter als einmal je Stunde; eine Aufgabe läuft höchstens stündlich – vorgeschlagen ist deshalb „jede Stunde“.";

    public override string FileBusy => "Aufgaben-Datei gerade belegt oder nicht lesbar (zu groß?) – bitte erneut speichern";

    public override string FileBusyAction => "Aufgaben-Datei gerade belegt – bitte noch einmal versuchen.";

    public override string FileUnreadable =>
        "Die Aufgaben-Datei ist unlesbar und bleibt unverändert – erst nach einer Reparatur lässt sich wieder etwas ändern.";

    public override string Elsewhere =>
        "Dieses Gespräch ist schon in einem anderen Programm offen – die Zentrale setzt es nicht ein zweites Mal fort.";

    public override string RunGone => "Den Lauf gibt es nicht mehr.";

    public override string NotResumable => "Dieser Lauf lässt sich nicht im Gespräch fortsetzen: Er ist nicht beendet oder hat keine Sitzung.";

    public override string FolderMissing(string folder) => $"Der Ordner der Aufgabe fehlt: {folder}";

    public override string NotPickedUp => "Kein Cockpit führt Aufgaben aus: Die Anfrage wurde in 10 s nicht abgeholt und zurückgenommen.";

    public override string NotPickedUpByRunner =>
        "Der Ausführer hat die Anfrage in 2 Minuten nicht abgeholt; sie wurde zurückgenommen – bitte noch einmal versuchen.";

    public override string RequestFailed => "Die Anfrage an den Ausführer ließ sich nicht schreiben; Einzelheiten stehen im Protokoll.";

    public override string ContinueFailed => "Das neue Cockpit ließ sich nicht starten; Einzelheiten stehen im Protokoll.";

    public override string ChangeFailed => "Das ging nicht; Einzelheiten stehen im Protokoll.";

    public override string HintHead(string name, string id, string folder, string when) =>
        $"Hinweis aus dem Claude Cockpit zur automatischen Aufgabe „{name}“ (Kennung {id}, Ordner {folder}), {when}.";

    public override string HintHeadNoTask(string id, string when) =>
        $"Hinweis aus dem Claude Cockpit zu einer automatischen Aufgabe (Kennung {id}), {when}.";

    public override string HintRunAt(DateTime start) => "Lauf vom " + start.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture);

    public override string HintNoStart => "Lauf ohne Startzeit";

    public override string HintIntro =>
        "Claude Code hat in diesem Lauf diese Befehle abgelehnt. Sie wechseln mit cd, pushd oder Set-Location den Ordner:";

    public override string HintMore(int n) => $"… und {n.ToString(CultureInfo.InvariantCulture)} weitere";

    public override string HintWhy =>
        "Warum keine Regel hilft: Läufe automatischer Aufgaben haben niemanden, der eine Rückfrage beantwortet. Einen Befehl, der den Ordner wechselt und danach schreibt oder git aufruft, lässt Claude Code dort ohne Rückfrage nicht zu, und keine Regel unter „Erlaubte Werkzeuge“ ändert das – auch nicht Bash(cd *).";

    public override string HintPleaseChange =>
        "Bitte passe den Auftrag der Aufgabe an (Server cockpit-aufgaben, Werkzeug update_task, Feld prompt; ohne den Server ändert der Nutzer den Auftrag im Cockpit mit „Bearbeiten“ – dann gib ihm den neuen Auftrag als Text) und nimm diese Anweisung auf:\n"
        + "„Benutze in Bash- und PowerShell-Befehlen nie cd, pushd oder Set-Location, auch nicht mit && oder in Klammern. Gib Pfade vollständig oder relativ zum Arbeitsordner an, z. B. mkdir \"sub/neu\", git -C \"sub\" status, npm --prefix \"sub\" test, Get-ChildItem -LiteralPath \"sub\". Dateien in anderen Ordnern liest du mit dem Werkzeug Read und vollem Pfad.“";

    public override string HintAlso => "Dazu:";

    public override string HintAllowedByUser =>
        "- Erlaubte Werkzeuge, Freigabemodus und Ordner der Aufgabe ändert nur der Nutzer im Cockpit. Nenne ihm die Regeln, die die neuen Befehle brauchen – einzeln und eng, z. B. Bash(mkdir *). git -C braucht Bash(git *); Bash(git status *) passt nicht auf git -C \"sub\" status. Keine Regel Bash(cd *): Sie ist nie nötig und hilft nicht.";

    public override string HintOtherFolder(string folder) =>
        $"- Liegt die Arbeit in einem anderen Ordner als {folder}, ist es besser, den Ordner der Aufgabe dorthin zu setzen: Schreiben außerhalb des Ordners der Aufgabe lässt keine Regel zu. Lesen dort geht mit dem Werkzeug Read und einer Regel wie Read(//c/Pfad/**).";

    public override string HintTaskFolder => "dem Ordner der Aufgabe";

    public override string HintOutside(string folder, string list) => $"- Diese Befehle wechseln in Ordner außerhalb von {folder}: {list}";

    public override string HintReadRule(string target, string rule) => $"{target} (zum Lesen: {rule})";

    public override string HintRights =>
        "- Die Aufgabe hat erlaubte Werkzeuge oder einen eigenen Freigabemodus: Nach deiner Änderung pausiert das Cockpit sie, bis der Nutzer sie im Cockpit prüft und aktiviert. Sag ihm das.";

    public override string ToastTaskWord => "Aufgabe";

    public override string ToastState(AutoTaskRunState state) => state switch
    {
        AutoTaskRunState.Waiting => "wartet",
        AutoTaskRunState.Running => "läuft",
        AutoTaskRunState.Done => "fertig",
        AutoTaskRunState.ToolDenied => "Werkzeug abgelehnt",
        AutoTaskRunState.QuotaExhausted => "Kontingent erschöpft",
        AutoTaskRunState.Error => "Fehler",
        AutoTaskRunState.BudgetLimit => "Kostengrenze",
        AutoTaskRunState.TimeLimit => "Zeitlimit",
        AutoTaskRunState.Stopped => "gestoppt",
        AutoTaskRunState.Aborted => "abgebrochen",
        _ => ((int)state).ToString(CultureInfo.InvariantCulture),
    };

    public override string QuotaToastBody => "Läufe laufen weiter";
}
