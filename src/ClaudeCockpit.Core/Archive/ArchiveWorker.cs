// ArchiveWorker.cs – Kern des Archivdienstes: einziger Schreiber aller Ablageorte
// Zweck: Die ganze Logik hinter ArchiveService (App), testbar ohne Fenster. Run läuft auf dem Thread des Aufrufers (der
//        Dienst gibt ihm Priorität und Hintergrundmodus); Protokoll und Stand gehen über Delegat bzw. Ereignis hinaus,
//        die Uhr ist ein TimeProvider.
//        - Takt (ArchiveSchedule.Next): erster Lauf 5 s nach dem Start, danach alle archive.syncMinutes nach dem Ende
//          des letzten Laufs, auf Anfrage sofort. Je Lauf: Orte öffnen (ArchiveSite; Sperre je Ort gehalten), Quelle
//          prüfen, ArchiveSync.Run, dann Index.Update je Sitzung (SessionsInOrder), dazwischen Anfragen und neue Konfiguration.
//        - archive.enabled = false: kein Takt, keine Übernahme, kein automatisches Nachführen; die Orte sind
//          trotzdem offen (Suche, Packen, Verschieben, Neuaufbau, gepackte Archive) und halten dafür ihre Sperre;
//          belegte, nur lesende und nicht erreichbare Orte versucht der Dienst je Minute und vor jeder Anfrage erneut.
//        - Start: Orte öffnet erst der Zeitpunkt started + 5 s (oder eine Anfrage bzw. RequestSync); Fassungen
//          sucht ein voller Gang durch sessions\ nur beim Öffnen eines Orts, danach gezielt neben Dateien mit Fassungen.
//        - ApplyConfig bricht Übernahme und Nachführen nur ab, wenn sich Archiv-Schlüssel ändern; dann läuft der
//          Rest gleich im nächsten Durchgang.
//        - Frühere Orte: nur lesend
//          (ArchiveSite.OpenReadOnly, keine Sperre); ihre packed-Zeilen zählen für die Übernahme.
//        - Anfragen (Preview, PackAsync, MoveAsync, OpenPackedAsync, RequestRebuild) laufen auf demselben Thread; eine
//          laufende Übernahme bricht für sie und für ApplyConfig ab und läuft danach gleich weiter. Ergebnisse über
//          TaskCompletionSource mit RunContinuationsAsynchronously; ein Abbruch des Aufrufers beendet seine Aufgabe sofort. Endet Run, gelten alle wartenden Anfragen als abgebrochen und der Stand als „off“.
//        - Verschieben: Ziel und Quelle nie in Claudes Ordner; scheitert es, öffnet der Ort bei gehaltener Sperre neu; ein verschobener Ort öffnet sich in dieser Sitzung nicht wieder und gilt nicht als fremd belegt.
//        - Stop bricht auch das Nachführen mitten in einer Sitzung ab: sie rollt zurück und
//          folgt beim nächsten Start; Protokoll „Index beim Beenden unterbrochen“ (Info).
//        - Status und LiveIndexes wie im Dienst (Volatile); StatusChanged auf dem Thread von Run.
//        Protokoll nur mit Zahlen, Typen und Nummern der Orte, nie Inhalte oder Pfade.
//        - Standardort: Ohne
//          archive.folder und mit archive.enabled gilt der Standardort (defaultFolder) als Ort, sobald dort archive.db liegt
//          oder – nur mit autoDefault – die
//          Platzprüfung in diesem Prozess gut ausging (_autoReady, gilt für die Sitzung). CheckDefaultRoom läuft am Anfang
//          jedes Laufs vor OpenSites (höchstens einmal je Lauf, nie vor FirstDelay außer auf Anfrage (RequestSync, z. B. Archivfenster
//          öffnen), nie ausgeschaltet – dann gibt es keinen Lauf; kommt während der Schätzung eine andere Archiv-Konfiguration,
//          endet der Lauf danach, der nächste rechnet mit ihr) und tut nichts mit archive.folder, mit archive.db am Standardort, ohne Quelle, nach dem
//          Einrichten oder nach dem Verschieben des Standardorts in dieser Sitzung. Sonst: freier Platz am Laufwerk
//          (defaultFree; unbekannt → nichts anlegen, eine Warnzeile je Sitzung), Schätzung ProjectsBytes (nur Größen),
//          ArchiveDefaultPlace.Room: reicht → _autoReady und Orte neu (ohne Abbruch, die Übernahme folgt im selben Lauf);
//          sonst _room, Warnzeile nur beim Wechsel null → Raum, Zeile „reicht wieder“
//          beim Wechsel zurück. Angelegt wird nur beim Öffnen mit der Sperre: fehlte archive.db vorher und ist der Ort
//          danach schreibend, hat dieser Prozess eingerichtet; ein
//          zweites Cockpit sieht archive.db oder die Sperre und bekommt keinen Hinweis. Der Ortsschlüssel enthält „Standardort
//          gilt“; jeder Lauf rechnet ihn nach, so liest ein Cockpit den Standardort, den ein anderes inzwischen angelegt hat.
//          Mit archive.folder oder ausgeschaltet: _room = null. Orte je Projekt bekommen auch bei zu wenig Platz Kopien. Der Dienst schreibt nie config.json.
//          SetsUpDefault sagt dem Dialog „Ablageorte“, ob dieser Dienst den Standardort
//          einrichten wird – false ohne autoDefault, ohne Quelle, nach dem Verschieben des Standardorts und solange die letzte
//          Platzprüfung den freien Platz nicht kannte (dann „nicht eingerichtet“ statt „wird eingerichtet“).
// Stand: 2026-12-07
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Texts;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Archive;

public enum ArchiveLogLevel { Info, Warn, Error }

public sealed class ArchiveWorker : IDisposable
{
    public static string NotRunningText => ArchiveTexts.Current.NotRunningText;
    public static string BusyText => ArchiveTexts.Current.BusyText;
    public static string UnreachableText => ArchiveTexts.Current.UnreachableText;
    public static string InvalidPathText => ArchiveTexts.Current.InvalidPathText;
    public static string PackedLaterText => ArchiveTexts.Current.PackedLaterText;
    public static string OtherVersionText => ArchiveTexts.Current.OtherVersionText;

    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(1);
    private const long PublishEveryMs = 250;
    // Protokoll, bleibt de-DE: formatiert nur Protokollzeilen, nie die Oberfläche.
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly string? _projectsDir;
    private readonly string? _sourceOption;
    private readonly IReadOnlyList<string> _claudeRoots;
    private readonly string _default;
    private readonly bool _autoDefault;
    private readonly Action<ArchiveLogLevel, string> _log;
    private readonly TimeProvider _time;
    private readonly Func<string, long?> _freeBytes;
    private readonly Func<string, long?> _defaultFree;
    private readonly ConcurrentQueue<Action<CancellationToken>> _requests = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly CancellationTokenSource _stop = new();
    private int _running;
    private int _stopped;
    private CockpitConfig? _newConfig;           // ApplyConfig → Thread von Run
    private volatile bool _syncRequested;
    private volatile bool _archiveChanged;       // ApplyConfig mit anderen Archiv-Schlüsseln
    private object _requestedKey;                // Archiv-Schlüssel der zuletzt übergebenen Konfiguration
    private volatile bool _packCancelRequested;
    private CancellationTokenSource? _yield;     // laufende Übernahme (bricht für Anfragen und Konfiguration ab)
    private CancellationTokenSource? _pack;      // laufendes Packen (CancelPack)
    private ArchiveStatus _status;
    private IReadOnlyList<ArchiveIndex> _live = [];
    private volatile bool _setsUpDefault;        // SetsUpDefault; schreibt nur der Konstruktor und CheckDefaultRoom

