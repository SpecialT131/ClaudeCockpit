// TaskRunLegacy.De.cs – die fünf gepinnten deutschen Sätze der Läufe (stehen in gespeicherten run.json)
// Stand: 2026-12-18
namespace ClaudeCockpit.Core.Texts;

/// <summary>Die gepinnten deutschen Sätze der Läufe (Kopf der Datei).</summary>
public static partial class TaskRunLegacy
{
    /// <summary>Aufgabe „bitte prüfen“ im Fenster „Aufgaben“.</summary>
    public const string NeedsReview = "Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und aktivieren.";

    public const string NeedsReviewBefore = "Von Claude geändert – erst im Fenster „Aufgaben“ prüfen und fortsetzen.";

    /// <summary>Claude hat die Aufgabe inzwischen erneut geändert.</summary>
    public const string ReviewStale = "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann aktivieren.";

    public const string ReviewStaleBefore = "Claude hat die Aufgabe inzwischen erneut geändert – bitte den neuen Auftrag ansehen und dann fortsetzen.";

    /// <summary>„Erlauben und erneut starten“ nach einer Änderung des Auftrags durch Claude.</summary>
    public const string AllowStale = "Claude hat den Auftrag nach diesem Lauf geändert – bitte den neuen Auftrag ansehen und die Aufgabe erneut starten oder die Regel im Formular eintragen.";
}
