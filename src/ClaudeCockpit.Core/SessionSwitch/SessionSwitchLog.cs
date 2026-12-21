// SessionSwitchLog.cs – Protokollzeilen der Wechsel-Automatik
// Zweck: Deutsche Zeilen mit Codes und Zahlen (de-DE), nie Inhalte: kein Bericht-, Prompt- oder Bildschirmtext, nie Pfade oder
//        Dateinamen aus dem Projekt; von der Sitzung nur die Kurzkennung (8 Zeichen). Rein, ohne Uhr; die Aufrufer schreiben
//        die Zeilen ins Protokoll (Texte nie über Texttypen).
// Stand: 2026-12-21
using System.Globalization;

namespace ClaudeCockpit.Core.SessionSwitch;

public static class SessionSwitchLog
{
    private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.0", De) + " s";

    public static string Configured(bool auto, bool ownRoutine) => // de: Protokoll
        $"Sitzungswechsel: Automatik {(auto ? "an" : "aus")}, eigene Routine {(ownRoutine ? "an" : "aus")}"; // de: Protokoll

    /// <summary>Routine des Cockpits für das Projekt an (wirkt ab dem nächsten Start) oder aus (wirkt sofort).</summary>
    public static string RoutineChanged(bool on) => // de: Protokoll
        on ? "Sitzungswechsel: Routine an (ab nächstem Start)" : "Sitzungswechsel: Routine aus"; // de: Protokoll

    public static string MarkValid(string sessionId) => // de: Protokoll
        $"Sitzungswechsel: Fertig-Marke gültig (Sitzung {(sessionId.Length > 8 ? sessionId[..8] : sessionId)})"; // de: Protokoll

    public static string Waiting(IReadOnlyList<SessionSwitchReason> reasons) => // de: Protokoll
        "Sitzungswechsel: wartet (" + string.Join(", ", reasons.Select(Describe)) + ")"; // de: Protokoll

    private static string Describe(SessionSwitchReason r)
    {
        if (r.Count is { } n) return $"{r.Code}({n.ToString(De)})";
        if (r.Until is { } u) return $"{r.Code}(bis {u.ToString("HH:mm:ss", De)})";
        return r.Code;
    }

    public static string Countdown(int seconds) => // de: Protokoll
        $"Sitzungswechsel: Ankündigung, Wechsel in {seconds.ToString(De)} s"; // de: Protokoll

    public static string Step(int step, TimeSpan took) => // de: Protokoll
        $"Sitzungswechsel: Schritt {step.ToString(De)} nach {Seconds(took)}"; // de: Protokoll

    /// <summary>Erfolg; bei <paramref name="count"/> ≤ 0 (manueller Wechsel) ohne „in Folge“.</summary>
    public static string Finished(TimeSpan total, int count, int max, double? percentBefore) // de: Protokoll
    {
        var line = "Sitzungswechsel: fertig nach " + Seconds(total); // de: Protokoll
        if (count <= 0) return line;
        line += $" ({count.ToString(De)} von {max.ToString(De)} in Folge"; // de: Protokoll
        if (percentBefore is { } p) line += $", Kontext vorher {Math.Round(p, MidpointRounding.AwayFromZero).ToString("0", De)} %"; // de: Protokoll
        return line + ")";
    }

    public static string Paused(string code, int? step) => // de: Protokoll
        step is { } s ? $"Sitzungswechsel: Pause ({code}, Schritt {s.ToString(De)})" : $"Sitzungswechsel: Pause ({code})"; // de: Protokoll

    public static string Cancelled(string code) => $"Sitzungswechsel: abgebrochen ({code})"; // de: Protokoll

    public static string StaleReport(long runId) => // de: Protokoll
        $"Sitzungswechsel: Meldung zu Lauf {runId.ToString(De)} verworfen"; // de: Protokoll
}
