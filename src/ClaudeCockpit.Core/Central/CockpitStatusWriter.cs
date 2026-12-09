// CockpitStatusWriter.cs – schreibt die Statusdatei eines Cockpits gedrosselt im Hintergrund und löscht sie beim Schließen
// Stand: 2026-12-07
namespace ClaudeCockpit.Core.Central;

/// <summary>Schreibt die Statusdatei gedrosselt im Hintergrund (Regeln im Kopf der Datei).</summary>
public sealed class CockpitStatusWriter
{
    /// <summary>Mindestabstand zweier Schreiben.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>Höchstens eine Meldung über ein gescheitertes Schreiben je dieser Zeit.</summary>
    public static readonly TimeSpan FailureLogInterval = TimeSpan.FromMinutes(1);

    /// <summary>Höchstens so oft schreibt eine Änderung nur von quota.at.</summary>
    public static readonly TimeSpan QuotaAtInterval = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time;
    private readonly Action<string> _warn;
    private readonly Func<CockpitStatus, StatusWriteResult> _write;
    private readonly Action<int, long> _delete;
    private readonly StatusThrottle _throttle;
    private readonly Lock _gate = new();
    private CockpitStatus? _latest;    // neuester Stand
    private CockpitStatus? _offered;   // neuester Stand ohne Updated (Vergleich)
    private CockpitStatus? _written;   // zuletzt geschriebener (bzw. als zu groß verworfener) Stand ohne Updated
    private bool _queued;              // ein Schreiben steht in der Schlange
    private ITimer? _timer;            // Fälligkeit nach der Drossel
    private DateTimeOffset _timerDue;   // wann _timer feuert
    private DateTimeOffset? _writtenAt; // Zeit des letzten gelungenen Schreibens (QuotaAtInterval)
    private bool _removed;
    private Task _queue = Task.CompletedTask;
    private Task? _removal;
    private DateTimeOffset? _lastFailureLog;   // nur in der Schlange gelesen und geschrieben

    /// <param name="folder">Ordner der Statusdateien (<see cref="CockpitStatusPaths.Default"/> bzw.
    /// <c>--cockpit-cockpits-dir</c>), voll qualifiziert.</param>
    /// <param name="time">Uhr und Zeitgeber.</param>
    /// <param name="warn">Meldung für das Protokoll (feste Zeilen, Thread-Pool).</param>
    public CockpitStatusWriter(string folder, TimeProvider time, Action<string> warn)
        : this(time, warn, WriteTo(folder), DeleteIn(folder))
    {
    }

