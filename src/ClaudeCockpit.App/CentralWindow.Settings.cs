// CentralWindow.Settings.cs
// Stand: 2026-12-17
using System.Text.Json.Nodes;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private readonly EditorDiscovery _discovery;   // Editoren (Voraussetzung „Editor“, config.json öffnen, Bereich „Dateien“)
    private readonly FileActions _files;           // config.json öffnen, Links, Bereiche „Dateien“ und „Aufgaben“
    private readonly ConfigWatcher _watcher;
    private readonly ConfigSaveQueue _themeSaves;
    private readonly ConfigSaveQueue _tasksMcpSaves;
    private readonly ConfigSaveQueue _statsMcpSaves;
    private readonly ConfigSaveQueue _artifactsInAppSaves;
    private IReadOnlyList<string> _configWarnings;   // Warnungen der Konfiguration von jetzt (banner im Handschlag)
    private bool _signingOut;                        // „abmelden und Daten löschen“ läuft

    /// <summary>Handschlag: config, dann je Warnung ein banner „info“ (wie das Hauptfenster).</summary>
    private void SendConfig(IBridgeSink sink)
    {
        sink.Send(HostMessages.Config(Config));
        foreach (var warning in _configWarnings)
            sink.Send(HostMessages.Banner("info", warning));
    }

    /// <summary>config.json neu geladen (UI-Thread, ConfigWatcher; Kopf). Wirft nie.</summary>
    private void OnConfigChanged(ConfigLoadResult result)
    {
        try
        {
            if (IsClosed || _closing) return;
            if (result.Config == Config && result.Warnings.SequenceEqual(_configWarnings))
                return;   // z. B. nur gespeichert, ohne Änderung
            var previous = ReplaceConfig(result.Config);
            _configWarnings = result.Warnings;
            _toasts.Enabled = Config.NotificationsWindows;   // aus nimmt die eigenen Toasts weg
            Log.Info($"{LogPrefix}Konfiguration neu geladen ({result.Warnings.Count} Warnung(en)).");
            foreach (var warning in result.Warnings)
                Log.Warn(warning);
            _tasksHost.ConfigChanged();          // Stand des Bereichs „Aufgaben“ neu
            if (previous.TaskbarBadge != Config.TaskbarBadge)
                ApplyBadge(_badgeRows);
            OnSessionsConfigChanged(previous);   // Takt von claude agents, claudePath, Orte des Archivs
            OnFilesConfigChanged(previous);      // git.enabled, git.path im Bereich „Dateien“
            _artifactsSortChosen = null;         // die Datei gilt jetzt
            SendArchiveState(force: false);      // archive.enabled → central-archive
            ApplyArtifactViewConfig();           // Thema und config an das Fenster der Anzeige
            ApplyArtifactsInApp();               // artifacts.inApp aus → Anzeige samt Fenster zu
            ApplyArchiveWindowConfig();          // Thema und config an das Archivfenster
            if (Ready && Sink is { } sink)
            {
                SendConfig(sink);
                QueueCentralState();   // agents „off“/„pending“ folgt central.agentsPoll
            }
            _update?.OnConfigChanged();   // Ansicht neu (autoCheck), Dienst liest neu
        }
        catch (Exception ex)
        {
            LogFailure("Neuladen der Konfiguration", ex);   // de: Protokoll
        }
    }

    /// <summary>Neue Konfiguration aus dem Menü ⚙ (UI-Thread): übernehmen, config an die Seite (ohne die Warnungen: an der
    /// Datei hat sich noch nichts geändert). Thema, tasks.mcp und artifacts.inApp ändern den Stand der Aufgaben nicht.</summary>
    private void ApplyChosen(CockpitConfig config)
    {
        ReplaceConfig(config);
        ApplyArtifactViewConfig();   // Thema und config an das Fenster der Anzeige claude.ai
        ApplyArchiveWindowConfig();  // und an das Archivfenster der Zentrale
        if (Ready && Sink is { } sink)
            sink.Send(HostMessages.Config(Config));
    }

    private static string OnOff(bool on) => on ? "an" : "aus";   // de: Protokoll

    // ── open-link ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>open-link der Zentrale (Kopf): ein file:-Link wird verworfen; ein Artefakt-Link von claude.ai geht mit
    /// eingeschalteter Anzeige in ihr Fenster, sonst LinkOpener (UrlPolicy). UI-Thread.</summary>
    private void OpenCentralLink(string uri, IBridgeSink reply)
    {
        // wie das Fenster „Aufgaben“ öffnet der Host keine Datei über open-link; mailto bleibt.
        if (CentralLinks.BlocksFileLink(uri))
        {
            Log.Info($"{LogPrefix}Datei-Link gesperrt; nichts geöffnet.");
            return;
        }
        LinkOpener.Open(uri, _files, reply, Log, TryShowArtifactLink);
    }

    // ── set-theme ─────────────────────────────────────────────────────────────────────────────────────────

    private void SetTheme(string theme)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Farbschema-Wahl ignoriert ({theme}): Das Fenster schließt gerade.");
            return;
        }
        Log.Info($"{LogPrefix}Farbschema gewählt ({theme}).");
        ApplyChosen(Config with { Theme = theme });
        _themeSaves.Request(theme);   // auch bei gleichem Wert: eine gescheiterte Wahl lässt sich so wiederholen
    }

    private string? SaveTheme(string theme) => Save("Farbschema", () => ConfigStore.SaveValues(StartupState.ConfigPath, [new("theme", theme)]));

    private void OnThemeSaved(string theme, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportSaved("Farbschema", theme, reason, superseded, HostTexts.ThemeNotSaved)));

    // ── tasks-mcp ─────────────────────────────────────────────────────────────────────────────────────────

    private void SetTasksMcp(bool on)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Einstellung „tasks.mcp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        Log.Info($"{LogPrefix}Einstellung „tasks.mcp“ gewählt ({OnOff(on)}).");
        ApplyChosen(Config with { TasksMcp = on });
        _tasksMcpSaves.Request(on ? "true" : "false");
    }

    private string? SaveTasksMcp(string value) => Save("Einstellung „tasks.mcp“",   // de: Protokoll
        () => ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("tasks.mcp", JsonValue.Create(value == "true"))]));

    private void OnTasksMcpSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
            ReportSaved("Einstellung „tasks.mcp“", OnOff(value == "true"), reason, superseded, HostTexts.TasksMcpNotSaved)));   // de: Protokoll

    // ── stats-mcp ────────────────────────────────────────────────────────

    private void SetStatsMcp(bool on)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Einstellung „stats.mcp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        Log.Info($"{LogPrefix}Einstellung „stats.mcp“ gewählt ({OnOff(on)}).");
        ApplyChosen(Config with { StatsMcp = on });
        _statsMcpSaves.Request(on ? "true" : "false");
    }

    private string? SaveStatsMcp(string value) => Save("Einstellung „stats.mcp“",   // de: Protokoll
        () => ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("stats.mcp", JsonValue.Create(value == "true"))]));

    private void OnStatsMcpSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
            ReportSaved("Einstellung „stats.mcp“", OnOff(value == "true"), reason, superseded, HostTexts.StatsMcpNotSaved)));   // de: Protokoll

    // ── artifacts-in-app ──────────────────────────────────────────────────────────────────────────────────

    private void SetArtifactsInApp(bool on)
    {
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Einstellung „artifacts.inApp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        Log.Info($"{LogPrefix}Einstellung „artifacts.inApp“ gewählt ({OnOff(on)}).");
        ApplyChosen(Config with { ArtifactsInApp = on });
        ApplyArtifactsInApp();   // aus → Anzeige der Zentrale samt Fenster zu
        _artifactsInAppSaves.Request(on ? "true" : "false");
    }

    private string? SaveArtifactsInApp(string value) => Save("Einstellung „artifacts.inApp“",   // de: Protokoll
        () => ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("artifacts.inApp", JsonValue.Create(value == "true"))]));

    private void OnArtifactsInAppSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() =>
            ReportSaved("Einstellung „artifacts.inApp“", OnOff(value == "true"), reason, superseded, HostTexts.ArtifactsInAppNotSaved)));   // de: Protokoll

    // ── Speichern (Thread-Pool, ConfigSaveQueue) und Melden (UI-Thread) ───────────────────────────────────

    /// <summary>Speichert über <paramref name="save"/>; ein Programmfehler kommt mit Typ und Aufrufliste ins Protokoll und
    /// geht weiter an die Schlange (Grund „Fehler ‹Typname›“).</summary>
    private string? Save(string what, Func<string?> save)
    {
        try
        {
            return save();
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{what} speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    /// <summary>Protokoll; banner „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht. Wirft nie.</summary>
    private void ReportSaved(string what, string shown, string? reason, bool superseded, Func<string, string> notSaved)
    {
        try
        {
            if (reason is null)
            {
                Log.Info($"{LogPrefix}{what} gespeichert ({shown}).");
                return;
            }
            Log.Warn($"{LogPrefix}{what} nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded)
                Banner("warn", notSaved(reason));
        }
        catch (Exception ex)
        {
            LogFailure($"Melden des Speicherns ({what})", ex);
        }
    }

    // ── artifact-view-signout ─────────────────────────────────────────────────────────────────────────────

    /// <summary>„claude.ai im Cockpit: abmelden und Daten löschen“. Wirft nie.</summary>
    private async Task SignOutArtifactViewAsync()
    {
        if (_signingOut)
        {
            Log.Info($"{LogPrefix}Anzeige claude.ai: Abmelden läuft schon; zweites Abmelden ignoriert.");
            return;
        }
        if (IsClosed || _closing)
        {
            Log.Info($"{LogPrefix}Anzeige claude.ai: Abmelden ignoriert: Das Fenster schließt gerade.");
            return;
        }
        _signingOut = true;   // „Anzeigen“, Links, „Laden“ und „Neu laden“ öffnen solange nichts (ArtifactOpenRefusal)
        try
        {
            var folder = ArtifactViewData;   // Prüf-Option, sonst der Standardordner (CentralWindow.ArtifactView.cs)
            var cleared = false;
            // 2. Ein eingerichtetes Steuerelement eines Reiters leert die Daten des gemeinsamen Profils, bevor die übrigen frei werden. Ohne eingerichtetes gilt der Ersatzweg von ArtifactDataEraser.
            if (_tabViews.All.Select(pair => pair.Value).FirstOrDefault(view => view.Ready) is { } open)
            {
                try
                {
                    await open.Host.ClearDataAsync();
                    cleared = true;
                }
                catch (Exception ex)
                {
                    Log.Warn($"{LogPrefix}Anzeige claude.ai: Daten der offenen Anzeige nicht geleert ({ex.GetType().Name}).");
                }
            }
            // 3. Alle Steuerelemente frei, SignedOut, Fenster zu (erst danach, damit sein Closed ohne Wirkung bleibt); dann die leere Reiterdatei – die Kette
            //    abwarten, erst danach der Löschweg.
            var forgotten = ForgetTabsForSignOut();
            Log.Info($"{LogPrefix}Anzeige claude.ai: Reiter: abgemeldet ({forgotten} Reiter vergessen).");
            await SaveTabsAsync(force: true);
            // 4.–6. unverändert (Hosting/ArtifactDataEraser.cs). Hält ein Cockpit den Ordner, ist der Ausgang „geleert, Ordner noch
            // in Benutzung“ (ArtifactViewSignedOutFolderInUse). jede Zeile mit dem Vorsatz der Zentrale.
            var outcome = await ArtifactDataEraser.EraseAsync(folder, _startup.Options?.ArtifactViewData, cleared,
                                                              WebViewContainer, Config.Theme, Dispatcher, Log,
                                                              () => IsClosed || _closing, LogPrefix);
            var (level, text) = ArtifactSignOutReport.Log(outcome, Log, LogPrefix);
            Banner(level, text);
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}Anzeige claude.ai: Abmelden gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
            var (level, text) = ArtifactSignOutReport.Log(ArtifactSignOutOutcome.Incomplete, Log, LogPrefix);
            Banner(level, text);
        }
        finally
        {
            _signingOut = false;
        }
    }
}
