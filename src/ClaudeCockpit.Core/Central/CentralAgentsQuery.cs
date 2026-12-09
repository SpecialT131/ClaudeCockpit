// CentralAgentsQuery.cs
// Stand: 2026-12-07
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Central;

/// <summary>Eine gelungene Liste aus claude agents --json und ihr Alter.</summary>
public sealed record CentralAgentsList(IReadOnlyList<ClaudeAgentEntry> Agents, TimeSpan Age);

/// <summary>Abfragen claude agents --json der Zentrale (Kopf); thread-sicher.</summary>
public sealed class CentralAgentsQuery
{
    private readonly Lock _gate = new();
    private readonly CentralPollSchedule _schedule = new(CentralPollSchedule.AgentsMinGap);
    private readonly Func<TimeSpan> _clock;
    private Task<CentralAgentsResult>? _running;
    private CentralAgentsResult? _last;
    private TimeSpan _lastAt;                    // Ende der Abfrage, die _last lieferte
    private IReadOnlyList<ClaudeAgentEntry>? _lastGood;
    private TimeSpan _lastGoodAt;

    /// <param name="clock">Monotone Zeit (App: Environment.TickCount64).</param>
    public CentralAgentsQuery(Func<TimeSpan> clock) => _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>Eine Abfrage läuft.</summary>
    public bool Running
    {
        get { lock (_gate) return _running is not null; }
    }

    /// <summary>Den nächsten Taktlauf vorholen (Wiederherstellen, „Aktualisieren“, Wiedereinschalten; CentralPollSchedule.Request).</summary>
    public void Request()
    {
        lock (_gate) _schedule.Request();
    }

    /// <summary>Takt: eine neue Abfrage, wenn keine läuft und der Takt sie freigibt; sonst null.</summary>
    public Task<CentralAgentsResult>? Poll(bool allowed, TimeSpan? interval, Func<Task<CentralAgentsResult>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        TaskCompletionSource<CentralAgentsResult> started;
        lock (_gate)
        {
            // Eine laufende Abfrage sperrt schon TryBegin: Auch eine frische beginnt über TryBegin (Running bis End in Drive).
            if (!_schedule.TryBegin(_clock(), allowed, interval)) return null;
            started = BeginLocked();
        }
        _ = Drive(run, started);
        return started.Task;
    }

    public Task<CentralAgentsResult> FreshAsync(bool allowed, Func<Task<CentralAgentsResult>> run)
    {
        ArgumentNullException.ThrowIfNull(run);
        TaskCompletionSource<CentralAgentsResult> started;
        lock (_gate)
        {
            if (_running is { } current) return current;
            var now = _clock();
            if (RecentLocked(now) is { } recent) return Task.FromResult(recent);
            // TryBegin mit dem Mindestabstand als Takt: läuft nur, wenn seit dem Ende der letzten mindestens 10 s vergingen.
            if (!allowed || !_schedule.TryBegin(now, allowed: true, _schedule.MinGap))
                return Task.FromResult(CentralAgentsResult.Skipped);
            started = BeginLocked();
        }
        _ = Drive(run, started);
        return started.Task;
    }

    /// <summary>Ergebnis der letzten Abfrage, wenn sie vor weniger als 10 s endete; sonst null (Kopf).</summary>
    public CentralAgentsResult? Recent()
    {
        lock (_gate) return RecentLocked(_clock());
    }

    /// <summary>Liste der letzten gelungenen Abfrage mit Alter; null, solange keine gelang.</summary>
    public CentralAgentsList? LastGood()
    {
        lock (_gate)
            return _lastGood is { } list ? new CentralAgentsList(list, _clock() - _lastGoodAt) : null;
    }

    private CentralAgentsResult? RecentLocked(TimeSpan now) =>
        _last is { } last && now >= _lastAt && now - _lastAt < _schedule.MinGap ? last : null;

    private TaskCompletionSource<CentralAgentsResult> BeginLocked()
    {
        var started = new TaskCompletionSource<CentralAgentsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _running = started.Task;
        return started;
    }

    /// <summary>Den Lauf ausführen, danach unter der Sperre beenden (Takt, Ergebnis), erst dann die Wartenden wecken.</summary>
    private async Task Drive(Func<Task<CentralAgentsResult>> run, TaskCompletionSource<CentralAgentsResult> started)
    {
        CentralAgentsResult? result = null;
        Exception? error = null;
        try
        {
            result = await run().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex;
        }
        lock (_gate)
        {
            var now = _clock();
            _schedule.End(now);
            _running = null;
            if (result is not null)
            {
                _last = result;
                _lastAt = now;
                if (result.State == CentralAgentsStates.Ok && result.Agents is { } list)
                {
                    _lastGood = list;
                    _lastGoodAt = now;
                }
            }
        }
        if (error is OperationCanceledException cancelled) started.TrySetCanceled(cancelled.CancellationToken);
        else if (error is not null) started.TrySetException(error);
        else if (result is null) started.TrySetException(new InvalidOperationException("Lauf ohne Ergebnis.")); // de: Protokoll
        else started.TrySetResult(result);
    }
}
