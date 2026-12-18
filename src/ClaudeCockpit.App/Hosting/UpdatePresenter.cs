// UpdatePresenter.cs – Anbindung des Update-Dienstes an ein Fenster (Cockpit oder Zentrale), eine Instanz je Fenster
// Stand: 2026-12-17
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Logging;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App.Hosting;

/// <summary>Was ein Fenster dem Präsentierer gibt (alles Funktionen, damit der Stand von jetzt gilt).</summary>
/// <param name="Dispatcher">Dispatcher des Fensters.</param>
/// <param name="LogPrefix">Vorsatz der Protokollzeilen (Zentrale „Zentrale: “, Cockpit leer).</param>
/// <param name="Config">Konfiguration von jetzt.</param>
/// <param name="Sink">Senke der Seite, wenn sie bereit ist, sonst null.</param>
/// <param name="IsClosing">Das Fenster schließt oder ist zu.</param>
/// <param name="IsActive">Das Fenster ist aktiv.</param>
/// <param name="Toasts">Die Benachrichtigungen des Fensters.</param>
/// <param name="BringToFront">Das Fenster nach vorn.</param>
/// <param name="SaveAutoCheck">updates.autoCheck setzen und speichern (UI-Thread; config sofort ändern).</param>
/// <param name="Options">Startoptionen des Prozesses (null bei ungültigen: dann keine Installation).</param>
/// <param name="CockpitsDir">Ordner der Statusdateien (voll qualifiziert) oder null.</param>
/// <param name="TaskPaths">Orte der automatischen Aufgaben (für die Zahl der laufenden Läufe) oder null.</param>
/// <param name="ProcessStart">Start dieses Prozesses (für den Wartenden).</param>
/// <param name="CloseForUpdate">Das Fenster fürs Update schließen (aus jedem Thread aufrufbar; das Fenster reiht es in seinen Dispatcher ein).</param>
internal sealed record UpdateHost(Dispatcher Dispatcher, string LogPrefix, Func<CockpitConfig> Config, Func<IBridgeSink?> Sink,
    Func<bool> IsClosing, Func<bool> IsActive, ToastService Toasts, Action BringToFront, Action<bool> SaveAutoCheck,
    LaunchOptions? Options, string? CockpitsDir, AutoTaskPaths? TaskPaths, DateTimeOffset ProcessStart, Action CloseForUpdate);

internal sealed class UpdatePresenter : IDisposable
{
    private readonly UpdateService _service;
    private readonly UpdateHost _host;
    private readonly FileLog _log;
    private static readonly TimeSpan FactsInterval = TimeSpan.FromSeconds(2);

    private int _viewPending;
    private int _disposed;
    private UpdateWaiter? _waiter;
    private DispatcherTimer? _factsTimer;          // UI-Thread; nur bei offenem Dialog
    private volatile UpdateDialogFacts? _facts;    // zuletzt gelesene Fakten, nur bei offenem Dialog
    private int _factsReading;
    private int _installing;
    private int _claiming;
    private ResultClick? _resultClick;             // UI-Thread: was ein Klick auf den Toast des Ergebnisses tut

    /// <summary>Was ein Klick auf den Toast des Ergebnisses tut: Erfolg öffnet die Seite der Neuerungen (wenn erlaubt), Fehlschlag den Dialog.</summary>
    private sealed record ResultClick(bool Succeeded, Uri? Page);