    // Nur Thread von Run (bzw. vorher der Konstruktor).
    private readonly Dictionary<string, ArchiveSite> _sites = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _former = new(StringComparer.OrdinalIgnoreCase);   // Schlüssel früherer Orte in _sites
    private readonly HashSet<string> _removed = new(StringComparer.OrdinalIgnoreCase);  // in dieser Sitzung aus der Konfiguration
    private readonly Dictionary<string, HashSet<string>> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _leftovers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ArchiveAccess> _loggedAccess = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _moved = [];
    private CockpitConfig _current;
    private object? _locationKey;
    private ArchiveLocations _locations = new(null, []);
    private IReadOnlyList<string> _formerFolders = [];
    private IReadOnlyList<string> _invalidFolders = [];
    private ArchiveSync? _sync;
    private ArchiveRoom? _room;                  // zu wenig Platz am Standardort, letzte Platzprüfung
    private bool _autoReady;                     // Platz am Standardort geprüft und gut; gilt für die Sitzung
    private string? _setUpFolder;                // Standardort, den dieser Prozess angelegt hat
    private bool _freeUnknownLogged;
    private bool _noAutoLogged;
    private bool _sourceMissing;
    private bool? _loggedEnabled;
    private SyncReport? _lastReport;
    private DateTimeOffset _startedAt;
    private bool _sitesOpened;                   // erstes OpenSites erst nach FirstDelay
    private DateTimeOffset _nextRetry;           // ausgeschaltet: nächster Neuversuch der Orte
    private IReadOnlyList<string> _fileFormer = [];   // frühere Orte aus config.json
    private DateTimeOffset? _lastRun;
    private DateTimeOffset? _lastSync;
    private long _siteGeneration;
    private long _lastPublish;
    private DateTimeOffset _factsAt;   // letzte Veröffentlichung der Orts-Zahlen
    private string _phase = ArchiveStatus.IdlePhase;
    private long _done;
    private long _total;
    private int _pausedLogged;

    /// <param name="projectsDir">Claudes Ordner <c>projects</c> (<see cref="ClaudeHome.ProjectsDir"/>); null = keine Übernahme.</param>
    /// <param name="sourceOption">Wert von <c>--cockpit-archive-source</c>, null ohne Option.</param>
    /// <param name="claudeRoots">Claudes Ordner, in denen nie etwas angelegt wird.</param>
    /// <param name="defaultFolder">Standardort (<see cref="ArchiveDefaultPlace.Folder"/>; App: StartupState.ArchiveDefaultFolder).</param>
    /// <param name="freeBytes">Freier Platz eines Orts; null = <see cref="ArchiveSpace.FreeBytesOf"/>.</param>
    /// <param name="autoDefault">Standardort ohne archive.folder nach der Platzprüfung selbst einrichten. false: der Standardort gilt nur, wenn dort schon archive.db liegt.</param>
    /// <param name="defaultFree">Freier Platz am Laufwerk des Standardorts für die Platzprüfung (App: --cockpit-archive-default-free);
    /// null = <paramref name="freeBytes"/>.</param>
    public ArchiveWorker(CockpitConfig config, string? projectsDir, string? sourceOption, IReadOnlyList<string> claudeRoots,
        string defaultFolder, Action<ArchiveLogLevel, string> log, TimeProvider time, Func<string, long?>? freeBytes = null,
        bool autoDefault = false, Func<string, long?>? defaultFree = null)
    {
        _current = config ?? throw new ArgumentNullException(nameof(config));
        _projectsDir = projectsDir;
        _sourceOption = sourceOption;
        _claudeRoots = claudeRoots ?? throw new ArgumentNullException(nameof(claudeRoots));
        _default = defaultFolder ?? throw new ArgumentNullException(nameof(defaultFolder));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _freeBytes = freeBytes ?? ArchiveSpace.FreeBytesOf;
        _autoDefault = autoDefault;
        _setsUpDefault = autoDefault && projectsDir is not null;
        _defaultFree = defaultFree ?? _freeBytes;
        _requestedKey = ArchiveKey(config);
        _status = ArchiveStatus.Empty(true, InvalidSource());
    }

    /// <summary>Sitzungen, die dieses Cockpit gerade als lebend kennt (Tracker), für das Packen; muss ohne Sperre
    /// auskommen, die der UI-Thread hält.</summary>
    public Func<IReadOnlyCollection<string>>? LiveSessions { get; set; }

    public ArchiveStatus Status => Volatile.Read(ref _status);

    /// <summary>Richtet dieser Dienst den Standardort ein, sobald der Platz reicht? false ohne autoDefault (Prüf-Option ohne
    /// <c>--cockpit-archive-default</c>), ohne Quelle, nach dem Verschieben des Standardorts in dieser Sitzung und solange die letzte
    /// Platzprüfung den freien Platz nicht kannte; von jedem Thread aus lesbar.</summary>
    public bool SetsUpDefault => _setsUpDefault;

    /// <summary>Neuer Stand; auf dem Thread von <see cref="Run"/>.</summary>
    public event Action<ArchiveStatus>? StatusChanged;

    /// <summary>Indizes der offenen Orte (schreibend und nur lesend), für die Suche des Fensters.</summary>
    public IReadOnlyList<ArchiveIndex> LiveIndexes => Volatile.Read(ref _live);

    public bool IsRunning => Volatile.Read(ref _running) == 1 && Volatile.Read(ref _stopped) == 0;

    /// <summary>Größe von Claudes projects für die Schätzung: nur auf dem Thread von Run, nur vor dem Einrichten,
    /// höchstens einmal je Lauf. Standard <see cref="ArchiveDefaultPlace.ProjectsBytes"/>; Tests zählen die Aufrufe.</summary>
    internal Func<string?, CancellationToken, long> ProjectsBytes { get; set; } = ArchiveDefaultPlace.ProjectsBytes;

    /// <summary>Nur Tests: nach jedem Lauf des Takts.</summary>
    internal Action? AfterTick { get; set; }

    /// <summary>Nur Tests: jeder Fortschritt, vor der Drosselung (auf dem Thread von Run).</summary>
    internal Action<ArchiveProgress>? ProgressHook { get; set; }

    // ── Steuerung (thread-sicher) ───────────────────────────────────────────────────────────────────────────

    public void RequestSync()
    {
        if (Volatile.Read(ref _stopped) != 0) return;
        _syncRequested = true;
        Wake(cancelSync: false);
    }

