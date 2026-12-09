// StatsService.Hints.cs – Hinweise und Warnungen im Dienst „Statistik“: Gegenprobe auf dem Thread „Statistik“, Liste der gesehenen und
//                         Nachricht central-stats-hints auf einem SerialRelay
// Stand: 2026-12-02
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Stats;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

internal sealed partial class StatsService
{
    private readonly Action<string> _hints;
    private readonly SerialRelay<HintsWork> _toHints;                  // central-stats-hints und die Liste der gesehenen, in Reihenfolge
    private readonly TaskCompletionSource _hintsFlushed = new(TaskCreationOptions.RunContinuationsAsynchronously);   // Ende des Relays (Stop)
    private readonly string _hintsSeenPath;

    // zwischen den Threads (Volatile)
    private long _hintsEntry;                       // Nummer des letzten Eintritts in den Bereich (schreibt nur der UI-Thread)

    // nur Thread „Statistik“
    private readonly StatsHintDirty _hintDirty = new();
    private readonly StatsHintDisk _hintDisk;       // eine Gegenprobe an der Platte samt Cache
    private HintFacts? _hintFacts;                  // zuletzt gelesene Fakten (gelten, solange der Merker nicht steht)
    private CancellationToken _hintVisible;         // Token des Zeitraums der laufenden Gegenprobe
    private long _hintsServed;                      // Eintritt, dessen Wunsch bedient ist
    private bool _passFinished;                     // in diesem Prozess war ein Durchgang fertig

    // nur Rückruf des Relays (einer zur Zeit, nacheinander)
    private StatsHintFeed? _hintFeed;
    private (int Warnings, int Infos, int Files)? _hintsLogged;   // Zahlen der letzten Zeile „Hinweise: …“
    private bool _hintsListLogged;                  // „unlesbar“ steht im Protokoll
    private readonly HashSet<string> _hintReportFailuresLogged = new(StringComparer.Ordinal);   // Typen „Bericht der Hinweise nicht geschrieben“ mit Zeile

    private abstract record HintsWork;

    private sealed record HintsEntered(long Entry, DateOnly RecentFrom) : HintsWork;

    private sealed record HintsChecked(long Entry, HintReport Report, IReadOnlyCollection<string>? Folders, bool FirstPass, DateTimeOffset At,
        int Files, long Milliseconds) : HintsWork;

    private sealed record HintsFailed(long Entry) : HintsWork;

    private sealed record HintsAction(CentralStatsHintMessage Message) : HintsWork;

    private sealed record HintsFlush : HintsWork
    {
        public static readonly HintsFlush Instance = new();
    }

