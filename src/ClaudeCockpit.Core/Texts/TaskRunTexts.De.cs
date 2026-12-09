// TaskRunTexts.De.cs – deutsche Texte der Hinweise eines Laufs
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Texts;

internal sealed class TaskRunTextsDe : TaskRunTexts
{
    public override string NeedsReview => HostTexts.TaskNeedsReview;

    public override string CentralNeedsReview => HostTexts.CentralTaskNeedsReview;

    public override string AllowStale => HostTexts.TaskAllowStale;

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
}
