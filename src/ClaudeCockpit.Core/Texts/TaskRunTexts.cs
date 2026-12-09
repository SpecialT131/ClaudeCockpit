// TaskRunTexts.cs – Texte der Hinweise eines Laufs (run.json „notes“), je Sprache eine Klasse
// Zweck: Zu jedem Code aus AutoTaskRunNoteCodes gehört hier ein Text in der Sprache
//        des lesenden Prozesses. Muster wie BadgeTexts (Kopf dort). Deutsch wörtlich wie das bisherige detail; die
//        Zahl „verpasst“ mit UiText.FormatCulture. Der Fehlertext von rulesRejected und launchRejected bleibt, wie er
//        kam.
// Stand: 2026-12-05
namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte der Hinweise eines Laufs in der aktuellen Sprache.</summary>
public abstract class TaskRunTexts
{
    private static readonly TaskRunTexts De = new TaskRunTextsDe();
    private static readonly TaskRunTexts En = new TaskRunTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static TaskRunTexts Current => UiText.Pick(De, En);

    /// <summary>Aufgabe „bitte prüfen“ im Fenster „Aufgaben“.</summary>
    public abstract string NeedsReview { get; }

    /// <summary>Dasselbe in der Zentrale (ohne Fenster „Aufgaben“).</summary>
    public abstract string CentralNeedsReview { get; }

    /// <summary>„Erlauben“ abgelehnt, weil Claude den Auftrag nach dem Lauf geändert hat.</summary>
    public abstract string AllowStale { get; }

    /// <summary>Regeln konnten nicht gespeichert werden.</summary>
    public abstract string RulesNotSaved { get; }

    /// <summary>Nach dem Ergebnis gestoppt.</summary>
    public abstract string ForcedStopped { get; }

    /// <summary>Nach dem Ergebnis wegen des Zeitlimits beendet.</summary>
    public abstract string ForcedTimeLimit { get; }

    /// <summary>Verpasste Termine: <paramref name="count"/> ab <c>AutoTaskPlanner.MissedMax</c> „mindestens …“; nur für count ≥ 1.</summary>
    public abstract string Missed(int count);

    /// <summary>Regeln abgelehnt mit dem Fehlertext des Prüfers.</summary>
    public abstract string RulesRejected(string error);

    /// <summary>Claude ließ sich nicht starten (Windows-Fehler, Pfad nur bei Fehler 2 oder 3).</summary>
    public abstract string StartFailed(int? win32Error, string? executable);
}
