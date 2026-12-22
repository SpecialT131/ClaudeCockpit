// CentralWindow.Start.cs – Start-Teile der Zentrale: Voraussetzungen, Ordnerliste, Aus- und Einblenden, Ordnerdialog, Ziehen eines
//                          Ordners, neue Cockpits starten (ohne sich zu schließen), Sprungliste, Stand central-state
// Stand: 2026-12-22
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.StartPage;
using ClaudeCockpit.Core.Windowing;
using ClaudeCockpit.Core.Texts;
using Microsoft.Win32;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    /// <summary>So lange nach einem Start liest die Zentrale die Ordnerliste neu (das neue Cockpit trägt sich beim Start von
    /// Claude ein).</summary>
    private static readonly TimeSpan FolderRefreshDelay = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource _startLifetime = new();   // Schließen bricht Messungen und Listenzugriffe ab
    private readonly RecentFoldersRecorder? _folderList;              // null ohne Pfad der Ordnerliste
    private PrerequisiteProbe? _probe;
    private CancellationTokenSource? _probeRun;                       // Abbruch des laufenden Prüflaufs
    private Task<IReadOnlyList<PrerequisiteItem>>? _prerequisites;     // laufende oder letzte Messung
    private IReadOnlyList<PrerequisiteItem> _lastPrerequisites = [];   // letztes fertiges Ergebnis
    private IReadOnlyList<StartFolderView> _folders = [];             // zuletzt gelesene Ordner
    private IReadOnlyList<HiddenProject> _hidden = [];                // ausgeblendete Projekte, zuletzt gelesen
    private int _hiddenRequest;                                       // jüngste Lesung von _hidden
    private bool _canStart;                                           // Claude auffindbar bzw. Voraussetzungen erfüllt
    private int _startDataRequest;                                    // jüngste Anfrage für Ordner und Voraussetzungen
    private bool _stateQueued;                                        // ein Senden von central-state steht aus
    private readonly CentralStateThrottle _stateThrottle = new();     // central-state und central-reading
    private DispatcherTimer? _stateTimer;                             // holt einen gedrosselten Stand nach
    private TimeSpan _stateTimerDue;                                  // wann _stateTimer feuert (Zeit von Now())
    private DispatcherTimer? _readingTimer;                           // holt einen gedrosselten Lesestand nach
    private bool _pickOnFirstReady;                                   // --cockpit-pick-folder: Dialog beim ersten Handschlag
    private bool _startBusy;                                          // ein Start wird geprüft, der Dialog ist offen, oder das neue Fenster fehlt noch
    private bool _folderDialogOpen;                                   // nur der Ordnerdialog ist offen
    private bool _folderRefreshQueued;                                // Neulesen der Ordnerliste nach einem Start steht aus
    private HandoffLauncher? _launcher;

    // Stand der Sitzungen für central-state.
    private IReadOnlyList<CentralRowView> _sessionViews = [];
    private string _sessionKey = CentralStateThrottle.StateKey([]);   // Zustände der Zeilen, mit _sessionViews gesetzt

    /// <summary>Ordnerliste dieses Prozesses (StartupState.RecentFoldersPath; Prüf-Ordnerliste: keine Sprungliste).</summary>
    private static RecentFoldersRecorder? CreateFolderList(StartupState startup) =>
        string.IsNullOrEmpty(startup.RecentFoldersPath)
            ? null
            : new RecentFoldersRecorder(startup.RecentFoldersPath, startup.Options?.RecentFoldersFile is not null);

    /// <summary>Einrichten (SourceInitialized; Kopf): Editor-Suche, erste Messung, Sprungliste.</summary>
    private void StartStartParts()
    {
        _pickOnFirstReady = _startup.Options?.PickFolder == true;
        _discovery.Start();   // im Hintergrund; „Öffnen mit …“ und die Voraussetzung „Editor“ warten sonst
        _ = MeasurePrerequisites();
        _ = RefreshHiddenAsync();
        _ = RefreshJumpListAsync();
    }

    /// <summary>Schließen (Closing): laufende Messungen und Listenzugriffe abbrechen. Wirft nie.</summary>
    private void StopStartParts()
    {
        try
        {
            _startLifetime.Cancel();
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Abbruch der Messungen gescheitert ({ex.GetType().Name}).");
        }
    }

    // ── Voraussetzungen und Ordner ───────────────────────────────────────────────────────────────────────────

    /// <summary>Voraussetzungen neu messen (Start, „Erneut prüfen“, Claude fehlt); ein laufender Lauf wird abgebrochen.</summary>
    private Task<IReadOnlyList<PrerequisiteItem>> MeasurePrerequisites()
    {
        _probe ??= new PrerequisiteProbe(Log, _discovery);
        var previous = _probeRun;
        var run = CancellationTokenSource.CreateLinkedTokenSource(_startLifetime.Token);
        _probeRun = run;
        try
        {
            _ = previous?.CancelAsync();   // die Rückrufe (KillTree der Prüfprozesse) nicht auf dem UI-Thread
        }
        catch (ObjectDisposedException)
        {
            // der vorige Lauf ist schon fertig
        }
        var task = RunProbeAsync(_probe, Config, run);
        _prerequisites = task;
        return task;
    }

    private static async Task<IReadOnlyList<PrerequisiteItem>> RunProbeAsync(PrerequisiteProbe probe, CockpitConfig config,
                                                                              CancellationTokenSource run)
    {
        try
        {
            return await probe.RunAsync(config, run.Token);   // zurück auf den UI-Thread
        }
        finally
        {
            run.Dispose();
        }
    }

    /// <summary>Ordner und Voraussetzungen lesen (Kopf, „central-state“) und senden; kehrt sofort zurück. UI-Thread.</summary>
    private void RefreshStartData(bool remeasure = false)
    {
        _ = RefreshHiddenAsync();
        _ = RefreshStartDataAsync(remeasure);
    }

    /// <summary>Ausgeblendete Projekte im Hintergrund lesen und mit central-state senden (Kopf). UI-Thread, wirft nie.</summary>
    private async Task RefreshHiddenAsync()
    {
        if (IsClosed || _closing || _folderList is not { } list) return;
        var request = ++_hiddenRequest;
        try
        {
            var hidden = await Task.Run(list.Hidden, _startLifetime.Token);
            if (request != _hiddenRequest || IsClosed || _closing) return;
            _hidden = hidden;
            QueueCentralState();
        }
        catch (OperationCanceledException)
        {
            // Fenster geschlossen
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Ausgeblendete Projekte nicht gelesen: {ex.GetType().Name}\n{ex.StackTrace}");   // de: Protokoll
        }
    }

    private async Task RefreshStartDataAsync(bool remeasure)
    {
        if (IsClosed || _closing) return;
        var request = ++_startDataRequest;
        try
        {
            var prerequisitesTask = remeasure || _prerequisites is not { IsFaulted: false, IsCanceled: false } known
                ? MeasurePrerequisites()
                : known;
            var list = _folderList;
            var token = _startLifetime.Token;
            var foldersTask = list is null
                ? Task.FromResult<IReadOnlyList<StartFolderView>>([])
                : list.ViewsAsync(withBranches: true, token);   // nie auf dem UI-Thread
            if (!remeasure && !prerequisitesTask.IsCompleted && _probe is { } probe)
            {
                // erst Ordner ohne Branch und canStart nach der Suche nach Claude, das Ergebnis der Prüfung folgt.
                var config = Config;
                var (quick, canStart) = await Task.Run(
                    () => (list?.Views(withBranches: false) ?? [], probe.CanFindClaude(config)), token);
                ApplyStartData(request, quick, _lastPrerequisites, canStart);
            }
            var prerequisites = await prerequisitesTask;
            var folders = await foldersTask;
            ApplyStartData(request, folders, prerequisites, Prerequisites.CanStart(prerequisites));
        }
        catch (OperationCanceledException)
        {
            // Fenster geschlossen oder der Lauf wurde durch einen neueren abgelöst: nichts senden.
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Ordner und Voraussetzungen nicht gelesen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Übernimmt Ordner und Voraussetzungen, wenn die Anfrage noch die jüngste ist, und sendet central-state.</summary>
    private void ApplyStartData(int request, IReadOnlyList<StartFolderView> folders, IReadOnlyList<PrerequisiteItem> prerequisites,
                                bool canStart)
    {
        if (request != _startDataRequest || IsClosed || _closing) return;
        _folders = folders;
        _lastPrerequisites = prerequisites;
        _canStart = canStart;
        UpdateFilesFolder(sameSelection: true);   // ein Projekt nur aus der Ordnerliste gilt erst, wenn sie gelesen ist
        QueueCentralState();
    }

    private string StateKeyNow =>
        CentralStateThrottle.WithHidden(CentralStateThrottle.WithFolder(_sessionKey, _filesRules.SelectionFolder), _hidden);

    /// <summary>central-state entprellt und gedrosselt senden (Kopf): minimiert nur als veraltet merken; sonst höchstens einmal
    /// je Sekunde (Zeitgeber), dann ein Beitrag je Takt des Dispatchers mit dem Stand von dann. UI-Thread.</summary>
    private void QueueCentralState()
    {
        if (IsClosed || _closing) return;
        var now = Now();
        var step = _stateThrottle.OfferState(now, WindowState == WindowState.Minimized, StateKeyNow);
        if (step.Kind == CentralSend.Hold) return;   // minimiert: beim Wiederherstellen einmal (UpdateStages)
        if (step.Kind == CentralSend.Later)
        {
            // ein Zustandswechsel darf einen späteren Zeitgeber vorziehen (der frühere bleibt, StartOneShot).
            var due = now + step.Delay;
            if (_stateTimer is { IsEnabled: true } && _stateTimerDue > due) _stateTimer.Stop();
            if (_stateTimer is not { IsEnabled: true }) _stateTimerDue = due;
            StartOneShot(ref _stateTimer, step.Delay, QueueCentralState);
            return;
        }
        if (_stateQueued) return;
        _stateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _stateQueued = false;
            Guarded("Senden von central-state", SendCentralStateNow);   // de: Protokoll
        }));
    }

    /// <summary>Lesestand gedrosselt als central-reading (Kopf). UI-Thread.</summary>
    private void QueueReading()
    {
        if (IsClosed || _closing) return;
        var step = _stateThrottle.OfferReading(Now(), _reading, WindowState == WindowState.Minimized);
        if (step.Kind == CentralSend.Hold) return;
        if (step.Kind == CentralSend.Later)
        {
            StartOneShot(ref _readingTimer, step.Delay, QueueReading);
            return;
        }
        if (IsClosed || _closing || !Ready || Sink is not { } sink) return;   // der nächste Handschlag bringt den ganzen Stand
        sink.Send(HostMessages.CentralReadingUpdate(_reading));
        _stateThrottle.ReadingSent(Now(), _reading);
    }

    /// <summary>Einmaliger Zeitgeber (Hintergrund-Priorität): läuft er schon, bleibt er (der letzte Stand gewinnt, weil
    /// <paramref name="then"/> den Stand von dann anbietet).</summary>
    private void StartOneShot(ref DispatcherTimer? timer, TimeSpan delay, Action then)
    {
        if (timer is { IsEnabled: true }) return;
        if (timer is null)
        {
            var created = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            created.Tick += (_, _) =>
            {
                created.Stop();
                Guarded("Zeitgeber der Zentrale", then);   // de: Protokoll
            };
            timer = created;
        }
        timer.Interval = delay < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : delay;
        timer.Start();
    }

    /// <summary>Schließen: Zeitgeber der Drossel aus.</summary>
    private void StopStateTimers()
    {
        _stateTimer?.Stop();
        _readingTimer?.Stop();
    }

    /// <summary>central-state mit dem Stand von jetzt, nur nach dem Handschlag und solange das Fenster offen ist.</summary>
    private void SendCentralStateNow()
    {
        if (IsClosed || _closing || !Ready || Sink is not { } sink) return;   // der nächste Handschlag sendet ihn
        var version = VersionText.Format(typeof(CentralWindow).Assembly.GetName().Version);
        var agents = _startup.Options is null ? CentralAgentsStates.Off : _book.AgentsState;
        sink.Send(HostMessages.CentralState(new CentralStateView(version, _sessionViews, _folders, _lastPrerequisites, _canStart,
                                                                 _book.Quota, _reading, agents, _selection,
                                                                 _frames.View(_sessionViews),   // frame { maxColumns, columns }
                                                                 _hidden)));
        _stateThrottle.StateSent(Now(), _reading, StateKeyNow);
    }

    /// <summary>central-recheck: Voraussetzungen neu messen, dann central-state (wie start-recheck).</summary>
    private void Recheck()
    {
        if (IsClosed || _closing) return;
        Log.Info($"{LogPrefix}Voraussetzungen erneut prüfen.");
        RefreshStartData(remeasure: true);
        _ = RefreshAgentsRunnerAsync("„Erneut prüfen“");   // auch der Läufer von claude agents   // de: Protokoll
    }

    /// <summary>central-hide und central-unhide (Kopf): im Hintergrund schreiben, dann central-state und Sprungliste;
    /// gescheitert → Hinweis an die Seite. Wirft nie.</summary>
    private async Task ChangeHiddenAsync(string cwd, bool hide)
    {
        if (IsClosed || _closing || _folderList is not { } list) return;
        var written = false;
        try
        {
            written = hide
                ? await list.HideAsync(cwd, DateTimeOffset.UtcNow, _startLifetime.Token)
                : await list.UnhideAsync(cwd, _startLifetime.Token);
            Log.Info(written
                ? $"{LogPrefix}Projekt {(hide ? "ausgeblendet" : "wieder eingeblendet")}."   // de: Protokoll
                : $"{LogPrefix}Ausgeblendete Projekte nicht geändert (gesperrt, nicht lesbar oder nicht schreibbar).");   // de: Protokoll
        }
        catch (OperationCanceledException) when (_startLifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // auch ein Pfad ohne Laufwerk (ArgumentException): die Seite schickt nur Ordner aus central-state
            Log.Error($"{LogPrefix}Ausgeblendete Projekte nicht geändert: {ex.GetType().Name}\n{ex.StackTrace}");   // de: Protokoll
        }
        if (!written) Banner("warn", hide ? CentralTexts.Current.HideFailed : CentralTexts.Current.UnhideFailed);
        await RefreshHiddenAsync();
        await RefreshJumpListAsync();
    }

    /// <summary>Sprungliste aus der Ordnerliste. Wirft nie.</summary>
    private async Task RefreshJumpListAsync()
    {
        if (IsClosed || _closing || _folderList is not { } list) return;
        try
        {
            var entries = await list.JumpEntriesAsync(_startLifetime.Token);
            if (entries is null)
            {
                Log.Info($"{LogPrefix}Sprungliste nicht gesetzt: Prüf-Ordnerliste.");
                return;
            }
            if (IsClosed || _closing) return;
            CockpitJumpList.Apply(entries, Log);
        }
        catch (OperationCanceledException) when (_startLifetime.IsCancellationRequested)
        {
            // Fenster geschlossen
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Sprungliste nicht gesetzt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Neue Cockpits starten ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Argumente eines Starts (Kopf, Schritt 3): Name fürs Protokoll und HandoffArguments (immer mit allen
    /// Prüf-Optionen).</summary>
    private sealed record StartPlan(string Label, Func<string, LaunchOptions, PixelRect?, IReadOnlyList<string>> Build)
    {
        public static StartPlan New { get; } =
            new("neu", (folder, options, frame) => HandoffArguments.Build(folder, false, options, frame: frame));

        public static StartPlan ContinueLast { get; } =
            new("fortsetzen", (folder, options, frame) => HandoffArguments.Build(folder, true, options, frame: frame));

        /// <summary>„Fortsetzen“ einer bekannten Sitzung: --resume ‹id› (GUID).</summary>
        public static StartPlan Resume(string sessionId) =>
            new("Sitzung fortsetzen", (folder, options, frame) => HandoffArguments.Build(folder, false, options, sessionId, frame));   // de: Protokoll

        /// <summary>„⇢ Anhängen“: attach ‹Kurzkennung›.</summary>
        public static StartPlan Attach(string jobId) =>
            new("anhängen", (folder, options, frame) => HandoffArguments.BuildAttach(options, folder, jobId, frame));   // de: Protokoll
    }

    /// <summary>central-new: neues Cockpit im Ordner ohne --continue.</summary>
    private void StartNew(string cwd) =>
        StartInFolder("central-new", cwd, StartPlan.New);

    private void StartInFolder(string type, string cwd, StartPlan plan)
    {
        if (!AcceptStart(type)) return;
        _ = CheckAndStartAsync(type, plan,
            () => FolderFor(cwd),
            () =>
            {
                Banner("warn", HostTexts.StartFolderNotFound(cwd));
                RefreshStartData();   // die Liste zeigt den Ordner dann als „nicht gefunden“
            });
    }

    /// <summary>central-drop-folder: der erste vorhandene Ordner unter den gezogenen Pfaden gilt wie central-new.</summary>
    private void DropFolder(IReadOnlyList<string> paths)
    {
        const string type = "central-drop-folder";
        if (!AcceptStart(type)) return;
        _ = CheckAndStartAsync(type, StartPlan.New,
            () => HandoffArguments.FirstDroppedFolder(paths, Directory.Exists),
            () => Banner("info", HostTexts.StartDropNoFolder));
    }

    /// <summary>Ordnerdialog (central-open-folder, CentralPickFolder eines Zweitstarts, --cockpit-pick-folder): gewählt → wie
    /// central-new.</summary>
    private void PickFolder(string type)
    {
        if (!AcceptStart(type)) return;
        _ = PickAndStartAsync(type);
    }

    /// <summary>Schritt 1 (Kopf): true = die Anfrage wird geprüft; sonst eine Protokollzeile und – nur wenn ein anderer Start
    /// noch läuft, nicht bei offenem Ordnerdialog – die Hinweisleiste „Ein Cockpit startet noch …“. <paramref name="scope"/> trägt der Hinweis mit.</summary>
    private bool AcceptStart(string type, string? scope = null)
    {
        var refusal = CentralStartGate.Check(IsClosed || _closing, _startBusy, _startup.Options is not null, _folderDialogOpen);
        if (refusal == CentralStartRefusal.None) return true;
        Log.Info($"{LogPrefix}„{type}“ verworfen ({CentralStartGate.Reason(refusal)}).");
        if (CentralStartGate.Banner(refusal) is { } text)
            Banner("info", text, scope);
        return false;
    }

    /// <summary>Nach jedem Warten: Fenster noch offen.</summary>
    private bool StillOpenFor(string type)
    {
        if (!IsClosed && !_closing) return true;
        Log.Info($"{LogPrefix}„{type}“ verworfen (das Fenster schließt).");
        return false;
    }

    /// <summary>Schritt 2 für central-new, central-continue-last und central-drop-folder (Kopf), dann Schritt 3. Wirft nie.</summary>
    private async Task CheckAndStartAsync(string type, StartPlan plan, Func<string?> findFolder, Action notFound)
    {
        _startBusy = true;
        try
        {
            var probe = _probe ??= new PrerequisiteProbe(Log, _discovery);
            var config = Config;
            var (canStart, folder) = await Task.Run(() =>
            {
                var found = probe.CanFindClaude(config);
                return (found, found ? findFolder() : null);
            }, _startLifetime.Token);
            if (!StillOpenFor(type)) return;
            if (!canStart)
            {
                ClaudeMissingForStart(type);
                return;
            }
            if (folder is null)
            {
                Log.Info($"{LogPrefix}„{type}“ ohne vorhandenen Ordner; kein Start.");
                notFound();
                return;
            }
            await LaunchFramedAsync(type, folder, plan);
        }
        catch (OperationCanceledException) when (_startLifetime.IsCancellationRequested)
        {
            // Fenster geschlossen
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}„{type}“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _startBusy = false;
        }
    }

    /// <summary>Ordnerdialog (Kopf, Schritt 2): nach dem Loslassen der Eingabetaste, Claude prüfen, Dialog über den
    /// Dispatcher, gewählt → Schritt 3 wie „Neu“. Wirft nie.</summary>
    private async Task PickAndStartAsync(string type)
    {
        _startBusy = true;   // auch während der Dialog offen ist
        try
        {
            var log = Log;
            var token = _startLifetime.Token;
            // Die Eingabetaste löst Knopf und Befehl beim Drücken aus; ihre Wiederholungen bestätigten sonst den Dialog.
            await Task.Run(() => HeldKeys.WaitForEnterRelease("Ordnerdialog der Zentrale", log), token);   // de: Protokoll
            var probe = _probe ??= new PrerequisiteProbe(Log, _discovery);
            var config = Config;
            var canStart = await Task.Run(() => probe.CanFindClaude(config), token);
            if (!StillOpenFor(type)) return;
            if (!canStart)
            {
                ClaudeMissingForStart(type);
                return;
            }
            // Dialoge nie im Ereignis des WebView2 (eigene Nachrichtenschleife; Muster ArchiveWindow.Later).
            string? chosen;
            _folderDialogOpen = true;
            try
            {
                chosen = await Dispatcher.InvokeAsync(ShowFolderDialog);
            }
            finally
            {
                _folderDialogOpen = false;
            }
            if (chosen is null)
            {
                Log.Info($"{LogPrefix}Ordnerdialog ohne Wahl geschlossen.");
                return;
            }
            var folder = await Task.Run(() => HandoffArguments.TargetFolder(chosen, Directory.Exists), token);
            if (!StillOpenFor(type)) return;
            if (folder is null)
            {
                Log.Info($"{LogPrefix}gewählter Ordner nicht vorhanden; kein Start.");
                Banner("warn", HostTexts.StartFolderNotFound(chosen));
                return;
            }
            await LaunchFramedAsync(type, folder, StartPlan.New);
        }
        catch (OperationCanceledException) when (_startLifetime.IsCancellationRequested)
        {
            // Fenster geschlossen
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}„{type}“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        finally
        {
            _startBusy = false;
        }
    }

    /// <summary>Ordnerdialog von Windows (UI-Thread, modal zur Zentrale); null = abgebrochen oder Fenster zu.</summary>
    private string? ShowFolderDialog()
    {
        if (IsClosed || _closing) return null;
        Log.Info($"{LogPrefix}Ordnerdialog geöffnet.");
        var dialog = new OpenFolderDialog { Title = HostTexts.StartPickTitle };
        return dialog.ShowDialog(this) == true && !IsClosed && !_closing ? dialog.FolderName : null;
    }

    /// <summary>Claude Code nicht auffindbar: Banner wie beim Start und neue Messung (die Seite hielt Claude für da);
    /// <paramref name="scope"/> für einen Start aus einem Ablauf des Rahmens.</summary>
    private void ClaudeMissingForStart(string type, string? scope = null)
    {
        Log.Info($"{LogPrefix}„{type}“ ohne Start: Claude Code nicht gefunden.");
        Banner("error", StartupState.ClaudeNotFoundText, scope);
        RefreshStartData(remeasure: true);
    }

    /// <summary>Schritt 3 (Kopf): nach dem Loslassen der Eingabetaste starten, mit <paramref name="frame"/> (ein nach FrameLayout.Check gültiges Rechteck, CentralFrameBook.StartRect)
    /// im Rahmen, und höchstens 5 s auf das Fenster warten; die Zentrale bleibt offen. Prozessnummer des
    /// neuen Cockpits, wenn es gestartet und nicht vor seinem Fenster beendet ist, sonst null. Nur UI-Thread; Ausnahmen gehen an
    /// den Aufrufer. <paramref name="scope"/>: scope der Hinweise – „frame“ nur für den Start aus einem Ablauf des Rahmens, sonst keiner.</summary>
    private async Task<int?> LaunchAsync(string type, string folder, StartPlan plan, PixelRect? frame = null, string? scope = null)
    {
        if (_startup.Options is not { } options)
        {
            FailStart("ohne Startoptionen", scope);
            return null;
        }
        var log = Log;
        var token = _startLifetime.Token;
        // Globale Vorgaben des Plans: vor jedem Start aus einer Taste (Wiederholungen gingen sonst an das neue Cockpit) Eingabe,
        // Leertaste und Strg (Strg+Klick).
        await Task.Run(() =>
        {
            HeldKeys.WaitForEnterAndSpaceRelease("Start aus der Zentrale", log);   // de: Protokoll
            HeldKeys.WaitForRelease(KeyRelease.Ctrl, "Start aus der Zentrale", log);   // de: Protokoll
        }, token);
        if (!StillOpenFor(type)) return null;
        var args = plan.Build(folder, options, frame);
        var launcher = _launcher ??= new HandoffLauncher(Log);
        var watch = Stopwatch.StartNew();
        var (started, process) = await Task.Run(() => (launcher.Start(args, out var p), p), token);
        if (!started || process is null)
        {
            FailStart("nicht gestartet", scope);   // de: Protokoll
            return null;
        }
        var framedText = frame is { } r
            ? $", im Rahmen {(r.Right - r.Left).ToString(CultureInfo.InvariantCulture)} × {(r.Bottom - r.Top).ToString(CultureInfo.InvariantCulture)}"   // de: Protokoll
            : "";
        Log.Info($"{LogPrefix}neues Cockpit gestartet ({plan.Label}, „{type}“{framedText}).");
        int pid;
        using (process)
        {
            pid = process.Id;
            var outcome = await HandoffLauncher.WaitForWindowAsync(process, HandoffLauncher.WindowWait, HandoffLauncher.PollInterval, token);
            if (outcome == HandoffWindow.Exited)
            {
                FailStart($"das neue Cockpit endete vor seinem Fenster, {ExitCodeOf(process)}", scope);   // de: Protokoll
                return null;
            }
            Log.Info(outcome == HandoffWindow.Shown
                ? $"{LogPrefix}Fenster des neuen Cockpits nach {watch.ElapsedMilliseconds} ms da."   // de: Protokoll
                : $"{LogPrefix}Fenster des neuen Cockpits nach {watch.ElapsedMilliseconds} ms noch nicht da; es kommt später.");   // de: Protokoll
        }
        ScheduleFolderRefresh();
        return pid;
    }

    private static string ExitCodeOf(Process process)
    {
        try
        {
            return $"Exit-Code {process.ExitCode}";
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return "Exit-Code unbekannt";
        }
    }

    /// <summary>Start gescheitert: Zeile und Banner; die Zentrale bleibt, wie
    /// sie ist.</summary>
    private void FailStart(string reason, string? scope = null)
    {
        Log.Warn($"{LogPrefix}Start eines Cockpits gescheitert ({reason}).");
        Banner("error", HostTexts.HandoffFailed, scope);
    }

    /// <summary>Nach einem Start einmal die Ordnerliste neu lesen (Kopf, Schritt 3); mehrere Starts teilen sich das Neulesen.</summary>
    private void ScheduleFolderRefresh()
    {
        if (_folderRefreshQueued || IsClosed || _closing) return;
        _folderRefreshQueued = true;
        _ = Task.Delay(FolderRefreshDelay, _startLifetime.Token).ContinueWith(
            _ => Dispatcher.BeginInvoke(new Action(() =>
            {
                _folderRefreshQueued = false;
                if (!IsClosed && !_closing) RefreshStartData();
            })),
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
    }

    /// <summary>Hinweis an die Seite der Zentrale, wenn sie geladen ist; <paramref name="scope"/> nur für die Hinweise der Abläufe
    /// des Rahmens samt ihren Starts, sonst ohne.</summary>
    private void Banner(string level, string text, string? scope = null)
    {
        if (!IsClosed && !_closing && Ready && Sink is { } sink)
            sink.Send(HostMessages.Banner(level, text, scope));
    }
}