    /// <summary>Für Tests: Schreiben und Löschen austauschbar.</summary>
    internal CockpitStatusWriter(TimeProvider time, Action<string> warn, Func<CockpitStatus, StatusWriteResult> write,
                                 Action<int, long> delete)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(warn);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(delete);
        _time = time;
        _warn = warn;
        _write = write;
        _delete = delete;
        _throttle = new StatusThrottle(Interval, time);
    }

    /// <summary>Für Tests: das Ende der Schlange, wie sie jetzt ist.</summary>
    internal Task Idle
    {
        get { lock (_gate) return _queue; }
    }

    /// <summary>Neuer Stand (UI-Thread); geschrieben wird im Hintergrund, höchstens einmal je <see cref="Interval"/>.</summary>
    public void Update(CockpitStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var key = status with { Updated = default };
        lock (_gate)
        {
            if (_removed || key == _offered) return;
            _offered = key;
            _latest = status;
            ScheduleLocked();
        }
    }

    /// <summary>Ab jetzt kein Schreiben mehr; die eigene Datei wird in der Schlange gelöscht (nach einem laufenden
    /// Schreiben). Wartet nicht; mehrfach aufrufbar; wirft nie.</summary>
    public void Remove()
    {
        lock (_gate)
        {
            if (_removed) return;
            _removed = true;
            _timer?.Dispose();
            _timer = null;
            if (_latest is not { } last)
            {
                _removal = Task.CompletedTask;   // nie angeboten: nichts zu löschen
                return;
            }
            var (pid, started) = (last.Pid, last.Started);
            _removal = _queue = _queue.ContinueWith(_ => Delete(pid, started), CancellationToken.None,
                                                    TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        }
    }

    /// <summary><see cref="Remove"/>, falls noch nicht geschehen, und höchstens <paramref name="timeout"/> auf das Löschen
    /// warten. true = gelöscht (oder nichts zu löschen). Wirft nie.</summary>
    public bool WaitRemoved(TimeSpan timeout)
    {
        Remove();
        Task removal;
        lock (_gate) removal = _removal ?? Task.CompletedTask;
        try
        {
            return removal.Wait(timeout);
        }
        catch (Exception ex) when (ex is AggregateException or ObjectDisposedException or ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>Unter <see cref="_gate"/>: Schreiben in die Schlange, wenn die Drossel es erlaubt, sonst Zeitgeber auf ihre
    /// Fälligkeit (ein Zeitgeber zur Zeit; ein früherer ersetzt einen späteren). ändert sich nur
    /// quota.at, erst <see cref="QuotaAtInterval"/> nach dem letzten Schreiben.</summary>
    private void ScheduleLocked()
    {
        if (_queued || _removed) return;
        var now = _time.GetUtcNow();
        if (QuotaAtOnlyLocked() && _writtenAt is { } at && now >= at && now - at < QuotaAtInterval)
        {
            SetTimerLocked(now, at + QuotaAtInterval - now);
            return;
        }
        if (_throttle.Offer())
        {
            _queued = true;
            _queue = _queue.ContinueWith(_ => WriteLatest(), CancellationToken.None, TaskContinuationOptions.DenyChildAttach,
                                         TaskScheduler.Default);
            return;
        }
        SetTimerLocked(now, (_throttle.DueAt ?? now + Interval) - now);
    }

    /// <summary>Unter <see cref="_gate"/>: Unterscheidet sich der angebotene Stand vom geschriebenen nur in quota.at?</summary>
    private bool QuotaAtOnlyLocked() =>
        _offered is { } offered && _written is { } written && offered != written && WithoutQuotaAt(offered) == WithoutQuotaAt(written);

    private static CockpitStatus WithoutQuotaAt(CockpitStatus status) =>
        status.Quota is { } quota ? status with { Quota = quota with { At = default } } : status;

    /// <summary>Unter <see cref="_gate"/>: ein Zeitgeber auf now + <paramref name="due"/>; ein früherer bleibt, ein späterer
    /// wird ersetzt (ein echter Inhalt wartet nicht auf die Minute von quota.at).</summary>
    private void SetTimerLocked(DateTimeOffset now, TimeSpan due)
    {
        if (due < TimeSpan.Zero) due = TimeSpan.Zero;
        var dueAt = now + due;
        if (_timer is not null && _timerDue <= dueAt) return;
        _timer?.Dispose();
        _timerDue = dueAt;
        _timer = _time.CreateTimer(_ => OnDue(), null, due, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Zeitgeber: noch einmal anbieten, wenn seit dem letzten Schreiben ein neuer Stand kam.</summary>
    private void OnDue()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            if (_removed || _offered == _written) return;
            ScheduleLocked();
        }
    }

    /// <summary>Schlange: den neuesten Stand schreiben, danach Written und bei einem neueren Stand neu anbieten. Wirft nie.</summary>
    private void WriteLatest()
    {
        CockpitStatus? status;
        lock (_gate)
        {
            _queued = false;
            if (_removed) return;
            status = _latest;
        }
        if (status is null) return;

        var result = StatusWriteResult.Failed;
        try
        {
            result = _write(status);
        }
        catch (Exception ex)
        {
            LogFailure(ex.GetType().Name);
        }
        if (result is StatusWriteResult.Failed or StatusWriteResult.TooLarge)
            LogFailure(result.ToString());

        lock (_gate)
        {
            _throttle.Written();
            // Failed: dieser Stand gilt als nicht geschrieben (Wiederholung nach der Drossel); TooLarge erst mit einem neuen.
            _written = result == StatusWriteResult.Failed ? null : status with { Updated = default };
            if (result != StatusWriteResult.Failed) _writtenAt = _time.GetUtcNow();
            if (!_removed && _offered != _written) ScheduleLocked();
        }
    }

    /// <summary>Schlange: eigene Datei löschen (fehlt sie oder ist sie gesperrt, nichts). Wirft nie.</summary>
    private void Delete(int pid, long started)
    {
        try
        {
            _delete(pid, started);
        }
        catch (Exception ex)
        {
            Warn($"Zentrale: Statusdatei nicht gelöscht ({ex.GetType().Name})."); // de: Protokoll
        }
    }

    /// <summary>Höchstens eine Meldung je <see cref="FailureLogInterval"/>; nur ein fester Text mit dem Ergebnis bzw. dem
    /// Typnamen.</summary>
    private void LogFailure(string what)
    {
        var now = _time.GetUtcNow();
        if (_lastFailureLog is { } last && now - last < FailureLogInterval && now >= last) return;
        _lastFailureLog = now;
        Warn($"Zentrale: Statusdatei nicht geschrieben ({what})."); // de: Protokoll
    }

    private void Warn(string line)
    {
        try
        {
            _warn(line);
        }
        catch (Exception)
        {
            // Der Rückruf darf die Schlange nie beenden.
        }
    }

    private static Func<CockpitStatus, StatusWriteResult> WriteTo(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        return status => CockpitStatusStore.Write(folder, status);
    }

    private static Action<int, long> DeleteIn(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        return (pid, started) => CockpitStatusStore.Delete(folder, pid, started);
    }
}
