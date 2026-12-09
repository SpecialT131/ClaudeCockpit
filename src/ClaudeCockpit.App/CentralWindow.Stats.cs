// CentralWindow.Stats.cs – Bereich „Statistik“ der Zentrale im Host: Stufe und Folge des Zählens, central-stats und
//                          central-stats-reading an die Seite, Handschlag, Beenden
// Stand: 2026-12-02
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    // Nur UI-Thread.
    private StatsService? _stats;                          // Dienst „Statistik“ (StartSessionParts)
    private ArtifactsStage _statsStage = ArtifactsStage.Off;   // zuletzt an den Dienst gegebene Stufe
    private string? _statsLine;                            // letzte Zeile central-stats (Handschlag)
    private string? _statsReadingLine;                     // letzte Zeile central-stats-reading (Handschlag)
    private string? _hintsLine;                            // letzte Zeile central-stats-hints (Handschlag)
    private IReadOnlyList<string> _statsFirst = [];        // zuletzt an SetFirst gegeben
    private IReadOnlyList<string> _statsKnown = [];        // zuletzt an SetKnown gegeben

    /// <summary>Stufe des Zählens an den Dienst (Kopf, „Stufe“).</summary>
    private void UpdateStatsStage()
    {
        if (_stats is not { } stats || IsClosed || _closing) return;
        var minimized = WindowState == WindowState.Minimized;
        var stage = CentralStats.StageFor(_centralArea, minimized, IsActive && !minimized);
        if (stage == _statsStage) return;
        _statsStage = stage;
        RefreshStatsOrder();   // vor Live: der Durchgang liest Auswahl und Bekannte, sobald er beginnt
        stats.SetStage(stage);
    }

    /// <summary>Projekte der Auswahl und Bekannte an den Dienst (Kopf, „Folge“), nur in der Stufe Live und nur bei Änderung.</summary>
    private void RefreshStatsOrder()
    {
        if (_stats is not { } stats || _statsStage != ArtifactsStage.Live || IsClosed || _closing) return;
        var known = KnownProjectDirs().ToList();
        var first = CentralStats.FirstProjects(_selection?.Scope, _selection?.Key, FrameColumns(), CatalogProjectDirOf, known);
        if (!first.SequenceEqual(_statsFirst, StringComparer.Ordinal))
        {
            _statsFirst = first;
            stats.SetFirst(first);
        }
        if (!known.SequenceEqual(_statsKnown, StringComparer.Ordinal))
        {
            _statsKnown = known;
            stats.SetKnown(known);
        }
    }

    /// <summary>Rückruf des Dienstes (UI-Thread): neue Zeile central-stats.</summary>
    private void OnStatsOverview(string line)
    {
        if (IsClosed || _closing) return;
        _statsLine = line;
        if (Ready && Sink is { } sink) sink.Send(line);
    }

    /// <summary>Rückruf des Dienstes (UI-Thread): neue Zeile central-stats-reading.</summary>
    private void OnStatsReading(string line)
    {
        if (IsClosed || _closing) return;
        _statsReadingLine = line;
        if (Ready && Sink is { } sink) sink.Send(line);
    }

    /// <summary>Rückruf des Dienstes (UI-Thread): neue Zeile central-stats-hints.</summary>
    private void OnStatsHints(string line)
    {
        if (IsClosed || _closing) return;
        _hintsLine = line;
        if (Ready && Sink is { } sink) sink.Send(line);
    }

    /// <summary>Handschlag (Kopf): letzte central-stats, letzte central-stats-reading, letzte central-stats-hints, dann eine neue
    /// Übersicht.</summary>
    private void SendStatsHandshake(IBridgeSink sink)
    {
        if (_statsLine is { } line) sink.Send(line);
        if (_statsReadingLine is { } reading) sink.Send(reading);
        if (_hintsLine is { } hints) sink.Send(hints);
        _stats?.RequestOverview();
    }

    /// <summary>Closed (Kopf, „Schließen“): den Dienst beenden, höchstens 2 s auf seinen Thread.</summary>
    private void StopStats() => _stats?.Dispose();
}
