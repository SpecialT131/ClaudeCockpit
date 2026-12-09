// TranscriptStoreWorker.cs – Hintergrund-Thread eines Dienstes, der Claudes Protokolle und die Kopien des Agenten-Archivs in einen
//                            eigenen SQLite-Store nachführt: Schleife mit Wecken und Fehlersperre, Ende, Protokoll in Reihenfolge,
//                            abbrechbare Pause der Drossel, Ablageorte
// Stand: 2026-12-03
using System.IO;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Storage;

namespace ClaudeCockpit.App.Hosting;

internal sealed class TranscriptStoreWorker<TStore> where TStore : class, IDisposable
{
    private readonly string _name;
    private readonly Func<CancellationToken, TimeSpan?> _step;
    private readonly Func<TimeSpan> _clock;
    private readonly Func<CockpitConfig> _config;
    private readonly FileLog _log;
    private readonly string _prefix;
    private readonly Func<string, string> _threadWarning;
    private readonly string _archiveDefault;   // Standardort aus StartupState
    private readonly CancellationTokenSource _stop = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly SerialRelay<(bool Warn, string Text)> _toLog;   // Protokollzeilen, in Reihenfolge

    // nur UI-Thread
    private Thread? _thread;

    /// <param name="name">Name des Threads („Artefakt-Verzeichnis“, „Statistik“).</param>
    /// <param name="step">Ein Schritt des Dienstes auf seinem Thread; liefert die längste Ruhe (null = bis zum Wecken).</param>
    /// <param name="open">Öffnet den Store (an StoreGuard).</param>
    /// <param name="schedule">Plan des Dienstes; StoreGuard nutzt seine Sperre nach Fehlern.</param>
    /// <param name="clock">Monotone Uhr des Dienstes (für die Sperre nach einem Programmfehler).</param>
    /// <param name="config">Einstellungen (Ablageorte).</param>
    /// <param name="archiveDefault">Standardort des Archivs aus <c>StartupState.ArchiveDefaultFolder</c>.</param>
    /// <param name="errorLine">Feste Zeile „Fehler (‹Typ›)“ des Dienstes aus dem Namen des Ausnahmetyps.</param>
    /// <param name="logPrefix">Vorsatz jeder Protokollzeile (Zentrale „Zentrale: “; im Cockpit leer).</param>
    /// <param name="threadWarning">Zeile aus einer Warnung von LowPriorityThread; null = unverändert.</param>
    public TranscriptStoreWorker(string name, Func<CancellationToken, TimeSpan?> step, Func<TStore> open, ArtifactCatalogSchedule schedule,
        Func<TimeSpan> clock, Func<CockpitConfig> config, string archiveDefault, FileLog log, Func<string, string> errorLine,
        string logPrefix = "", Func<string, string>? threadWarning = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(archiveDefault);
        ArgumentNullException.ThrowIfNull(errorLine);
        _name = name;
        _step = step ?? throw new ArgumentNullException(nameof(step));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _prefix = logPrefix ?? "";
        _threadWarning = threadWarning ?? (text => text);
        _archiveDefault = archiveDefault;
        _toLog = new SerialRelay<(bool Warn, string Text)>(WriteLog);
        Guard = new StoreGuard<TStore>(open, schedule, type => PostLog(true, errorLine(type)));
    }

    /// <summary>Store und Fehlersperre (nur der Thread des Dienstes).</summary>
    public StoreGuard<TStore> Guard { get; }

    /// <summary>UI-Thread: der Thread wurde gestartet.</summary>
    public bool Started => _thread is not null;

    /// <summary>Die Schleife ist (oder wird) beendet.</summary>
    public bool IsStopping => _stop.IsCancellationRequested;

    /// <summary>UI-Thread: den Thread beim ersten Aufruf starten (Kopf).</summary>
    public void Start()
    {
        _thread ??= LowPriorityThread.Start(_name, Run, text => PostLog(true, _threadWarning(text)));
    }

    /// <summary>Die Schleife wecken (Kopf).</summary>
    public void Wake() => _wake.Set();

    /// <summary>UI-Thread: die Schleife beenden (ohne zu warten).</summary>
    public void Cancel() => _stop.Cancel();

    /// <summary>UI-Thread: höchstens <paramref name="wait"/> auf das Ende warten; true ohne Thread oder nach dem Ende.</summary>
    public bool Join(TimeSpan wait) => _thread is not { } thread || thread.Join(wait);

    /// <summary>Pause der Drossel, abbrechbar über das Token des Durchgangs; false = abgebrochen.</summary>
    public bool Pause(TimeSpan pause, CancellationToken token) => !token.WaitHandle.WaitOne(pause);

    /// <summary>Ablageorte des Archivs (Kopf); bei einem Fehler keine.</summary>
    public IReadOnlyList<string> ArchiveFolders()
    {
        try
        {
            return ArchiveSchedule.Locations(_config(), _archiveDefault, ArchiveRequests.HasArchive(_archiveDefault)).Folders;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    /// <summary>Ins Protokoll über den einen Verbraucher auf dem Thread-Pool (normale Priorität, nie vom Hintergrundthread aus);
    /// die Zeilen kommen in der Reihenfolge an, in der sie entstanden.</summary>
    public void PostLog(bool warn, string text) => _toLog.Post((warn, text));

    // ── Thread des Dienstes ─────────────────────────────────────────────────────────────────────────────────

    private void Run()
    {
        var stop = _stop.Token;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                TimeSpan? wait;
                try
                {
                    wait = _step(stop);
                }
                catch (Exception ex)
                {
                    Guard.Fail(ex);   // Programmfehler: mit Typ und Sperre wie ein Fehler des Stores; der Thread läuft weiter
                    wait = Guard.Failed(_clock());
                }
                WaitHandle.WaitAny([_wake, stop.WaitHandle], wait ?? Timeout.InfiniteTimeSpan);
            }
        }
        finally
        {
            Guard.Release();   // nur hier oder nach einem Fehler: kein anderer Thread benutzt den Store
        }
    }

    private void WriteLog((bool Warn, string Text) line)
    {
        try
        {
            if (line.Warn) _log.Warn(_prefix + line.Text); else _log.Info(_prefix + line.Text);
        }
        catch
        {
            // das Protokoll darf den Dienst nie stören
        }
    }
}
