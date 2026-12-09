// PreviewService.cs – Vorschau-Reiter des Hauptfensters: liest Dateien nach Regel 13.6 und der Endpfad-Regel im
//                     Hintergrund, beobachtet offene Reiter und liefert die Bilder der Markdown-Vorschau
// Stand: 2026-12-06
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using Microsoft.Win32.SafeHandles;

namespace ClaudeCockpit.App.Hosting;

internal sealed class PreviewService : IDisposable
{
    /// <summary>Takt der Beobachtung offener Reiter.</summary>
    public static readonly TimeSpan WatchInterval = TimeSpan.FromMilliseconds(500);

    private const int BufferSize = 4096;
    private const FileShare ShareAll = FileShare.ReadWrite | FileShare.Delete;   // Dateien des Nutzers nur lesen

    /// <summary>Ergebnis eines Lesens der Vorschau: Antwort und der Stand der Beobachtung danach.</summary>
    private sealed record ReadResult(
        string Json, string State, string? Reason, string? WatchPath, FileStamp? Stamp, PreviewCursor? Cursor,
        long TotalBytes, string? Failure);

    /// <summary>Eintrag eines Reiters (eine Generation).</summary>
    private sealed class Entry(string tab, long generation, string rawPath, IBridgeSink sink)
    {
        // Nie freigegeben: ohne Zeitgeber und Verknüpfung hält er nichts fest, und Hintergrundarbeit fragt ihn noch ab.
        private readonly CancellationTokenSource _cancel = new();
        private int _busy = 1;   // das Lesen beim Öffnen läuft schon (Open startet es gleich)

        public string Tab { get; } = tab;
        public long Generation { get; } = generation;
        public string RawPath { get; } = rawPath;
        public IBridgeSink Sink { get; } = sink;
        public CancellationToken Token => _cancel.Token;

        // Stand der Beobachtung: nur, wer _busy hält, liest und schreibt ihn (Lesen beim Öffnen, dann der Durchlauf).
        public string? WatchPath { get; private set; }
        public FileStamp? Stamp { get; private set; }
        public PreviewCursor? Cursor { get; private set; }
        public string? State { get; private set; }
        public string? Reason { get; private set; }

        public void Cancel() => _cancel.Cancel();

        public bool TryEnter() => Interlocked.CompareExchange(ref _busy, 1, 0) == 0;

        public void Exit() => Volatile.Write(ref _busy, 0);

        public void Remember(ReadResult result)
        {
            WatchPath = result.WatchPath;
            Stamp = result.Stamp;
            Cursor = result.Cursor;
            State = result.State;
            Reason = result.Reason;
        }

        public void RememberFailure()
        {
            WatchPath = null;   // unerwarteter Fehler: nicht weiter beobachten
            State = PreviewStates.Error;
            Reason = HostTexts.PreviewUnreadable;
        }
    }

    private readonly string? _checkedRoot;
    private readonly Func<string, bool> _isWorkfile;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher;
    private readonly RetryingLookup _rootFinal;                      // Endpfad des Arbeitsordners, nur im Hintergrund
    private readonly Lock _gate = new();
    private readonly PreviewTabs<Entry> _tabs = new();               // unter _gate
    private readonly FailureLogGate _failures = new();               // unter _gate: unerwartete Fehler der Hintergrundarbeit
    private readonly SemaphoreSlim _imageGate = new(1, 1);           // Bilder nacheinander
    private readonly CancellationTokenSource _lifetime = new();      // Ende der Beobachtung (Dispose)
    private bool _watchRunning;                                      // unter _gate
    private volatile bool _disposed;

