// TasksStatePump.cs – Regeln für Lesen, Senden und Takt des Stands einer Seite „Aufgaben“ (Fenster oder Bereich der Zentrale)
// Stand: 2026-11-23
namespace ClaudeCockpit.Core.AutoTasks;

/// <summary>Stufe, in der eine Seite „Aufgaben“ liest.</summary>
public enum TasksPageStage
{
    /// <summary>Nichts lesen, nichts senden (Zentrale minimiert).</summary>
    Off,

    /// <summary>Lesen auf Ereignisse (mit slowRefresh, solange dieses Cockpit nicht selbst Ausführer ist (anderes oder keines), dazu alle 60 s); Änderungen gehen an die Seite.</summary>
    Events,

    /// <summary>Wie <see cref="Events"/>, dazu der 2-s-Takt, solange ein Lauf läuft oder der Ausführer nicht dieses Cockpit ist.</summary>
    Full,
}

/// <summary>Ergebnis von <see cref="TasksStatePump.Completed"/>.</summary>
/// <param name="Send">Der Stand ist neu und geht jetzt an die Seite.</param>
/// <param name="ReadAgain">Ein Lesen wurde vorgemerkt und startet jetzt (die Pumpe gilt schon als lesend).</param>
/// <param name="Poll">Abstand des nächsten Lesens aus dem Takt oder null (kein Takt).</param>
public readonly record struct TasksPumpResult(bool Send, bool ReadAgain, TimeSpan? Poll);

/// <summary>Zustand und Regeln des Lesens und Sendens des Stands einer Seite „Aufgaben“; nicht thread-sicher.</summary>
public sealed class TasksStatePump
{
    /// <summary>Takt in Full, solange ein Lauf läuft oder der Ausführer nicht dieses Cockpit ist.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Langsamer Takt der Zentrale ohne eigenen Ausführer (dort kommt kein Changed).</summary>
    public static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(60);

    /// <summary>Mindestabstand zweier Lesen auf Changed des eigenen Ausführers.</summary>
    public static readonly TimeSpan ChangedThrottle = TimeSpan.FromMilliseconds(500);

    private readonly bool _slowRefresh;
    private TasksPageStage _stage = TasksPageStage.Full;
    private bool _reading;
    private bool _readAgain;
    private string? _lastSent;
    private bool _anyRunning;
    private bool _runnerSelf;   // zuletzt gelesener Zustand; vor dem ersten Lesen: fremder Ausführer (Takt bleibt an)

    /// <summary>Neue Pumpe in Stufe <see cref="TasksPageStage.Full"/>.</summary>
    /// <param name="slowRefresh">Der 60-s-Takt in <see cref="TasksPageStage.Events"/> bei fremdem Ausführer (nur Zentrale).</param>
    public TasksStatePump(bool slowRefresh) => _slowRefresh = slowRefresh;

    /// <summary>Aktuelle Stufe.</summary>
    public TasksPageStage Stage => _stage;

    /// <summary>Stufe setzen. true = jetzt lesen: beim Verlassen von Off und beim Wechsel von Events nach Full (der Aufrufer
    /// ruft dann das Lesen und danach <see cref="Completed"/>). Läuft ein Lesen, wird nur nachgeholt (false).</summary>
    public bool SetStage(TasksPageStage stage)
    {
        var old = _stage;
        _stage = stage;
        return Wakes(old, stage) && Begin();
    }

    /// <summary>Ob der Wechsel von <paramref name="from"/> nach <paramref name="to"/> ein Lesen verlangt: beim Verlassen von
    /// Off und von Events nach Full.</summary>
    public static bool Wakes(TasksPageStage from, TasksPageStage to) =>
        from != to && to != TasksPageStage.Off
        && (from == TasksPageStage.Off || (from == TasksPageStage.Events && to == TasksPageStage.Full));

    /// <summary>Ein Lesen anfordern. true = der Aufrufer startet es jetzt; läuft eins, ist ein Nachholen vorgemerkt (false);
    /// in Off wird nichts gelesen (false, das Verlassen von Off liest einmal).</summary>
    public bool Request()
    {
        if (_stage == TasksPageStage.Off) return false;
        return Begin();
    }

    private bool Begin()
    {
        if (_reading)
        {
            _readAgain = true;
            return false;
        }
        _reading = true;
        return true;
    }

    /// <summary>Ein Lesen ist fertig (bei einem Fehler stattdessen <see cref="Failed"/>).</summary>
    public TasksPumpResult Completed(string json, bool anyRunning, bool runnerSelf)
    {
        _reading = false;
        _anyRunning = anyRunning;
        _runnerSelf = runnerSelf;
        var send = _stage != TasksPageStage.Off && !string.Equals(json, _lastSent, StringComparison.Ordinal);
        if (send) _lastSent = json;

        var again = false;
        if (_readAgain)
        {
            _readAgain = false;
            if (_stage != TasksPageStage.Off)
            {
                _reading = true;
                again = true;
            }
        }
        return new TasksPumpResult(send, again, PollFor(anyRunning, runnerSelf));
    }

    /// <summary>Ein Lesen ist gescheitert (Ausnahme): nichts senden; ein vorgemerktes Nachholen startet (<c>ReadAgain</c>), und
    /// der Takt bleibt nach dem zuletzt gelesenen Zustand erhalten (<c>Poll</c>), sonst endete er nach einem Fehler still.</summary>
    public TasksPumpResult Failed()
    {
        _reading = false;
        var again = false;
        if (_readAgain)
        {
            _readAgain = false;
            if (_stage != TasksPageStage.Off)
            {
                _reading = true;
                again = true;
            }
        }
        return new TasksPumpResult(false, again, PollFor(_anyRunning, _runnerSelf));
    }

    /// <summary>Neue Seite oder Handschlag: der nächste Stand geht wieder hinaus, auch ein gleicher.</summary>
    public void Reset() => _lastSent = null;

    /// <summary>Seit dem letzten <see cref="Reset"/> ging ein Stand an die Seite (Bedingung für task-select und task-prefill).</summary>
    public bool HasSent => _lastSent is not null;

    /// <summary>Ein Stand ging ohne Lesen an die Seite (Stand „aus“ ohne Dienst): zählt wie gesendet; startet und belegt kein
    /// Lesen.</summary>
    public void MarkSent(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        _lastSent = json;
    }

    /// <summary>Takt nach der Stufe von jetzt und dem zuletzt gelesenen Zustand (wie <see cref="TasksPumpResult.Poll"/>);
    /// nach einem <see cref="SetStage"/> ohne Lesen setzt der Aufrufer damit seinen Zeitgeber neu.</summary>
    public TimeSpan? Poll => PollFor(_anyRunning, _runnerSelf);

    /// <summary>Wartezeit bis zum nächsten Lesen auf Changed: der Rest von <see cref="ChangedThrottle"/> nach
    /// <paramref name="sinceLast"/> (negativ = volle Drossel, abgelaufen = <see cref="TimeSpan.Zero"/>).</summary>
    public TimeSpan ChangedDelay(TimeSpan sinceLast)
    {
        if (sinceLast < TimeSpan.Zero) return ChangedThrottle;
        var rest = ChangedThrottle - sinceLast;
        return rest > TimeSpan.Zero ? rest : TimeSpan.Zero;
    }

    private TimeSpan? PollFor(bool anyRunning, bool runnerSelf)
    {
        if (_stage == TasksPageStage.Off) return null;
        if (_stage == TasksPageStage.Full && (anyRunning || !runnerSelf)) return PollInterval;
        if (_slowRefresh && !runnerSelf) return SlowInterval;
        return null;
    }
}
