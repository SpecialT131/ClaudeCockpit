// MainWindow.SessionSwitch.cs – Teil des Hauptfensters: Wechsel-Automatik
// Zweck: Verbindet Fakten (HookSession.SwitchFacts, Tracker, Zustand der Hauptsitzung), die Ordnerprüfung im Hintergrund
//   (SessionSwitchScanWorker), den Automaten (Core/SessionSwitch/SessionSwitchMachine) und die Hauptseite (session-switch,
//   session-switch-run, session-switch-report, session-switch-action). Alles auf dem UI-Thread; Datei- und Ordnerzugriff
//   nie hier (Quelltext-Test Host_ohne_File_und_Directory), sondern im Worker. Der Host tippt nie selbst: Tasten kommen nur
//   aus der Seite.
// Stand: 2026-12-21
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Handover;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.SessionSwitch;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private SessionSwitchMachine? _switchMachine;
    private SessionSwitchSettings? _switchSettings;
    private SessionSwitchScanWorker? _switchWorker;
    private readonly SessionSwitchBusyMemo _switchBusy = new();
    private ConfigSaveQueue? _switchSaves;
    private bool _switchPopupOpen;          // Popup der Seite offen
    private long _switchSentVersion = -1;   // zuletzt gesendete View.Version
    private string? _switchSentLoader;      // zuletzt gesendete LoaderSource
    private string? _switchSentNotes;       // zuletzt gesendete Hinweis-Codes
    private readonly RoutineSchedule _routineSchedule = new();      // Takt der routine.json
    private readonly FailureLogGate _routineFailures = new();       // Fehler des Host-Schritts: die ersten drei, dann jeder hundertste

    /// <summary>Legt Automat, Worker und Schlange an (Konstruktor); die erste Konfiguration schreibt „Automatik an/aus“ nur
    /// für einen Eintrag ins Protokoll.</summary>
    private void InitSessionSwitch()
    {
        _switchSettings = CurrentSwitchSettings();
        _switchMachine = new SessionSwitchMachine(_switchSettings);
        _switchWorker = new SessionSwitchScanWorker(line => Dispatcher.BeginInvoke(new Action(() => _log.Warn(line))));
        _switchSaves = new ConfigSaveQueue(SaveSessionSwitch, OnSessionSwitchSaved);
        var effects = _switchMachine.Configure(_switchSettings, BuildSwitchInputs(DateTimeOffset.Now));
        ApplySwitchEffects(effects, logLines: _switchSettings.Listed);
    }

    private SessionSwitchSettings CurrentSwitchSettings() =>
        SessionSwitchSettings.From(_config, _startup.WorkingDirectory, SessionSwitchTexts.Current.DefaultPrompt,
            routineActive: _startup.Hooks?.RoutineHooksActive == true);

    private SessionSwitchInputs BuildSwitchInputs(DateTimeOffset now) =>
        SessionSwitchInputsBuilder.Build(now, _startup.Hooks, ClaudeRunning, _lastStatus?.State ?? Core.Session.MainState.Idle,
            _switchBusy, _switchWorker?.LatestScan, WindowState == WindowState.Minimized);

    private bool SwitchPageReady => _host?.IsPageLoaded == true && _sink is not null && _closeState == CloseState.Open && !_closed;

    private void RequestSwitchScan()
    {
        if (_switchSettings is { } s)
            _switchWorker?.RequestScan(_startup.WorkingDirectory, s.Folder);
    }

    /// <summary>Takt der Wechsel-Automatik (Aufruf aus <c>OnTrackerTick</c> nach RefreshMainStatus; eigener try).</summary>
    private void RunSessionSwitch()
    {
        if (!_host.IsPageLoaded)
        {
            _switchPopupOpen = false;   // eine nicht geladene Seite hat kein offenes Popup
            return;
        }
        if (_switchMachine is not { } machine || _closed || _closeState != CloseState.Open) return;
        try
        {
            var now = DateTimeOffset.Now;
            var inputs = BuildSwitchInputs(now);
            if (machine.ScanDue(now, _switchPopupOpen, inputs.Facts.LastStop?.At))
                RequestSwitchScan();
            ApplySwitchEffects(machine.Tick(inputs));
            SendSwitchState(force: false);
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Sitzungswechsel", ex);
        }
    }

    /// <summary>Host-Schritt der Übergabe-Routine: Aufruf aus <c>OnTrackerTick</c> nach dem if/else, auch
    /// ohne geladene Seite, eigener try. Nur mit wirksamen Routine-Hooks: Auftrag aus der Identität des Starts, den aktuellen Einstellungen des Projekts (<c>_switchSettings</c>: routine, auto, Ordner), der Konfiguration
    /// (Stufen, Tage), der Sprache des Prozesses und dem Kontext der Hauptsitzung; geht nach <see cref="RoutineSchedule"/> an den
    /// Worker (Dateizugriff nur dort). Fehler nur mit Typname, gedrosselt.</summary>
    private void RunHandoverRoutine()
    {
        if (_closed || _closeState != CloseState.Open) return;
        if (_startup.Hooks is not { RoutineHooksActive: true, RoutineWriter: { } writer, RoutineIdentity: { } identity } hooks
            || _switchSettings is not { } settings || _switchWorker is not { } worker)
            return;
        try
        {
            // SessionId zuerst: Der Tracker setzt beim Wechsel unter seiner Sperre auch das Prozent zurück (Usage.SetMainSession),
            // so trägt eine neue Sitzung nie das Prozent der alten.
            var context = RoutineSchedule.ContextOf(hooks.Tracker.SessionId, hooks.Tracker.Usage.MainUsedPercent);
            var request = RoutineRequestBuilder.Build(_config, settings, identity, UiText.Language, context);
            if (_routineSchedule.ShouldSend(request, DateTimeOffset.Now))
                worker.RequestRoutineWrite(writer, request);
        }
        catch (Exception ex)
        {
            if (_routineFailures.ShouldLog())
            {
                var line = $"Übergabe-Routine: Auftrag nicht gestellt ({ex.GetType().Name}, {_routineFailures.Count}. Fehler)."; // de: Protokoll
                _log.Warn(line);
            }
        }
    }

    /// <summary>Wirkungen anwenden: Protokoll, Läufe (nur geladene Seite), Hinweis und Toast.</summary>
    private void ApplySwitchEffects(SessionSwitchEffects effects, bool logLines = true)
    {
        if (logLines)
            foreach (var line in effects.Log)
                _log.Info(line);
        if (SwitchPageReady && _sink is { } sink)
            foreach (var run in effects.Runs)
                sink.Send(HostMessages.SessionSwitchRun(run));
        if (effects.Notice is { } notice)
        {
            var text = SwitchNoticeText(notice);
            if (SwitchPageReady && _sink is { } bannerSink)
                bannerSink.Send(HostMessages.Banner(notice.Kind == "paused" ? "warn" : "info", text));
            if (notice.Toast) ShowSwitchToast(text);
        }
    }

    /// <summary>Text des Hinweises nach Art und Code.</summary>
    private static string SwitchNoticeText(SessionSwitchNotice n)
    {
        var t = SessionSwitchTexts.Current;
        if (n.Kind == "switched")
            return n.Count is { } count ? t.Switched(count, n.Max ?? 0) : t.SwitchedNow;
        return n.Code switch
        {
            "max-in-row" => t.PausedMaxInRow(n.Count ?? 0),
            "loop" => t.PausedLoop(n.Percent ?? 0),
            "cancelled" => t.PausedCancelled,
            "input" => t.PausedInput,
            _ => t.PausedFailed(n.Step ?? 0),
        };
    }

    /// <summary>Toast wie <c>ShowTaskToast</c>: nicht beim Schließen, nur mit notifications.windows und
    /// notifications.sessionSwitch, nicht im Vordergrund bei onlyWhenUnfocused, nur wenn Windows Toasts zeigt.</summary>
    private void ShowSwitchToast(string text)
    {
        if (_closeState != CloseState.Open || _closed) return;
        var config = _config;
        if (!config.NotificationsWindows || !config.NotificationsSessionSwitch) return;
        var foreground = IsActive || (_agentWindow?.IsActive ?? false) || (_tasksWindow?.IsActive ?? false);
        if (foreground && config.NotificationsOnlyWhenUnfocused) return;
        if (!_toasts.Available) return;
        _toasts.Show(new ToastContent("session-switch", SessionSwitchTexts.Current.Title, text,
            ToastLaunch.Build(Environment.ProcessId, ToastTarget.Main)));
    }

    /// <summary>Zustand an die Seite, wenn sich Version oder Lader geändert haben (oder mit <paramref name="force"/>).</summary>
    private void SendSwitchState(bool force)
    {
        if (!SwitchPageReady || _sink is not { } sink || _switchMachine is not { } machine || _switchSettings is not { } settings) return;
        var loader = _switchWorker?.LoaderSource;
        var version = machine.View.Version;
        // Hinweis-Codes bei jedem Aufruf rechnen: die Version der CLI ändert die Ansicht nicht, der Getter hat keine Listen
        var usage = _startup.Hooks?.Tracker.Usage;
        var notes = SessionSwitchNotes.For(settings, usage?.Forwarding == true, usage?.MainCliVersion);
        var notesKey = string.Join(',', notes);
        if (!force && version == _switchSentVersion && string.Equals(loader, _switchSentLoader, StringComparison.Ordinal)
            && string.Equals(notesKey, _switchSentNotes, StringComparison.Ordinal)) return;
        sink.Send(HostMessages.SessionSwitch(machine.View, settings, loader, notes));
        _switchSentVersion = version;
        _switchSentLoader = loader;
        _switchSentNotes = notesKey;
    }

    /// <summary>Handschlag der Seite (<c>MainWindow.xaml.cs</c>, nach den Nachrichten des Publishers): „Popup offen“ endet,
    /// der Zustand geht noch einmal an die Seite.</summary>
    private void OnSessionSwitchPageLoaded()
    {
        _switchPopupOpen = false;
        try
        {
            SendSwitchState(force: true);
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Sitzungswechsel (Handschlag)", ex);
        }
    }

    /// <summary>Konfiguration geändert (aus <c>OnConfigChanged</c>, nach dem Senden von config): Configure sofort;
    /// nach Ordnerwechsel und beim Einschalten der Automatik einmal prüfen.</summary>
    private void OnSessionSwitchConfigChanged()
    {
        if (_switchMachine is not { } machine || _switchSettings is not { } previous) return;
        try
        {
            var next = CurrentSwitchSettings();
            if (next == previous) return;
            _switchSettings = next;
            var effects = machine.Configure(next, BuildSwitchInputs(DateTimeOffset.Now));
            ApplySwitchEffects(effects, logLines: next.Listed || previous.Listed);
            if ((next.Auto && !previous.Auto) || !string.Equals(next.Folder, previous.Folder, StringComparison.Ordinal))
                RequestSwitchScan();
            SendSwitchState(force: true);   // auch bei gleicher View.Version: listed, prompt und projectsValid stehen nicht im Schlüssel
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Sitzungswechsel (Konfiguration)", ex);
        }
    }

    void IRouterWindow.SessionSwitchReport(SessionSwitchReportMessage m)
    {
        if (_switchMachine is not { } machine || _closed || _closeState != CloseState.Open) return;
        try
        {
            ApplySwitchEffects(machine.OnReport(m.Id, m.Result, BuildSwitchInputs(DateTimeOffset.Now)));
            SendSwitchState(force: false);
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Sitzungswechsel (Meldung)", ex);
        }
    }

    void IRouterWindow.SessionSwitchAction(SessionSwitchActionMessage m)
    {
        if (_switchMachine is not { } machine || _closed || _closeState != CloseState.Open) return;
        try
        {
            switch (m.Action)
            {
                case "now":
                    ApplySwitchAction(machine, Core.SessionSwitch.SessionSwitchAction.Now);
                    break;
                case "cancel":
                    ApplySwitchAction(machine, Core.SessionSwitch.SessionSwitchAction.Cancel);
                    break;
                case "resume":
                    ApplySwitchAction(machine, Core.SessionSwitch.SessionSwitchAction.Resume);
                    break;
                case "popup":
                    _switchPopupOpen = m.Open == true;
                    if (_switchPopupOpen && _switchSettings is { OwnRoutine: true })
                        if (SwitchLoaderInputs() is { } loaderInputs) _switchWorker?.RequestLoaderSearch(loaderInputs);
                    SendSwitchState(force: false);
                    break;
                case "set":
                    SetSwitchProject(m.Auto == true, m.OwnRoutine == true, m.Routine);
                    if (_switchPopupOpen && m.OwnRoutine == true)
                        if (SwitchLoaderInputs() is { } loaderInputs) _switchWorker?.RequestLoaderSearch(loaderInputs);
                    break;
            }
        }
        catch (Exception ex)
        {
            LogTrackerFailure("Sitzungswechsel (Handlung)", ex);
        }
    }

    private void ApplySwitchAction(SessionSwitchMachine machine, Core.SessionSwitch.SessionSwitchAction action)
    {
        ApplySwitchEffects(machine.OnAction(action, BuildSwitchInputs(DateTimeOffset.Now)));
        SendSwitchState(force: false);
    }

    /// <summary>Eingaben der Suche nach dem Lader; null, wenn Claudes Ordner nicht bestimmt werden kann (dann keine Suche).</summary>
    private ClearLoaderInputs? SwitchLoaderInputs() =>
        ClaudeHome.ProjectsDir(_startup.ArchiveSource, Environment.GetEnvironmentVariable) is { } projects
            ? new ClearLoaderInputs(ClaudeHome.RootOf(projects), _startup.WorkingDirectory)
            : null;

    /// <summary><c>set</c>: Eintrag des Projekts in <c>_config</c> sofort, config an die Seite, Speichern im Hintergrund.
    /// Eine ungültige Liste in der Datei schreibt das Popup nicht.</summary>
    private void SetSwitchProject(bool auto, bool ownRoutine, bool? routine)
    {
        if (!_config.SessionSwitchProjectsValid)
        {
            SendSwitchState(force: true);   // die Seite kennt projectsValid sonst veraltet
            return;
        }
        var routineBefore = SessionSwitchSettings.From(_config, _startup.WorkingDirectory, "").Routine;
        _config = SessionSwitchConfigEdit.Apply(_config, _startup.WorkingDirectory, auto, ownRoutine, routine);   // routine null = unverändert
        if (routine is { } routineNow && routineNow != routineBefore)
            _log.Info(SessionSwitchLog.RoutineChanged(routineNow));   // Einschalten wirkt ab dem nächsten Start, Ausschalten sofort
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));
        _switchSaves?.Request("set");   // auch bei gleichem Wert: eine gescheiterte Wahl lässt sich wiederholen
        OnSessionSwitchConfigChanged();   // Configure sofort, nicht erst nach dem Neuladen der Datei
    }

    /// <summary>Speichert den Eintrag des Projekts (Thread-Pool, aus <see cref="ConfigSaveQueue"/>) mit der Konfiguration von
    /// dann.</summary>
    private string? SaveSessionSwitch(string _)
    {
        var config = _config;
        var settings = SessionSwitchSettings.From(config, _startup.WorkingDirectory, "");
        var values = SessionSwitchConfigEdit.SetProject(config, _startup.WorkingDirectory, settings.Auto, settings.OwnRoutine, settings.Routine);   // routine ausdrücklich, nie null
        if (values is null) return "Liste der Projekte in der Datei ungültig";   // de: Protokoll
        return ConfigStore.SaveJsonValues(StartupState.ConfigPath, values);
    }

    private void OnSessionSwitchSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (reason is null || superseded) return;
            var line = $"Sitzungswechsel: Einstellung nicht gespeichert ({reason}).";   // de: Protokoll; Gründe ohne Pfad (ConfigStore)
            _log.Warn(line);
        }));

    /// <summary>OnClosed: Worker freigeben (mehrfach aufrufbar).</summary>
    private void OnSessionSwitchClosed() => _switchWorker?.Dispose();
}