    /// <param name="workingDirectory">Arbeitsordner der Sitzung, roh (StartupState); geht durch die Pfadregel.</param>
    /// <param name="isWorkfile">Workfile der Sitzung für einen geprüften Pfad (AgentTracker.IsWorkfile, thread-sicher);
    /// ohne Hooks <c>_ =&gt; false</c>.</param>
    public PreviewService(string workingDirectory, Func<string, bool> isWorkfile, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(workingDirectory);
        ArgumentNullException.ThrowIfNull(isWorkfile);
        ArgumentNullException.ThrowIfNull(log);
        _checkedRoot = UrlPolicy.CheckLocalPath(workingDirectory);   // nur Zeichenketten, kein Dateizugriff
        _isWorkfile = isWorkfile;
        _log = log;
        _dispatcher = Dispatcher.CurrentDispatcher;                   // nur auf dem UI-Thread anlegen (MainWindow.OnLoaded)
        _rootFinal = new RetryingLookup(
            () => _checkedRoot is null ? null : FinalPath.OfDirectory(_checkedRoot),
            () => TimeSpan.FromMilliseconds(Environment.TickCount64),
            failed: n =>
            {
                if (n == 1)
                    _log.Warn("Vorschau: Endpfad des Arbeitsordners nicht bestimmbar; lesbar sind nur Workfiles der Sitzung " +
                              "(neuer Versuch frühestens nach 10 s).");
            },
            recovered: () => _log.Info("Vorschau: Endpfad des Arbeitsordners wieder bestimmbar."));
    }

    /// <summary>
    /// Reiter <paramref name="tab"/> mit der Datei <paramref name="rawPath"/> belegen (alter Eintrag abgebrochen), im
    /// Hintergrund lesen, Antwort preview an <paramref name="sink"/> (Senke der Seite, ForPage), danach beobachten.
    /// </summary>
    public void Open(string tab, string rawPath, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(rawPath);
        ArgumentNullException.ThrowIfNull(sink);
        _dispatcher.VerifyAccess();
        if (_disposed) return;

        PreviewTabOpened<Entry> opened;
        bool startWatch;
        lock (_gate)
        {
            opened = _tabs.Open(tab, generation => new Entry(tab, generation, rawPath, sink));
            startWatch = !_watchRunning;
            _watchRunning = true;
        }
        if (opened.Replaced is { } replaced)
            CancelEntry(replaced);
        if (opened.Evicted is { } evicted)
        {
            CancelEntry(evicted);
            _log.Info($"Vorschau: mehr als {PreviewTabs.MaxTabs} Reiter offen; der älteste ({opened.EvictedTab}) fällt weg.");
        }
        var entry = opened.Entry;
        _ = Task.Run(() => ReadOnOpen(entry));
        if (startWatch)
            _ = Task.Run(WatchLoopAsync);
    }

    /// <summary>Reiter schließen: Lesen und Bilder des Eintrags abbrechen, danach nichts mehr für ihn.</summary>
    public void Close(string tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        _dispatcher.VerifyAccess();
        Entry? entry;
        lock (_gate) entry = _tabs.Close(tab);
        if (entry is not null)
            CancelEntry(entry);
    }

    /// <summary>Alle Reiter schließen (Neuladen der Seite im Handschlag, Schließen des Fensters); mit
    /// <paramref name="keep"/> bleiben die Reiter, für deren Kennung es true liefert. <paramref name="keep"/> läuft unter der Sperre
    /// des Dienstes und darf ihn nicht aufrufen.</summary>
    public void CloseAll(Func<string, bool>? keep = null)
    {
        _dispatcher.VerifyAccess();
        IReadOnlyList<Entry> entries;
        lock (_gate) entries = _tabs.CloseAll(keep);
        foreach (var entry in entries)
            CancelEntry(entry);
    }

    /// <summary>
    /// Bild <paramref name="id"/> der Markdown-Vorschau im Reiter <paramref name="tab"/>: nur für einen offenen
    /// Reiter, im Hintergrund und nach den Bildern davor; Antwort preview-image an <paramref name="sink"/>.
    /// </summary>
    public void RequestImage(string tab, string id, string rawPath, IBridgeSink sink)
    {
        ArgumentNullException.ThrowIfNull(tab);
        ArgumentNullException.ThrowIfNull(id);
        ArgumentNullException.ThrowIfNull(rawPath);
        ArgumentNullException.ThrowIfNull(sink);
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        Entry? entry;
        lock (_gate) entry = _tabs.TryFind(tab, out _, out var found) ? found : null;
        if (entry is null) return;   // nur für offene Reiter; die Seite wartet auf nichts mehr
        _ = Task.Run(() => ImageAsync(entry, id, rawPath, sink));
    }

