// UpdateResultRule.cs – Soll dieser Prozess das Ergebnis der letzten Installation zeigen?
// Zweck: Genau ein Prozess zeigt das Ergebnis. Rein; die
//        Lebendprüfung kommt als Funktion herein.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

/// <summary>Regel „Ergebnis zeigen“ (im Kopf der Datei).</summary>
public static class UpdateResultRule
{
    /// <summary>Soll der Prozess <paramref name="self"/> das Ergebnis <paramref name="last"/> zeigen? <paramref name="isAlive"/>
    /// prüft Pid und Startzeit (Unix-ms) eines Prozesses.</summary>
    public static bool ShouldShow(UpdateInstallResult? last, UpdateProcessRef self, Func<int, long, bool> isAlive)
    {
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(isAlive);
        if (last is null || last.Shown) return false;
        if (last.Reopening && last.Helper is { } helper && isAlive(helper.Pid, helper.StartedMs)) return false;
        if (last.ShowBy is not { } by) return true;
        if (by.Pid == self.Pid
            && Math.Abs(by.StartedMs - self.StartedMs) <= CockpitStatusStore.StartTolerance.TotalMilliseconds) return true;
        return !isAlive(by.Pid, by.StartedMs);
    }
}