    public void ApplyConfig(CockpitConfig c)
    {
        ArgumentNullException.ThrowIfNull(c);
        // nur andere Archiv-Schlüssel brechen ab; ein Farbwechsel o. Ä. wird nur übernommen.
        var key = ArchiveKey(c);
        var changed = !Equals(Interlocked.Exchange(ref _requestedKey, key), key);
        if (changed) _archiveChanged = true;
        Volatile.Write(ref _newConfig, c);
        Wake(cancelSync: changed);
    }

    // Unveränderlicher Schnappschuss der Schlüssel, die Orte oder Übernahme ändern (ValueList vergleicht nach Inhalt).
    private static object ArchiveKey(CockpitConfig c) =>
        (c.ArchiveEnabled, c.ArchiveFolder, c.ArchiveProjects, c.ArchiveFormerFolders);

    /// <summary>Vorschau über alle Orte, an denen dieses Cockpit schreibt; wartet auf den Thread von Run (nie auf dem
    /// UI-Thread aufrufen). Läuft der Dienst nicht oder endet er dabei: keine Sitzungen.</summary>
    public PackPreview Preview(DateOnly from, DateOnly to)
    {
        var empty = new PackPreview(from, to, [], 0, 0, ArchiveRefusals.Of(ArchiveRefusalCode.Empty));
        if (!IsRunning) return empty;
        try
        {
            return Enqueue(_ => DoPreview(from, to), CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            return empty;
        }
        catch (InvalidOperationException) when (!IsRunning)
        {
            return empty;
        }
    }

    /// <summary>Packt den Zeitraum an jedem schreibenden Ort mit Sitzungen; je Ort ein Ergebnis.
    /// Verweigert ein Ort (Begründung der Vorschau) → <see cref="InvalidOperationException"/> mit der Begründung.</summary>
    public Task<IReadOnlyList<PackResult>> PackAsync(DateOnly from, DateOnly to)
    {
        _packCancelRequested = false;
        return Enqueue(stop => DoPack(from, to, stop), CancellationToken.None);
    }

    public void CancelPack()
    {
        _packCancelRequested = true;
        Cancel(Volatile.Read(ref _pack));
    }

    /// <summary>Verschiebt einen Ort (ArchiveMover). Danach Sperre frei, archive.lock und leerer Ordner weg; der alte
    /// Ort öffnet sich in dieser Sitzung nicht wieder.</summary>
    public Task<ArchiveMoveResult> MoveAsync(string from, string to, CancellationToken ct = default) =>
        Enqueue(stop => DoMove(from, to, stop, ct), ct);

    /// <summary>Öffnet ein gepacktes Archiv; fehlt sein Index (Completeness &lt; 1), baut es ihn unter
    /// <c>&lt;zip&gt;.index.lock</c>; ist die Sperre belegt, nur lesend. Der Aufrufer gibt das Archiv frei.</summary>
    public Task<PackedArchive> OpenPackedAsync(string zipPath, CancellationToken ct = default) =>
        Enqueue(stop => DoOpenPacked(zipPath, stop, ct), ct);

    public void RequestRebuild()
    {
        if (!IsRunning) return;
        _requests.Enqueue(stop =>
        {
            if (!stop.IsCancellationRequested) DoRebuild(stop);
        });
        Wake(cancelSync: true);
    }

    /// <summary>Bricht ab, ohne zu warten; Run kehrt danach zurück.</summary>
    public void Stop()
    {
        Cancel(_stop);
        Cancel(Volatile.Read(ref _yield));
        Cancel(Volatile.Read(ref _pack));
        TrySet(_wake);
    }

    /// <summary>Wartende Anfragen als abgebrochen beenden (nach Stop, falls Run nicht mehr läuft).</summary>
    public void CancelWaiting()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        while (_requests.TryDequeue(out var request)) request(cancelled.Token);
    }

    /// <summary>Gibt die Wartegriffe frei; nur nach dem Ende von Run.</summary>
    public void Dispose()
    {
        Stop();
        CancelWaiting();
        if (Volatile.Read(ref _running) == 1 && Volatile.Read(ref _stopped) == 0) return;   // Run benutzt sie noch
        _wake.Dispose();
        _stop.Dispose();
    }

    // ── Run ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Die Schleife des Dienstes; kehrt nach <see cref="Stop"/> zurück. Wirft nie.</summary>
    public void Run()
    {
        if (Interlocked.Exchange(ref _running, 1) != 0) throw new InvalidOperationException("Run läuft schon.");
        _startedAt = _time.GetUtcNow();
        var stop = _stop.Token;
        try
        {
            if (_projectsDir is null && _sourceOption is not null)
                Log(ArchiveLogLevel.Warn, "Archiv: Quelle aus --cockpit-archive-source ungültig; es wird nichts übernommen.");
            ApplyConfigOnWorker(force: true);
            while (!stop.IsCancellationRequested)
            {
                ApplyConfigOnWorker(force: false);
                RunRequests(stop);
                var now = _time.GetUtcNow();
                if (!_sitesOpened)
                {
                    // Start und Terminal nicht bremsen – Orte erst nach FirstDelay oder auf Anfrage.
                    var first = _startedAt + ArchiveSchedule.FirstDelay;
                    if (now < first && !_syncRequested)
                    {
                        Wait(first - now, stop);
                        continue;
                    }
                    OpenSites();
                    _nextRetry = now + MaxWait;
                    PublishFacts();
                }
                if (!_current.ArchiveEnabled)
                {
                    _syncRequested = false;
                    if (now >= _nextRetry)
                    {
                        OpenSites();   // belegte, nur lesende und nicht erreichbare Orte erneut versuchen
                        _nextRetry = now + MaxWait;
                        PublishFacts();
                    }
                    Wait(_nextRetry - now, stop);
                    continue;
                }
                var due = ArchiveSchedule.Next(now, _startedAt, _lastRun, _current.ArchiveSyncMinutes, _syncRequested);
                if (now < due)
                {
                    Wait(due - now, stop);
                    continue;
                }
                _syncRequested = false;
                try
                {
                    Tick(stop);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    Log(ArchiveLogLevel.Error, $"Archiv: Lauf gescheitert ({e.GetType().Name}).");
                }
                _lastRun = _time.GetUtcNow();
                SetProgress(ArchiveStatus.IdlePhase, 0, 0);
                PublishFacts();
                AfterTick?.Invoke();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            Log(ArchiveLogLevel.Error, $"Archiv: Dienst angehalten ({e.GetType().Name}).");
        }
        finally
        {
            Volatile.Write(ref _stopped, 1);   // zuerst: ein Enqueue danach sieht das Ende und wartet nicht
            CloseAll();
            CancelWaiting();
            Publish(Status with { Phase = ArchiveStatus.OffPhase, Done = 0, Total = 0 });
        }
    }

    private void Wait(TimeSpan timeout, CancellationToken stop)
    {
        var bounded = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout > MaxWait ? MaxWait : timeout;
        WaitHandle.WaitAny([_wake, stop.WaitHandle], bounded);
    }

    private void Wake(bool cancelSync)
    {
        if (cancelSync) Cancel(Volatile.Read(ref _yield));
        TrySet(_wake);
    }

    private static void TrySet(EventWaitHandle handle)
    {
        try
        {
            handle.Set();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static void Cancel(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private Task<T> Enqueue<T>(Func<CancellationToken, T> work, CancellationToken callerCt)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!IsRunning)
        {
            tcs.SetException(new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.NotRunning)));
            return tcs.Task;
        }
        // Ein Abbruch des Aufrufers beendet seine Aufgabe sofort, auch wenn sie noch wartet.
        var registration = callerCt.CanBeCanceled ? callerCt.Register(() => tcs.TrySetCanceled(callerCt)) : default;
        _requests.Enqueue(stop =>
        {
            using (registration)
            {
                if (stop.IsCancellationRequested || callerCt.IsCancellationRequested || tcs.Task.IsCompleted)
                {
                    tcs.TrySetCanceled();
                    return;
                }
                try
                {
                    var result = work(stop);
                    // Hat der Aufrufer inzwischen abgebrochen, holt niemand das Ergebnis – freigeben.
                    if (!tcs.TrySetResult(result)) (result as IDisposable)?.Dispose();
                }
                catch (OperationCanceledException)
                {
                    tcs.TrySetCanceled();
                }
                catch (Exception e)
                {
                    Log(ArchiveLogLevel.Warn, $"Archiv: Anfrage gescheitert ({e.GetType().Name}).");
                    tcs.TrySetException(e);
                }
            }
        });
        Wake(cancelSync: true);
        if (Volatile.Read(ref _stopped) != 0) CancelWaiting();   // kam nach dem Ende von Run: nicht hängen lassen
        return tcs.Task;
    }

