// UpdateWaiter.cs – der Wartende „Wenn alle fertig sind“
// Stand: 2026-12-17
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App.Hosting;

internal sealed class UpdateWaiter : IDisposable
{
    private static readonly TimeSpan DisposeWait = TimeSpan.FromMilliseconds(300);

    private readonly UpdateService _service;
    private readonly string _cockpitsDir;
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _processStart;
    private readonly Action _fire;
    private readonly FileLog _log;
    private readonly ManualResetEventSlim _wake = new(false);
    private readonly UpdateProcessRef _self;
    private Thread? _thread;
    private volatile bool _stopping;
    private int _disposed;
    private Mutex? _mutex;                          // nur Thread
    private UpdateIdleWatch _watch = new();         // nur Thread
    private bool _firstRound = true;                // nur Thread
    private bool _inherited;                        // nur Thread: waitingIdle stammt aus einer früheren Sitzung (beim Start vorgefunden)

    public UpdateWaiter(UpdateService service, string cockpitsDir, TimeProvider time, DateTimeOffset processStart, Action fire, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentException.ThrowIfNullOrEmpty(cockpitsDir);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(fire);
        ArgumentNullException.ThrowIfNull(log);
        _service = service;
        _cockpitsDir = cockpitsDir;
        _time = time;
        _processStart = processStart;
        _fire = fire;
        _log = log;
        _self = service.Self;
    }

    /// <summary>Startet den Thread; nur bei eingerichteter Update-Funktion, einmal. Wirft nie.</summary>
    public void Start()
    {
        if (!_service.Setup.Enabled || _thread is not null || Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _service.Changed += Wake;
            _thread = LowPriorityThread.Start("UpdateWait", Loop, text => _log.Warn(text));
        }
        catch (Exception ex)
        {
            _service.Changed -= Wake;
            _log.Warn($"Update: Wartender nicht gestartet ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopping = true;
        _service.Changed -= Wake;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
        var thread = _thread;
        if (thread is null)
        {
            try { _wake.Dispose(); } catch (Exception) { }
            return;
        }
        if (!thread.Join(DisposeWait)) _log.Warn("Update: Wartender endet nicht rechtzeitig; er beendet sich allein.");   // de: Protokoll
    }

    private void Wake()
    {
        if (_stopping) return;
        try { _wake.Set(); } catch (ObjectDisposedException) { }
    }

    private void Loop()
    {
        try
        {
            while (!_stopping)
            {
                _wake.Reset();
                try
                {
                    Round();
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    _log.Warn($"Update: Runde des Wartenden fehlgeschlagen ({e.GetType().Name}).");   // de: Protokoll
                }
                if (_stopping) break;
                try
                {
                    _wake.Wait(UpdateWaitRules.Tick);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }
        finally
        {
            ReleaseMutex();   // auf dem Thread, der ihn erworben hat
            try { _wake.Dispose(); } catch (Exception) { }
        }
    }

    private void Round()
    {
        var now = _time.GetUtcNow();
        var phase = _service.State.Phase;
        var holding = _mutex is not null;
        // Rest einer früheren Sitzung nur, wenn die Phase beim Start schon so stand; ein Klick dieses Prozesses setzt nie zurück.
        _inherited = UpdateWaitRules.NextInherited(_inherited, _firstRound, phase);
        _firstRound = false;
        var starting = _inherited && now - _processStart < UpdateWaitRules.StartWindow;
        var others = 0;
        IReadOnlyList<CockpitStatus> living = [];
        // Lebende Statusdateien nur lesen, wenn die Regel sie braucht (ohne Warten kein Lesen im 5-s-Takt).
        if (phase == UpdatePhase.WaitingIdle && holding)
        {
            living = ReadLiving();
            others = living.Count(s => !IsSelf(s));
        }
        switch (UpdateWaitRules.Next(phase, holding, starting, others))
        {
            case UpdateWaitStep.Acquire:
                Acquire();
                break;
            case UpdateWaitStep.ResetToReady:
                _log.Info("Update: „Wenn alle fertig sind“ stammt aus einer früheren Sitzung; zurück auf „bereit“.");   // de: Protokoll
                using (LowPriorityThread.LeaveBackground(text => _log.Warn(text)))   // geteilte Sperre nicht mit niedriger E/A-Priorität halten
                {
                    UpdateStateStore.TryChange(_service.Setup.Paths!,
                        s => s.Phase == UpdatePhase.WaitingIdle ? s with { Phase = UpdatePhase.Ready } : s, out _);
                }
                ReleaseMutex();
                _service.Refresh();
                break;
            case UpdateWaitStep.Evaluate:
                if (_watch.Observe(UpdateIdleRule.IsQuiet(living, now), now))
                {
                    _log.Info("Update: alle ruhen seit 60 s; die Installation beginnt.");   // de: Protokoll
                    _watch = new UpdateIdleWatch();   // eine Beobachtung nur ein Mal; läuft die Installation nicht an, beginnt die Zählung neu
                    _fire();
                }
                break;
            case UpdateWaitStep.Release:
                ReleaseMutex();
                break;
        }
    }

    private void Acquire()
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(false, _service.Setup.Paths!.WaitMutexName);
            bool got;
            try
            {
                got = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                got = true;   // der frühere Halter endete: wir übernehmen
            }
            if (!got)
            {
                mutex.Dispose();
                return;
            }
            _mutex = mutex;
            _watch = new UpdateIdleWatch();
            _log.Info("Update: dieser Prozess wartet auf Ruhe („Wenn alle fertig sind“).");   // de: Protokoll
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or ApplicationException)
        {
            try { mutex?.Dispose(); } catch (Exception) { }
            _log.Warn($"Update: Mutex des Wartenden nicht erworben ({e.GetType().Name}).");   // de: Protokoll
        }
    }

    private void ReleaseMutex()
    {
        var mutex = _mutex;
        _mutex = null;
        if (mutex is null) return;
        try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
        try { mutex.Dispose(); } catch (Exception) { }
    }

    private IReadOnlyList<CockpitStatus> ReadLiving() =>
        CockpitStatusStore.ReadAll(_cockpitsDir, CockpitStatusStore.IsAlive, deleteDead: false);

    private bool IsSelf(CockpitStatus s) => _self.IsSame(s.Pid, s.Started);
}
