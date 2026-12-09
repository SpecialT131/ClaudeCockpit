// MainWindow.Previews.cs – Vorschaufenster im Hauptfenster: Ab- und Andocken, Nach-vorn-Holen, Fenster zu, Beenden
// Stand: 2026-12-06
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    // Nur UI-Thread (Kopf).
    private readonly PreviewWindowRegistry _detachedPreviews = new();   // abgedockte Reiter
    private readonly Dictionary<string, PreviewWindow> _previewWindows = new(StringComparer.Ordinal);   // offene Fenster je Kennung
    private WindowPlacement? _sessionPreviewPlacement;   // eigene Lage dieser Sitzung: nur im Prozess, null = keine
    private bool _closingPreviews;                       // gesetzt in ClosePreviewWindows vor dem ersten Close

    /// <summary>Das Cockpit schließt (Kopf): Vorschaufenster werden weder geöffnet noch angedockt.</summary>
    private bool PreviewsClosing => _closingPreviews || _closeState != CloseState.Open || _closed;

    // ── Abdocken ─────────────────────────────────────────────────────────────────────────────────────────────

    void IRouterWindow.UndockPreview(PreviewUndockMessage message)
    {
        try
        {
            var refusal = PreviewWindowRules.UndockRefusal(PreviewsClosing, _detachedPreviews, message.Tab,
                                                           SessionPaths.CheckFilePath(message.Path));
            // „schon abgedockt“ erst nach dem Warten: Dann kommt das Fenster nach vorn, nie bei gehaltener Eingabetaste.
            if (refusal is not null && refusal != PreviewWindowRules.AlreadyDetached)
            {
                RefuseUndock(refusal);
                return;
            }
            // Seite der Hauptseite beim Eingang: Lädt sie während des Wartens neu, zählt die neue wieder ab p1.
            var page = _sink?.PageNumber;
            _ = WaitForEnterThenAsync("Abdocken", "nicht mehr ausgeführt", () => OpenPreviewWindow(message, page)); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Error($"Abdocken nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>
    /// <see cref="WaitForKeyThenAsync"/> mit der Eingabetaste. Wirft nie.
    /// </summary>
    private Task WaitForEnterThenAsync(string name, string notDone, Action after) =>
        WaitForKeyThenAsync(KeyRelease.Enter, name, notDone, after);

    /// <summary>
    /// Wartet auf dem Thread-Pool auf das Loslassen von <paramref name="keys"/> (<see cref="HeldKeys.WaitForRelease"/> mit
    /// <paramref name="name"/>, höchstens KeyRelease.Limit) und stellt <paramref name="after"/> dann auf den Dispatcher –
    /// auch nach einem Fehler beim Warten. Eingabetaste über <see cref="WaitForEnterThenAsync"/>, F6 für die Anzeige claude.ai. Warnungen „‹name›: Warten auf
    /// das Loslassen ‹der Eingabetaste|von F6› gescheitert (‹Typ›).“ bzw. „‹name›: ‹notDone› (‹Typ›).“. Wirft nie.
    /// </summary>
    private async Task WaitForKeyThenAsync(HeldKeyNames keys, string name, string notDone, Action after)
    {
        try
        {
            await Task.Run(() => HeldKeys.WaitForRelease(keys, name, _log)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warn($"{name}: Warten auf das Loslassen {keys.Released} gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(after);
        }
        catch (Exception ex)
        {
            _log.Warn($"{name}: {notDone} ({ex.GetType().Name}).");
        }
    }

    /// <summary>Abdocken nach dem Warten (Kopf): Prüfungen erneut – dazu, ob die Hauptseite noch die von
    /// <paramref name="page"/> ist –, dann Register, Platz, Publisher, Fenster, git, Ereignisse, ShowByHand,
    /// Protokoll, preview-windows. Ein Fehler nimmt den Eintrag zurück und schließt das Fenster; die Hauptseite behält den
    /// Reiter. Wirft nie.</summary>
    private void OpenPreviewWindow(PreviewUndockMessage message, int? page)
    {
        var tab = message.Tab;
        var added = false;
        PreviewWindow? window = null;
        try
        {
            var path = SessionPaths.CheckFilePath(message.Path);
            var samePage = page is { } asked && _sink?.PageNumber == asked;
            if (PreviewWindowRules.UndockRefusal(PreviewsClosing, _detachedPreviews, tab, path, samePage) is { } refusal)
            {
                if (refusal == PreviewWindowRules.AlreadyDetached)
                    DetachedWindow(_detachedPreviews.Contains(tab) ? tab : _detachedPreviews.FindByPath(path))?.BringToFront();
                RefuseUndock(refusal);
                return;
            }
            var preview = _preview ?? throw new InvalidOperationException("Vorschaufenster ohne PreviewService.");
            var entry = new PreviewWindowEntry(tab, path!, message.Kind, message.State);
            if (!_detachedPreviews.TryAdd(entry))
            {
                RefuseUndock(PreviewWindowRules.AlreadyDetached);   // nach UndockRefusal nicht zu erwarten
                return;
            }
            added = true;
            var slot = FreeSlot();
            var mainRect = WindowPosition.FrameBounds(_hwnd) ?? ScreenList.WindowRect(_hwnd) ?? MainWindowRectFallback();
            var (placement, rule) = PreviewWindowPlacement.Choose(
                _sessionPreviewPlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultPreviewWindowPath, _log),
                ScreenList.Query(), mainRect, slot);
            // Je Fenster ein eigener Publisher: Mit dem des Hauptfensters nähme das Fenster dem Tracker die Hinweise,
            // Drosseln und Versionen wären geteilt. Nur mit Cockpit-Hooks.
            var hooks = _startup.Hooks;
            var publisher = hooks is null
                ? null
                : new TrackerPublisher(hooks.Tracker, hooks.HooksActive, () => TimeSpan.FromMilliseconds(Environment.TickCount64),
                                       PublisherScope.PreviewWindow);
            var context = new PreviewWindowContext(_files, preview, _git, hooks?.Tracker, publisher, _log, ShowInMain, DockPreview,
                                                    _folderName, ShowArtifactLinkFromSideWindow);
            var created = new PreviewWindow(entry, slot, _config, placement, context);
            window = created;
            if (_git is { } git)
                created.SendGit(HostMessages.Git(git.Current));   // gemerkt bis zum Handschlag
            created.Closed += (_, _) => OnPreviewWindowClosed(created);
            // Git-Takt: ein aktives Vorschaufenster zählt wie das Hauptfenster.
            created.Activated += (_, _) => PostUpdateGitActive();
            created.Deactivated += (_, _) => PostUpdateGitActive();
            _previewWindows[tab] = created;
            created.ShowByHand();
            _log.Info($"Vorschaufenster {tab} geöffnet: {rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}.");
            SendPreviewWindows();   // erst jetzt löst die Hauptseite den Reiter; wirft nie
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschaufenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
            // Zuerst aus dem Register: Dann schließt Closed den Reiter nicht (PreviewWindowRules.Closed → None).
            if (added)
                _detachedPreviews.Remove(tab);
            if (window is not null)
            {
                if (IsListed(window))
                    _previewWindows.Remove(tab);
                try
                {
                    window.Close();
                }
                catch (Exception closeEx)
                {
                    _log.Warn($"Vorschaufenster nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
        }
    }

    /// <summary>„Abdocken verworfen (‹Grund›).“; bei „Pfad gesperrt“ dazu banner „info“ an die Hauptseite (wie
    /// show-in-main).</summary>
    private void RefuseUndock(string reason)
    {
        if (reason == PreviewWindowRules.PathDenied && !PreviewsClosing && _host.IsPageLoaded && _sink is { } sink)
            sink.Send(HostMessages.Banner("info", HostTexts.PathDenied));
        _log.Info($"Abdocken verworfen ({reason}).");
    }

    /// <summary>Kleinste Platznummer ≥ 0, die kein offenes Vorschaufenster trägt.
    /// Ein angedocktes Fenster, das noch nicht zu ist, zählt mit.</summary>
    private int FreeSlot() => PreviewWindowPlacement.FreeSlot(_previewWindows.Values.Select(w => w.Slot));

    /// <summary>Das offene, nicht angedockte Fenster eines abgedockten Reiters oder null.</summary>
    private PreviewWindow? DetachedWindow(string? tab) =>
        tab is not null && _detachedPreviews.Contains(tab) && _previewWindows.TryGetValue(tab, out var window) && !window.Docked
            ? window
            : null;

    /// <summary>Ist <paramref name="window"/> das Fenster seines Reiters in der Liste? (Ein angedocktes, das noch nicht zu
    /// ist, kann von einem neuen Fenster derselben Kennung ersetzt sein.)</summary>
    private bool IsListed(PreviewWindow window) =>
        _previewWindows.TryGetValue(window.Tab, out var listed) && ReferenceEquals(listed, window);

    /// <summary>preview-windows mit den abgedockten Reitern an die Hauptseite, nur bei geladener Seite und solange das
    /// Cockpit nicht schließt. Wirft nie.</summary>
    private void SendPreviewWindows()
    {
        try
        {
            if (PreviewsClosing || !_host.IsPageLoaded || _sink is not { } sink) return;
            sink.Send(HostMessages.PreviewWindows(_detachedPreviews.Entries));
        }
        catch (Exception ex)
        {
            _log.Error($"preview-windows nicht gesendet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Erneut öffnen und show-in-main ───────────────────────────────────────────────────────────────────────

    void IRouterWindow.RevealDetachedPreview(PreviewRevealRequest request)
    {
        try
        {
            if (PreviewsClosing || DetachedWindow(request.Tab) is null) return;   // unbekannte Kennung: nichts
            _ = WaitForEnterThenAsync("Vorschaufenster", "nicht mehr nach vorn geholt", () => RevealAfterWait(request)); // de: Protokoll
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschaufenster nicht nach vorn geholt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Nach dem Warten (UI-Thread): erneut prüfen (das Cockpit schließt, Fenster zu oder angedockt → nichts),
    /// dann <see cref="PreviewWindow.Reveal"/>. Wirft nie.</summary>
    private void RevealAfterWait(PreviewRevealRequest request)
    {
        try
        {
            if (PreviewsClosing || DetachedWindow(request.Tab) is not { } window) return;
            window.Reveal(request);   // holt nach vorn, merkt es für den nächsten Handschlag
            _log.Info($"Vorschaufenster {window.Tab}: nach vorn geholt (Datei erneut geöffnet).");
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschaufenster nicht nach vorn geholt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>show-in-main: Liegt die geprüfte Datei <paramref name="path"/> in einem Vorschaufenster, nur dieses
    /// nach vorn (mit Zeile, Suche und Sprungmarke; das Hauptfenster bleibt, wo es ist) und true; sonst false.</summary>
    private bool TryRevealDetached(string path, int? line, string? query, string? anchor)
    {
        if (PreviewsClosing || DetachedWindow(_detachedPreviews.FindByPath(path)) is not { } window) return false;
        window.Reveal(new PreviewRevealRequest(window.Tab, null, line, query, anchor, null));
        _log.Info($"Vorschaufenster {window.Tab}: nach vorn geholt (Datei erneut geöffnet).");
        return true;
    }

    // ── Andocken ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>PreviewWindowContext.Dock (UI-Thread, aus dem Router des Fensters über dessen Dispatcher): erst auf dem
    /// Thread-Pool auf das Loslassen der Eingabetaste warten, dann <see cref="DockAfterWait"/>. Wirft nie.</summary>
    private void DockPreview(PreviewWindow window, PreviewViewState state) =>
        _ = WaitForEnterThenAsync("Andocken", "nicht mehr ausgeführt", () => DockAfterWait(window, state)); // de: Protokoll

    /// <summary>
    /// Andocken nach dem Warten: <see cref="PreviewWindowRules.DockRefusal"/> zuerst – das Cockpit
    /// schließt, das Fenster ist zu, schon angedockt oder sein Reiter nicht mehr im Register, die Hauptseite ist nicht
    /// geladen. Sonst aus dem Register, MarkDocked, preview-docked, preview-windows, BringMainToFront, Protokoll und Close
    /// über den Dispatcher – genau einmal je Reiter. Wirft nie.
    /// </summary>
    private void DockAfterWait(PreviewWindow window, PreviewViewState state)
    {
        try
        {
            var tab = window.Tab;
            var open = IsListed(window);
            var pageLoaded = _host.IsPageLoaded && _sink is not null;
            if (PreviewWindowRules.DockRefusal(PreviewsClosing, open, window.Docked, open && _detachedPreviews.Contains(tab), pageLoaded)
                is { } refusal)
            {
                if (refusal == PreviewWindowRules.MainPageNotLoaded)
                    window.Banner("info", HostTexts.PreviewDockUnavailable);
                _log.Info($"Andocken verworfen ({refusal}).");
                return;
            }
            var entry = _detachedPreviews.Remove(tab) ?? window.Entry;
            window.MarkDocked();   // vor allem Senden: ab jetzt verwirft das Fenster alles außer log
            _sink!.Send(HostMessages.PreviewDocked(entry with { State = state }));
            SendPreviewWindows();
            BringMainToFront();    // aktiviert das Hauptfenster; den Fokus legt FocusAfterActivation, die Seite in die Vorschau
            _log.Info($"Vorschaufenster {tab} angedockt.");
            _ = Dispatcher.BeginInvoke(new Action(() => CloseDockedPreview(window)));
        }
        catch (Exception ex)
        {
            _log.Error($"Andocken fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Das angedockte Fenster schließen (Dispatcher, nach DockAfterWait). Wirft nie.</summary>
    private void CloseDockedPreview(PreviewWindow window)
    {
        try
        {
            window.Close();
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschaufenster {window.Tab} nach dem Andocken nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Fenster zu und Beenden ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Closed eines Vorschaufensters (Kopf): aus der Liste, eigene Lage dieser Sitzung, dann nach
    /// <see cref="PreviewWindowRules.Closed"/> Reiter zu, „mit dem Cockpit geschlossen“ oder nichts; danach
    /// PostUpdateGitActive. Wirft nie.</summary>
    private void OnPreviewWindowClosed(PreviewWindow window)
    {
        try
        {
            var tab = window.Tab;
            var listed = IsListed(window);
            if (listed)
                _previewWindows.Remove(tab);
            if (!PreviewsClosing && window.ClosedPlacement is { } placement && !window.ClosedAfterError)
                _sessionPreviewPlacement = placement;
            // Schloss das Fenster nach einem eigenen Fehler vor seinem ersten Handschlag
            // (WebView2 nicht eingerichtet), geht der Reiter an eine geladene Hauptseite zurück, statt ganz zu schließen.
            var mainPageLoaded = !PreviewsClosing && _host.IsPageLoaded && _sink is not null;
            switch (PreviewWindowRules.Closed(_closingPreviews, window.Docked, listed && _detachedPreviews.Contains(tab),
                                              window.FailedBeforeReady, mainPageLoaded))
            {
                case PreviewWindowClosedAction.DockBack:
                    // Wie beim Andocken, aber mit dem Zustand vom Abdocken (die Seite hat nie etwas anderes gezeigt) und ohne
                    // BringMainToFront: Das Fenster war eben erst aufgegangen, Windows aktiviert beim Schließen das darunter.
                    var entry = _detachedPreviews.Remove(tab) ?? window.Entry;
                    _sink!.Send(HostMessages.PreviewDocked(entry));
                    SendPreviewWindows();
                    _log.Info($"Vorschaufenster {tab} nach einem Fehler beim Einrichten angedockt (Reiter bleibt offen).");
                    break;
                case PreviewWindowClosedAction.CloseTab:
                    _detachedPreviews.Remove(tab);
                    _preview?.Close(tab);   // genau hier und nur hier
                    SendPreviewWindows();
                    _log.Info($"Vorschaufenster {tab} geschlossen (Reiter zu).");
                    break;
                case PreviewWindowClosedAction.WithCockpit:
                    _detachedPreviews.Remove(tab);   // kein PreviewService.Close (Dispose in OnClosed), kein preview-windows
                    _log.Info($"Vorschaufenster {tab} mit dem Cockpit geschlossen.");
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error($"Vorschaufenster: Abmelden nach dem Schließen gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
        PostUpdateGitActive();
    }

    /// <summary>Beenden (OnClosing, direkt nach CloseArchiveWindow): Merker vor dem ersten Close, dann jedes
    /// Vorschaufenster schließen. Wirft nie.</summary>
    private void ClosePreviewWindows()
    {
        _closingPreviews = true;
        ForEachPreviewWindow("Schließen beim Beenden", window => window.Close()); // de: Protokoll
    }

    /// <summary>Für jedes offene Vorschaufenster (Kopie der Liste: Close ändert sie), je Fenster ein eigener try; ein Fehler
    /// nur ins Protokoll (Kennung, Typ, Aufrufliste). Wirft nie.</summary>
    private void ForEachPreviewWindow(string what, Action<PreviewWindow> action)
    {
        if (_previewWindows.Count == 0) return;
        foreach (var window in _previewWindows.Values.ToList())
        {
            try
            {
                action(window);
            }
            catch (Exception ex)
            {
                _log.Error($"Vorschaufenster {window.Tab}: {what} fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            }
        }
    }

    /// <summary>Ist ein Vorschaufenster aktiv?</summary>
    private bool AnyPreviewWindowActive => _previewWindows.Values.Any(w => w.IsActive);
}