    private void RunRequests(CancellationToken stop)
    {
        while (_requests.TryDequeue(out var request))
        {
            request(stop);
            stop.ThrowIfCancellationRequested();
        }
    }

    private void Log(ArchiveLogLevel level, string text)
    {
        try
        {
            _log(level, text);
        }
        catch (Exception)
        {
            // Protokoll darf den Dienst nie anhalten.
        }
    }

    // ── Konfiguration und Orte ──────────────────────────────────────────────────────────────────────────────

    // „Archiv vorhanden“ = archive.db liegt am Standardort.
    private bool DefaultExists() => File.Exists(Path.Combine(_default, ArchiveStore.DatabaseFileName));

    private bool IsDefault(string folder) => SamePath(folder, _default);

    // Wie ArchiveSchedule.Locations: ein gesetzter archive.folder geht vor (auch ein ungültiger).
    private static bool HasFolder(CockpitConfig c) => !string.IsNullOrWhiteSpace(c.ArchiveFolder);

    // angegebene, aber ungültige Quelle; oder eine Quelle, die es nicht gibt.
    private string? InvalidSource() =>
        _projectsDir is null ? _sourceOption : _sourceMissing ? _sourceOption ?? _projectsDir : null;

    private void ApplyConfigOnWorker(bool force)
    {
        _archiveChanged = false;   // vor dem Holen: ein ApplyConfig danach setzt es wieder
        var next = Interlocked.Exchange(ref _newConfig, null);
        if (next is null && !force) return;
        if (next is not null) _current = next;
        if (_loggedEnabled != _current.ArchiveEnabled)
        {
            if (!_current.ArchiveEnabled || _loggedEnabled is not null)
                Log(ArchiveLogLevel.Info, _current.ArchiveEnabled
                    ? "Archiv: Übernahme an." // de: Protokoll
                    : "Archiv: Übernahme aus (archive.enabled = false); vorhandene Ablageorte bleiben lesbar."); // de: Protokoll
            _loggedEnabled = _current.ArchiveEnabled;
        }
        // Mit gewähltem Ort oder ausgeschaltet gibt es kein „zu wenig Platz“ – gleich mit dem nächsten Stand.
        if (!_current.ArchiveEnabled || HasFolder(_current)) _room = null;
        UpdateLocations(force, inTick: false);
    }

    // Orte aus _current. Der Schlüssel enthält „Standardort gilt“, nur
    // ohne archive.folder: Ein Lauf (inTick) rechnet ihn nach CheckDefaultRoom nach – so gilt der eingerichtete Standardort
    // gleich, und ein Cockpit liest den, den ein anderes inzwischen angelegt hat (6.1.4). Im Lauf ohne _syncRequested und ohne
    // OpenSites/PublishFacts: der Lauf öffnet die Orte gleich danach und veröffentlicht am Ende (kein Abbruch der Übernahme).
    private void UpdateLocations(bool force, bool inTick)
    {
        var usable = DefaultExists() || _autoReady;
        var key = (_current.ArchiveEnabled, _current.ArchiveFolder, _current.ArchiveProjects, _current.ArchiveFormerFolders,
            _current.ArchiveEnabled && !HasFolder(_current) && usable);
        if (_locationKey is not null && _locationKey.Equals(key))
        {
            if (!inTick) PublishFacts();
            return;
        }
        _locationKey = key;
        var previous = _locations.Folders;
        _locations = ArchiveSchedule.Locations(_current, _default, usable);
        // Nur ein entfernter Ort mit Archiv wird ein früherer (ein korrigierter Tippfehler bleibt nicht „nicht erreichbar“).
        foreach (var folder in previous)
            if (!_locations.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(folder, ArchiveStore.DatabaseFileName)))
                _removed.Add(folder);
        foreach (var folder in _locations.Folders) _removed.Remove(folder);
        _fileFormer = ArchiveSchedule.FormerFolders(_current, _locations);
        _formerFolders = _fileFormer.Concat(_removed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var invalid = ArchiveSchedule.InvalidFolders(_current);
        if (invalid.Count > 0 && invalid.Count != _invalidFolders.Count)
            Log(ArchiveLogLevel.Warn, $"Archiv: {invalid.Count} Ablageort(e) in config.json ungültig.");
        _invalidFolders = invalid;
        // Neue Konfiguration → neue Instanz; die Sperren hält der Dienst (ArchiveSite).
        _sync = _projectsDir is null || !_locations.HasAny || !_current.ArchiveEnabled
            ? null
            : new ArchiveSync(_projectsDir, _locations, _freeBytes, _time) { AcquireLock = LockFor, ExtraPackedFolders = _formerFolders };
        if (!force)
        {
            if (_current.ArchiveEnabled && !inTick) _syncRequested = true;
            Log(ArchiveLogLevel.Info, $"Archiv: Ablageorte neu ({_locations.Folders.Count} Ort(e), {_formerFolders.Count} frühere).");
        }
        if (inTick) return;
        if (_sitesOpened) OpenSites();   // vor FirstDelay öffnet die Schleife
        PublishFacts();
    }

    // Für ArchiveSync: Der Dienst hält die Sperre schreibender Orte selbst; sonst belegt.
    private IDisposable? LockFor(string folder) =>
        _sites.TryGetValue(folder, out var site) && !_former.Contains(folder) && site.Access == ArchiveAccess.Write
            ? NoRelease.Instance
            : null;

    private sealed class NoRelease : IDisposable
    {
        public static readonly NoRelease Instance = new();
        public void Dispose()
        {
        }
    }

    private bool IsMoved(string folder) => _moved.Any(m => SamePath(m, folder));