    public UpdatePresenter(UpdateService service, UpdateHost host, FileLog log)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(log);
        _service = service;
        _host = host;
        _log = log;
        _service.Changed += OnServiceChanged;
        _service.Notice += OnServiceNotice;
    }

    /// <summary>Startet den Dienst und den Wartenden (nur bei Prüfung eingerichtet); wirft nie.</summary>
    public void Start()
    {
        _service.Start();
        try
        {
            if (_service.Setup.Enabled && _host.CockpitsDir is { } cockpits)
            {
                _waiter = new UpdateWaiter(_service, cockpits, TimeProvider.System, _host.ProcessStart, FireInstall, _log);
                _waiter.Start();
            }
        }
        catch (Exception ex)
        {
            _log.Warn($"{_host.LogPrefix}Update: Wartender nicht eingerichtet ({ex.GetType().Name}).");   // de: Protokoll
        }
        ClaimResult();   // ein Ergebnis aus einer früheren Sitzung (das Fenster öffnet nach dem Update)
    }

    /// <summary>Ansicht an die Seite (UI-Thread), wenn sie bereit ist und das Fenster nicht schließt. Wirft nie.</summary>
    public void SendView()
    {
        try
        {
            if (Volatile.Read(ref _disposed) != 0 || _host.IsClosing()) return;
            if (_host.Sink() is not { } sink) return;
            sink.Send(HostMessages.Update(_service.View(_host.Config().UpdatesAutoCheck, _facts)));
        }
        catch (Exception ex)
        {
            _log.Warn($"{_host.LogPrefix}Update: Ansicht nicht gesendet ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Konfiguration geändert (UI-Thread): Ansicht neu, Dienst liest neu.</summary>
    public void OnConfigChanged()
    {
        SendView();
        _service.Refresh();
    }

    /// <summary>Eine der drei Update-Nachrichten (UI-Thread); sonst false. Wirft nie.</summary>
    public bool Handle(WebMessage message)
    {
        switch (message)
        {
            case UpdateCheckNowMessage:
                Guard("update-check-now", () =>
                {
                    if (_host.IsClosing()) return;
                    var started = _service.CheckNow();
                    if (!started) _log.Info($"{_host.LogPrefix}Update: „Jetzt prüfen“ abgelehnt (läuft oder zu früh).");   // de: Protokoll
                    SendView();
                });
                return true;
            case UpdateAutoCheckMessage auto:
                Guard("update-auto-check", () =>
                {
                    if (_host.IsClosing()) return;
                    _host.SaveAutoCheck(auto.On);
                    SendView();
                    _service.Refresh();
                });
                return true;
            case UpdateOpenNotesMessage:
                Guard("update-open-notes", OpenNotes);
                return true;
            case UpdateInstallMessage:
                Guard("update-install", StartInstall);
                return true;
            case UpdateWaitMessage:
                Guard("update-wait", () => ChangeWaiting(UpdatePhase.Ready, UpdatePhase.WaitingIdle));
                return true;
            case UpdateWaitCancelMessage:
                Guard("update-wait-cancel", () => ChangeWaiting(UpdatePhase.WaitingIdle, UpdatePhase.Ready));
                return true;
            case UpdateDialogMessage dialog:
                Guard("update-dialog", () => SetDialogOpen(dialog.Open));
                return true;
            default:
                return false;
        }
    }

    /// <summary>Klick auf den Toast (UI-Thread, nach dem Loslassen von Eingabe- und Leertaste): Fenster nach vorn; bei Phase
    /// „ready“ öffnet die Hauptseite den Dialog. Wirft nie.</summary>
    public void OnToastActivated() => Guard("Toast-Klick", () =>   // de: Protokoll
    {
        if (_host.IsClosing()) return;
        _host.BringToFront();
        if (_resultClick is { } click)
        {
            _resultClick = null;
            if (click.Succeeded)
            {
                if (_service.OpenablePage(click.Page) is { } page) LinkOpener.OpenInBrowser(page.AbsoluteUri, _log);   // nur über UrlPolicy/LinkOpener
                return;
            }
            if (_host.Sink() is { } failedSink) failedSink.Send(HostMessages.UpdateShowDialog());   // Fehlschlag: der Dialog zeigt den Grund
            return;
        }
        if (_service.ReadyOffer is not null && _host.Sink() is { } sink)
            sink.Send(HostMessages.UpdateShowDialog());
    });

    /// <summary>Das Fenster wurde aktiviert: Stand neu lesen.</summary>
    public void OnActivated() => _service.Refresh();

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _service.Changed -= OnServiceChanged;
        _service.Notice -= OnServiceNotice;
        try { _factsTimer?.Stop(); } catch (Exception) { }
        _factsTimer = null;
        try { _waiter?.Dispose(); } catch (Exception) { }   // vor dem Dienst: der Wartende liest dessen Stand
        _service.Dispose();
    }

    // ── Dienst → Fenster ──────────────────────────────────────────────────────────────────────────────────

    private void OnServiceChanged()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        ClaimResult();   // jede Änderung: gibt es ein Ergebnis, das dieser Prozess zeigen soll?
        if (Interlocked.Exchange(ref _viewPending, 1) != 0) return;   // eine Sendung steht schon aus
        try
        {
            _ = _host.Dispatcher.BeginInvoke(new Action(() =>
            {
                Volatile.Write(ref _viewPending, 0);
                SendView();
            }));
        }
        catch (Exception)
        {
            Volatile.Write(ref _viewPending, 0);   // Dispatcher beendet: das Fenster schließt
        }
    }

    private void OnServiceNotice(UpdateNotice notice)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try
        {
            _ = _host.Dispatcher.BeginInvoke(new Action(() => ShowNotice(notice)));
        }
        catch (Exception)
        {
            // Dispatcher beendet: kein Toast mehr
        }
    }

    private void ShowNotice(UpdateNotice notice) => Guard("Hinweis", () =>   // de: Protokoll
    {
        if (Volatile.Read(ref _disposed) != 0 || _host.IsClosing()) return;
        var texts = UpdateTexts.Current;
        var version = notice.Version.ToString();
        var ready = notice.Kind == UpdateNoticeKind.Ready;
        ShowToast(ready ? texts.ReadyTitle(version) : texts.UntrustedTitle(version), ready ? texts.ReadyBody : texts.UntrustedBody);
    });

    // ── Installation, Warten, Dialog ─────────────────────────────────────────────────────

    /// <summary>update-install: Dateiarbeit und Start des Helfers auf dem Thread-Pool, nie auf dem UI-Thread.</summary>
    private void StartInstall()
    {
        if (_host.IsClosing()) return;
        if (_host.Options is null)
        {
            _log.Info($"{_host.LogPrefix}Update: „Jetzt aktualisieren“ ohne gültige Startoptionen; nichts getan.");   // de: Protokoll
            return;
        }
        FireInstall();
    }

    /// <summary>Löst die Installation aus: vom Klick (UI-Thread) oder vom Wartenden (dessen Thread); die Arbeit läuft auf dem Thread-Pool.</summary>
    private void FireInstall()
    {
        if (Volatile.Read(ref _disposed) != 0 || _host.Options is not { } options) return;
        if (Interlocked.Exchange(ref _installing, 1) != 0) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (!UpdateInstaller.Start(_service, options, _log, OnInstallNotify, _host.CloseForUpdate))
                    _log.Info($"{_host.LogPrefix}Update: Installation nicht ausgelöst oder zurückgenommen.");   // de: Protokoll
            }
            catch (Exception ex)
            {
                _log.Warn($"{_host.LogPrefix}Update: Installation fehlgeschlagen ({ex.GetType().Name}).");   // de: Protokoll
            }
            finally
            {
                Volatile.Write(ref _installing, 0);
                _service.Refresh();
            }
        });
    }

    private void OnInstallNotify(bool started)
    {
        if (!started) return;   // ein Fehlstart steht als lastInstall im Stand; den Toast dazu zeigt ClaimResult (einmal)
        try
        {
            _ = _host.Dispatcher.BeginInvoke(new Action(() => Guard("Hinweis „wird aktualisiert“", ShowInstalling)));   // de: Protokoll
        }
        catch (Exception)
        {
            // Dispatcher beendet: kein Toast mehr
        }
    }

    /// <summary>update-wait und update-wait-cancel: Phase <paramref name="from"/> → <paramref name="to"/> (nur mit Angebot) im Stand ändern.</summary>
    private void ChangeWaiting(UpdatePhase from, UpdatePhase to)
    {
        if (_host.IsClosing() || _service.Setup.Paths is not { } paths || !_service.Setup.Enabled) return;
        _ = Task.Run(() =>
        {
            try
            {
                var ok = UpdateStateStore.TryChange(paths,
                    s => s.Phase == from && s.Offer is not null ? s with { Phase = to } : s, out var result);
                _log.Info(ok && result.Phase == to
                    ? $"{_host.LogPrefix}Update: „Wenn alle fertig sind“ {(to == UpdatePhase.WaitingIdle ? "eingeschaltet" : "abgebrochen")}."   // de: Protokoll
                    : $"{_host.LogPrefix}Update: „Wenn alle fertig sind“ nicht geändert (Stand anders oder nicht geschrieben).");   // de: Protokoll
            }
            catch (Exception ex)
            {
                _log.Warn($"{_host.LogPrefix}Update: Wartezustand nicht geändert ({ex.GetType().Name}).");   // de: Protokoll
            }
            finally
            {
                _service.Refresh();
                try { _ = _host.Dispatcher.BeginInvoke(new Action(SendView)); } catch (Exception) { }
            }
        });
    }

    /// <summary>update-dialog: offen → sofort lesen und alle 2 s erneuern; zu → Liste weglassen.</summary>
    private void SetDialogOpen(bool open)
    {
        if (open)
        {
            if (_factsTimer is null)
            {
                var timer = new DispatcherTimer(DispatcherPriority.Background, _host.Dispatcher) { Interval = FactsInterval };
                timer.Tick += (_, _) => Guard("Fakten der Ansicht", ReadFacts);   // de: Protokoll
                _factsTimer = timer;
                timer.Start();
            }
            ReadFacts();
            return;
        }
        try { _factsTimer?.Stop(); } catch (Exception) { }
        _factsTimer = null;
        _facts = null;
        SendView();
    }

    private void ReadFacts()
    {
        if (Volatile.Read(ref _disposed) != 0 || _host.IsClosing() || _host.CockpitsDir is not { } cockpits) return;
        if (Interlocked.Exchange(ref _factsReading, 1) != 0) return;   // die letzte Lesung läuft noch
        _ = Task.Run(() =>
        {
            UpdateDialogFacts? facts = null;
            try
            {
                facts = UpdateDialogFactsReader.Read(cockpits, _host.TaskPaths);
            }
            catch (Exception ex)
            {
                _log.Warn($"{_host.LogPrefix}Update: Fakten der Ansicht nicht gelesen ({ex.GetType().Name}).");   // de: Protokoll
            }
            finally
            {
                Volatile.Write(ref _factsReading, 0);
            }
            if (facts is null) return;
            try
            {
                _ = _host.Dispatcher.BeginInvoke(new Action(() => ApplyFacts(facts)));
            }
            catch (Exception)
            {
                // Dispatcher beendet
            }
        });
    }

    private void ApplyFacts(UpdateDialogFacts facts)
    {
        if (Volatile.Read(ref _disposed) != 0 || _host.IsClosing() || _factsTimer is null) return;   // der Dialog ist inzwischen zu
        var old = _facts;
        _facts = facts;
        if (old is not null && old.BackgroundSessions == facts.BackgroundSessions && old.TaskRuns == facts.TaskRuns
            && old.Windows.SequenceEqual(facts.Windows)) return;   // nichts Neues: nicht erneut senden
        SendView();
    }

    // ── Ergebnis der letzten Installation ───────────────────────────────────────────────────

    /// <summary>Prüft (beliebiger Thread), ob dieser Prozess ein Ergebnis zeigen soll, und holt es dann auf dem Thread-Pool: Nur wer in
    /// state.json „shown“ setzen konnte, zeigt es.</summary>
    private void ClaimResult()
    {
        if (Volatile.Read(ref _disposed) != 0 || !_service.Setup.Enabled || _service.Setup.Paths is not { } paths) return;
        var self = _service.Self;
        if (!UpdateResultRule.ShouldShow(_service.State.LastInstall, self, CockpitStatusStore.IsAlive)) return;
        if (Interlocked.Exchange(ref _claiming, 1) != 0) return;
        _ = Task.Run(() =>
        {
            UpdateInstallResult? claimed = null;
            try
            {
                var ok = UpdateStateStore.TryChange(paths, current =>
                {
                    // Erst normalisieren: ein totes „installing“ wird hier zum Ergebnis „Hilfsprogramm beendet“ und mit „gezeigt“ festgehalten.
                    var s = UpdateStateStore.Normalize(current, _service.Installed, CockpitStatusStore.IsAlive, File.Exists, paths,
                        TimeProvider.System.GetUtcNow());
                    if (!UpdateResultRule.ShouldShow(s.LastInstall, self, CockpitStatusStore.IsAlive)) return current;   // inzwischen anders entschieden
                    claimed = s.LastInstall;
                    return s with { LastInstall = s.LastInstall! with { Shown = true } };
                }, out _);
                if (!ok) claimed = null;   // nicht geschrieben: ein anderer Versuch holt es noch
            }
            catch (Exception ex)
            {
                claimed = null;
                _log.Warn($"{_host.LogPrefix}Update: Ergebnis nicht geholt ({ex.GetType().Name}).");   // de: Protokoll
            }
            finally
            {
                Volatile.Write(ref _claiming, 0);
            }
            if (claimed is null) return;
            _service.Refresh();
            try
            {
                _ = _host.Dispatcher.BeginInvoke(new Action(() => Guard("Ergebnis", () => ShowResult(claimed))));   // de: Protokoll
            }
            catch (Exception)
            {
                // Dispatcher beendet: kein Toast mehr
            }
        });
    }

    private void ShowResult(UpdateInstallResult result)
    {
        if (Volatile.Read(ref _disposed) != 0 || _host.IsClosing()) return;
        var succeeded = result.Outcome == UpdateInstallOutcome.Succeeded;
        _log.Info($"{_host.LogPrefix}Update: Ergebnis der Installation {(succeeded ? "Erfolg" : "Fehlschlag")} wird gezeigt.");   // de: Protokoll
        var texts = UpdateTexts.Current;
        var version = result.Version.ToString();
        // Der Klick gilt nur für einen Toast, der wirklich erschien; sonst bliebe die alte Seite für einen späteren Toast-Klick.
        _resultClick = null;
        if (ShowToast(succeeded ? texts.InstalledTitle(version) : texts.FailedTitle(version),
                succeeded ? texts.InstalledBody : texts.Reason(result.Reason, result.Detail)))
            _resultClick = new ResultClick(succeeded, result.ReleasePage);
    }

    private void ShowInstalling()
    {
        var texts = UpdateTexts.Current;
        ShowToast(texts.InstallingTitle, texts.InstallingBody);
    }

    private bool ShowToast(string title, string? body)
    {
        var config = _host.Config();
        if (!config.NotificationsWindows) return false;
        if (_host.IsActive() && config.NotificationsOnlyWhenUnfocused) return false;
        if (!_host.Toasts.Available) return false;
        return _host.Toasts.Show(new ToastContent(ToastTags.Update, title, body,
            ToastLaunch.Build(Environment.ProcessId, new ToastTarget(ToastTarget.UpdateKind, null))));
    }

    private void OpenNotes()
    {
        if (_service.OpenableReleasePage is not { } page)
        {
            _log.Info($"{_host.LogPrefix}Update: Seite der Neuerungen nicht vorhanden oder gesperrt; nichts geöffnet.");   // de: Protokoll
            return;
        }
        LinkOpener.OpenInBrowser(page.AbsoluteUri, _log);
    }

    private void Guard(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Warn($"{_host.LogPrefix}Update: {what} fehlgeschlagen ({ex.GetType().Name}).");   // de: Protokoll
        }
    }
}
