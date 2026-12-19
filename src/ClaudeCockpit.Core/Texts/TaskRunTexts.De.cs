// TaskRunTexts.De.cs – deutsche Texte der Hinweise eines Laufs
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskRunTextsDe : TaskRunTexts
{
    public override string NeedsReview => TaskRunLegacy.NeedsReview;

    public override string CentralNeedsReview => "Erst prüfen und aktivieren – Claude hat den Auftrag geändert.";

    public override string ReviewStale => TaskRunLegacy.ReviewStale;

    public override string CentralReviewStale => TaskRunLegacy.ReviewStale;   // die Zentrale hat denselben Satz

    public override string AllowStale => TaskRunLegacy.AllowStale;

    public override string RulesNotSaved => "Regeln nicht gespeichert: Aufgaben-Datei belegt oder unlesbar";

    public override string ForcedStopped => "nach dem Ergebnis gestoppt";

    public override string ForcedTimeLimit => "nach dem Ergebnis wegen Zeitlimit beendet";

    public override string Missed(int count)
    {
        if (count >= AutoTaskPlanner.MissedMax)
            return $"mindestens {AutoTaskPlanner.MissedMax.ToString("N0", UiText.FormatCulture)} ältere Termine verpasst";
        return count == 1 ? "1 älterer Termin verpasst" : $"{count.ToString("N0", UiText.FormatCulture)} ältere Termine verpasst";
    }

    public override string RulesRejected(string error) => "Regeln ungültig: " + error;

    public override string StartFailed(int? win32Error, string? executable) => win32Error switch
    {
        2 or 3 => string.IsNullOrEmpty(executable)
            ? "Claude ließ sich nicht starten: Programmdatei nicht gefunden"
            : $"Claude ließ sich nicht starten: Programmdatei nicht gefunden ({executable})",
        { } code => string.Create(CultureInfo.InvariantCulture, $"Claude ließ sich nicht starten (Windows-Fehler {code})"),
        _ => "Claude ließ sich nicht starten",
    };

    public override string TaskInvalid(string field, string check) => $"Aufgabe ungültig: {field}: {check}";

    protected override string ForbiddenValue => "Aufgabe ungültig: verbotener Wert in der Befehlszeile";

    protected override string ClaudeNotFound => "claude.exe nicht gefunden";

    protected override string TestNotExe => "Prüf-Programm muss eine .exe sein";

    protected override string CmdOnly => "claude.exe ist nur über cmd.exe erreichbar – automatische Aufgaben brauchen claude.exe";

    protected override string FolderNotAllowed(string folder) => $"Ordner nicht erlaubt: {folder}";

    protected override string FolderMissing(string folder) => $"Ordner fehlt: {folder}";

    protected override string CommandTooLong(int length) =>
        string.Create(CultureInfo.InvariantCulture, $"Befehlszeile zu lang ({length} Zeichen, höchstens 32 000)");
}