    /// <summary>Alle Reiter schließen und die Beobachtung beenden, ohne zu warten (MainWindow.OnClosed, vor den Hooks).</summary>
    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        _disposed = true;
        CloseAll();
        try
        {
            _lifetime.Cancel();
        }
        catch (AggregateException ex)
        {
            _log.Error($"Vorschau: Beobachtung nicht sauber beendet: {ex.GetType().Name}");
        }
    }

    // ------------------------------------------------------------------ Vorschau (Hintergrund)

    /// <summary>Erstes Lesen eines Eintrags, immer ohne gemerkten Stand; wirft nie.</summary>
    private void ReadOnOpen(Entry entry)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var result = Read(entry, known: null);
            entry.Remember(result);
            Send(entry, result.Json);
            _log.Info($"Vorschau {entry.Tab}: {Summary(result)}, {watch.ElapsedMilliseconds} ms.");
        }
        catch (OperationCanceledException)
        {
            // Reiter geschlossen, ersetzt oder Dienst freigegeben: nichts senden.
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschau {entry.Tab}: Fehler beim Lesen: {ex.GetType().Name}\n{ex.StackTrace}");
            entry.RememberFailure();
            Send(entry, HostMessages.Preview(entry.Tab, entry.RawPath, null, PreviewStates.Error, null, HostTexts.PreviewUnreadable));
        }
        finally
        {
            entry.Exit();
        }
    }

    /// <summary>Ein Lesen mit dem Ablauf 1–5 des Kopfs; Lesefehler werden zu Zuständen, Abbruch wirft.</summary>
    private ReadResult Read(Entry entry, PreviewCursor? known)
    {
        var token = entry.Token;
        token.ThrowIfCancellationRequested();
        var access = SessionPaths.CheckPreview(entry.RawPath, _checkedRoot, _isWorkfile);
        if (access.Path is not { } path)
            return Answer(entry, entry.RawPath, null, PreviewStates.Denied, access.DeniedReason);

        var relPath = SessionPaths.Relative(path, _checkedRoot);
        var stamp = StampOf(path);
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ShareAll, FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var (state, reason) = PreviewStates.OfReadError(ex, () => Directory.Exists(path));
            return Answer(entry, path, relPath, state, reason, watchPath: path, stamp: stamp, failure: Describe(ex));
        }
        using (handle)
        {
            if (SessionPaths.CheckFinalPath(path, FinalPath.Of(handle), _rootFinal.Value, _isWorkfile).Path is null)
                return Answer(entry, path, relPath, PreviewStates.Denied, SessionPaths.OutsideRoot, watchPath: path, stamp: stamp,
                              failure: "Endpfad außerhalb");   // de: Protokoll
            token.ThrowIfCancellationRequested();
            try
            {
                using var stream = new FileStream(handle, FileAccess.Read, BufferSize);
                var content = PreviewFile.Read(stream, known, out var next, token);
                return Answer(entry, path, relPath, PreviewStates.Ok, null, content, path, stamp, next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var (state, reason) = PreviewStates.OfReadError(ex, static () => false);   // offen war es eine Datei
                return Answer(entry, path, relPath, state, reason, watchPath: path, stamp: stamp, failure: Describe(ex));
            }
        }
    }

    private static ReadResult Answer(
        Entry entry, string path, string? relPath, string state, string? reason, PreviewText? content = null,
        string? watchPath = null, FileStamp? stamp = null, PreviewCursor? cursor = null, string? failure = null) =>
        new(HostMessages.Preview(entry.Tab, path, relPath, state, content, reason), state, reason, watchPath, stamp, cursor,
            content?.TotalBytes ?? 0, failure);

    /// <summary>Stand für die Beobachtung; fehlt die Datei, ist sie ein Ordner oder scheitert die Abfrage: default.</summary>
    private static FileStamp StampOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileStamp(true, info.Length, info.LastWriteTimeUtc) : default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return default;
        }
    }

    // ------------------------------------------------------------------ Beobachtung

    private async Task WatchLoopAsync()
    {
        var stoppedEmpty = false;
        try
        {
            using var timer = new PeriodicTimer(WatchInterval);
            while (await timer.WaitForNextTickAsync(_lifetime.Token).ConfigureAwait(false))
            {
                IReadOnlyList<Entry> entries;
                lock (_gate)
                {
                    if (_tabs.Count == 0)
                    {
                        _watchRunning = false;   // unter derselben Sperre wie Open: das nächste Open startet neu
                        stoppedEmpty = true;
                        return;
                    }
                    entries = _tabs.Entries();
                }
                foreach (var entry in entries)
                {
                    if (_disposed) return;
                    if (entry.Token.IsCancellationRequested || !entry.TryEnter()) continue;
                    try
                    {
                        Recheck(entry);
                    }
                    catch (OperationCanceledException)
                    {
                        // Eintrag inzwischen geschlossen
                    }
                    catch (Exception ex)
                    {
                        LogFailure($"Vorschau {entry.Tab}: Fehler beim Neulesen", ex);   // de: Protokoll
                    }
                    finally
                    {
                        entry.Exit();
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Dispose
        }
        catch (Exception ex)
        {
            LogFailure("Vorschau: Beobachtung beendet", ex);   // de: Protokoll
        }
        finally
        {
            if (!stoppedEmpty)
            {
                lock (_gate) _watchRunning = false;
            }
        }
    }

    /// <summary>Ein Eintrag im Durchlauf (unter _busy): neu lesen nach PreviewStates.NeedsReread, senden bei Änderung.</summary>
    private void Recheck(Entry entry)
    {
        if (entry.WatchPath is not { } path) return;
        var now = StampOf(path);
        if (!PreviewStates.NeedsReread(entry.Stamp, now, entry.State)) return;
        var stampChanged = entry.Stamp != now;
        var (lastState, lastReason) = (entry.State, entry.Reason);
        var result = Read(entry, entry.Cursor);
        entry.Remember(result);
        var stateChanged = result.State != lastState || !string.Equals(result.Reason, lastReason, StringComparison.Ordinal);
        if (stampChanged || stateChanged)
            Send(entry, result.Json);
        if (stateChanged)
            _log.Info($"Vorschau {entry.Tab}: neu gelesen, {Summary(result)}.");
    }

    // ------------------------------------------------------------------ Bilder

    private async Task ImageAsync(Entry entry, string id, string rawPath, IBridgeSink sink)
    {
        try
        {
            await _imageGate.WaitAsync(entry.Token).ConfigureAwait(false);
            string? json;
            try
            {
                json = ReadImage(entry, id, rawPath);
            }
            finally
            {
                _imageGate.Release();
            }
            if (json is not null)
                SendImage(entry, sink, json);
        }
        catch (OperationCanceledException)
        {
            // Reiter geschlossen oder ersetzt
        }
        catch (Exception ex)
        {
            LogFailure($"Vorschau {entry.Tab}: Fehler beim Lesen eines Bildes", ex);   // de: Protokoll
            SendImage(entry, sink, HostMessages.PreviewImage(entry.Tab, id, PreviewStates.Missing, null, null));
        }
    }

    /// <summary>Ein Bild nach dem Ablauf 1, 3–5 des Kopfs; null, wenn der Eintrag nicht mehr aktuell ist.</summary>
    private string? ReadImage(Entry entry, string id, string rawPath)
    {
        var token = entry.Token;
        token.ThrowIfCancellationRequested();
        string Answer(string state, string? mime = null, string? data = null) =>
            HostMessages.PreviewImage(entry.Tab, id, state, mime, data);

        var access = SessionPaths.CheckPreview(rawPath, _checkedRoot, _isWorkfile);
        if (access.Path is not { } path) return Answer(PreviewStates.Denied);
        SafeFileHandle handle;
        try
        {
            handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, ShareAll);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Answer(PreviewStates.Missing);   // jeder Lesefehler eines Bildes
        }
        using (handle)
        {
            if (SessionPaths.CheckFinalPath(path, FinalPath.Of(handle), _rootFinal.Value, _isWorkfile).Path is null)
                return Answer(PreviewStates.Denied);
            try
            {
                using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1);   // 1 = ohne Puffer
                var length = stream.Length;
                if (length > ImageSniff.MaxBytes) return Answer(PreviewStates.TooLarge);
                // Kopf in einen eigenen kleinen Puffer: der große entsteht erst nach der Prüfung des Budgets.
                Span<byte> head = stackalloc byte[ImageSniff.HeadBytes];
                var headLength = (int)Math.Min(ImageSniff.HeadBytes, length);
                var read = stream.ReadAtLeast(head[..headLength], headLength, throwOnEndOfStream: false);
                if (ImageSniff.MimeOf(head[..read]) is not { } mime) return Answer(PreviewStates.Unsupported);

                ImageCharge charge;
                lock (_gate) charge = _tabs.CheckImage(entry.Tab, entry.Generation, length);
                if (charge == ImageCharge.Closed) return null;
                if (charge == ImageCharge.OverBudget) return Answer(PreviewStates.TooLarge);

                token.ThrowIfCancellationRequested();
                var bytes = new byte[(int)length];
                head[..read].CopyTo(bytes);
                read += stream.ReadAtLeast(bytes.AsSpan(read), bytes.Length - read, throwOnEndOfStream: false);
                lock (_gate) charge = _tabs.ChargeImage(entry.Tab, entry.Generation, read);
                return charge switch
                {
                    ImageCharge.Ok => Answer(PreviewStates.Ok, mime, Convert.ToBase64String(bytes, 0, read)),
                    ImageCharge.OverBudget => Answer(PreviewStates.TooLarge),
                    _ => null,
                };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Answer(PreviewStates.Missing);
            }
        }
    }

    // ------------------------------------------------------------------ Senden (UI-Thread)

    /// <summary>preview an den Reiter, nur solange er diesen Eintrag hat; beginnt sein Bildbudget neu.</summary>
    private void Send(Entry entry, string json) => Post(() =>
    {
        lock (_gate)
        {
            if (_disposed || !_tabs.IsCurrent(entry.Tab, entry.Generation)) return;
            _tabs.ResetImages(entry.Tab, entry.Generation);
        }
        entry.Sink.Send(json);
    });

    /// <summary>preview-image an die Senke der Anfrage, nur solange der Reiter diesen Eintrag hat.</summary>
    private void SendImage(Entry entry, IBridgeSink sink, string json) => Post(() =>
    {
        lock (_gate)
        {
            if (_disposed || !_tabs.IsCurrent(entry.Tab, entry.Generation)) return;
        }
        sink.Send(json);
    });

    /// <summary>Auf den UI-Thread posten (Priorität Background, unter den Eingaben); wirft nie.</summary>
    private void Post(Action action)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Guarded(action)));
        }
        catch (Exception)
        {
            // Dispatcher beendet: nichts mehr zu tun
        }
    }

    /// <summary>Aktionen auf dem UI-Thread werfen nie.</summary>
    private void Guarded(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschau: Fehler auf dem UI-Thread: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ------------------------------------------------------------------ Hilfen

    /// <summary>Abbrechen wirft nie (Close, CloseAll und Dispose laufen auch aus OnClosed).</summary>
    private void CancelEntry(Entry entry)
    {
        try
        {
            entry.Cancel();
        }
        catch (AggregateException ex)
        {
            _log.Error($"Vorschau {entry.Tab}: Abbruch mit Fehler: {ex.GetType().Name}");
        }
    }

    /// <summary>Unerwarteter Fehler im Hintergrund: Typ und Aufrufliste, die ersten drei und dann jeder hundertste.</summary>
    private void LogFailure(string what, Exception ex)
    {
        bool log;
        long count;
        lock (_gate)
        {
            log = _failures.ShouldLog();
            count = _failures.Count;
        }
        if (log)
            _log.Error($"{what} ({count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
    }

    /// <summary>Zustand fürs Protokoll: fester Grund, Größe bzw. Typ und HRESULT – nie Pfade.</summary>
    private static string Summary(ReadResult result) => result.State == PreviewStates.Ok
        ? $"{result.State}, {result.TotalBytes} Bytes"
        : $"{result.State} ({result.Reason ?? "ohne Grund"}{(result.Failure is null ? "" : "; " + result.Failure)})";

    /// <summary>Typ und HRESULT, nie die Meldung (sie nennt den Pfad).</summary>
    private static string Describe(Exception ex) => $"{ex.GetType().Name}, HRESULT 0x{ex.HResult:X8}";
}
