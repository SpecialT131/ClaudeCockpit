// CockpitStatusRules.cs – Wert state der Statusdatei aus dem Zustand der Hauptsitzung; Drossel für das Schreiben
// Zweck: Das Cockpit leitet
//        den Wert state seiner Statusdatei aus MainStatusTracker (Idle | Working | Waiting), dem Ende von Claude und den
//        Zeiten since und seen ab (DeriveState) und schreibt die Datei höchstens einmal je Sekunde (StatusThrottle).
// Stand: 2026-11-20
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Central;

public static class CockpitStatusRules
{
    /// <summary>Zustand für die Statusdatei aus dem Zustand der Hauptsitzung <paramref name="main"/>, dem Ende von Claude
    /// <paramref name="claudeEnded"/>, der Zeit des letzten Zustandswechsels <paramref name="since"/> und der Zeit, zu der
    /// zuletzt ein Fenster des Cockpits aktiv war.</summary>
    /// <param name="doneHeld">Der Tracker hält „fertig“ zurück, weil Agenten der Hauptsitzung laufen: eine ruhende Hauptsitzung gilt dann als arbeitend.</param>
    public static string DeriveState(MainState main, bool claudeEnded, DateTimeOffset? since, DateTimeOffset? seen,
                                     bool doneHeld = false)
    {
        if (claudeEnded) return CockpitStates.Ended;
        return EffectiveMain(main, doneHeld) switch
        {
            MainState.Waiting => CockpitStates.Waiting,
            MainState.Working => CockpitStates.Working,
            MainState.Idle => since is { } changed && (seen is not { } looked || looked < changed)
                ? CockpitStates.Done
                : CockpitStates.Idle,
            _ => throw new ArgumentOutOfRangeException(nameof(main), main, "Unbekannter Zustand der Hauptsitzung."),
        };
    }

    /// <summary>Zustand der Hauptsitzung, wie die Statusdatei ihn zählt: ruht sie, während der Tracker
    /// „fertig“ zurückhält (<paramref name="doneHeld"/>), gilt sie als arbeitend; sonst unverändert. Auch die Zeiten
    /// (<see cref="CockpitStatusTimes.Observe"/>) zählen so, damit erst das Ende des Zurückhaltens der Wechsel ist.</summary>
    public static MainState EffectiveMain(MainState main, bool doneHeld) =>
        main == MainState.Idle && doneHeld ? MainState.Working : main;
}

/// <summary>Drossel für das Schreiben der Statusdatei: höchstens ein Schreiben je <c>interval</c>, der letzte Stand
/// gewinnt. Regeln im Kopf der Datei.</summary>
public sealed class StatusThrottle
{
    private readonly TimeSpan _interval;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private DateTimeOffset? _last;
    private bool _pending;

    /// <summary>Drossel mit dem Mindestabstand <paramref name="interval"/> (≥ 0) und der Uhr <paramref name="time"/>.</summary>
    public StatusThrottle(TimeSpan interval, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(interval, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(time);
        _interval = interval;
        _time = time;
    }

    /// <summary>Zeitpunkt, ab dem <see cref="Offer"/> wieder true liefert, solange ein Schreiben aussteht; sonst
    /// null.</summary>
    public DateTimeOffset? DueAt
    {
        get
        {
            lock (_gate)
            {
                if (!_pending || _last is not { } last) return null;
                var now = _time.GetUtcNow();
                return now < last ? now : last + _interval;
            }
        }
    }

    /// <summary>true = jetzt schreiben (zählt sofort als Schreiben); false = später, <see cref="DueAt"/> sagt
    /// wann.</summary>
    public bool Offer()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (_last is not { } last || now < last || now - last >= _interval)
            {
                _last = now;
                _pending = false;
                return true;
            }
            _pending = true;
            return false;
        }
    }

    /// <summary>Ein Schreiben ist zu Ende: Der Mindestabstand zählt ab jetzt.</summary>
    public void Written()
    {
        lock (_gate) _last = _time.GetUtcNow();
    }
}
