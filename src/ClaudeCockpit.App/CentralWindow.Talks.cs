// CentralWindow.Talks.cs – Suche in Gesprächen im Host der Zentrale: archive-search → Ablageorte nur lesend → central-talks
// Stand: 2026-12-07
using System.Diagnostics;
using System.Windows;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private readonly CentralTalkSessions _talkSessions = new();
    private readonly FailureLogGate _talksOkLog = new(first: 10);
    private readonly FailureLogGate _talksShortLog = new();
    private readonly FailureLogGate _talksCancelLog = new();
    private readonly FailureLogGate _talksFailedLog = new();
    private readonly FailureLogGate _talksDiscardLog = new();

    // Nur UI-Thread.
    private CancellationTokenSource? _talksSearch;   // laufende Suche (die neueste Anfrage gewinnt)
    private int _talksTicket;                        // gilt die Antwort noch? (jede Anfrage und jedes Anhalten zählt weiter)

    // ── archive-search ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Suche in Gesprächen (Kopf, „archive-search“): die laufende abbrechen, minimiert verwerfen, sonst ein Ticket.</summary>
    private void SearchTalks(ArchiveSearchRequest request)
    {
        if (IsClosed || _closing) return;
        StopTalks();   // auch minimiert: eine ältere Suche gilt nicht mehr
        if (WindowState == WindowState.Minimized)
        {
            if (_talksDiscardLog.ShouldLog()) Log.Info($"{LogPrefix}Suche in Gesprächen: verworfen (minimiert).");
            return;
        }
        if (_startup.Options is null)
        {
            if (_talksFailedLog.ShouldLog()) Log.Warn($"{LogPrefix}Suche in Gesprächen: ohne gültige Startoptionen nicht gesucht.");
            WithReply(reply => reply.Send(HostMessages.CentralTalks(request, new TalkPage([], 0, null, CentralTalks.FailedError))));
            return;
        }
        var config = Config;
        var projectsDir = _projectsDir;
        WithReply(reply =>
        {
            var search = CancellationTokenSource.CreateLinkedTokenSource(_sessionsLifetime.Token);   // Schließen bricht ab
            _talksSearch = search;
            _ = RunTalksAsync(++_talksTicket, request, config, projectsDir, search, reply);
        });
    }

    /// <summary>Thread-Pool: Orte lesen und suchen; UI-Thread: merken und antworten, nur mit gültigem Ticket. Wirft nie.</summary>
    private async Task RunTalksAsync(int ticket, ArchiveSearchRequest request, CockpitConfig config, string? projectsDir,
                                     CancellationTokenSource search, IBridgeSink reply)
    {
        var clock = Stopwatch.StartNew();
        TalkSearch? result = null;
        string? failure = null;
        try
        {
            var token = search.Token;
            var archiveDefault = _startup.ArchiveDefaultFolder;
            result = await Task.Run(() =>
            {
                var (folders, roots) = ArchivePlaces(config, projectsDir, archiveDefault);
                return CentralTalks.SearchPlaces(folders, roots, request, token);   // gibt die Orte in jedem Ausgang frei
            }, token);
        }
        catch (OperationCanceledException) when (search.IsCancellationRequested)
        {
            // neuere Anfrage, Minimieren oder das Fenster schließt: unten ohne Antwort
        }
        catch (Exception ex)
        {
            failure = ex.GetType().Name;
        }
        finally
        {
            if (ReferenceEquals(_talksSearch, search)) _talksSearch = null;
            search.Dispose();
        }
        try
        {
            if (IsClosed || _closing) return;
            if (ticket != _talksTicket || (result is null && failure is null))
            {
                if (_talksCancelLog.ShouldLog()) Log.Info($"{LogPrefix}Suche in Gesprächen: abgebrochen.");
                return;
            }
            var page = result?.Page ?? new TalkPage([], 0, null, CentralTalks.FailedError);
            LogTalks(result, failure ?? page.Error, clock.ElapsedMilliseconds);
            _talkSessions.Remember(page);   // die Sitzungen der Seite, die die Seite gleich zeigt
            reply.Send(HostMessages.CentralTalks(request, page));
        }
        catch (Exception ex)
        {
            LogFailure("Antwort „Suche in Gesprächen“", ex);   // de: Protokoll
        }
    }

    /// <summary>Feste Zeile je Ausgang (Kopf, „Protokoll“).</summary>
    private void LogTalks(TalkSearch? result, string? error, long milliseconds)
    {
        switch (error)
        {
            case null when result is { } done:
                // ein übersprungener Ort steht als Zahl dahinter (der Vermerk „teilweise“ der Seite).
                var skipped = done.Page.Skipped > 0 ? $" (teilweise, {done.Page.Skipped} übersprungen)" : "";   // de: Protokoll
                if (_talksOkLog.ShouldLog())
                    Log.Info($"{LogPrefix}Suche in Gesprächen: {done.Page.Total} Treffer aus {done.Readable} von {done.Places} Orten in {milliseconds} ms{skipped}.");
                break;
            case CentralTalks.TooShortError:
                if (_talksShortLog.ShouldLog()) Log.Info($"{LogPrefix}Suche in Gesprächen: Begriff zu kurz.");
                break;
            default:
                if (_talksFailedLog.ShouldLog()) Log.Warn($"{LogPrefix}Suche in Gesprächen: gescheitert ({error ?? "unbekannt"}).");
                break;
        }
    }

    // ── Anhalten ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Aus UpdateStages (Aktivieren, Deaktivieren, Minimieren, Wiederherstellen, Schließen): minimiert oder schließend endet
    /// die laufende Suche.</summary>
    private void UpdateTalksStage()
    {
        if (IsClosed || _closing || WindowState == WindowState.Minimized) StopTalks();
    }

    /// <summary>Die laufende Suche abbrechen; ihre Antwort gilt nicht mehr (auch wenn sie schon fertig ist).</summary>
    private void StopTalks()
    {
        _talksTicket++;
        if (_talksSearch is not { } running) return;
        _talksSearch = null;
        running.Cancel();
    }
}
