// TaskRunTexts.cs – Texte der Hinweise eines Laufs (run.json „notes“), je Sprache eine Klasse
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Texts;

/// <summary>Texte der Hinweise eines Laufs in der aktuellen Sprache.</summary>
public abstract class TaskRunTexts
{
    /// <summary>Die deutschen Texte (für Zugriffe, die eine Sprache festlegen, und Tests).</summary>
    internal static readonly TaskRunTexts German = new TaskRunTextsDe();

    /// <summary>Die englischen Texte.</summary>
    internal static readonly TaskRunTexts English = new TaskRunTextsEn();

    /// <summary>Die Texte der Sprache, die gerade gilt (bei jedem Zugriff neu gewählt).</summary>
    public static TaskRunTexts Current => UiText.Pick(German, English);

    /// <summary>Aufgabe „bitte prüfen“ im Fenster „Aufgaben“.</summary>
    public abstract string NeedsReview { get; }

    /// <summary>Dasselbe in der Zentrale (ohne Fenster „Aufgaben“).</summary>
    public abstract string CentralNeedsReview { get; }

    /// <summary>Claude hat die Aufgabe inzwischen erneut geändert („Geprüft, aktivieren“ ohne den gezeigten Stand), im Fenster.</summary>
    public abstract string ReviewStale { get; }

    /// <summary>Dasselbe in der Zentrale (ohne Fenster „Aufgaben“).</summary>
    public abstract string CentralReviewStale { get; }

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

    /// <summary>„Aufgabe ungültig: ‹Feld›: ‹Prüfung›“ (Prüfung wie gespeichert, in der Sprache des Schreibers).</summary>
    public abstract string TaskInvalid(string field, string check);

    /// <summary>Satz zu einem abgelehnten Start: <paramref name="reason"/> aus <see cref="AutoTaskLaunchReasons"/> mit seinen Werten
    /// (<c>field</c>+<c>check</c>, <c>folder</c> oder <c>length</c>); null bei unbekanntem Grund oder fehlendem oder unlesbarem Wert.</summary>
    public string? LaunchRejected(string reason, IReadOnlyDictionary<string, string>? values)
    {
        string? Get(string key) => values is not null && values.TryGetValue(key, out var v) ? v : null;
        switch (reason)
        {
            case AutoTaskLaunchReasons.TaskInvalid:
                return Get("field") is { } field && Get("check") is { } check ? TaskInvalid(field, check) : null;
            case AutoTaskLaunchReasons.ForbiddenValue: return ForbiddenValue;
            case AutoTaskLaunchReasons.ClaudeNotFound: return ClaudeNotFound;
            case AutoTaskLaunchReasons.TestNotExe: return TestNotExe;
            case AutoTaskLaunchReasons.CmdOnly: return CmdOnly;
            case AutoTaskLaunchReasons.FolderNotAllowed: return Get("folder") is { } denied ? FolderNotAllowed(denied) : null;
            case AutoTaskLaunchReasons.FolderMissing: return Get("folder") is { } missing ? FolderMissing(missing) : null;
            case AutoTaskLaunchReasons.CommandTooLong:
                return int.TryParse(Get("length"), NumberStyles.None, CultureInfo.InvariantCulture, out var length) ? CommandTooLong(length) : null;
            default: return null;
        }
    }

    /// <summary>Ein Argument außer dem Auftrag enthielt ein verbotenes Wort.</summary>
    protected abstract string ForbiddenValue { get; }

    /// <summary>claude.exe nicht gefunden.</summary>
    protected abstract string ClaudeNotFound { get; }

    /// <summary>Das Prüf-Programm ist keine .exe.</summary>
    protected abstract string TestNotExe { get; }

    /// <summary>claude.exe nur über cmd.exe erreichbar.</summary>
    protected abstract string CmdOnly { get; }

    /// <summary>Ordner nicht erlaubt.</summary>
    protected abstract string FolderNotAllowed(string folder);

    /// <summary>Ordner fehlt.</summary>
    protected abstract string FolderMissing(string folder);

    /// <summary>Befehlszeile zu lang (Länge als Zahl ohne Gruppierung).</summary>
    protected abstract string CommandTooLong(int length);
}