    // ── UI-Thread ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>UI-Thread: Eintritt in den Bereich „Statistik“: „wird geprüft …“ an die Seite und der Wunsch
    /// nach einer Gegenprobe, bedient in Live. Wirft nie.</summary>
    public void EnterHints()
    {
        try
        {
            _dispatcher.VerifyAccess();
            if (_stopped) return;
            var entry = _hintsEntry + 1;
            _toHints.Post(new HintsEntered(entry, CentralStats.RecentFrom(DateTimeOffset.Now, TimeZoneInfo.Local)));
            Volatile.Write(ref _hintsEntry, entry);
            if (_worker.Started) _worker.Wake();
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    public void HintAction(CentralStatsHintMessage message)
    {
        try
        {
            _dispatcher.VerifyAccess();
            ArgumentNullException.ThrowIfNull(message);
            if (_stopped) return;
            _toHints.Post(new HintsAction(message));
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>UI-Thread (Closed, nach <see cref="Stop"/>): höchstens <paramref name="wait"/> auf die schon angenommenen Handlungen
    /// warten (Kopf, „Beenden“).</summary>
    public void FinishHints(TimeSpan wait)
    {
        _dispatcher.VerifyAccess();
        if (!_stopped) return;
        if (!_hintsFlushed.Task.Wait(wait)) WarnNow(StatsLog.HintsNotEnded);
    }

    /// <summary>UI-Thread: die fertige Zeile an den Rückruf hints. Wirft nie.</summary>
    private void ShowHints(string json)
    {
        try
        {
            if (_stopped) return;
            _hints(json);
        }
        catch (Exception ex)
        {
            if (_uiFailures.ShouldLog()) WarnNow(StatsLog.Error(ex.GetType().Name));
        }
    }

    // ── Thread „Statistik“ ────────────────────────────────────────────────────────────────────────────────

    /// <summary>Seit dem letzten Eintritt gab es noch keine Gegenprobe.</summary>
    private bool HintsWanted => Volatile.Read(ref _hintsEntry) != _hintsServed;

    /// <summary>Eine Gegenprobe (Kopf, „Thread“); false nach einem Fehler des Stores.</summary>
    private bool CheckHints(CancellationToken visible)
    {
        var entry = Volatile.Read(ref _hintsEntry);
        if (visible.IsCancellationRequested) return true;   // Wunsch und Merker bleiben
        var watch = Stopwatch.StartNew();
        try
        {
            var recentFrom = CentralStats.RecentFrom(DateTimeOffset.Now, TimeZoneInfo.Local);
            if (entry != _hintsServed) _hintDirty.Entered();
            _hintDirty.Day(recentFrom.AddDays(CentralStats.RecentDays));   // heute
            if (_hintDirty.IsSet || _hintFacts is not { } facts) _hintFacts = facts = ReadHintFacts(recentFrom);
            if (facts.Stands.Count > 0 && !_catalogLoaded) LoadCatalog();   // sonst lud ihn schon die Übersicht oder der Durchgang
            _hintVisible = visible;
            _hintDisk.Begin();
            var report = StatsHintBuilder.Build(facts, _hintDisk, _catalog, _claudeRoot, TimeZoneInfo.Local);
            if (report is null || visible.IsCancellationRequested) return true;   // abgebrochen: verworfen, Wunsch und Merker bleiben
            var folders = _hintDisk.Folders(_projectsDir);
            _hintDirty.Clear();
            _hintsServed = entry;
            _toHints.Post(new HintsChecked(entry, report, folders, !_passFinished || _firstPass, DateTimeOffset.Now, _hintDisk.Files,
                                           watch.ElapsedMilliseconds));
            return true;
        }
        catch (Exception ex)
        {
            _hintsServed = entry;   // die nächste Gegenprobe folgt dem nächsten Durchgang: ein offener Wunsch ließe das Zählen nie dran (Merker steht noch)
            _toHints.Post(new HintsFailed(entry));
            if (StoreGuard.IsFailure(ex))
            {
                _guard.StoreFailed(ex, log: true);
                return false;
            }
            _guard.Fail(ex);
            return true;
        }
        finally
        {
            _hintVisible = CancellationToken.None;   // das Token gehört dem Zeitraum und wird danach freigegeben
        }
    }

    /// <summary>Die Fakten aus stats.db; fehlt die Datei, leere, ohne sie anzulegen.</summary>
    private HintFacts ReadHintFacts(DateOnly recentFrom)
    {
        if (_guard.Current is null && !File.Exists(_databasePath)) return new HintFacts(recentFrom, [], [], []);
        return OpenStore().HintFacts(recentFrom);
    }

    /// <summary>Pause nach jeder gelesenen Datei der Gegenprobe wie beim Zählen; false = abgebrochen.</summary>
    private bool PauseHints()
    {
        if (_hintVisible.IsCancellationRequested) return false;
        var pause = Throttle().NextPause();
        return pause <= TimeSpan.Zero || _worker.Pause(pause, _hintVisible);
    }

    /// <summary>Die Gegenprobe kam nicht dran (die Übersicht scheiterte oder der Store ruht): failed = true, der Wunsch bleibt.</summary>
    private void FailHints() => _toHints.Post(new HintsFailed(Volatile.Read(ref _hintsEntry)));

    // ── Rückruf des Relays (Thread-Pool, normale Priorität, nie zwei zugleich) ───────────────────────────────

    /// <summary>Ein Auftrag des Relays (Kopf, „Relay“). Wirft nie.</summary>
    private void HandleHints(HintsWork work)
    {
        try
        {
            if (work is HintsFlush)
            {
                _hintsFlushed.TrySetResult();
                return;
            }
            var feed = _hintFeed ??= new StatsHintFeed(StatsHintSeen.Load(_hintsSeenPath));
            var always = false;
            switch (work)
            {
                case HintsEntered entered:
                    feed.Entered(entered.Entry, entered.RecentFrom);
                    always = true;
                    break;
                case HintsChecked done:
                    if (!feed.Checked(done.Entry, done.Report, done.Folders, done.FirstPass, done.At)) return;   // begann vor dem Eintritt
                    LogHints(feed, done.Files, done.Milliseconds);
                    break;
                case HintsFailed failed:
                    if (!feed.Failed(failed.Entry)) return;
                    break;
                case HintsAction action:
                    ActOnHints(feed, action.Message);
                    always = true;   // ack geht auch unverändert hinaus
                    break;
            }
            LogHintsList(feed);
            if (feed.Line(always) is not { } json) return;
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => ShowHints(json)));
            WriteHintReport(feed);   // erst nach der Zeile an die Seite; nur nach einer gesendeten, geänderten Zeile
        }
        catch (Exception ex)
        {
            PostLog(true, StatsLog.Error(ex.GetType().Name));
        }
    }

    /// <summary>hints-report.json für den Statistik-Server schreiben (Kopf, „Bericht“); nur der Rückruf des Relays ruft es. Ein Fehler
    /// schreibt beim ersten Mal je Typ eine feste Zeile. Wirft nie.</summary>
    private void WriteHintReport(StatsHintFeed feed)
    {
        string? failure;
        try
        {
            if (StatsHintReportFile.Build(feed.State()) is not { } report) return;   // wird geprüft: die Datei bleibt, wie sie ist
            if (StatsHintReportFile.Write(StatsPaths.ReportPath(_databasePath), report, out failure)) return;
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
        }
        if (_hintReportFailuresLogged.Add(failure ?? "")) PostLog(true, StatsLog.HintReportFailed(failure));
    }

    private void ActOnHints(StatsHintFeed feed, CentralStatsHintMessage message)
    {
        try
        {
            switch (feed.Act(message, DateOnly.FromDateTime(DateTime.Now)))   // Tag in Ortszeit
            {
                case HintActed.Saved:
                    PostLog(false, StatsLog.HintsSeenSet(feed.Entries));
                    break;
                case HintActed.Failed:
                    PostLog(true, StatsLog.HintsSeenFailed(feed.ListState.ToString()));
                    break;
            }
        }
        catch (Exception ex)
        {
            PostLog(true, StatsLog.HintsSeenFailed(ex.GetType().Name));
        }
    }

    /// <summary>„Hinweise: …“ nur bei geänderten Zahlen.</summary>
    private void LogHints(StatsHintFeed feed, int files, long milliseconds)
    {
        var numbers = (feed.Warnings, feed.Infos, files);
        if (_hintsLogged == numbers) return;
        _hintsLogged = numbers;
        PostLog(false, StatsLog.Hints(feed.Warnings, feed.Infos, files, milliseconds));
    }

    /// <summary>Die Liste der gesehenen wurde unlesbar: eine Zeile je Wechsel dahin.</summary>
    private void LogHintsList(StatsHintFeed feed)
    {
        var unreadable = feed.ListUnreadable;
        if (unreadable && !_hintsListLogged) PostLog(true, StatsLog.HintsListAside);
        _hintsListLogged = unreadable;
    }
}
