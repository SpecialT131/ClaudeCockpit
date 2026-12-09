// UsageReportService.cs – Bericht des Reiters „Nutzung“ im Hintergrund: nachlesen, weiterlesen, usage-report senden
// Stand: 2026-12-06
using System.Diagnostics;
using System.Globalization;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.App.Hosting;

internal sealed class UsageReportService : IDisposable
{
    /// <summary>Kennung der Hauptseite (index.html) für <see cref="Open"/>, <see cref="Close"/> und <see cref="Transfer"/>.</summary>
    public const string MainPage = UsageReaders.MainPage;

    /// <summary>Kennung der Seite des Nutzungsfensters.</summary>
    public const string WindowPage = UsageReaders.WindowPage;

    private const string ThreadName = "Nutzung";   // de: Protokoll
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan DisposeWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromMinutes(1);

    private readonly AgentTracker _tracker;
    private readonly UsageFeeder _feeder;
    private readonly Dispatcher _dispatcher;
    private readonly FileLog _log;
    private readonly DispatcherTimer _timer;
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _stop = new();

    // nur UI-Thread
    private readonly UsageReaders _readers = new();   // offene Seiten und ihre Senken (Core)
    private CancellationTokenSource? _open;   // je Öffnung (erste Seite auf bis letzte zu)
    private Thread? _thread;
    private long _shownSeq;                   // Nummer des zuletzt gesendeten Berichts
    private bool _disposed;

    // zwischen den Threads
    private State? _state;                    // Volatile; null = keine Seite offen
    private int _forced;                      // 1 = nach einem Öffnen einmal senden

    // nur Thread „Nutzung“
    private readonly UpdateThrottle _throttle = new(Tick);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private long _seq;
    private long _sentVersion = -1;
    private bool? _sentBackfilling;
    private string? _measuredSession;         // Sitzung, deren Nachlesen gemessen wird bzw. wurde
    private Stopwatch? _backfill;             // läuft, solange nachgelesen wird und eine Seite offen ist
    private long _backfillLines;
    private readonly FailureBackoff _failures = new(Tick, MaxRetryWait);

    /// <summary>Stand des Trackers für den Thread „Nutzung“ (auf dem UI-Thread gelesen).</summary>
    private sealed record State(string? SessionId, string? MainTranscript, IReadOnlyList<AgentTranscriptInfo> Agents, CancellationToken Token);

