// UpdateIdle.cs – Ruhe-Regel 9.5: Ruhen alle Cockpits so lange, dass ein Update installiert werden darf?
// Zweck: UpdateIdleRule beurteilt die lebenden Statusdateien der Zentrale und
//        der Cockpits zu einem Zeitpunkt; UpdateIdleWatch verlangt, dass die Ruhe 60 s ohne Unterbrechung hält. Rein, ohne
//        Uhr, Dateien und Prozesse.
// Stand: 2026-12-17
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Update;

/// <summary>Ruhe-Regel des Wartenden.</summary>
public static class UpdateIdleRule
{
    /// <summary>So lange muss die letzte Eingabe zurückliegen.</summary>
    public static readonly TimeSpan InputQuiet = TimeSpan.FromMinutes(2);

    /// <summary>Eine Eingabe, die weiter als das in der Zukunft liegt, gilt als Fehlwert und wird übergangen.</summary>
    public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

    /// <summary>Ruhen alle lebenden Einträge <paramref name="living"/> zur Zeit <paramref name="now"/>?</summary>
    public static bool IsQuiet(IReadOnlyList<CockpitStatus> living, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(living);
        var cutoffMs = (now - InputQuiet).ToUnixTimeMilliseconds();
        var futureLimit = (now + FutureTolerance).ToUnixTimeMilliseconds();
        foreach (var status in living)
        {
            // Ein Wert weit in der Zukunft (Uhr zurückgestellt, fehlerhafte Datei) hielte „Ruhe“ dauerhaft auf: ignorieren.
            if (status.LastInput is { } input && input <= futureLimit && input > cutoffMs) return false;
            if (status.Kind != CockpitStatusKinds.Session || status.State == CockpitStates.Ended) continue;
            if (status.State is not (CockpitStates.Done or CockpitStates.Idle)) return false;
            if (status.Agents is { } agents && (agents.Running > 0 || agents.Waiting > 0)) return false;
            if (!string.IsNullOrEmpty(status.WaitingFor)) return false;
            if (status.PromptEmpty != true) return false;
        }
        return true;
    }
}

/// <summary>Verlangt, dass die Ruhe <see cref="Hold"/> ohne Unterbrechung hält. Nur ein Thread.</summary>
public sealed class UpdateIdleWatch
{
    /// <summary>So lange muss die Ruhe ohne Unterbrechung halten.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(60);

    private DateTimeOffset? _since;

    /// <summary>Meldet den Stand eines Takts; <c>true</c>, sobald <paramref name="quiet"/> seit mindestens
    /// <see cref="Hold"/> ohne Unterbrechung gilt. Ein Takt ohne Ruhe beginnt die Zählung neu.</summary>
    public bool Observe(bool quiet, DateTimeOffset now)
    {
        if (!quiet)
        {
            _since = null;
            return false;
        }
        _since ??= now;
        return now - _since.Value >= Hold;
    }
}