    private void OpenSites()
    {
        _sitesOpened = true;
        // Jetzige Orte: schreibend, wenn die Sperre frei ist.
        for (var i = 0; i < _locations.Folders.Count; i++)
        {
            var folder = _locations.Folders[i];
            if (IsMoved(folder)) continue;
            if (_sites.TryGetValue(folder, out var site))
            {
                if (_former.Contains(folder))
                    RemoveSite(folder);   // war früher, ist jetzt wieder ein Ort der Konfiguration
                else if (site.Access == ArchiveAccess.Write)
                    continue;
                else if (site.Access is ArchiveAccess.Read or ArchiveAccess.Busy)
                {
                    var missing = MissingDefault(folder);   // Busy ohne archive.db: legt dieses Cockpit jetzt an
                    // TryUpgrade schließt den nur lesenden Index – vorher aus LiveIndexes, danach erst melden.
                    _sites.Remove(folder);
                    RefreshLive();
                    bool upgraded;
                    try { upgraded = site.TryUpgrade(_freeBytes); }
                    finally
                    {
                        // Auch bei einem unerwarteten Wurf bleibt der Ort in _sites, sonst würde er (samt Sperre) nie
                        // freigegeben (Nachprüfung 2, a).
                        _sites[folder] = site;
                        RefreshLive();
                    }
                    if (upgraded)
                    {
                        Opened(i, folder, site);
                        NoteSetUp(folder, site, missing);
                    }
                    continue;
                }
                else
                    RemoveSite(folder);   // nicht erreichbar oder anderer Stand: neu versuchen
            }
            var created = MissingDefault(folder);
            site = ArchiveSite.Open(folder, _claudeRoots, _freeBytes);
            _sites[folder] = site;
            Opened(i, folder, site);
            NoteSetUp(folder, site, created);
        }
        // Frühere Orte: nur lesend, nie mit Sperre.
        foreach (var folder in _formerFolders)
        {
            if (IsMoved(folder)) continue;
            if (_sites.TryGetValue(folder, out var site))
            {
                if (_former.Contains(folder) && site.Access == ArchiveAccess.Read) continue;
                RemoveSite(folder);   // aus der Konfiguration genommen (Sperre frei) oder bisher nicht lesbar
            }
            site = ArchiveSite.OpenReadOnly(folder, _claudeRoots);
            _sites[folder] = site;
            _former.Add(folder);
            Opened(-1, folder, site);
        }
        // Weder jetzt noch früher (aus beiden Listen genommen): schließen.
        foreach (var key in _sites.Keys.ToList())
            if (!_locations.Folders.Contains(key, StringComparer.OrdinalIgnoreCase)
                && !_formerFolders.Contains(key, StringComparer.OrdinalIgnoreCase))
                RemoveSite(key);
        RefreshLive();
    }

    private void Opened(int number, string folder, ArchiveSite site)
    {
        if (site.Access == ArchiveAccess.Write)
        {
            _leftovers[folder] = site.Leftovers;
            Pending(folder).UnionWith(site.Index!.Unindexed(fullScan: true));   // einmal je Öffnen der volle Gang
        }
        if (_loggedAccess.TryGetValue(folder, out var logged) && logged == site.Access) return;
        _loggedAccess[folder] = site.Access;
        var name = number >= 0 ? $"Ablageort {number + 1}" : "Früherer Ablageort"; // de: Protokoll
        var access = site.Access switch
        {
            ArchiveAccess.Write => "schreibend",
            ArchiveAccess.Read when _former.Contains(folder) => "nur lesend",
            ArchiveAccess.Read => "nur lesend, ein anderes Cockpit schreibt", // de: Protokoll
            ArchiveAccess.Busy => "ausgelassen, ein anderes Cockpit schreibt", // de: Protokoll
            ArchiveAccess.OtherVersion => "ausgelassen (anderer Stand des Archivs)",
            _ => "nicht erreichbar", // de: Protokoll
        };
        Log(ArchiveLogLevel.Info, $"Archiv: {name} {access}" + (site.Leftovers > 0 ? $", {site.Leftovers} Reste." : "."));
    }

    // vor dem Öffnen des Standardorts – fehlt archive.db dort noch?
    private bool MissingDefault(string folder) =>
        IsDefault(folder) && !File.Exists(Path.Combine(folder, ArchiveStore.DatabaseFileName));

    // Fehlte archive.db vor dem Öffnen und ist der Ort danach schreibend (Sperre gehalten), hat dieser Prozess den
    // Standardort angelegt – einmal je Sitzung. Ein anderes Cockpit sieht archive.db schon oder bekommt die Sperre nicht.
    private void NoteSetUp(string folder, ArchiveSite site, bool dbWasMissing)
    {
        if (!dbWasMissing || site.Access != ArchiveAccess.Write || _setUpFolder is not null) return;
        _setUpFolder = folder;
        Log(ArchiveLogLevel.Info, "Archiv: Standardort eingerichtet.");
    }

    private HashSet<string> Pending(string folder)
    {
        if (!_pending.TryGetValue(folder, out var set)) _pending[folder] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return set;
    }

    private List<(string Key, ArchiveSite Site)> WriteSites() =>
        _sites.Where(p => p.Value.Access == ArchiveAccess.Write && !_former.Contains(p.Key)).Select(p => (p.Key, p.Value)).ToList();

    // Zuerst aus LiveIndexes, dann schließen (eine Suche nimmt den Index nicht mehr neu).
    private void RemoveSite(string key)
    {
        if (!_sites.Remove(key, out var site)) return;
        _siteGeneration++;
        _former.Remove(key);
        RefreshLive();
        site.Dispose();
        _pending.Remove(key);
        _leftovers.Remove(key);
    }

    private void CloseAll()
    {
        foreach (var key in _sites.Keys.ToList()) RemoveSite(key);
        RefreshLive();
    }

    private void RefreshLive() =>
        Volatile.Write(ref _live, _sites.Values.Select(s => s.Index).OfType<ArchiveIndex>().ToArray());

