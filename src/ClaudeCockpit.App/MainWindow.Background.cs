// MainWindow.Background.cs – Schließen mit Hintergrund-Sitzungen: Frage in der Hauptseite, Antwort, claude stop
// Stand: 2026-12-17
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private enum BackgroundAsk
    {
        None,    // keine Frage offen
        Asking,  // claude agents läuft bzw. close-background ist an der Seite
        Keep,    // „Weiterlaufen lassen“ (auch ohne Dialog): der heutige Weg des Schließens
        Stop,    // „Stoppen“: der heutige Weg, danach claude stop je Kennung
    }

    // Nur UI-Thread (Kopf).
    private BackgroundAsk _backgroundAsk;
    private int _backgroundRequest;                          // Nummer der letzten Frage an die Seite
    private long? _backgroundShownAt;                        // Environment.TickCount64 beim Senden; null = nichts an der Seite
    private IReadOnlyList<CloseItem> _backgroundItems = [];  // Zeilen der offenen Frage
    private bool _backgroundCanStop;                         // die offene Frage bietet „Stoppen“ an
    private IReadOnlyList<string> _backgroundStopIds = [];   // nach „Stoppen“: Kennungen für claude stop
    private bool _sessionEnding;                             // Application.SessionEnding: Windows meldet sich ab bzw. fährt herunter
    private ClaudeCliRunner? _claudeCli;
    private readonly CancellationTokenSource _cliLifetime = new();   // OnClosed bricht laufende Aufrufe ab (Prozessbaum)

    private ClaudeCliRunner ClaudeCli => _claudeCli ??= new ClaudeCliRunner(_startup.Claude, _startup.WorkingDirectory, _log);

    /// <summary>Die Hauptseite kann den Dialog zeigen (geladen, Senke da, keine Ersatzanzeige).</summary>
    private bool BackgroundPageReady => _host.IsPageLoaded && _sink is not null && !_recoveryFailed;

    /// <summary>Seit wann die offene Frage an der Seite ist; null = noch keine (claude agents läuft) bzw. keine Frage.</summary>
    private TimeSpan? BackgroundShownFor =>
        _backgroundShownAt is { } at ? TimeSpan.FromMilliseconds(Environment.TickCount64 - at) : null;

    /// <summary>Windows beendet die Sitzung (Abmelden, Herunterfahren): kein Dialog beim Schließen. WPF
    /// ruft danach selbst Shutdown auf. Im Konstruktor abonniert, in <see cref="StopClaudeCli"/> abgemeldet.</summary>
    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        _sessionEnding = true;
        _log.Info($"Windows beendet die Sitzung ({e.ReasonSessionEnding}): beim Schließen keine Frage nach Hintergrund-Sitzungen.");
    }

    /// <summary>
    /// Ganz am Anfang von <see cref="OnClosing"/> (Kopf): true = dieses Schließen ist angehalten (<c>e.Cancel</c> gesetzt),
    /// OnClosing endet sofort; false = der heutige Weg. Wirft nie (im Zweifel false mit <c>e.Cancel</c> false).
    /// </summary>
    private bool HoldCloseForBackground(CancelEventArgs e)
    {
        try
        {
            if (_closeState != CloseState.Open) return false;
            switch (_backgroundAsk)
            {
                case BackgroundAsk.Keep:
                case BackgroundAsk.Stop:
                    return false;
                case BackgroundAsk.Asking:
                    if (_sessionEnding || App.ShutdownRequested || _updateClosing)
                    {
                        EndBackgroundQuestion(BackgroundAsk.Keep);
                        _log.Info("Schließen: Windows bzw. das Cockpit beendet sich während der Frage; die Hintergrund-Sitzungen laufen weiter.");
                        return false;
                    }
                    if (BackgroundClose.RepeatedCloseKeeps(BackgroundShownFor))
                    {
                        var open = _backgroundItems.Count;
                        EndBackgroundQuestion(BackgroundAsk.Keep);
                        _log.Info($"Schließen erneut während der Frage: Hintergrund-Sitzungen laufen weiter: {open}.");
                        return false;
                    }
                    e.Cancel = true;   // ein weiteres Schließen während der Frage tut nichts
                    return true;
            }

            IReadOnlyList<BackgroundCandidate> seen = _startup.Hooks is { } hooks ? hooks.Tracker.BackgroundCandidates() : [];
            if (seen.Count == 0) return false;   // Abnahme 6.3, Punkt 4: kein Aufruf von claude agents
            var context = new BackgroundCloseContext(seen.Count, IsVisible, _sessionEnding, App.ShutdownRequested || _updateClosing, BackgroundPageReady);
            if (!BackgroundClose.ShouldAsk(context))
            {
                _log.Info($"Schließen: {seen.Count} Hintergrund-Sitzung(en) gesehen, kein Dialog ({NoAskReason(context)}); sie laufen weiter.");
                return false;
            }
            e.Cancel = true;
            _backgroundAsk = BackgroundAsk.Asking;
            _backgroundShownAt = null;
            _ = AskBackgroundAsync(seen);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Frage nach Hintergrund-Sitzungen nicht gestellt: {ex.GetType().Name}\n{ex.StackTrace}");
            EndBackgroundQuestion(BackgroundAsk.Keep);
            e.Cancel = false;
            return false;
        }
    }

    /// <summary>
    /// Ob ein Schließen jetzt bei der Frage nach Hintergrund-Sitzungen anhielte – dieselben Bedingungen wie
    /// <see cref="HoldCloseForBackground"/>, ohne etwas zu ändern: eine Frage ist offen, oder keine ist beantwortet, das
    /// Cockpit hat Hintergrund-Sitzungen gesehen und <see cref="BackgroundClose.ShouldAsk"/> gilt. Für <c>close</c> aus der
    /// Zentrale. Wirft nie.
    /// </summary>
    private bool CloseWouldAskForBackground()
    {
        try
        {
            if (_closeState != CloseState.Open) return false;
            if (_backgroundAsk == BackgroundAsk.Asking) return true;
            if (_backgroundAsk != BackgroundAsk.None) return false;
            var seen = _startup.Hooks is { } hooks ? hooks.Tracker.BackgroundCandidates().Count : 0;
            return seen > 0 && BackgroundClose.ShouldAsk(
                new BackgroundCloseContext(seen, IsVisible, _sessionEnding, App.ShutdownRequested || _updateClosing, BackgroundPageReady));
        }
        catch (Exception ex)
        {
            _log.Warn($"Frage nach Hintergrund-Sitzungen: Vorprüfung gescheitert ({ex.GetType().Name}).");
            return false;
        }
    }

    private static string NoAskReason(BackgroundCloseContext c) =>
        c.SessionEnding ? "Windows beendet die Sitzung" // de: Protokoll
        : c.AppShuttingDown ? "das Cockpit beendet sich" // de: Protokoll
        : !c.WindowVisible ? "Fenster nicht sichtbar" // de: Protokoll
        : "Seite nicht geladen"; // de: Protokoll

    /// <summary>
    /// Liste abgleichen und fragen (Kopf, „AskBackgroundAsync“). Nur UI-Thread (die Fortsetzung nach dem Lauf kommt dorthin
    /// zurück); wirft nie.
    /// </summary>
    private async Task AskBackgroundAsync(IReadOnlyList<BackgroundCandidate> seen)
    {
        try
        {
            var listed = await ListBackgroundAsync();
            if (_closed || _backgroundAsk != BackgroundAsk.Asking) return;   // inzwischen beendet (Abmelden, Shutdown)
            var items = BackgroundClose.Filter(seen, listed);
            var noDialog = items.Count == 0 ? "" : !IsVisible ? "Fenster nicht sichtbar" : !BackgroundPageReady ? "Seite nicht geladen" : null; // de: Protokoll
            if (noDialog is not null)
            {
                EndBackgroundQuestion(BackgroundAsk.Keep);
                _log.Info(items.Count == 0
                    ? $"Schließen: {seen.Count} Hintergrund-Sitzung(en) gesehen, keine im Dialog." // de: Protokoll
                    : $"Schließen: {seen.Count} Hintergrund-Sitzung(en) gesehen, keine im Dialog ({noDialog}; {items.Count} laufen weiter)."); // de: Protokoll
                CloseLater();
                return;
            }

            if (WindowState == WindowState.Minimized)
                WindowState = _restoreState;   // minimiert zählt als sichtbar, das Fenster kommt für den Dialog zurück
            Activate();
            _backgroundRequest++;
            _backgroundItems = items;
            _backgroundCanStop = ClaudeCli.Available && BackgroundClose.HasStoppable(items);
            _backgroundShownAt = Environment.TickCount64;
            _sink!.Send(HostMessages.CloseBackground(_backgroundRequest, items, _backgroundCanStop));
            _log.Info($"Schließen: Frage nach {items.Count} Hintergrund-Sitzung(en) an die Seite (Anfrage {_backgroundRequest}"
                + (_backgroundCanStop ? ")." : ", ohne Stoppen).")); // de: Protokoll
        }
        catch (OperationCanceledException) when (_closed)
        {
            // Fenster inzwischen zu (Abmelden, Shutdown): der Aufruf ist abgebrochen, sein Prozessbaum beendet.
        }
        catch (Exception ex)
        {
            _log.Error($"Frage nach Hintergrund-Sitzungen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
            if (!_closed && _backgroundAsk == BackgroundAsk.Asking)
            {
                EndBackgroundQuestion(BackgroundAsk.Keep);   // im Zweifel der Standard: schließen, die Sitzungen laufen weiter
                CloseLater();
            }
        }
    }

    /// <summary><c>claude agents --json</c> (Kopf); null = die eigene Liste gilt. Wirft nur
    /// <see cref="OperationCanceledException"/> (Fenster geschlossen).</summary>
    private async Task<IReadOnlyList<ClaudeAgentEntry>?> ListBackgroundAsync()
    {
        var cli = ClaudeCli;
        if (!cli.Available)
        {
            _log.Info("claude agents --json nicht aufgerufen (Claude nur über cmd.exe oder nicht gefunden); die eigene Liste gilt.");
            return null;
        }
        var watch = Stopwatch.StartNew();
        var run = await cli.RunAsync(ClaudeCliArgs.AgentsJson, ClaudeCliArgs.AgentsTimeout, _cliLifetime.Token);
        var listed = run.Ok ? ClaudeAgentsList.Parse(run.StdOut) : null;
        if (listed is not null)
            _log.Info($"claude agents --json: {listed.Count} Einträge in {watch.ElapsedMilliseconds} ms.");
        else
            _log.Info($"claude agents --json gescheitert ({ClaudeCliRunner.Describe(run, ClaudeCliArgs.AgentsTimeout)}"
                + (run.Ok ? ", keine JSON-Liste" : "") + "); die eigene Liste gilt."); // de: Protokoll
        return listed;
    }

    void IRouterWindow.CloseBackgroundChosen(int request, string choice)
    {
        try
        {
            if (_closed || _closeState != CloseState.Open || _backgroundAsk != BackgroundAsk.Asking
                || _backgroundShownAt is null || request != _backgroundRequest)
            {
                _log.Info("Antwort auf close-background verworfen.");
                return;
            }
            var items = _backgroundItems;
            if (choice == CloseBackgroundChoices.Cancel)
            {
                EndBackgroundQuestion(BackgroundAsk.None);
                _log.Info("Schließen abgebrochen (Hintergrund-Sitzungen).");
                return;
            }
            if (choice == CloseBackgroundChoices.Stop && _backgroundCanStop)
            {
                var ids = BackgroundClose.StopIds(items);
                EndBackgroundQuestion(BackgroundAsk.Stop);
                _backgroundStopIds = ids;
                var without = items.Count(i => !HookOrigin.IsValidJobId(i.JobId));
                _log.Info($"Hintergrund-Sitzungen werden nach dem Ausblenden gestoppt: {ids.Count}"
                    + (without > 0 ? $"; {without} ohne Kurzkennung laufen weiter." : "."));
                CloseLater();
                return;
            }
            if (choice == CloseBackgroundChoices.Stop)
                _log.Warn("Antwort „stop“ ohne angebotenes Stoppen; die Hintergrund-Sitzungen laufen weiter.");
            EndBackgroundQuestion(BackgroundAsk.Keep);
            _log.Info($"Hintergrund-Sitzungen laufen weiter: {items.Count}.");
            CloseLater();
        }
        catch (Exception ex)
        {
            _log.Error($"Antwort auf close-background nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Neuladen der Hauptseite (WebViewHost.PageUnloading, abonniert in SubscribeHost) bzw. Abbau der Anzeige
    /// (ReleaseDisplay): Eine Frage an der alten Seite gilt als „Abbrechen“ (Kopf). Eine Frage, deren claude agents noch
    /// läuft, bleibt; sie prüft danach selbst, ob die Seite geladen ist. Wirft nie.</summary>
    private void AbandonBackgroundQuestion(string reason)
    {
        if (_backgroundAsk != BackgroundAsk.Asking || _backgroundShownAt is null) return;
        EndBackgroundQuestion(BackgroundAsk.None);
        _log.Info($"Schließen abgebrochen (Hintergrund-Sitzungen): {reason}.");
    }

    private void OnPageUnloadingDuringQuestion() => AbandonBackgroundQuestion("Seite neu geladen");

    /// <summary>Frage beenden: neuer Merker, nichts mehr an der Seite.</summary>
    private void EndBackgroundQuestion(BackgroundAsk next)
    {
        _backgroundAsk = next;
        _backgroundShownAt = null;
        _backgroundItems = [];
        _backgroundCanStop = false;
    }

    /// <summary>Nach „Stoppen“ mit mindestens einer Kennung: true, und OnClosing ruft <see cref="StopBackgroundAsync"/> bei
    /// ausgeblendetem Fenster.</summary>
    private bool BackgroundStopPending => _backgroundAsk == BackgroundAsk.Stop && _backgroundStopIds.Count > 0;

    /// <summary>
    /// claude stop je Kennung, nacheinander (je höchstens <see cref="ClaudeCliArgs.StopTimeout"/>), aus OnClosing bei
    /// ausgeblendetem Fenster (Kopf, „Stoppen“). Nur UI-Thread; wirft nie.
    /// </summary>
    private async Task StopBackgroundAsync()
    {
        var ids = _backgroundStopIds;
        _backgroundStopIds = [];
        foreach (var id in ids)
        {
            try
            {
                var run = await ClaudeCli.RunAsync(ClaudeCliArgs.Stop(id), ClaudeCliArgs.StopTimeout, _cliLifetime.Token);
                if (run.Ok)
                    _log.Info($"Hintergrund-Sitzung {id} gestoppt.");
                else
                    _log.Warn($"Hintergrund-Sitzung {id} nicht gestoppt ({ClaudeCliRunner.Describe(run, ClaudeCliArgs.StopTimeout)}).");
            }
            catch (OperationCanceledException)
            {
                _log.Warn("Hintergrund-Sitzungen: Stoppen abgebrochen (Fenster geschlossen).");
                return;
            }
            catch (Exception ex)
            {
                _log.Error($"Hintergrund-Sitzung {id} nicht gestoppt: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }
    }

    /// <summary>Close() über den Dispatcher (nie im Ereignis selbst; Muster IRouterWindow.CloseWindow).</summary>
    private void CloseLater() =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_closed) Close();
        }));

    /// <summary>Aus OnClosed: SessionEnding ab, laufende Aufrufe des CLI abbrechen (beendet ihren Prozessbaum). Wirft nie.</summary>
    private void StopClaudeCli()
    {
        try
        {
            if (Application.Current is { } app)
                app.SessionEnding -= OnSessionEnding;
            _cliLifetime.Cancel();
        }
        catch (Exception ex)
        {
            _log.Warn($"Aufrufe des Claude-CLI nicht abgebrochen ({ex.GetType().Name}).");
        }
    }
}
