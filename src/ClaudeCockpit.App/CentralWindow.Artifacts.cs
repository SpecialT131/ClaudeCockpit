// CentralWindow.Artifacts.cs – Bereich „Artefakte“ der Zentrale im Host: Umfang des Nachlesens, Stufe der Übersicht, Lesestand,
//                              central-artifacts und central-archive an die Seite, „Im Browser öffnen“
// Stand: 2026-12-03
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    // Nur UI-Thread.
    private string? _artifactsLine;                                       // letzte Zeile central-artifacts (Handschlag)
    private CatalogReadingReport _catalogReading = CatalogReadingReport.None;   // letzter Lesestand des Dienstes
    private (int Readable, int Places)? _archivePlaces;                   // Orte des Archivs beim letzten Lesen
    private string? _archiveLineSent;                                     // zuletzt an die Seite gegebene Zeile central-archive
    private StatusArchiveRoom? _archiveRoom;                              // zu wenig Platz laut Statusdateien, sonst null

    // ── Umfang und Stufe ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Umfang des Nachlesens an Quelle und Dienst (Kopf, „Umfang“).</summary>
    private void RefreshCatalogScope()
    {
        if (_catalog is not { } catalog) return;
        var scope = CentralArtifacts.ScopeFor(_centralArea, _selection?.Scope, _selection?.Key, FrameColumns(), CatalogProjectDirOf,
                                              KnownProjectDirs());
        _catalogSource.Request(scope);
        catalog.Tick();   // auch bei gleichem Umfang: neue Bekannte; der Dienst vergleicht selbst
        catalog.SetVisible(_catalogSource.ReadsBack(_stages));
    }

    /// <summary>Kennungen der Zeilen im Nebeneinander in Spaltenfolge.</summary>
    private IReadOnlyList<string> FrameColumns() => _frames.View(_sessionViews)?.Columns ?? [];

    /// <summary>Claudes Projektordner zu Projekt (Ordner nach UrlPolicy) bzw. Sitzung.</summary>
    private string? CatalogProjectDirOf(string scope, string? key) => scope == CentralScopes.Project
        ? (UrlPolicy.CheckLocalPath(key) is { } folder ? _book.ProjectDirOf(CentralScopes.Project, folder) : null)
        : _book.ProjectDirOf(scope, key);

    /// <summary>Projektordner, die die Liste kennt; erst ausgewertet, wenn ScopeFor sie braucht.</summary>
    private IEnumerable<string> KnownProjectDirs() =>
        _book.Rows.Select(r => r.ProjectDir).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Stufe der Übersicht an den Dienst, dann der Lesestand (Kopf, „Stufe der Übersicht“).</summary>
    private void UpdateArtifactsStage()
    {
        if (_catalog is not { } catalog || IsClosed || _closing) return;
        var minimized = WindowState == WindowState.Minimized;
        catalog.SetOverviewStage(CentralArtifacts.StageFor(_centralArea, minimized, IsActive && !minimized));
        RefreshReading();
    }

    // ── Rückrufe des Dienstes ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Rückruf des Verzeichnisses (UI-Thread): neue Zeile central-artifacts (Kopf).</summary>
    private void OnCatalogOverview(string line)
    {
        if (IsClosed || _closing) return;
        _artifactsLine = line;
        if (Ready && Sink is { } sink) sink.Send(line);
        RefreshTitlesFromCatalog();   // Name gelesener Artefakte: offene Reiter ziehen einen später eingetragenen Titel nach
    }

    /// <summary>Rückruf des Verzeichnisses (UI-Thread): Lesestand des Durchgangs (Kopf, „Lesestand“).</summary>
    private void OnCatalogReading(CatalogReadingReport report)
    {
        if (IsClosed || _closing) return;
        _catalogReading = report;
        RefreshReading();
    }

    /// <summary>Zeile des Lesestands aus dem Bericht des Dienstes, dem Bereich und dem Minimieren; nur bei Änderung.</summary>
    private void RefreshReading()
    {
        var report = _catalogReading;
        var next = CentralOverviewSchedule.ReadingFor(report.Last, report.Running, report.Finished, report.MultiProject,
                                                      areaShown: _centralArea == CentralAreas.Artifacts,
                                                      minimized: WindowState == WindowState.Minimized);
        if (next == _reading) return;
        _reading = next;
        QueueReading();   // eigene kleine Nachricht central-reading, gedrosselt
    }

    // ── Lage des Archivs ──────────────────────────────────────────────────────────────────────────

    /// <summary>Nach dem Lesen der Orte (LoadArchivePastAsync): lesbare und bekannte Orte merken, Zeile bei Änderung.</summary>
    private void SetArchiveState(int readable, int places)
    {
        _archivePlaces = (readable, places);
        SendArchiveState(force: false);
    }

    /// <summary>central-archive mit archive.enabled von jetzt und dem Raum aus den Statusdateien (_archiveRoom) an eine geladene
    /// Seite; ohne <paramref name="force"/> nur bei geänderter Zeile. Vor dem ersten Lesen der Orte nichts.</summary>
    private void SendArchiveState(bool force)
    {
        if (_archivePlaces is not { } places || IsClosed || _closing || !Ready || Sink is not { } sink) return;
        var line = HostMessages.CentralArchive(Config.ArchiveEnabled, places.Readable, places.Places, _archiveRoom);
        if (!force && string.Equals(line, _archiveLineSent, StringComparison.Ordinal)) return;
        _archiveLineSent = line;
        sink.Send(line);
    }

    /// <summary>Handschlag (Kopf): letzte Übersicht, Lage des Archivs, dann eine neue Übersicht.</summary>
    private void SendArtifactsHandshake(IBridgeSink sink)
    {
        if (_artifactsLine is { } line) sink.Send(line);
        SendArchiveState(force: true);
        _catalog?.RequestOverview();
    }

    // ── artifact-open-browser ──────────────────────────────────────────────────────────────────────────────

    /// <summary>„Im Browser öffnen“ im Bereich „Artefakte“: Link nur aus der Tabelle der Übersicht, nie eine Anzeige.</summary>
    private void OpenArtifactInBrowser(string key, IBridgeSink reply)
    {
        if (IsClosed || _closing) return;
        if (ArtifactViewRules.BrowserLink(_catalog?.Lookup(key)) is not { } url)
        {
            Log.Info($"{LogPrefix}Artefakt im Browser nicht geöffnet (unbekannt oder gelöscht).");
            reply.Send(HostMessages.Banner("info", HostTexts.CentralArtifactUnknown));
            _catalog?.RequestOverview();   // die Liste wird gleich neu gelesen (Wortlaut des Hinweises)
            return;
        }
        LinkOpener.OpenInBrowser(url, Log);   // UrlPolicy, nur Browser, nach dem Loslassen der Eingabetaste
    }
}
