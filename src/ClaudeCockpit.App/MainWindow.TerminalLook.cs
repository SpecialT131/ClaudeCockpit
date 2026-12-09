// MainWindow.TerminalLook.cs – Teil des Hauptfensters: Aussehen des Terminals aus dem Menü ⚙ (terminal.colorScheme,
//                              terminal.focusView, terminal.focusViewHint)
// Zweck: set-term-scheme { scheme }, focus-view { on } und focus-view-hint-off {} der Hauptseite: _config sofort, Fenster und WebView2 neu färben
//   (nur beim Schema; WindowBackdrop.For, vor dem Handschlag), config an alle offenen Fenster (wie set-theme: Agenten-, Archiv-,
//   Aufgaben-, Vorschau-, Nutzungsfenster und Fenster der Anzeige claude.ai) und im Hintergrund speichern (je Einstellung eine
//   ConfigSaveQueue, die neueste Wahl gewinnt). Das Echo des ConfigWatcher ändert nichts: Es findet dieselbe Konfiguration
//   (MainWindow.OnConfigChanged vergleicht mit _config). Ein Wechsel in config.json von Hand geht denselben Weg über
//   OnConfigChanged. Ins Protokoll nur feste Zeilen („Farben des Terminals gewählt (‹Schema›).“, „Fokus-Ansicht gewählt (an|aus).“,
//   „… gespeichert/nicht gespeichert“).
// Stand: 2026-12-06
using System.Text.Json.Nodes;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    void IRouterWindow.SetTermScheme(string scheme) => SetTermScheme(scheme);

    void IRouterWindow.FocusView(bool on) => SetFocusView(on);

    void IRouterWindow.FocusViewHintOff() => SetFocusViewHintOff();

    /// <summary>set-term-scheme: Schema sofort anwenden, Fenster neu färben, config an alle Fenster, im Hintergrund speichern.</summary>
    private void SetTermScheme(string scheme)
    {
        if (TerminalLookClosing("Farben des Terminals")) return;
        if (!CockpitConfig.TerminalColorSchemeValues.Contains(scheme, StringComparer.Ordinal))
            return;   // der Parser lässt nur diese Werte durch; eine zweite Sicherung vor dem Schreiben in die Datei
        _log.Info($"Farben des Terminals gewählt ({scheme}).");
        _config = _config with { TerminalColorScheme = scheme };
        ApplyTheme();   // Fenster und WebView2 in den Farben des Schemas (WindowBackdrop.For)
        SendChosenConfig();
        _termSchemeSaves.Request(scheme);   // auch bei gleichem Wert: eine gescheiterte Wahl lässt sich so wiederholen
    }

    /// <summary>focus-view: Fokus-Ansicht an oder aus.</summary>
    private void SetFocusView(bool on)
    {
        if (TerminalLookClosing("Fokus-Ansicht")) return;
        _log.Info($"Fokus-Ansicht gewählt ({(on ? "an" : "aus")}).");
        _config = _config with { TerminalFocusView = on };
        SendChosenConfig();
        _focusViewSaves.Request(on ? "true" : "false");
    }

    /// <summary>focus-view-hint-off: den Hinweis auf die Fokus-Ansicht nicht mehr zeigen.</summary>
    private void SetFocusViewHintOff()
    {
        if (TerminalLookClosing("Hinweis der Fokus-Ansicht")) return; // de: Protokoll
        _log.Info("Hinweis der Fokus-Ansicht: nicht mehr zeigen.");
        _config = _config with { TerminalFocusViewHint = false };
        SendChosenConfig();
        _focusViewHintSaves.Request("false");
    }

    private bool TerminalLookClosing(string what)
    {
        if (_closeState == CloseState.Open && !_closed) return false;
        _log.Info($"{what}: Wahl ignoriert, das Fenster schließt gerade.");
        return true;
    }

    /// <summary>Die geänderte Konfiguration an alle offenen Fenster und die Hauptseite (ohne die Warnungen: an der Datei hat
    /// sich noch nichts geändert), auf demselben Weg wie set-theme. Wirft nie (die Fenster fangen selbst).</summary>
    private void SendChosenConfig()
    {
        _agentWindow?.ApplyConfig(_config);
        _archiveWindow?.ApplyConfig(_config);
        _tasksWindow?.ApplyConfig(_config);
        ForEachPreviewWindow("Terminal-Aussehen", window => window.ApplyConfig(_config));
        _usageWindow?.ApplyConfig(_config);
        _artifactWindow?.ApplyConfig(_config);
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));
    }

    private string? SaveTermScheme(string value) => SaveTerminalKey("terminal.colorScheme", JsonValue.Create(value));

    private string? SaveFocusView(string value) => SaveTerminalKey("terminal.focusView", JsonValue.Create(value == "true"));

    private string? SaveFocusViewHint(string value) => SaveTerminalKey("terminal.focusViewHint", JsonValue.Create(value == "true"));

    /// <summary>Speichert einen Schlüssel von terminal.* (Thread-Pool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler
    /// kommt mit Typ und Aufrufliste ins Protokoll und geht weiter an die Schlange.</summary>
    private string? SaveTerminalKey(string key, JsonNode? value)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new(key, value)]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „{key}“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private void OnTermSchemeSaved(string value, string? reason, bool superseded) => ReportTerminalSaved("terminal.colorScheme", reason, superseded);

    private void OnFocusViewSaved(string value, string? reason, bool superseded) => ReportTerminalSaved("terminal.focusView", reason, superseded);

    private void OnFocusViewHintSaved(string value, string? reason, bool superseded) => ReportTerminalSaved("terminal.focusViewHint", reason, superseded);

    private void ReportTerminalSaved(string key, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (reason is null)
                    _log.Info($"Einstellung „{key}“ gespeichert.");
                else
                {
                    _log.Warn($"Einstellung „{key}“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
                    if (!superseded && _closeState == CloseState.Open && !_closed && _host.IsPageLoaded && _sink is { } sink)
                        sink.Send(HostMessages.Banner("warn", HostTexts.TerminalLookNotSaved(reason)));
                }
            }
            catch (Exception ex)
            {
                _log.Error($"Ergebnis des Speicherns von „{key}“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }));
}
