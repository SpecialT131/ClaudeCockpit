// CentralPolling.cs – Takt der Zentrale (claude agents --json, Rückfall der Statusdateien) und Auswertung eines Laufs von
//                     claude agents --json
// Stand: 2026-11-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Central;

/// <summary>Stand der Abfrage claude agents --json (Kopf): die Liste nur bei <see cref="CentralAgentsStates.Ok"/>.</summary>
public sealed record CentralAgentsResult(IReadOnlyList<ClaudeAgentEntry>? Agents, string State)
{
    /// <summary>Keine Abfrage: central.agentsPoll = 0 oder kein startbares Claude.</summary>
    public static CentralAgentsResult Off { get; } = new(null, CentralAgentsStates.Off);

    /// <summary>Vor der ersten Abfrage.</summary>
    public static CentralAgentsResult Pending { get; } = new(null, CentralAgentsStates.Pending);

    /// <summary>Frische Abfrage nicht erlaubt: für den Abgleich wie gescheitert, nie in den Stand der Seite.</summary>
    public static CentralAgentsResult Skipped { get; } = new(null, CentralAgentsStates.Failed);

    /// <summary>Auswertung eines Laufs: <paramref name="exited"/> = Prozess beendet (sonst Zeitlimit, Überlauf, Start- oder
    /// Lesefehler), dann <paramref name="exitCode"/> und <paramref name="stdout"/>. Wirft nie.</summary>
    public static CentralAgentsResult FromRun(bool exited, int exitCode, string? stdout) =>
        exited && exitCode == 0 && ClaudeAgentsList.Parse(stdout) is { } list
            ? new CentralAgentsResult(list, CentralAgentsStates.Ok)
            : new CentralAgentsResult(null, CentralAgentsStates.Failed);
}

/// <summary>Freigabe der Läufe eines Takts (Kopf); nur UI-Thread.</summary>
/// <param name="minGap">Mindestabstand nach dem Ende des letzten Laufs; negativ gilt wie 0.</param>
public sealed class CentralPollSchedule(TimeSpan minGap = default)
{
    /// <summary>Rückfall-Takt der Statusdateien, solange die Zentrale nicht minimiert ist.</summary>
    public static readonly TimeSpan StatusFallback = TimeSpan.FromSeconds(10);

    /// <summary>Mindestabstand zweier Aufrufe von claude agents --json: eine Liste, die jünger ist, gilt als frisch.</summary>
    public static readonly TimeSpan AgentsMinGap = TimeSpan.FromSeconds(10);

    private TimeSpan? _endedAt;
    private bool _requested;

    /// <summary>Mindestabstand dieses Takts (Kopf).</summary>
    public TimeSpan MinGap { get; } = minGap < TimeSpan.Zero ? TimeSpan.Zero : minGap;

    /// <summary>Ende des letzten Laufs; null, solange keiner lief.</summary>
    public TimeSpan? EndedAt => _endedAt;

    /// <summary>Ein Lauf ist freigegeben und noch nicht beendet.</summary>
    public bool Running { get; private set; }

    /// <summary>Takt aus <c>central.agentsPoll</c>: Sekunden, 0 oder kleiner = aus.</summary>
    public static TimeSpan? AgentsInterval(int agentsPollSeconds) =>
        agentsPollSeconds > 0 ? TimeSpan.FromSeconds(agentsPollSeconds) : null;

    /// <summary>Den nächsten Lauf vorholen (Wiederherstellen, „Aktualisieren“, Wiedereinschalten); gilt, sobald die Stufe ihn
    /// erlaubt und der Mindestabstand vorbei ist – innerhalb des Mindestabstands ist er erfüllt (Kopf).</summary>
    public void Request() => _requested = true;

    /// <summary>true = jetzt einen Lauf starten (Kopf); danach <see cref="End"/>.</summary>
    public bool TryBegin(TimeSpan now, bool allowed, TimeSpan? interval)
    {
        if (!allowed || interval is not { } every || Running) return false;
        if (_endedAt is { } ended)
        {
            var since = now - ended;
            if (since < MinGap)
            {
                _requested = false;   // die Liste ist jünger als der Mindestabstand und gilt als frisch
                return false;
            }
            if (!_requested && since < (every > MinGap ? every : MinGap)) return false;
        }
        _requested = false;
        Running = true;
        return true;
    }

    /// <summary>Lauf beendet (auch gescheitert); die Frist läuft ab <paramref name="now"/>.</summary>
    public void End(TimeSpan now)
    {
        Running = false;
        _endedAt = now;
    }
}