    public UsageReportService(AgentTracker tracker, UsageFeeder feeder, Dispatcher dispatcher, FileLog log)
    {
        _tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
        _feeder = feeder ?? throw new ArgumentNullException(nameof(feeder));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        dispatcher.VerifyAccess();
        _timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = Tick };
        _timer.Tick += (_, _) => Capture();
    }

    /// <summary>Reiter „Nutzung“ der Seite <paramref name="page"/> ist offen (usage-open): ab jetzt lesen und an
    /// <paramref name="sink"/> senden; gleich einmal den Stand.</summary>
    public void Open(string page, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(sink);
        _dispatcher.VerifyAccess();
        if (_disposed || _stop.IsCancellationRequested) return;
        _readers.Open(page, sink);
        Activate();
    }

    /// <summary>Abdocken bzw. Andocken: Zustand „offen“ lückenlos von <paramref name="from"/> an
    /// <paramref name="to"/> (UsageReaders.Transfer; <paramref name="sink"/> nur, wenn <paramref name="to"/> noch keine
    /// Senke hat, null = noch keine Seite), dann einmal der Stand. Nie ein Abbruch dazwischen.</summary>
    public void Transfer(string from, string to, IBridgeSink? sink)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        _dispatcher.VerifyAccess();
        if (_disposed || _stop.IsCancellationRequested) return;
        _readers.Transfer(from, to, sink);
        Activate();
    }

    /// <summary>Nach Open oder Transfer: Öffnung beginnen, falls noch keine läuft, einmal den Stand senden lassen, Thread
    /// starten (beim ersten Mal).</summary>
    private void Activate()
    {
        if (_open is null)
        {
            _open = new CancellationTokenSource();
            _timer.Start();
        }
        Volatile.Write(ref _forced, 1);
        Capture();
        _thread ??= LowPriorityThread.Start(ThreadName, Run, text => PostLog(LogLevel.Warn, text));
    }

    /// <summary>Reiter der Seite <paramref name="page"/> zu (usage-close, Neuladen, Abbau der Anzeige); die letzte offene
    /// Seite beendet das Lesen.</summary>
    public void Close(string page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _dispatcher.VerifyAccess();
        if (_readers.Close(page) == UsageReadChange.Stopped) EndOpen();
    }

    /// <summary>Beginn des Schließens: abbrechen, ohne zu warten. Mehrfach aufrufbar.</summary>
    public void Stop()
    {
        _dispatcher.VerifyAccess();
        _readers.Clear();
        EndOpen();
        _stop.Cancel();
        _wake.Set();
    }

    /// <summary>Wartet höchstens 2 s auf den Thread. Wirft nie.</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        Stop();
        if (_thread is { } thread && !thread.Join(DisposeWait))
            _log.Warn("Nutzung: Nachlesen nach 2 s noch nicht beendet; es endet mit dem Prozess.");
    }

    private void EndOpen()
    {
        _timer.Stop();
        Volatile.Write(ref _state, null);
        _open?.Cancel();   // ohne Rückrufe: nur das Token und sein Wartegriff
        _open = null;
        _wake.Set();
    }

    /// <summary>Stand des Trackers ablegen und den Thread wecken (UI-Thread; jede Sekunde, solange offen).</summary>
    private void Capture()
    {
        if (_open is not { } open) return;
        try
        {
            Volatile.Write(ref _state, new State(_tracker.SessionId, _tracker.MainTranscript, _tracker.AgentTranscripts(), open.Token));
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzung: Stand des Trackers nicht gelesen ({ex.GetType().Name})\n{ex.StackTrace}");
            return;
        }
        _wake.Set();
    }

    // ── Thread „Nutzung“ ────────────────────────────────────────────────────────────────────────────────

    private void Run()
    {
        var stop = _stop.Token;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var state = Volatile.Read(ref _state);
                if (state is null || state.Token.IsCancellationRequested)
                {
                    // Keine Seite offen: Dateien zu, Messung anhalten, schlafen bis zum nächsten Öffnen.
                    _feeder.CloseFiles();
                    _backfill?.Stop();
                    _failures.Succeeded();   // ein neues Öffnen beginnt wieder mit dem kurzen Abstand
                    WaitHandle.WaitAny([_wake, stop.WaitHandle]);
                    continue;
                }
                bool done;
                try
                {
                    done = Step(state);
                    _failures.Succeeded();
                }
                catch (Exception ex)
                {
                    var failure = _failures.Fail(ex.GetType().FullName + "|" + ex.StackTrace);
                    if (failure.Log)
                        PostLog(LogLevel.Error, failure.WithStack
                            ? $"Nutzung: Fehler beim Nachlesen ({ex.GetType().Name})\n{ex.StackTrace}"   // de: Protokoll
                            : string.Create(CultureInfo.InvariantCulture, $"Nutzung: Fehler beim Nachlesen ({ex.GetType().Name}, {failure.Count}. Mal)."));   // de: Protokoll
                    // Wachsender Abstand; der Takt des Trackers weckt hier nicht, nur Schließen und Beenden.
                    WaitHandle.WaitAny([state.Token.WaitHandle, stop.WaitHandle], failure.Delay);
                    continue;
                }
                if (done) Wait(state.Token, stop);
            }
        }
        finally
        {
            _feeder.CloseFiles();
        }
    }

    /// <summary>Ein Durchgang; true = alles gelesen (dann warten), false = es geht gleich weiter.</summary>
    private bool Step(State state)
    {
        var ct = state.Token;
        if (state.SessionId is { Length: > 0 } session && state.MainTranscript is { Length: > 0 } main)
            _feeder.SetSession(main, session);
        if (_feeder.SessionId is { } current && current != _measuredSession)
        {
            _measuredSession = current;
            _backfill = new Stopwatch();
            _backfillLines = 0;
        }
        _backfill?.Start();
        foreach (var agent in state.Agents)
            _feeder.AddAgent(agent);   // unverändert: nur ein Vergleich; genauer: neue Gruppe
        Publish();   // nach einem Öffnen sofort den Stand (auch vor dem Nachlesen)

        var lines = _feeder.Pump(ct);   // Hauptprotokoll zuerst, dann einmal je Sitzung die früheren Agenten
        if (_backfill is { } watch)
        {
            _backfillLines += lines;
            if (_feeder.CaughtUp && _feeder.SessionId is not null)
            {
                watch.Stop();
                PostLog(LogLevel.Info, string.Create(CultureInfo.InvariantCulture,
                    $"Nutzung: Nachlesen fertig: {_backfillLines} Zeilen in {watch.ElapsedMilliseconds} ms."));
                _backfill = null;
            }
        }
        Publish();
        return _feeder.CaughtUp || ct.IsCancellationRequested;
    }

    /// <summary>Bericht, wenn fällig: nach einem Öffnen oder bei neuem Stand, höchstens 1/s.</summary>
    private void Publish()
    {
        var forced = Volatile.Read(ref _forced) != 0;
        var version = _feeder.Ledger.Version;
        var backfilling = !_feeder.CaughtUp;
        if (!forced && version == _sentVersion && backfilling == _sentBackfilling) return;
        var now = _clock.Elapsed;
        if (!_throttle.IsDue(now)) return;
        Interlocked.Exchange(ref _forced, 0);
        var report = _feeder.Ledger.Report();
        _throttle.MarkSent(now);
        _sentVersion = version;
        _sentBackfilling = backfilling;
        var seq = ++_seq;
        ThreadPool.UnsafeQueueUserWorkItem(static item => item.Service.Deliver(item.Seq, item.Report, item.Backfilling),
            (Service: this, Seq: seq, Report: report, Backfilling: backfilling), preferLocal: false);
    }

    private void Wait(CancellationToken open, CancellationToken stop) =>
        WaitHandle.WaitAny([_wake, open.WaitHandle, stop.WaitHandle], Tick);

    // ── Ausgang auf normaler Priorität (Thread-Pool) ───────────────────────────────────────────────────────

    private void Deliver(long seq, UsageReport report, bool backfilling)
    {
        try
        {
            var json = HostMessages.UsageReport(report, backfilling);
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Send(seq, json)));
        }
        catch (Exception ex)
        {
            _log.Error($"Nutzung: Bericht nicht gesendet ({ex.GetType().Name})\n{ex.StackTrace}");
        }
    }

    /// <summary>UI-Thread: an jede offene Seite; ein älterer Bericht als der zuletzt gesendete fällt weg.</summary>
    private void Send(long seq, string json)
    {
        if (_disposed || seq <= _shownSeq) return;
        _shownSeq = seq;
        foreach (var sink in _readers.Sinks)
            sink.Send(json);
    }

    private enum LogLevel { Info, Warn, Error }

    private void PostLog(LogLevel level, string text) =>
        ThreadPool.UnsafeQueueUserWorkItem(static item =>
        {
            try
            {
                switch (item.Level)
                {
                    case LogLevel.Error: item.Log.Error(item.Text); break;
                    case LogLevel.Warn: item.Log.Warn(item.Text); break;
                    default: item.Log.Info(item.Text); break;
                }
            }
            catch (Exception)
            {
                // Protokoll selbst gescheitert: nichts mehr zu tun.
            }
        }, (Log: _log, Level: level, Text: text), preferLocal: false);
}
