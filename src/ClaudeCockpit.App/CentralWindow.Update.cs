// CentralWindow.Update.cs – Update-Funktion in der Zentrale: Dienst, Präsentierer, Einstellung updates.autoCheck
// Zweck: MainWindow.Update.cs. InitUpdate legt am Ende des Konstruktors Dienst und
//        Präsentierer an und startet den Dienst; ein Fehler dabei lässt das Fenster öffnen (Warnung, kein Präsentierer). Die drei
//        Update-Nachrichten gehen aus OnWebMessage an UpdatePresenter.Handle. update-auto-check speichert wie tasks.mcp.
// Stand: 2026-12-17
using System.Text.Json.Nodes;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Update;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private UpdatePresenter? _update;
    private ConfigSaveQueue? _updateAutoCheckSaves;

    /// <summary>Dienst und Präsentierer anlegen und starten (Konstruktor). Wirft nie.</summary>
    private void InitUpdate()
    {
        try
        {
            _updateAutoCheckSaves = new ConfigSaveQueue(SaveUpdateAutoCheck, OnUpdateAutoCheckSaved);
            var service = UpdateService.Create(_startup.Options, () => Config.UpdatesAutoCheck, Log, _processStarted);
            var host = new UpdateHost(Dispatcher, LogPrefix, () => Config,
                () => Ready ? Sink : null,
                () => IsClosed || _closing, () => IsActive, _toasts, BringToFront, SetUpdateAutoCheck,
                _startup.Options, _startup.CockpitsFolder, _startup.TaskPaths, _processStarted,
                () => Dispatcher.BeginInvoke(new Action(CloseForUpdate)));   // aus dem Thread-Pool: das Schließen läuft auf dem UI-Thread
            _update = new UpdatePresenter(service, host, Log);
            Activated += (_, _) => _update?.OnActivated();
            _update.Start();
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Update: Anbindung nicht eingerichtet ({ex.GetType().Name}); das Fenster öffnet ohne Update-Prüfung.");   // de: Protokoll
        }
    }

    private long? _lastInputAt;   // letzte Eingabe des Nutzers (Unix-ms, höchstens jetzt) aus update-idle-facts; sonst null

    /// <summary>Eigener Eintrag der Statusdatei (CentralHandoff.OwnStatus) mit <c>lastInput</c>.</summary>
    private CockpitStatus OwnStatusNow() =>
        CentralHandoff.OwnStatus(Environment.ProcessId, _processStarted.ToUnixTimeMilliseconds(), Hwnd, TimeProvider.System.GetUtcNow(), _lastInputAt);

    /// <summary>update-idle-facts: <c>lastInput</c> auf höchstens jetzt begrenzt, Statusdatei neu schreiben (<c>promptEmpty</c>
    /// kennt die Zentrale nicht: sie hat keine Eingabezeile). Wirft nie.</summary>
    private void ApplyIdleFacts(UpdateIdleFactsMessage facts)
    {
        try
        {
            if (IsClosed || _closing) return;
            var now = TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds();
            _lastInputAt = facts.LastInputAt is { } at ? Math.Min(at, now) : null;
            _statusWriter?.Update(OwnStatusNow());
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}Update: Tatsachen der Ruhe nicht übernommen ({ex.GetType().Name}).");   // de: Protokoll
        }
    }

    /// <summary>CentralUpdateClose: eigenen Eintrag in restore.json ergänzen (ohne Lage: die Zentrale öffnet an ihrer
    /// gemerkten Lage) und schließen. Das Schließen fragt nie. Wirft nie.</summary>
    private bool _updateClosing;   // das Fenster schließt fürs Update: Closed lässt den Update-Toast stehen

    private void CloseForUpdate()
    {
        if (IsClosed || _closing) return;
        _updateClosing = true;
        UpdateRestoreWriter.CompleteOwn(
            UpdatePaths.For(_startup.Options?.UpdateData, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
            OwnStatusNow(), placement: null, frame: null,
            _startup.Options is { } options ? HandoffArguments.TestArguments(options) : [], Log);
        Log.Info($"{LogPrefix}Update-Schließen: Fenster wird fürs Update geschlossen.");   // de: Protokoll
        Close();
    }

    /// <summary>Handschlag und Änderung der Konfiguration: Ansicht an die Seite (wirft nie).</summary>
    private void SendUpdateView() => _update?.SendView();

    private void SetUpdateAutoCheck(bool on)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Einstellung „updates.autoCheck“ ignoriert: Das Fenster schließt gerade.");   // de: Protokoll
            return;
        }
        Log.Info($"{LogPrefix}Einstellung „updates.autoCheck“ gewählt ({OnOff(on)}).");   // de: Protokoll
        ApplyChosen(Config with { UpdatesAutoCheck = on });
        _updateAutoCheckSaves?.Request(on ? "true" : "false");
    }

    private string? SaveUpdateAutoCheck(string value) => Save("Einstellung „updates.autoCheck“",   // de: Protokoll
        () => ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("updates.autoCheck", JsonValue.Create(value == "true"))]));

    private void OnUpdateAutoCheckSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
            ReportSaved("Einstellung „updates.autoCheck“", OnOff(value == "true"), reason, superseded,   // de: Protokoll
                UpdateTexts.Current.AutoCheckNotSaved)));
}
