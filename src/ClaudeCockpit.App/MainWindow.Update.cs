// MainWindow.Update.cs – Update-Funktion im Hauptfenster (Cockpit): Dienst, Präsentierer, Einstellung updates.autoCheck
// Stand: 2026-12-17
using System.Text.Json.Nodes;
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Texts;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private UpdatePresenter? _update;
    private ConfigSaveQueue? _updateAutoCheckSaves;

    /// <summary>Dienst und Präsentierer anlegen und starten (Konstruktor). Wirft nie: Ein Fehler hindert das Fenster nie am Öffnen.</summary>
    private void InitUpdate()
    {
        try
        {
            _updateAutoCheckSaves = new ConfigSaveQueue(SaveUpdateAutoCheck, OnUpdateAutoCheckSaved);
            var service = UpdateService.Create(_startup.Options, () => _config.UpdatesAutoCheck, _log, _processStarted);
            var host = new UpdateHost(Dispatcher, "", () => _config,
                () => _sink is { } sink && _host.IsPageLoaded ? sink : null,
                () => _closeState != CloseState.Open || _closed, () => IsActive, _toasts, BringMainToFront, SetUpdateAutoCheck,
                _startup.Options, _startup.CockpitsFolder, _startup.TaskPaths, _processStarted,
                () => Dispatcher.BeginInvoke(new Action(CloseForUpdate)));   // aus dem Thread-Pool: das Schließen läuft auf dem UI-Thread
            _update = new UpdatePresenter(service, host, _log);
            _update.Start();
        }
        catch (Exception ex)
        {
            _log.Warn($"Update: Anbindung nicht eingerichtet ({ex.GetType().Name}); das Fenster öffnet ohne Update-Prüfung.");   // de: Protokoll
        }
    }

    void IRouterWindow.UpdateMessage(WebMessage message)
    {
        if (message is UpdateIdleFactsMessage facts)
        {
            ApplyIdleFacts(facts);   // die Tatsachen der Seite gehören der Statusdatei, nicht dem Präsentierer
            return;
        }
        _update?.Handle(message);
    }

    /// <summary>update-idle-facts: <c>lastInput</c> (auf höchstens jetzt begrenzt: eine Eingabe liegt nie in der Zukunft)
    /// und <c>promptEmpty</c> in die Statusdatei. UI-Thread; wirft nie.</summary>
    private void ApplyIdleFacts(UpdateIdleFactsMessage facts)
    {
        try
        {
            var now = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();
            _lastInputAt = facts.LastInputAt is { } at ? Math.Min(at, now) : null;
            _promptEmpty = facts.PromptEmpty;
            UpdateCockpitStatus();
        }
        catch (Exception ex)
        {
            _log.Warn($"Update: Tatsachen der Ruhe nicht übernommen ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>Aus OnSourceInitialized: <c>--cockpit-window</c> anwenden, wenn sie auf einem Bildschirm
    /// liegt (<c>WindowPlacement.IsOnAnyScreen</c>); true = angewandt (dann nicht <c>window.json</c>). Sonst der bisherige Weg. Wirft nie.</summary>
    private bool ApplyWindowOptionAtStart()
    {
        if (_startup.Options?.Window is not { } placement) return false;
        try
        {
            if (!placement.IsOnAnyScreen(ScreenList.Query().Select(s => s.Bounds)))
            {
                _log.Info("Update: gemerkte Fensterlage liegt auf keinem Bildschirm; Lage aus window.json.");   // de: Protokoll
                return false;
            }
            if (!WindowPlacementStore.Apply(_hwnd, placement, _log)) return false;
            if (placement.Maximized) WindowState = WindowState.Maximized;   // WPF auf denselben Stand bringen
            _log.Info($"Update: Fensterlage aus --cockpit-window übernommen{(placement.Maximized ? " (maximiert)" : "")}.");   // de: Protokoll
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"Update: Fensterlage nicht übernommen ({ex.GetType().Name}); Lage aus window.json.");   // de: Protokoll
            return false;
        }
    }

    /// <summary>updates.autoCheck aus dem Menü ⚙: sofort in <c>_config</c>, config an die Seite, im Hintergrund speichern.</summary>
    private void SetUpdateAutoCheck(bool on)
    {
        if (_closeState != CloseState.Open || _closed)
        {
            _log.Info("Einstellung „updates.autoCheck“ ignoriert: Das Fenster schließt gerade.");   // de: Protokoll
            return;
        }
        _log.Info($"Einstellung „updates.autoCheck“ gewählt ({OnOff(on)}).");   // de: Protokoll
        _config = _config with { UpdatesAutoCheck = on };
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));   // ohne die Warnungen: an der Datei hat sich noch nichts geändert
        _updateAutoCheckSaves?.Request(on ? "true" : "false");   // auch bei gleichem Wert: eine gescheiterte Wahl lässt sich wiederholen
    }

    /// <summary>Speichert updates.autoCheck (Thread-Pool, aus <see cref="ConfigSaveQueue"/>).</summary>
    private string? SaveUpdateAutoCheck(string value)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("updates.autoCheck", JsonValue.Create(value == "true"))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „updates.autoCheck“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");   // de: Protokoll
            throw;
        }
    }

    private void OnUpdateAutoCheckSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportUpdateAutoCheckSaved(value, reason, superseded)));

    private void ReportUpdateAutoCheckSaved(string value, string? reason, bool superseded)
    {
        try
        {
            if (reason is null)
            {
                _log.Info($"Einstellung „updates.autoCheck“ gespeichert ({OnOff(value == "true")}).");   // de: Protokoll
                return;
            }
            _log.Warn($"Einstellung „updates.autoCheck“ nicht gespeichert ({reason}).");   // de: Protokoll; Gründe ohne Pfad (ConfigStore)
            if (!superseded && _closeState == CloseState.Open && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", UpdateTexts.Current.AutoCheckNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „updates.autoCheck“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");   // de: Protokoll
        }
    }
}
