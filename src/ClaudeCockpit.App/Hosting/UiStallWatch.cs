// UiStallWatch.cs – Wächter des UI-Threads im Prozess: ein Herzschlag je Sekunde, Zeilen nur bei einem Hänger
// Zweck: Hänger-Diagnose. Ein blockierter UI-Thread schreibt selbst keine
//        Zeile; dieser Prüftakt im Thread-Pool sagt, dass er steht, seit wann, in welchem Abschnitt (UiActivity) und wie voll der
//        Speicher ist. Was wann zu melden ist, entscheidet UiStallMonitor (Core).
// Stand: 2026-12-01
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.App.Hosting;

internal sealed class UiStallWatch
{
    private static UiStallWatch? s_current;   // höchstens einer je Prozess

    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly UiStallMonitor _monitor = new();
    private readonly Action _beat;            // einmal angelegt
    private readonly Timer _timer;
    private int _ticking;                     // 1 = ein Prüftakt läuft
    private long _lastTick;                   // Environment.TickCount64 des vorigen Prüftakts (nur unter _ticking)
    private long? _lastUnbiased;              // UnbiasedTime des vorigen Prüftakts (nur unter _ticking)
    private volatile bool _stopped;

    private UiStallWatch(Dispatcher dispatcher, FileLog log)
    {
        _dispatcher = dispatcher;
        _log = log;
        _beat = OnBeat;
        _timer = new Timer(static state => ((UiStallWatch)state!).OnTick(), this, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Wächter dieses Prozesses starten (UI-Thread; ein zweiter Aufruf tut nichts).</summary>
    public static void Start(Dispatcher dispatcher, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(log);
        dispatcher.VerifyAccess();
        var watch = new UiStallWatch(dispatcher, log);
        if (Interlocked.CompareExchange(ref s_current, watch, null) is not null)
        {
            watch._timer.Dispose();
            return;
        }
        UiActivity.BindToCurrentThread();
        watch._timer.Change(UiStallMonitor.IntervalMs, UiStallMonitor.IntervalMs);
    }

    /// <summary>Wächter anhalten (Kopf, „Stop“); ohne Start und mehrfach ohne Wirkung. Jeder Thread.</summary>
    public static void Stop()
    {
        if (Volatile.Read(ref s_current) is not { } watch) return;
        watch._stopped = true;
        watch._timer.Dispose();
    }

    private void OnTick()
    {
        if (_stopped || Interlocked.Exchange(ref _ticking, 1) != 0) return;
        try
        {
            if (_dispatcher.HasShutdownStarted) return;
            var now = Environment.TickCount64;
            var unbiased = UnbiasedTime.Milliseconds();
            // Was die Uhr ohne Standby weniger zählte, war Standby; ohne Angabe von Windows gilt 0.
            var asleep = unbiased is { } u && _lastUnbiased is { } before ? Math.Max(0, now - _lastTick - (u - before)) : 0;
            _lastTick = now;
            _lastUnbiased = unbiased;
            var tick = _monitor.Tick(now, UiActivity.Current, GC.GetTotalPauseDuration());
            if (tick.SendBeat)
                _ = _dispatcher.BeginInvoke(DispatcherPriority.Input, _beat);
            if (tick.Stall is { } stall && !_stopped)
                _log.Warn(UiStallLines.Begin(stall, MemoryLoad.Percent(), Environment.WorkingSet));
            var asleepTime = TimeSpan.FromMilliseconds(asleep);
            if (tick.Late > TimeSpan.Zero && UiStallMonitor.WorthReporting(tick.Late, asleepTime) && !_stopped)
                _log.Info(UiStallLines.Late(tick.Late, asleepTime, MemoryLoad.Percent(), Environment.WorkingSet));
        }
        catch (Exception)
        {
            // Bewusst alles: Der Wächter darf nie beenden, was er beobachtet (Dispatcher am Ende, Speicher knapp).
        }
        finally
        {
            Volatile.Write(ref _ticking, 0);
        }
    }

    private void OnBeat()
    {
        try
        {
            if (_monitor.Answered(Environment.TickCount64, GC.GetTotalPauseDuration()) is { } end && !_stopped)
                _log.Info(UiStallLines.End(end));
        }
        catch (Exception)
        {
            // Bewusst alles (wie OnTick).
        }
    }
}
