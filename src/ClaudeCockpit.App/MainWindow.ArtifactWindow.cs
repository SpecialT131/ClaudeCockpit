// MainWindow.ArtifactWindow.cs – Anzeige claude.ai abdocken und andocken: Fenster der Anzeige öffnen, nach vorn holen,
//                                schließen, Beenden
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    // Nur UI-Thread (Kopf).
    private ArtifactWindow? _artifactWindow;                // höchstens eines je Cockpit, offen nur abgedockt
    private WindowPlacement? _sessionArtifactPlacement;     // eigene Lage dieser Sitzung: nur im Prozess, null = keine
    private bool _closingArtifactWindow;                    // gesetzt in CloseArtifactViewForExit vor dem ersten Close

    /// <summary>Das Fenster der Anzeige ist offen.</summary>
    private bool ArtifactWindowOpen => _artifactWindow is { IsOpen: true };

    /// <summary>Die Hauptseite steht und kann die Anzeige in der Schublade zeigen (Andocken, DockBack).</summary>
    private bool ArtifactMainPageReady =>
        !ArtifactViewClosing && !_rebuilding && !_recoveryFailed && _host.IsPageLoaded && _sink is not null;

    // ── Abdocken ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>„⧉ Abdocken“ (Kopf): erst nach dem Loslassen der Eingabetaste. Wirft nie.</summary>
    private void UndockArtifactView()
    {
        if (ArtifactViewClosing)
        {
            _log.Info($"Anzeige claude.ai: Abdocken verworfen ({PreviewWindowRules.CockpitClosing}).");
            return;
        }
        _ = WaitForEnterThenAsync(ArtifactKeyWait, "Abdocken nicht mehr ausgeführt", UndockArtifactViewAfterWait); // de: Protokoll
    }

    /// <summary>Abdocken nach dem Warten (Kopf): ArtifactWindowRules.Undock, dann Fenster öffnen und dort laden. Wirft nie.</summary>
    private void UndockArtifactViewAfterWait()
    {
        try
        {
            var decision = ArtifactWindowRules.Undock(ArtifactViewClosing, _artifactSigningOut, _artifactSession.Status,
                                                      ArtifactWindowOpen);
            if (decision.Step == ArtifactUndockStep.Refuse)
            {
                _log.Info($"Anzeige claude.ai: Abdocken verworfen ({decision.Reason}).");
                return;
            }
            if (decision.Step == ArtifactUndockStep.BringToFront)
            {
                _artifactWindow?.BringToFront();
                _log.Info("Anzeige claude.ai: Fenster nach vorn geholt.");
                return;
            }
            var before = _artifactSession.Status;
            if (!_artifactSession.Undock())
            {
                _log.Info($"Anzeige claude.ai: Abdocken verworfen ({ArtifactWindowRules.NothingShown}).");   // nach der Regel nicht zu erwarten
                return;
            }
            ReleaseCurrentTarget();   // das angedockte Steuerelement
            if (OpenArtifactWindow() is null)
            {
                // Ohne Fenster keine Anzeige ohne Ort: zurück in die Schublade.
                _artifactSession.Dock();
                LoadIntoCurrentTarget();
                ArtifactStateChanged(before);
                return;
            }
            LoadIntoCurrentTarget();
            _log.Info("Anzeige claude.ai: abgedockt.");
            ArtifactStateChanged(before);
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Abdocken gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Neues Fenster der Anzeige (Kopf): Platz, Zusammenhang, Ereignisse, ShowByHand, Protokoll; null bei einem
    /// Fehler (das halb angelegte Fenster ist dann abgemeldet und zu). Wirft nie.</summary>
    private ArtifactWindow? OpenArtifactWindow()
    {
        ArtifactWindow? created = null;
        try
        {
            var mainRect = WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var (placement, rule) = ArtifactWindowPlacement.Choose(
                _sessionArtifactPlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultArtifactWindowPath, _log),
                ScreenList.Query(), mainRect);
            var context = new ArtifactWindowContext(
                _log, () => _artifactSession.Status, () => ArtifactViewHandle,
                Dock: window => FromArtifactWindow(window, "artifact-view-dock", DockArtifactView),
                Browser: (window, reply) => FromArtifactWindow(window, "artifact-view-browser", () => OpenArtifactInBrowser(reply)),
                Reload: window => FromArtifactWindow(window, "artifact-view-reload", ReloadArtifactView),
                Consent: window => FromArtifactWindow(window, "artifact-view-consent", ConsentArtifactView),
                Folder: _folderName,
                PlacementPath: WindowPlacementStore.DefaultArtifactWindowPath);
            created = new ArtifactWindow(_config, placement, context);
            var opened = created;
            created.Closing += (_, _) => OnArtifactWindowClosing(opened);
            created.Closed += (_, _) => OnArtifactWindowClosed(opened);
            _artifactWindow = created;
            created.ShowByHand();   // aktiviert; den Fokus legt FocusAfterActivation des Fensters (Kopf, nie die Anzeige weg)
            _log.Info($"Fenster der Anzeige claude.ai geöffnet: {rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}.");
            return created;
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster der Anzeige claude.ai nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            if (created is not null)
            {
                if (ReferenceEquals(_artifactWindow, created))
                    _artifactWindow = null;   // zuerst abmelden: Closed tut dann nichts an der Anzeige
                try
                {
                    created.Close();
                }
                catch (Exception closeEx)
                {
                    _log.Warn($"Fenster der Anzeige claude.ai nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
            return null;
        }
    }

    /// <summary>Rückruf des Fensters (Kopf): nur vom aktuellen, offenen Fenster, sonst je Typ eine Zeile. Wirft nie.</summary>
    private void FromArtifactWindow(ArtifactWindow window, string type, Action action)
    {
        try
        {
            if (!ReferenceEquals(_artifactWindow, window) || !window.IsOpen)
            {
                _log.Info($"Anzeige claude.ai: „{type}“ aus einem geschlossenen Fenster verworfen.");
                return;
            }
            action();
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: „{type}“ aus dem Fenster nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Andocken ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>„⇤ Andocken“ (Hauptseite oder Fenster; Kopf): erst nach dem Loslassen der Eingabetaste. Wirft nie.</summary>
    private void DockArtifactView()
    {
        if (ArtifactViewClosing)
        {
            _log.Info($"Anzeige claude.ai: Andocken verworfen ({PreviewWindowRules.CockpitClosing}).");
            return;
        }
        _ = WaitForEnterThenAsync(ArtifactKeyWait, "Andocken nicht mehr ausgeführt", DockArtifactViewAfterWait); // de: Protokoll
    }

    /// <summary>Andocken nach dem Warten (Kopf): DockRefusal, dann Dock() vor dem Schließen des Fensters, in der Schublade
    /// laden. Genau ein Ausgang auch bei einem Doppelklick. Wirft nie.</summary>
    private void DockArtifactViewAfterWait()
    {
        try
        {
            if (ArtifactWindowRules.DockRefusal(ArtifactViewClosing, _artifactSigningOut, _artifactSession.Status.Detached,
                                                ArtifactMainPageReady) is { } refusal)
            {
                if (ArtifactWindowRules.DockRefusalNotice(refusal) is { } notice)
                    _artifactWindow?.Banner("info", notice);   // wie Vorschau- und Nutzungsfenster; wirft nie
                _log.Info($"Anzeige claude.ai: Andocken verworfen ({refusal}).");
                return;
            }
            var before = _artifactSession.Status;
            _artifactSession.Dock();   // vor dem Schließen des Fensters: WindowClosed bleibt ohne Wirkung
            ReleaseCurrentTarget();    // das Steuerelement im Fenster
            CloseArtifactWindow();
            LoadIntoCurrentTarget();   // in der Schublade neu
            _log.Info("Anzeige claude.ai: angedockt.");
            ArtifactStateChanged(before);
            if (!IsActive)
                BringMainToFront();   // aktiviert; den Fokus legt FocusAfterActivation
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Andocken gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Nach vorn, schließen ─────────────────────────────────────────────────────────────────────────────────

    /// <summary>Abgedockt: das Fenster nach dem Loslassen der Eingabetaste nach vorn (Kopf, „Nach vorn“). Wirft nie.</summary>
    private void BringArtifactWindowToFront() =>
        _ = WaitForEnterThenAsync(ArtifactKeyWait, "Fenster nicht nach vorn geholt", () => // de: Protokoll
        {
            if (ArtifactViewClosing || !_artifactSession.Status.Detached || _artifactWindow is not { IsOpen: true } window) return;
            window.BringToFront();   // wirft nie (ein Fehler schließt nur das Fenster)
        });

    /// <summary>Das Fenster schließen, ohne dass sein Closed etwas an der Anzeige tut: erst abmelden, dann Close (Kopf). Für
    /// Andocken, Einstellung aus und Abmelden – die Anzeige ist dann schon angedockt bzw. zu. Wirft nie.</summary>
    private void CloseArtifactWindow()
    {
        if (_artifactWindow is not { } window) return;
        _artifactWindow = null;
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster der Anzeige claude.ai nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Closing des Fensters: das Steuerelement freigeben, wenn es dort liegt – vor dem Abbau seines Fensters. Der
    /// Rahmen bricht das Schließen nie ab. Wirft nie.</summary>
    private void OnArtifactWindowClosing(ArtifactWindow window)
    {
        try
        {
            if (ReferenceEquals(_artifactControlWindow, window))
                ReleaseCurrentTarget();
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Steuerelement beim Schließen des Fensters nicht freigegeben ({ex.GetType().Name}).");
        }
    }

    /// <summary>Closed des Fensters (Kopf): abmelden, eigene Lage dieser Sitzung, dann ArtifactWindowRules.Closed. Wirft nie.</summary>
    private void OnArtifactWindowClosed(ArtifactWindow window)
    {
        try
        {
            var listed = ReferenceEquals(_artifactWindow, window);
            if (listed)
                _artifactWindow = null;
            if (ReferenceEquals(_artifactControlWindow, window))
                ReleaseCurrentTarget();   // normal schon in Closing
            var closing = _closingArtifactWindow || ArtifactViewClosing;
            if (!closing && window.ClosedPlacement is { } placement && !window.ClosedAfterError)
                _sessionArtifactPlacement = placement;
            var before = _artifactSession.Status;
            switch (ArtifactWindowRules.Closed(closing, listed, before.Detached, window.FailedBeforeReady, ArtifactMainPageReady))
            {
                case PreviewWindowClosedAction.WithCockpit:
                    _log.Info("Anzeige claude.ai: Fenster mit dem Cockpit geschlossen.");
                    break;
                case PreviewWindowClosedAction.DockBack:
                    _artifactSession.Dock();
                    LoadIntoCurrentTarget();
                    _log.Info("Anzeige claude.ai: Fenster nach einem Fehler geschlossen; angedockt.");
                    ArtifactStateChanged(before);
                    break;
                case PreviewWindowClosedAction.CloseTab:
                    _artifactSession.WindowClosed();   // Anzeige zu
                    ArtifactStateChanged(before);      // „Anzeige claude.ai: geschlossen.“
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Abmelden nach dem Schließen des Fensters gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }
}
