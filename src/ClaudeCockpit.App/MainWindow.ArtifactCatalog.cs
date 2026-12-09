// MainWindow.ArtifactCatalog.cs – Teil des Hauptfensters: Artefakt-Verzeichnis für „Ganzes Projekt“ im Reiter „Artefakte“
// Stand: 2026-12-03
using System.Text.Json.Nodes;
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Archive;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private const char PrefsSeparator = '|';

    void IRouterWindow.ArtifactsProjectVisible(bool visible) => _artifactCatalog?.SetVisible(visible);   // wirft nie

    void IRouterWindow.ArtifactsProjectPrefs(string sort, bool open) => SetArtifactsProjectPrefs(sort, open);

    /// <summary>Eintrag für Anzeige und Browser (Kopf): Tracker zuerst, dann das Verzeichnis, gelöscht, wenn einer von beiden es
    /// sagt (ArtifactLookup.Combine); null = unbekannt.</summary>
    private ArtifactLookup? LookupArtifact(string key) =>
        ArtifactLookup.Combine(key, _startup.Hooks?.Tracker.LookupArtifact(key), k => _artifactCatalog?.Lookup(k));

    /// <summary>Zustand des Hauptfensters an das Verzeichnis (OnStateChanged und beim Anlegen): minimiert = nicht sichtbar.</summary>
    private void ReportArtifactsProjectMinimized() => _artifactCatalog?.SetMinimized(WindowState == WindowState.Minimized);   // wirft nie

    /// <summary>Dienst des Verzeichnisses (Kopf, „Anlegen“); OnLoaded ruft ihn nur mit HookSession.</summary>
    private ArtifactCatalogService CreateArtifactCatalogService(HookSession hooks)
    {
        var path = _startup.Options?.ArtifactCatalog is { } folder
            ? ArtifactCatalogPaths.ForTesting(folder)
            : ArtifactCatalogPaths.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        var projects = ClaudeHome.ProjectsDir(_startup.ArchiveSource, Environment.GetEnvironmentVariable);
        return new ArtifactCatalogService(new TrackerCatalogSource(hooks.Tracker), path, projects, () => _config, _startup.ArchiveDefaultFolder,
                                          Dispatcher, _log, SendArtifactsProject);
    }

    /// <summary>artifacts-project an die Hauptseite, wenn sie geladen ist und das Fenster nicht schließt (UI-Thread).</summary>
    private void SendArtifactsProject(string json)
    {
        if (!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
            sink.Send(json);
    }

    /// <summary>Neue Hauptseite oder Abbau der Anzeige: die Gruppe ist nicht mehr zu sehen (Kopf).</summary>
    private void HideArtifactsProjectForNewPage() => _artifactCatalog?.SetVisible(false);

    /// <summary>artifacts-project-prefs (Kopf): sofort in <c>_config</c>, im Hintergrund speichern.</summary>
    private void SetArtifactsProjectPrefs(string sort, bool open)
    {
        if (ArtifactViewClosing)
        {
            _log.Info("Einstellung „artifacts.projectSort/projectOpen“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        if (!CockpitConfig.ArtifactsProjectSortValues.Contains(sort, StringComparer.Ordinal))
            return;   // der Parser lässt nur diese Werte durch; eine zweite Sicherung vor dem Schreiben in die Datei
        _config = _config with { ArtifactsProjectSort = sort, ArtifactsProjectOpen = open };
        // Auch bei gleichem Wert: Eine gescheiterte Wahl lässt sich so wiederholen.
        _artifactsProjectSaves.Request(sort + PrefsSeparator + (open ? "true" : "false"));
    }

    /// <summary>Speichert beide Werte in einem Schreiben (Thread-Pool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler
    /// kommt mit Typ und Aufrufliste ins Protokoll und geht weiter an die Schlange.</summary>
    private string? SaveArtifactsProjectPrefs(string value)
    {
        try
        {
            var (sort, open) = ParsePrefs(value);
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath,
                [new("artifacts.projectSort", JsonValue.Create(sort)), new("artifacts.projectOpen", JsonValue.Create(open))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „artifacts.projectSort/projectOpen“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private static (string Sort, bool Open) ParsePrefs(string value)
    {
        var at = value.IndexOf(PrefsSeparator, StringComparison.Ordinal);
        return (value[..at], value[(at + 1)..] == "true");
    }

    private void OnArtifactsProjectPrefsSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportArtifactsProjectPrefsSaved(value, reason, superseded)));

    /// <summary>Protokoll; banner „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht.</summary>
    private void ReportArtifactsProjectPrefsSaved(string value, string? reason, bool superseded)
    {
        try
        {
            var (sort, open) = ParsePrefs(value);
            if (reason is null)
            {
                _log.Info($"Einstellung „artifacts.projectSort/projectOpen“ gespeichert ({sort}, {(open ? "aufgeklappt" : "zugeklappt")}).");
                return;
            }
            _log.Warn($"Einstellung „artifacts.projectSort/projectOpen“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded && !ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", HostTexts.ArtifactsProjectNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „artifacts.projectSort/projectOpen“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }
}
