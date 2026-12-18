// CentralHandoff.cs – Entscheidung beim Start der Zentrale (selbst Zentrale werden, an die laufende weiterreichen, warten
//                     oder aufgeben) und der Eintrag der Zentrale in ihrer Statusdatei
// Stand: 2026-12-17
namespace ClaudeCockpit.Core.Central;

/// <summary>Ergebnis eines Versuchs, den Mutex der Zentrale anzulegen (App: CentralMutex.TryAcquire).</summary>
public enum CentralMutexState
{
    /// <summary>Dieser Versuch hat den Mutex angelegt: dieser Prozess ist die Zentrale.</summary>
    Acquired,

    /// <summary>Der Mutex besteht schon (eine Zentrale läuft, startet oder schließt gerade).</summary>
    Held,

    /// <summary>Ausnahme beim Anlegen (Zugriff verweigert, Objekt anderer Art, Fehler von Windows): unbekannt, ob eine
    /// Zentrale läuft – die Statusdateien entscheiden.</summary>
    Failed,
}

/// <summary>Ergebnis von <see cref="CentralHandoff.Decide"/>: genau einer der vier Fälle.</summary>
public abstract record CentralHandoffDecision
{
    private CentralHandoffDecision()
    {
    }

    /// <summary>Selbst die Zentrale werden (Mutex erhalten): Fenster öffnen.</summary>
    public sealed record Start : CentralHandoffDecision;

    /// <summary>Die laufende Zentrale (Prozess <paramref name="Pid"/>, Fenster <paramref name="Hwnd"/>) bekommt den Befehl;
    /// danach ohne Fenster enden.</summary>
    public sealed record Forward(int Pid, long Hwnd) : CentralHandoffDecision;

    /// <summary>Mutex gehalten, Statusdatei noch nicht da: nach <see cref="CentralHandoff.PollInterval"/> neu fragen.</summary>
    public sealed record Wait : CentralHandoffDecision;

    /// <summary>Nach <see cref="CentralHandoff.MaxWait"/> ohne Statusdatei: ohne Fenster enden (feste Protokollzeile).</summary>
    public sealed record GiveUp : CentralHandoffDecision;
}

/// <summary>Zweitstart der Zentrale und ihr eigener Eintrag (Regeln im Kopf der Datei).</summary>
public static class CentralHandoff
{
    /// <summary>So lange wartet ein Zweitstart höchstens auf die Statusdatei der laufenden Zentrale (Schwerpunkt 3).</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);

    /// <summary>Abstand zweier Runden des Zweitstarts (Mutex und Statusdateien neu fragen).</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Was der Start der Zentrale jetzt tut (Regeln im Kopf der Datei). Wirft nie.</summary>
    /// <param name="mutex">Ergebnis des Versuchs dieser Runde, den Mutex der Zentrale anzulegen.</param>
    /// <param name="running">Eintrag der laufenden Zentrale (<see cref="FindCentral"/>) oder null.</param>
    /// <param name="waited">Seit dem ersten Versuch vergangen.</param>
    /// <param name="forwardFailed">Ein früheres Weiterreichen dieses Starts kam nicht an.</param>
    public static CentralHandoffDecision Decide(CentralMutexState mutex, CockpitStatus? running, TimeSpan waited,
                                                bool forwardFailed = false)
    {
        if (mutex == CentralMutexState.Acquired) return new CentralHandoffDecision.Start();
        var inTime = waited < MaxWait;
        if (running is not null && IsCentralWithWindow(running))
            return !forwardFailed || inTime
                ? new CentralHandoffDecision.Forward(running.Pid, running.Hwnd)
                : new CentralHandoffDecision.GiveUp();
        if (mutex == CentralMutexState.Failed) return new CentralHandoffDecision.Start();
        return inTime ? new CentralHandoffDecision.Wait() : new CentralHandoffDecision.GiveUp();
    }

    /// <summary>Der Eintrag der laufenden Zentrale unter <paramref name="entries"/> (lebende Einträge aus
    /// <see cref="CockpitStatusStore.ReadAll"/>): Art central mit Fenster, die jüngste; sonst null.</summary>
    public static CockpitStatus? FindCentral(IReadOnlyList<CockpitStatus> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        CockpitStatus? best = null;
        foreach (var entry in entries)
        {
            if (entry is null || !IsCentralWithWindow(entry)) continue;
            if (best is null || entry.Started > best.Started || (entry.Started == best.Started && entry.Pid > best.Pid))
                best = entry;
        }
        return best;
    }

    /// <summary>Eintrag der Zentrale für ihre Statusdatei: Art central, Zustand idle, ohne Sitzung.</summary>
    public static CockpitStatus OwnStatus(int pid, long started, long hwnd, DateTimeOffset now, long? lastInput = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        ArgumentOutOfRangeException.ThrowIfNegative(started);
        return new CockpitStatus(CockpitStatusKinds.Central, pid, started, hwnd, Cwd: null, ProjectDir: null, SessionId: null,
                                 Title: null, State: CockpitStates.Idle, WaitingFor: null, Since: null, Seen: null, Model: null,
                                 Effort: null, Context: null, Agents: null, Background: 0, Quota: null, EndHint: null,
                                 Updated: now, LastInput: lastInput);
    }

    private static bool IsCentralWithWindow(CockpitStatus entry) =>
        string.Equals(entry.Kind, CockpitStatusKinds.Central, StringComparison.Ordinal) && entry.Pid > 0 && entry.Hwnd != 0;
}