    private static bool SamePath(string a, string b)
    {
        try
        {
            return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private bool InClaude(string path) => _claudeRoots.Any(root => ClaudeHome.Contains(root, path));

    // ── Lauf ────────────────────────────────────────────────────────────────────────────────────────────────

    private void Tick(CancellationToken stop)
    {
        CheckDefaultRoom(stop);
        // Kam während der Schätzung eine andere Archiv-Konfiguration (Ordnerwahl), rechnet dieser Lauf
        // nicht mehr mit der alten; die Schleife übernimmt sie und der geänderte Schlüssel löst den nächsten Lauf aus.
        if (_archiveChanged) return;
        UpdateLocations(force: false, inTick: true);
        OpenSites();
        CheckSource();
        if (_sync is { } sync && !_sourceMissing) RunSync(sync, stop);
        IndexPending(stop);
    }

    // Platzprüfung vor dem ersten Kopieren an den Standardort, höchstens einmal je Lauf.
    // Legt nichts an – das tut erst OpenSites mit der Sperre; liest in Claudes Ordner nur Größen.
    private void CheckDefaultRoom(CancellationToken stop)
    {
        if (!_current.ArchiveEnabled || HasFolder(_current) || _autoReady || DefaultExists())
        {
            _room = null;
            return;
        }
        if (!_autoDefault)
        {
            _room = null;
            if (!_noAutoLogged)
            {
                _noAutoLogged = true;
                Log(ArchiveLogLevel.Info, "Archiv: kein automatischer Standardort (Prüf-Option).");
            }
            return;
        }
        // Ohne Quelle nichts zu übernehmen; ein in dieser Sitzung verschobener Standardort öffnet sich nicht wieder.
        if (_projectsDir is null || IsMoved(_default))
        {
            _room = null;
            _setsUpDefault = false;
            return;
        }
        long? free;
        try
        {
            free = _defaultFree(_default);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            free = null;
        }
        _setsUpDefault = free is not null;   // Platz unbekannt → „nicht eingerichtet“
        if (free is not { } freeBytes)
        {
            _room = null;
            if (!_freeUnknownLogged)
            {
                _freeUnknownLogged = true;
                Log(ArchiveLogLevel.Warn, "Archiv: freier Platz am Standardort unbekannt; nicht eingerichtet.");
            }
            return;
        }
        var projectsBytes = ProjectsBytes(_projectsDir, stop);
        var room = ArchiveDefaultPlace.Room(projectsBytes, freeBytes, ArchiveDefaultPlace.DriveOf(_default));
        if (room is null)
        {
            if (_room is not null) Log(ArchiveLogLevel.Info, "Archiv: Platz am Standardort reicht wieder.");
            _room = null;
            _autoReady = true;   // Tick rechnet die Orte gleich danach neu (UpdateLocations)
            Log(ArchiveLogLevel.Info, $"Archiv: Standardort wird eingerichtet ({ArchiveSchedule.Size(freeBytes)} frei, " +
                                      $"Schätzung {ArchiveSchedule.Size(ArchiveDefaultPlace.Estimate(projectsBytes))}).");
            return;
        }
        if (_room is null)
            Log(ArchiveLogLevel.Warn, $"Archiv: zu wenig Platz am Standardort ({ArchiveSchedule.Size(freeBytes)} frei, " +
                                      $"etwa {ArchiveSchedule.Size(room.NeededBytes)} nötig); nichts übernommen.");
        _room = room;
    }

    private void CheckSource()
    {
        var missing = _projectsDir is not null && !Directory.Exists(_projectsDir);
        if (missing == _sourceMissing) return;
        _sourceMissing = missing;
        Log(missing ? ArchiveLogLevel.Warn : ArchiveLogLevel.Info,
            missing ? "Archiv: Quelle fehlt; es wird nichts übernommen." : "Archiv: Quelle wieder vorhanden.");
    }

    private void RunSync(ArchiveSync sync, CancellationToken stop)
    {
        using var yield = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Volatile.Write(ref _yield, yield);
        try
        {
            if (!_requests.IsEmpty || _archiveChanged) yield.Cancel();
            var watch = Stopwatch.StartNew();
            var report = sync.Run(yield.Token, new Reporter(this, null));
            _lastReport = report;
            _lastSync = _time.GetUtcNow();   // nur eine fertige Übernahme
            // Pfadvergleich wie überall im Archiv (SamePath); _sites behält einen Ort unter dem
            // Schlüssel, mit dem er geöffnet wurde, die Konfiguration kann ihn in anderer Schreibweise nennen.
            var writable = WriteSites();
            foreach (var (folder, rels) in report.Changed)
                if (writable.FirstOrDefault(p => SamePath(p.Key, folder)).Key is { } key) Pending(key).UnionWith(rels);
            LogSync(report, watch.Elapsed);
            PublishFacts();   // die Fußzeile zeigt die Übernahme sofort, nicht erst nach dem Index
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // Für eine Anfrage oder neue Konfiguration unterbrochen: Fertiges gilt, die Nachführung holt Unindexed nach.
            Log(ArchiveLogLevel.Info, "Archiv: Übernahme unterbrochen; sie läuft danach weiter.");
            foreach (var (key, site) in WriteSites()) Pending(key).UnionWith(site.Index!.Unindexed(fullScan: false));
            _syncRequested = true;
        }
        finally
        {
            Volatile.Write(ref _yield, null);
        }
    }

    private void LogSync(SyncReport report, TimeSpan elapsed)
    {
        if (report.FilesCopied > 0)
            Log(ArchiveLogLevel.Info, $"Archiv: Übernahme fertig, {ArchiveSchedule.Counted(report.FilesCopied, "Datei", "Dateien")}, {ArchiveSchedule.Size(report.BytesCopied)}, " +
                                      $"{elapsed.TotalSeconds.ToString("0.0", German)} s.");
        if (report.SkippedFiles > 0) Log(ArchiveLogLevel.Warn, $"Archiv: {ArchiveSchedule.Counted(report.SkippedFiles, "Datei", "Dateien")} konnten nicht übernommen werden.");
        if (report.Unreachable.Count > 0) Log(ArchiveLogLevel.Warn, $"Archiv: {report.Unreachable.Count} Ablageort(e) nicht erreichbar.");
        if (report.Paused.Count != _pausedLogged)
        {
            Log(report.Paused.Count > 0 ? ArchiveLogLevel.Warn : ArchiveLogLevel.Info, report.Paused.Count > 0
                ? $"Archiv: Übernahme an {report.Paused.Count} Ablageort(en) angehalten (weniger als 2 GB frei)." // de: Protokoll
                : "Archiv: Übernahme läuft wieder an allen Ablageorten."); // de: Protokoll
            _pausedLogged = report.Paused.Count;
        }
    }

    private void IndexPending(CancellationToken stop)
    {
        foreach (var (key, site) in WriteSites())
        {
            // Der Ort kann seit der Momentaufnahme geschlossen oder ersetzt sein (Verschieben, neue Konfiguration).
            if (!_sites.TryGetValue(key, out var now) || !ReferenceEquals(now, site) || site.Index is null) continue;
            if (_archiveChanged)
            {
                _syncRequested = true;   // neue Orte gleich übernehmen, der Rest folgt im nächsten Durchgang
                return;
            }
            if (!_pending.TryGetValue(key, out var set) || set.Count == 0) continue;
            var generation = _siteGeneration;
            var sessions = site.Index.SessionsInOrder(set.ToList());
            var watch = Stopwatch.StartNew();
            var files = 0;
            var done = 0;
            var complete = true;
            for (var i = 0; i < sessions.Count; i++)
            {
                stop.ThrowIfCancellationRequested();
                if (!_requests.IsEmpty) RunRequests(stop);
                if (generation != _siteGeneration || site.Index is null || _archiveChanged)
                {
                    complete = false;
                    _syncRequested = true;   // der Rest wartet nicht auf den nächsten Takt
                    break;
                }
                SetProgress(ArchiveIndex.IndexPhase, i, sessions.Count);
                try
                {
                    files += site.Index.Update(sessions[i], stop).Files;
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    // Beenden bricht auch mitten in einer Sitzung ab; sie rollt zurück und bleibt offen (Unindexed beim
                    // nächsten Öffnen des Orts). Kein Fehler: Info, dann endet Run ohne „Lauf gescheitert“.
                    Log(ArchiveLogLevel.Info, $"Archiv: Index beim Beenden unterbrochen, {done} von {ArchiveSchedule.Counted(sessions.Count, "Sitzung", "Sitzungen")} fertig; der Rest folgt beim nächsten Start.");
                    throw;
                }
                catch (SqliteException e)
                {
                    Log(ArchiveLogLevel.Warn, $"Archiv: Index nicht nachgeführt ({e.GetType().Name}, Code {e.SqliteErrorCode}).");
                    complete = false;
                    break;
                }
                set.ExceptWith(sessions[i]);
                done++;
                if (_time.GetUtcNow() - _factsAt >= ArchiveSchedule.FactsEvery) PublishFacts();   // gedrosselt nachführen
            }
            if (complete) set.Clear();   // auch Pfade ohne Sitzung (SessionsInOrder lässt sie aus)
            if (done > 0)
                Log(ArchiveLogLevel.Info, $"Archiv: Index nachgeführt, {ArchiveSchedule.Counted(done, "Sitzung", "Sitzungen")}, {ArchiveSchedule.Counted(files, "Datei", "Dateien")}, " +
                                          $"{watch.Elapsed.TotalSeconds.ToString("0.0", German)} s.");
        }
    }

    // ── Anfragen ────────────────────────────────────────────────────────────────────────────────────────────

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    // Hauptprotokoll in den letzten 10 min geändert, dazu die lebenden Sitzungen dieses Cockpits.
    private IReadOnlySet<string> Running()
    {
        var running = new HashSet<string>(ArchiveSchedule.RecentSessions(_projectsDir, _time.GetUtcNow()), StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var id in LiveSessions?.Invoke() ?? []) running.Add(id);
        }
        catch (Exception e)
        {
            Log(ArchiveLogLevel.Warn, $"Archiv: lebende Sitzungen nicht lesbar ({e.GetType().Name}).");
        }
        return running;
    }

    private ArchivePacker Packer(ArchiveSite site) => new(site.Store!, site.Index!, _freeBytes);

    private PackPreview DoPreview(DateOnly from, DateOnly to)
    {
        OpenSites();
        var today = Today();
        var running = Running();
        return ArchiveSchedule.CombinePreviews(from, to,
            WriteSites().Select(p => Packer(p.Site).Preview(from, to, today, running)).ToList());
    }

    private IReadOnlyList<PackResult> DoPack(DateOnly from, DateOnly to, CancellationToken stop)
    {
        OpenSites();
        using var pack = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Volatile.Write(ref _pack, pack);
        try
        {
            if (_packCancelRequested) pack.Cancel();
            var today = Today();
            var running = Running();
            var plans = WriteSites().Select(p => (p.Key, p.Site, Preview: Packer(p.Site).Preview(from, to, today, running))).ToList();
            if (ArchiveSchedule.CombinePreviews(from, to, plans.Select(p => p.Preview).ToList()).Refusal is { } refusal)
                throw new ArchiveRefusalException(refusal);
            var results = new List<PackResult>();
            foreach (var (key, site, preview) in plans.Where(p => p.Preview.Sessions.Count > 0))
            {
                if (pack.IsCancellationRequested)
                {
                    results.Add(new PackResult(string.Empty, 0, 0, true, 0));
                    continue;
                }
                var result = Packer(site).Pack(preview, running, pack.Token, new Reporter(this, null));
                results.Add(result);
                _leftovers[key] = result.Leftovers;
                // Gepackte Sitzungen sind aus files und Index gefallen; offen bleibt, was der Index noch nicht gelesen hat.
                _siteGeneration++;
                var pending = Pending(key);
                pending.Clear();
                pending.UnionWith(site.Index!.Unindexed(fullScan: false));
            }
            var sessions = results.Where(r => !r.Cancelled).Sum(r => r.Sessions);
            Log(ArchiveLogLevel.Info, results.Any(r => r.Cancelled)
                ? $"Archiv: Packen abgebrochen ({ArchiveSchedule.Counted(sessions, "Sitzung", "Sitzungen")} gepackt)." // de: Protokoll
                : $"Archiv: Zeitraum gepackt, {ArchiveSchedule.Counted(sessions, "Sitzung", "Sitzungen")}, {ArchiveSchedule.Size(results.Sum(r => r.ZipBytes))}."); // de: Protokoll
            return results;
        }
        finally
        {
            Volatile.Write(ref _pack, null);
            _packCancelRequested = false;
            SetProgress(ArchiveStatus.IdlePhase, 0, 0);
            PublishFacts();
        }
    }

    private ArchiveMoveResult DoMove(string from, string to, CancellationToken stop, CancellationToken callerCt)
    {
        var source = UrlPolicy.CheckLocalPath(from);
        var target = UrlPolicy.CheckLocalPath(to);
        if (source is null || target is null || InClaude(source)) return new ArchiveMoveResult(0, 0, InvalidPathText);
        if (InClaude(target)) return new ArchiveMoveResult(0, 0, ArchiveMover.UnderClaudeError);
        OpenSites();   // ein inzwischen freier oder wieder erreichbarer Ort
        string? key = _sites.FirstOrDefault(p => SamePath(p.Value.Folder, source)).Key;
        var site = key is null ? null : _sites[key];
        var wasFormer = key is not null && _former.Contains(key);
        if (site is { Access: ArchiveAccess.Unreachable or ArchiveAccess.OtherVersion }) return new ArchiveMoveResult(0, 0, UnreachableText);
        if (site is { Access: ArchiveAccess.Read or ArchiveAccess.Busy } && !wasFormer) return new ArchiveMoveResult(0, 0, BusyText);
        if (!File.Exists(Path.Combine(source, ArchiveStore.DatabaseFileName))) return new ArchiveMoveResult(0, 0, ArchiveMover.MissingError);

        ArchiveLock? own = null;
        if (site is not null && !wasFormer)
        {
            // Vorbedingung des Movers: Datenbank und Index zu, Sperre gehalten.
            _siteGeneration++;
            _sites.Remove(key!);
            RefreshLive();
            site.CloseKeepLock();
        }
        else
        {
            if (wasFormer) RemoveSite(key!);   // nur lesend geöffnet: schließen, dann die Sperre holen
            own = ArchiveLock.TryAcquire(source);
            if (own is null)
            {
                if (wasFormer) Reopen(key!, null, null);
                return new ArchiveMoveResult(0, 0, BusyText);
            }
        }

        ArchiveMoveResult result;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, callerCt);
        try
        {
            result = ArchiveMover.Move(source, target, linked.Token, new Reporter(this, null));
        }
        catch
        {
            Reopen(key, wasFormer ? null : site, own);   // Abbruch: der Mover hat am Ziel aufgeräumt, der alte Ort ist unverändert
            throw;
        }
        finally
        {
            SetProgress(ArchiveStatus.IdlePhase, 0, 0);
        }
        if (result.Error is not null && result.Files == 0)
        {
            Reopen(key, wasFormer ? null : site, own);
            PublishFacts();
            return result;
        }
        // Verschoben: Sperre frei, dann archive.lock und den leeren Ordner wegräumen.
        if (!wasFormer) site?.Dispose();
        own?.Dispose();
        TryDelete(Path.Combine(source, ArchiveLock.FileName));
        try
        {
            Directory.Delete(source, recursive: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        if (key is not null)
        {
            _pending.Remove(key);
            _leftovers.Remove(key);
            _loggedAccess.Remove(key);
        }
        _moved.Add(source);
        _moved.RemoveAll(m => SamePath(m, target));
        _syncRequested = true;
        Log(ArchiveLogLevel.Info, $"Archiv: Ablageort verschoben, {ArchiveSchedule.Counted(result.Files, "Datei", "Dateien")}, {ArchiveSchedule.Size(result.Bytes)}" +
                                  (result.Error is null ? "." : ", mit Resten am alten Ort."));
        PublishFacts();
        return result;
    }

    // Nach einem gescheiterten oder abgebrochenen Verschieben: ein schreibender Ort öffnet bei gehaltener Sperre neu;
    // ein früherer oder vorher nicht offener Ort gibt die eigene Sperre ab und öffnet wieder nur lesend.
    private void Reopen(string? key, ArchiveSite? writable, ArchiveLock? own)
    {
        own?.Dispose();
        if (key is null) return;
        if (writable is not null)
        {
            writable.Reopen(_freeBytes);
            _sites[key] = writable;
            if (writable.Access == ArchiveAccess.Write)
            {
                _leftovers[key] = writable.Leftovers;
                Pending(key).UnionWith(writable.Index!.Unindexed(fullScan: false));
            }
            _loggedAccess[key] = writable.Access;
        }
        else
        {
            var site = ArchiveSite.OpenReadOnly(key, _claudeRoots);
            _sites[key] = site;
            _former.Add(key);
        }
        RefreshLive();
    }

    private PackedArchive DoOpenPacked(string zipPath, CancellationToken stop, CancellationToken callerCt)
    {
        var full = UrlPolicy.CheckLocalPath(zipPath) ?? throw new ArgumentException(InvalidPathText, nameof(zipPath));
        if (InClaude(full)) throw new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.UnderClaudeZip));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, callerCt);
        var lockPath = full + ".index.lock";
        var gate = ArchiveLock.TryAcquireFile(lockPath);
        PackedArchive? packed = null;
        try
        {
            if (gate is null)
            {
                // Ein anderes Cockpit baut den Index – nur lesend, ohne anzulegen.
                try
                {
                    packed = PackedArchive.OpenReadOnly(full);
                }
                catch (FileNotFoundException)
                {
                    throw new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.PackedLater));
                }
                catch (ArchiveVersionException)
                {
                    throw new ArchiveRefusalException(ArchiveRefusals.Of(ArchiveRefusalCode.OtherVersion));
                }
                Log(ArchiveLogLevel.Info, "Archiv: gepacktes Archiv nur lesend geöffnet (ein anderes Cockpit baut seinen Index).");
                return packed;
            }
            packed = PackedArchive.Open(full);
            if (packed.Index.Completeness < 1)
            {
                var watch = Stopwatch.StartNew();
                packed.Index.Rebuild(linked.Token, new Reporter(this, ArchiveStatus.PackedIndexPhase));
                Log(ArchiveLogLevel.Info, $"Archiv: Index des gepackten Archivs aufgebaut, {watch.Elapsed.TotalSeconds.ToString("0.0", German)} s.");
            }
            return packed;
        }
        catch
        {
            packed?.Dispose();
            throw;
        }
        finally
        {
            if (gate is not null)
            {
                gate.Dispose();
                TryDelete(lockPath);
            }
            SetProgress(ArchiveStatus.IdlePhase, 0, 0);
        }
    }

    private void DoRebuild(CancellationToken stop)
    {
        OpenSites();
        var sites = WriteSites();
        foreach (var (key, site) in sites)
        {
            if (site.Index is null) continue;
            var watch = Stopwatch.StartNew();
            _siteGeneration++;
            try
            {
                site.Index.Rebuild(stop, new Reporter(this, ArchiveStatus.RebuildPhase));
                Pending(key).Clear();
                Log(ArchiveLogLevel.Info, $"Archiv: Index neu aufgebaut, {ArchiveSchedule.Counted(site.Facts(_freeBytes).Sessions, "Sitzung", "Sitzungen")}, " +
                                          $"{watch.Elapsed.TotalSeconds.ToString("0.0", German)} s.");
            }
            catch (SqliteException e)
            {
                Log(ArchiveLogLevel.Warn, $"Archiv: Neuaufbau gescheitert ({e.GetType().Name}, Code {e.SqliteErrorCode}).");
            }
            finally
            {
                SetProgress(ArchiveStatus.IdlePhase, 0, 0);
            }
        }
        if (sites.Count == 0) Log(ArchiveLogLevel.Info, "Archiv: Neuaufbau ohne schreibenden Ablageort – nichts zu tun.");
        PublishFacts();
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }


    // ── Stand ───────────────────────────────────────────────────────────────────────────────────────────────

    private void SetProgress(string phase, long done, long total)
    {
        ProgressHook?.Invoke(new ArchiveProgress(phase, done, total));
        var now = Environment.TickCount64;
        var changed = !string.Equals(phase, _phase, StringComparison.Ordinal);
        _phase = phase;
        _done = done;
        _total = total;
        if (!changed && now - _lastPublish < PublishEveryMs) return;
        _lastPublish = now;
        Publish(Status with { Phase = phase, Done = done, Total = total });
    }

    private void PublishFacts()
    {
        _factsAt = _time.GetUtcNow();
        // Ein früherer Ort aus dieser Sitzung, den es nicht (mehr) gibt, ist kein Fehler; aus config.json schon.
        var facts = _sites
            .Where(p => !(_former.Contains(p.Key) && !_fileFormer.Contains(p.Key, StringComparer.OrdinalIgnoreCase)
                          && p.Value.Access is ArchiveAccess.Unreachable or ArchiveAccess.OtherVersion))
            .Select(p => p.Value.Facts(_freeBytes) with
            {
                Leftovers = _leftovers.GetValueOrDefault(p.Key),
                Former = _former.Contains(p.Key),
            })
            .ToList();
        // Ein verschobener Ort ist weder belegt noch nicht erreichbar, bis die Konfiguration ihn nicht mehr nennt.
        var report = _lastReport is null ? null : _lastReport with
        {
            Busy = _lastReport.Busy.Where(f => !IsMoved(f)).ToList(),
            Unreachable = _lastReport.Unreachable.Where(f => !IsMoved(f)).ToList(),
        };
        var phase = _phase == ArchiveStatus.IdlePhase && !_current.ArchiveEnabled ? ArchiveStatus.OffPhase : _phase;
        Publish(ArchiveSchedule.Compose(phase, _done, _total, facts, report, _lastSync, _room, InvalidSource(), 0, _invalidFolders,
            _setUpFolder));
    }

    private void Publish(ArchiveStatus status)
    {
        Volatile.Write(ref _status, status);
        try
        {
            StatusChanged?.Invoke(status);
        }
        catch (Exception e)
        {
            Log(ArchiveLogLevel.Warn, $"Archiv: Empfänger des Stands gescheitert ({e.GetType().Name}).");
        }
    }

    // Fortschritt synchron auf dem Thread von Run (kein Progress<T>: der fängt einen Synchronisationskontext).
    private sealed class Reporter(ArchiveWorker owner, string? phase) : IProgress<ArchiveProgress>
    {
        public void Report(ArchiveProgress value) => owner.SetProgress(phase ?? value.Phase, value.Done, value.Total);
    }
}
