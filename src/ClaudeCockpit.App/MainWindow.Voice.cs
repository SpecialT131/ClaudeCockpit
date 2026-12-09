// MainWindow.Voice.cs – Teil des Hauptfensters: Modus des Diktat-Knopfs „🎤“ (Einstellung voice.buttonMode).
// Stand: 2026-11-19
using System.Text.Json.Nodes;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    void IRouterWindow.VoiceButtonMode(string mode) => SetVoiceButtonMode(mode);

    /// <summary>voice-button-mode: sofort in <c>_config</c>, config an die Seite, im Hintergrund speichern.</summary>
    private void SetVoiceButtonMode(string mode)
    {
        if (ArtifactViewClosing)
        {
            _log.Info("Einstellung „voice.buttonMode“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        if (!CockpitConfig.VoiceButtonModeValues.Contains(mode, StringComparer.Ordinal))
            return;   // der Parser lässt nur diese Werte durch; eine zweite Sicherung vor dem Schreiben in die Datei
        _log.Info($"Diktat-Knopf: Modus {mode}");
        // Kein Zustand neben _config (wie tasks.mcp): Das Neuladen nach dem Speichern findet dieselbe Konfiguration.
        _config = _config with { VoiceButtonMode = mode };
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));
        // Auch bei gleichem Wert: Eine gescheiterte Wahl lässt sich so wiederholen.
        _voiceButtonModeSaves.Request(mode);
    }

    /// <summary>Speichert voice.buttonMode (Thread-Pool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler kommt mit Typ
    /// und Aufrufliste ins Protokoll und geht weiter an die Schlange.</summary>
    private string? SaveVoiceButtonMode(string mode)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("voice.buttonMode", JsonValue.Create(mode))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „voice.buttonMode“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private void OnVoiceButtonModeSaved(string mode, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportVoiceButtonModeSaved(mode, reason, superseded)));

    /// <summary>Protokoll; banner „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht.</summary>
    private void ReportVoiceButtonModeSaved(string mode, string? reason, bool superseded)
    {
        try
        {
            if (reason is null)
                _log.Info($"Einstellung „voice.buttonMode“ gespeichert ({mode}).");
            else
            {
                _log.Warn($"Einstellung „voice.buttonMode“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
                if (!superseded && !ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                    sink.Send(HostMessages.Banner("warn", HostTexts.VoiceButtonModeNotSaved(reason)));
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „voice.buttonMode“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }
}
