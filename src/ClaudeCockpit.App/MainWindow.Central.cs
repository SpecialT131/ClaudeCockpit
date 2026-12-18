// MainWindow.Central.cs – das Cockpit meldet der Zentrale seinen Stand (Statusdatei) und nimmt ihre Befehle an
// Stand: 2026-12-17
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    /// <summary>So lange wartet <see cref="StopCockpitStatus"/> in OnClosed höchstens auf das Löschen der Statusdatei.</summary>
    private static readonly TimeSpan StatusRemoveWait = TimeSpan.FromSeconds(1);

    /// <summary>Höchstens eine Zeile je dieser Zeit zu angenommenen Befehlen „nach vorn“.</summary>
    private const long CentralFrontLogIntervalMs = 60_000;

    // Zentrale (Kopf dieser Datei): nur UI-Thread.
    private uint _centralMessage;                       // registrierte Nachricht ClaudeCockpit.Central.v1; 0 = keine
    private CockpitStatusWriter? _statusWriter;         // null bei ungültigen Cockpit-Optionen oder ohne Ordner
    private readonly CockpitStatusTimes _statusTimes = new();   // since und seen
    private readonly FailureLogGate _centralRejected = new();   // Zeilen zu verworfenen Befehlen
    private readonly FailureLogGate _statusFailures = new();    // Fehler beim Ermitteln des Stands
    private bool _anyWindowActive;      // irgendein Fenster des Cockpits aktiv (Application.Activated/Deactivated)
    private bool _claudeEndShown;       // das Ende des letzten Starts ist gesendet (EndSent) – bis zum nächsten Start
    private int? _claudePid;            // claude.exe des letzten Starts, bleibt nach dem Ende stehen
    private string? _programWaitKind;   // kind der letzten Meldung der Wurzel über OSC 7501, solange sie blocked ist
    private string? _attachedTo;        // Kurzkennung aus „attach ‹id›“ der Claude-Argumente, sonst null
    private long _centralFrontLoggedAt = long.MinValue;   // Environment.TickCount64 der letzten Zeile „nach vorn“
    private int _centralFrontUnlogged;                    // angenommene „nach vorn“ seit dieser Zeile ohne eigene Zeile
    private bool _centralOpening;                         // ein „◈ Zentrale“ läuft (bis zum Ende von OpenCentralAsync)

    private bool _updateClosing;       // das Fenster schließt auf Befehl des Update-Helfers (UpdateClose): die Frage nach Hintergrund-Sitzungen endet mit „Behalten“
    private bool _claudeArgs;          // der erste Start hatte eigene Claude-Argumente (fest ab StartCockpitStatus; Feld claudeArgs der Statusdatei)
    private long? _lastInputAt;        // letzte Eingabe des Nutzers (Unix-ms, auf höchstens jetzt begrenzt) aus update-idle-facts, sonst null
    private bool? _promptEmpty;        // Eingabezeile leer (update-idle-facts), null = unbekannt

    // Thread-Pool (OnArchiveStatus), unter _archiveBannerGate: zuletzt gesehener Raum des Archivs.
    private ArchiveRoom? _archiveRoomOffered;

    /// <summary>Aus <see cref="OnSourceInitialized"/> (Handle da): Nachricht registrieren, im Sitzungsmodus mit gültigen
    /// Optionen den Schreiber anlegen, Aktivierung abonnieren und den ersten Stand melden. Wirft nie.</summary>
    private void StartCockpitStatus()
    {
        try
        {
            _centralMessage = CentralChannel.Register();
            if (_centralMessage == 0)
                _log.Warn("Zentrale: Fensternachricht nicht registriert; Befehle der Zentrale kommen nicht an.");
            if (_startup.Options is not { } options) return;
            var folder = options.CockpitsDir
                         ?? CockpitStatusPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            if (!System.IO.Path.IsPathFullyQualified(folder))
            {
                _log.Warn("Zentrale: kein Ordner für die Statusdatei (LOCALAPPDATA fehlt); keine Statusdatei.");
                return;
            }
            // mit „attach ‹id›“ gestartet → Feld attachedTo (fest für dieses Cockpit: „Neu
            // starten“ nimmt dieselben Argumente).
            _attachedTo = HandoffArguments.AttachTarget(options.ClaudeArgs);
            _claudeArgs = HandoffArguments.HasOwnClaudeArgs(options.ClaudeArgs);   // fest, wie attachedTo
            _statusWriter = new CockpitStatusWriter(folder, TimeProvider.System, _log.Warn);
            var file = CockpitStatusPaths.FileName(Environment.ProcessId, _processStarted.ToUnixTimeMilliseconds());
            _log.Info($"Zentrale: Statusdatei „{System.IO.Path.Combine(folder, file)}“{(options.CockpitsDir is null ? "" : " (Prüf-Option)")}.");
            if (Application.Current is { } app)
            {
                app.Activated += OnAppActivated;
                app.Deactivated += OnAppDeactivated;
            }
            UpdateCockpitStatus();
        }
        catch (Exception ex)
        {
            _log.Error($"Zentrale: Statusdatei nicht eingerichtet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Aus <see cref="OnClosing"/>, sobald das Schließen nicht mehr angehalten wird: kein Stand mehr, die
    /// Datei im Hintergrund löschen, ohne zu warten. Mehrfach aufrufbar; wirft nie.</summary>
    private void BeginRemoveCockpitStatus()
    {
        try
        {
            _statusWriter?.Remove();
        }
        catch (Exception ex)
        {
            _log.Error($"Zentrale: Löschen der Statusdatei nicht angestoßen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Aus <see cref="OnClosed"/>: Ereignisse ab, auf das Löschen warten (≤ 1 s; stößt es an, falls OnClosing es
    /// nicht tat). Wirft nie.</summary>
    private void StopCockpitStatus()
    {
        try
        {
            if (Application.Current is { } app)
            {
                app.Activated -= OnAppActivated;
                app.Deactivated -= OnAppDeactivated;
            }
            var writer = _statusWriter;
            _statusWriter = null;
            if (writer is not null && !writer.WaitRemoved(StatusRemoveWait))
                _log.Warn("Zentrale: Statusdatei beim Beenden nicht rechtzeitig gelöscht.");
        }
        catch (Exception ex)
        {
            _log.Error($"Zentrale: Statusdatei nicht abgemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void OnAppActivated(object? sender, EventArgs e)
    {
        _anyWindowActive = true;
        UpdateCockpitStatus();
    }

    private void OnAppDeactivated(object? sender, EventArgs e)
    {
        _anyWindowActive = false;
        UpdateCockpitStatus();
    }

    /// <summary>Das Ende des Starts ist gesendet (<see cref="TerminalSessionController.EndSent"/>, UI-Thread): ab jetzt
    /// ended mit dem Hinweis des Endes.</summary>
    private void OnClaudeEndSentForCentral()
    {
        _claudeEndShown = true;
        UpdateCockpitStatus();
    }

    /// <summary>Claude ist beendet: ohne Startplan, nach dem gesendeten Ende oder nach dem Ende des Prozesses.</summary>
    private bool ClaudeEndedNow() => _startup.Plan is null || _claudeEndShown || (!ClaudeRunning && _claudeStarts > 0);

    /// <summary>Stand jetzt an den Schreiber (Kopf dieser Datei). Nur UI-Thread; wirft nie.</summary>
    private void UpdateCockpitStatus()
    {
        if (_statusWriter is not { } writer || _closed || _closeState != CloseState.Open) return;
        try
        {
            if (BuildCockpitStatus() is { } status)
                writer.Update(status);
        }
        catch (Exception ex)
        {
            if (_statusFailures.ShouldLog())
                _log.Error($"Zentrale: Stand nicht ermittelt ({_statusFailures.Count}. Fehler): {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Der Stand jetzt als Eintrag der Statusdatei (aus <see cref="UpdateCockpitStatus"/> und für den Eintrag in der
    /// Wiederöffnen-Liste beim Schließen fürs Update). Nur UI-Thread; kann werfen (die Aufrufer fangen).</summary>
    private CockpitStatus BuildCockpitStatus()
    {
        var now = TimeProvider.System.GetUtcNow();
        var main = _lastStatus?.State ?? MainState.Idle;
        var ended = ClaudeEndedNow();
        var tracker = _startup.Hooks?.Tracker;
        // hält der Tracker „fertig“ wegen laufender Agenten zurück, arbeitet das Cockpit.
        var doneHeld = tracker?.DoneHeld ?? false;
        _statusTimes.Observe(main, ended, _anyWindowActive, now, doneHeld);
        var facts = new CockpitStatusFacts(
            Pid: Environment.ProcessId,
            Started: _processStarted.ToUnixTimeMilliseconds(),
            Hwnd: _hwnd,
            Cwd: _startup.WorkingDirectory,
            SessionId: tracker?.SessionId,
            ProjectDir: tracker?.MainProjectDir,
            Title: tracker?.MainTitle,
            Main: main,
            ClaudeEnded: ended,
            Attention: _publisher?.LastAttention,
            ProgramWaitKind: _programWaitKind,
            Since: _statusTimes.Since,
            Seen: _statusTimes.Seen,
            Session: tracker?.SessionState(),
            Usage: tracker?.Usage.Snapshot(),
            Tracker: _publisher?.LastSnapshot,
            EndHint: _controller?.EndHint,
            ClaudePid: _claudePid,
            Now: now,
            DoneHeld: doneHeld,
            AttachedTo: _attachedTo,
            Frame: _frameState,   // none schreibt kein Feld (CockpitStatusSnapshot.From)
            ClaudeArgs: _claudeArgs,   // nur bei true ein Feld
            LastInput: _lastInputAt,
            PromptEmpty: _promptEmpty);
        // zu wenig Platz am Standardort (Status des Dienstes, Volatile; null schreibt kein Feld).
        return CockpitStatusSnapshot.From(facts, _archive.Status.Room);
    }

    /// <summary>Thread-Pool (aus OnArchiveStatus; Kopf dieser Datei): hat sich der Raum des Archivs geändert, die Statusdatei
    /// über den Dispatcher neu anstoßen; sonst nichts. Wirft nie.</summary>
    private void OfferArchiveRoomForCentral(ArchiveStatus status)
    {
        try
        {
            lock (_archiveBannerGate)
            {
                if (Equals(status.Room, _archiveRoomOffered)) return;
                _archiveRoomOffered = status.Room;
            }
            _ = Dispatcher.BeginInvoke(new Action(UpdateCockpitStatus));
        }
        catch (Exception ex)
        {
            _log.Warn($"Zentrale: Raum des Archivs nicht an die Statusdatei weitergereicht ({ex.GetType().Name}).");
        }
    }

    /// <summary>Registrierte Nachricht der Zentrale im <see cref="WndProc"/> (UI-Thread; Kopf dieser Datei). Wirft nie.</summary>
    private void OnCentralCommand(nint wParam, nint lParam)
    {
        using var section = UiActivity.Enter(UiSections.CentralCommand);
        try
        {
            // lParam je Befehl (Frame nur mit gültigem Rechteck, sonst 0).
            if (!CentralCommands.TryDecode(wParam, out var command) || !CentralCommands.AcceptsLParam(command, lParam))
            {
                LogCentralRejected("Zentrale: unbekannter Befehl verworfen."); // de: Protokoll
                return;
            }
            using var named = UiActivity.Enter(UiSections.Command(command));
            if (_closeState != CloseState.Open || _closed)
            {
                LogCentralRejected("Zentrale: Befehl verworfen (das Fenster schließt)."); // de: Protokoll
                return;
            }
            var state = CockpitStatusRules.DeriveState(_lastStatus?.State ?? MainState.Idle, ClaudeEndedNow(),
                                                       _statusTimes.Since, _statusTimes.Seen);
            if (!CentralCommands.Accept(command, isCentral: false, state))
            {
                LogCentralRejected(command == CentralCommand.Close
                    ? "Zentrale: „schließen“ verworfen (Claude läuft)." // de: Protokoll
                    : "Zentrale: Befehl verworfen (nur für die Zentrale)."); // de: Protokoll
                return;
            }
            switch (command)
            {
                case CentralCommand.Front:
                    LogCentralFront(BringMainToFront(log: false));
                    break;
                case CentralCommand.Close:
                    _log.Info("Zentrale: Fenster wird geschlossen (Claude beendet).");
                    if (CloseWouldAskForBackground())
                    {
                        // jetzt nach vorn, solange das Vordergrundrecht der Zentrale gilt – die Frage kommt erst
                        // nach claude agents --json (bis 2 s), dann wäre es verfallen.
                        _log.Info(BringMainToFront(log: false)
                            ? "Zentrale: Fenster für die Frage nach Hintergrund-Sitzungen nach vorn geholt." // de: Protokoll
                            : "Zentrale: Fenster für die Frage nach Hintergrund-Sitzungen nicht nach vorn geholt (Aktivieren abgelehnt)."); // de: Protokoll
                    }
                    ((IRouterWindow)this).CloseWindow();
                    break;
                case CentralCommand.Frame:
                case CentralCommand.FrameStay:
                    if (FrameLayout.TryDecodeRect(lParam, out var rect))
                        ApplyFrame(rect, raise: command == CentralCommand.Frame);
                    break;
                case CentralCommand.Release:
                    _central.Set(true);
                    ReleaseFrame();
                    break;
                case CentralCommand.Detach:
                    DetachFrame();
                    break;
                // der Helfer bittet das Fenster, fürs Update zu schließen (jeder Zustand, auch bei
                // laufendem Claude). Erst die Lage in die Wiederöffnen-Liste, dann schließen wie „Schließen“; eine offene Frage nach
                // Hintergrund-Sitzungen endet mit „Behalten“ (HoldCloseForBackground).
                case CentralCommand.UpdateClose:
                    CloseForUpdate();
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Zentrale: Befehl nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    private void CloseForUpdate()
    {
        if (_updateClosing) return;   // der Helfer wiederholt den Befehl; ein schon schließendes Fenster nimmt ihn nicht noch einmal
        _updateClosing = true;
        CompleteRestoreEntry();
        _log.Info("Update-Schließen: Fenster wird fürs Update geschlossen.");   // de: Protokoll
        ((IRouterWindow)this).CloseWindow();
    }

    /// <summary>Update-Schließen: eigenen Eintrag in <c>restore.json</c> ergänzen – im Rahmen der Zentrale das Rechteck, sonst die Lage
    /// des Fensters (<c>WindowPlacementStore.Read</c>), dazu die Prüf-Optionen dieses Prozesses. Wirft nie.</summary>
    private void CompleteRestoreEntry()
    {
        try
        {
            var own = BuildCockpitStatus();
            var framed = _frameState == CockpitFrameStates.Framed ? FramedRect() : null;
            var placement = framed is null ? WindowPlacementStore.Read(_hwnd, _log) : null;
            var options = _startup.Options;
            var paths = UpdatePaths.For(options?.UpdateData, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            UpdateRestoreWriter.CompleteOwn(paths, own, placement, framed, options is null ? [] : HandoffArguments.TestArguments(options), _log);
        }
        catch (Exception ex)
        {
            _log.Warn($"Update-Schließen: Lage nicht ermittelt ({ex.GetType().Name}); das Fenster schließt trotzdem.");   // de: Protokoll
        }
    }

    private void LogCentralRejected(string line)
    {
        if (_centralRejected.ShouldLog()) _log.Info(line);
    }

    // ── „◈ Zentrale“ (central-open; Kopf dieser Datei) ──────────────────────────────────────────────────────────────

    void IRouterWindow.OpenCentral()
    {
        var why = _closed || _closeState != CloseState.Open ? "das Fenster schließt" // de: Protokoll
            : _startup.Options is null ? "Startoptionen ungültig" // de: Protokoll
            : _centralOpening ? "ein Öffnen läuft schon" // de: Protokoll
            : null;
        if (why is not null)
        {
            LogCentralRejected($"Zentrale: „central-open“ verworfen ({why})."); // de: Protokoll
            // bei ungültigen Startoptionen eine Rückmeldung an die Seite, sonst bliebe
            // der Knopf stumm – gerade in diesem Fenster wäre die Zentrale der naheliegende Ausweg.
            if (_startup.Options is null && !_closed && _closeState == CloseState.Open && _sink is { } sink && _host.IsPageLoaded)
                sink.Send(HostMessages.Banner("info", HostTexts.CentralOpenInvalidOptions));
            return;
        }
        _centralOpening = true;
        _ = OpenCentralAsync(_startup.Options!, _startup.CockpitsFolder);
    }

    /// <summary>Ablauf im Kopf („◈ Zentrale“). Beginnt und endet auf dem UI-Thread, die Arbeit im Thread-Pool; wirft nie.</summary>
    private async Task OpenCentralAsync(LaunchOptions options, string? folder)
    {
        var log = _log;
        var token = _lifetime.Token;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var (fronted, process) = await Task.Run(async () =>
            {
                HeldKeys.WaitForEnterRelease("Zentrale", log); // de: Protokoll
                var entries = folder is null ? null : CockpitStatusStore.ReadAll(folder, CockpitStatusStore.IsAlive, deleteDead: false);
                var decision = CentralOpen.Decide(entries, frontFailed: false);
                if (decision is CentralOpenDecision.Front front)
                {
                    if (CentralChannel.Send(front.Hwnd, front.Pid, CentralCommand.CentralShow))
                    {
                        await Task.Delay(CentralChannel.FrontWait, token).ConfigureAwait(false);
                        if (CentralChannel.IsShown(front.Hwnd, front.Pid)) return (true, (System.Diagnostics.Process?)null);
                    }
                    log.Info("Zentrale: Befehl an die laufende Zentrale nicht angekommen; starte eine neue.");
                    decision = CentralOpen.Decide(entries, frontFailed: true);
                }
                if (decision is not CentralOpenDecision.Start) return (false, null);   // nach frontFailed immer Start (Core)
                var launcher = new HandoffLauncher(log);
                return (false, launcher.Start(CentralOpen.StartArguments(options), out var started) ? started : null);
            }, token);
            watch.Restart();
            if (fronted)
            {
                log.Info("Zentrale: läuft schon, nach vorn geholt.");
                return;
            }
            if (process is null)
            {
                log.Warn("Zentrale: nicht gestartet.");
                SendCentralOpenFailed();
                return;
            }
            using (process)
            {
                var outcome = await HandoffLauncher.WaitForWindowAsync(process, HandoffLauncher.WindowWait,
                                                                       HandoffLauncher.PollInterval, token);
                switch (outcome)
                {
                    case HandoffWindow.Shown:
                        log.Info($"Zentrale: gestartet, Fenster nach {watch.ElapsedMilliseconds} ms da.");
                        break;
                    case HandoffWindow.TimedOut:
                        log.Info($"Zentrale: gestartet, Fenster nach {watch.ElapsedMilliseconds} ms noch nicht da.");
                        break;
                    default:   // Exited: ein Zweitstart reicht weiter und endet mit 0 (App.xaml.cs)
                        var code = ExitCodeOrNull(process);
                        if (code == 0)
                        {
                            log.Info("Zentrale: der neue Start reichte an die laufende Zentrale weiter.");
                        }
                        else
                        {
                            log.Warn($"Zentrale: der neue Start endete ohne Fenster (Exit-Code {(code is { } c ? c.ToString(System.Globalization.CultureInfo.InvariantCulture) : "unbekannt")}).");
                            SendCentralOpenFailed();
                        }
                        break;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Fenster geschlossen: nichts mehr zu melden.
        }
        catch (Exception ex)
        {
            log.Error($"Zentrale: Knopf „Zentrale“ nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
            SendCentralOpenFailed();
        }
        finally
        {
            _centralOpening = false;   // zurück auf dem UI-Thread (await ohne ConfigureAwait(false))
        }
    }

    /// <summary>Hinweisleiste „Die Zentrale ließ sich nicht starten …“ an die geladene Hauptseite (UI-Thread).</summary>
    private void SendCentralOpenFailed()
    {
        if (!_closed && _sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Banner("error", HostTexts.CentralOpenFailed));
    }

    private static int? ExitCodeOrNull(System.Diagnostics.Process process)
    {
        try
        {
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Zeile zu einem angenommenen „nach vorn“: höchstens eine je Minute, mit der Zahl der Befehle seit der letzten
    /// Zeile.</summary>
    private void LogCentralFront(bool activated)
    {
        var now = Environment.TickCount64;
        if (_centralFrontLoggedAt != long.MinValue && now - _centralFrontLoggedAt < CentralFrontLogIntervalMs)
        {
            _centralFrontUnlogged++;
            return;
        }
        var more = _centralFrontUnlogged > 0 ? $" ({_centralFrontUnlogged} weitere seit der letzten Zeile)" : ""; // de: Protokoll
        _centralFrontLoggedAt = now;
        _centralFrontUnlogged = 0;
        _log.Info(activated ? $"Zentrale: nach vorn geholt{more}." : $"Zentrale: nach vorn holen: Aktivieren abgelehnt{more}.");
    }
}
