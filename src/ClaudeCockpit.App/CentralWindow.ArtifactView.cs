// CentralWindow.ArtifactView.cs – Anzeige claude.ai der Zentrale: eigenes Fenster (immer abgedockt, ohne Andocken) mit Reitern,
//                                 je geladenem Reiter ein Steuerelement, Anzeigen aus dem Bereich „Artefakte“ und aus Links,
//                                 Lebenszyklus
// Zweck: Statt genau eines
//        Steuerelements hält die Zentrale je geladenem Reiter eines, gesteuert vom Modell ArtifactTabs (Core). Diese Datei hat das
//        Fenster, die Steuerelemente samt ArtifactViewHost, ihre Ereignisse, Sichtbarkeit und Speicherziel; die Abläufe der Reiter
//        (Öffnen, Bedienen, Datei, Frist, Befehle 13 und 14, Fokus) stehen in CentralWindow.ArtifactTabs.cs. Die Umgebung legt nur
//        ArtifactViewHost über ArtifactViewEnvironment an – ohne Optionen, mit dem Leeren der WEBVIEW2_*-Variablen, mit derselben
//        Prüfung ArtifactViewGuard wie im Cockpit. Alle Reiter teilen diese Umgebung.
//        Datenordner: --cockpit-artifact-view-data (LaunchOptions.ArtifactViewData, nur echt unter dem Temp-Ordner, von
//        HandoffArguments an jedes Kind weitergegeben), sonst ArtifactViewEnvironment.DefaultFolder – dieselbe Stelle wie im Cockpit.
// Stand: 2026-12-07
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Files;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Texts;
using ClaudeCockpit.Core.Windowing;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private const string ArtifactLine = "Anzeige claude.ai: ";            // nach LogPrefix: „Zentrale: Anzeige claude.ai: …“   // de: Protokoll
    private const string ArtifactKeyWait = "Zentrale: Anzeige claude.ai";  // fester Name der Zeilen von HeldKeys   // de: Protokoll
    private static string CentralArtifactFolder => WindowTexts.Current.Hub;   // Titel „claude.ai – Zentrale – Claude Cockpit“ (englisch „Hub“)

    /// <summary>Stand für den Zusammenhang des Fensters; mit Reitern ungenutzt.</summary>
    private static readonly ArtifactViewStatus UnusedViewStatus = new(ArtifactViewPhase.Closed, null, null, Detached: true, null);

    /// <summary>Ein Steuerelement eines Reiters: WPF-WebView2, sein Host, das Fenster, in dem es liegt, und ob InitializeAsync
    /// bestanden ist (Laden geht).</summary>
    private sealed class TabView(WebView2 control, ArtifactViewHost host, ArtifactWindow window)
    {
        public WebView2 Control { get; } = control;
        public ArtifactViewHost Host { get; } = host;
        public ArtifactWindow Window { get; } = window;
        public bool Ready { get; set; }
    }

    // Nur UI-Thread (Kopf).
    private readonly ArtifactTabs _tabs = new ArtifactTabs();                      // Reiter-Modell
    private readonly ArtifactTabSlots<TabView> _tabViews = new ArtifactTabSlots<TabView>();   // je geladenem Reiter eines
    private ArtifactWindow? _artifactWindow;              // höchstens eines; der einzige Ort der Anzeige
    private WindowPlacement? _sessionArtifactPlacement;   // eigene Lage dieser Sitzung: nur im Prozess, null = keine

    /// <summary>Die Zentrale schließt (Kopf): nichts wird mehr geöffnet oder geladen.</summary>
    private bool ArtifactViewClosing => IsClosed || _closing || _closingSideWindows;

    /// <summary>Datenordner der Anzeige: Prüf-Option, sonst der Standardordner.</summary>
    private string ArtifactViewData => _startup.Options?.ArtifactViewData ?? ArtifactViewEnvironment.DefaultFolder;

    /// <summary>Fenster des sichtbaren Steuerelements des vorderen Reiters; 0 ohne (Fokus beim Aktivieren, Rahmen).</summary>
    private nint FrontTabHandle =>
        _tabs.Front is { } front && _tabViews.Get(front) is { } view && ArtifactTabLayout.Visible(true, PhaseOf(front))
            ? view.Host.Handle
            : 0;

    /// <summary>Warum gerade nichts angezeigt wird (fester Text für das Protokoll), null = es geht.</summary>
    private string? ArtifactOpenRefusal() =>
        ArtifactViewClosing ? "die Zentrale schließt"   // de: Protokoll
        : !Config.ArtifactsInApp ? "Einstellung aus"   // de: Protokoll
        : _signingOut ? "Abmelden läuft"   // de: Protokoll
        : null;

    /// <summary>Zustand des Reiters; NotLoaded, wenn es ihn nicht gibt.</summary>
    private ArtifactTabPhase PhaseOf(string key) =>
        _tabs.View.Tabs.FirstOrDefault(t => t.Key == key)?.Phase ?? ArtifactTabPhase.NotLoaded;

    // ── Anzeigen und Links ──────────────────────────────────────────────────────────────────────────────

    /// <summary>artifact-view-open der Seite („Anzeigen“, Eingabe, Doppelklick; Kopf, „Anzeigen“). Wirft nie.</summary>
    internal void OpenArtifactInView(string key)
    {
        try
        {
            if (ArtifactOpenRefusal() is { } refusal)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}Öffnen verworfen ({refusal}).");
                return;
            }
            AfterKeysReleased("Anzeigen nicht mehr ausgeführt", () => OpenArtifactInViewAfterWait(key));   // de: Protokoll
        }
        catch (Exception ex)
        {
            LogFailure("Anzeigen eines Artefakts", ex);
        }
    }

    /// <summary>Anzeigen nach dem Loslassen der Tasten (Kopf): Ablehnung erneut, Eintrag nur aus der Tabelle der Übersicht.</summary>
    private void OpenArtifactInViewAfterWait(string key)
    {
        if (ArtifactOpenRefusal() is { } refusal)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Öffnen verworfen ({refusal}).");
            return;
        }
        switch (_catalog?.Lookup(key))
        {
            case null:
                Log.Info($"{LogPrefix}{ArtifactLine}Eintrag unbekannt; nichts geöffnet.");
                Banner("info", HostTexts.CentralArtifactUnknown);
                _catalog?.RequestOverview();   // die Liste wird gleich neu gelesen (Wortlaut des Hinweises)
                return;
            case { Deleted: true }:
                Log.Info($"{LogPrefix}{ArtifactLine}Eintrag gelöscht; nichts geöffnet.");
                return;
            case { } entry:
                RequestArtifactView(entry.Key, entry.Url, entry.Title);
                return;
        }
    }

    /// <summary>
    /// showArtifact von LinkOpener (open-link der Zentrale; Kopf, „Link aus Texten“): false nur ohne echten Artefakt-Link oder
    /// mit ausgeschalteter Anzeige (dann wie Stufe A); sonst true – angezeigt nach dem Loslassen der Tasten oder, bei einer
    /// Ablehnung, nichts geöffnet (nie still in den Browser). Wirft nie.
    /// </summary>
    internal bool TryShowArtifactLink(string link)
    {
        try
        {
            if (!ArtifactLinks.TryNormalize(link, out var normalized)) return false;
            if (!Config.ArtifactsInApp) return false;   // Anzeige aus: wie Stufe A über UrlPolicy in den Browser (ohne Zeile)
            if (ArtifactOpenRefusal() is { } refusal)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}Link nicht angezeigt ({refusal}); nichts geöffnet.");
                return true;
            }
            AfterKeysReleased("Link nicht mehr angezeigt", () =>   // de: Protokoll
            {
                if (ArtifactOpenRefusal() is { } late)
                {
                    Log.Info($"{LogPrefix}{ArtifactLine}Link nicht angezeigt ({late}); nichts geöffnet.");
                    return;
                }
                // Ohne Eintrag ist der Schlüssel link:‹Hex›, nie der Link selbst; den Link hält nur das Modell der Reiter.
                var known = _catalog?.Lookup(normalized);
                RequestArtifactView(known?.Key ?? ArtifactLinks.ExternalKey(normalized), normalized, known?.Title);
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}Link nicht angezeigt ({ex.GetType().Name}); nichts geöffnet.");
            return true;
        }
    }

    /// <summary>Ein Artefakt als Reiter zeigen (Kopf, „RequestArtifactView“): erst nach dem Lesen der Reiterdatei, dann
    /// OpenTab (CentralWindow.ArtifactTabs.cs).</summary>
    private void RequestArtifactView(string key, string url, string? title) =>
        WhenTabsRestored(() => OpenTab(key, url, title));

    // ── Warten auf Tasten ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Nach dem Loslassen von Eingabe und Leertaste <paramref name="after"/> auf dem Dispatcher.</summary>
    private void AfterKeysReleased(string notDone, Action after) => _ = WaitForKeysThenAsync(notDone, after, f6: false);

    /// <summary>Wartet auf dem Thread-Pool auf das Loslassen von Eingabe und Leertaste bzw. (<paramref name="f6"/>) von F6 –
    /// höchstens KeyRelease.Limit – und stellt <paramref name="after"/> dann auf den Dispatcher, auch nach einem Fehler beim
    /// Warten (Muster MainWindow.WaitForKeyThenAsync). Wirft nie.</summary>
    private async Task WaitForKeysThenAsync(string notDone, Action after, bool f6)
    {
        var log = Log;
        try
        {
            await Task.Run(() =>
            {
                if (f6)
                    HeldKeys.WaitForRelease(KeyRelease.F6, ArtifactKeyWait, log);
                else
                    HeldKeys.WaitForEnterAndSpaceRelease(ArtifactKeyWait, log);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn($"{CentralPrefix}{ArtifactLine}Warten auf das Loslassen der Tasten gescheitert ({ex.GetType().Name}).");
        }
        try
        {
            _ = Dispatcher.BeginInvoke(new Action(() => Guarded("Anzeige claude.ai", after)));   // de: Protokoll
        }
        catch (Exception ex)
        {
            log.Warn($"{CentralPrefix}{ArtifactLine}{notDone} ({ex.GetType().Name}).");
        }
    }

    // ── Fenster ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Neues Fenster der Anzeige (Kopf, „Fenster“): Platz, Zusammenhang ohne Andocken und mit Reitern, Ereignisse,
    /// ShowByHand, Protokoll; null bei einem Fehler (das halb angelegte Fenster ist dann abgemeldet und zu). Wirft nie.</summary>
    private ArtifactWindow? OpenArtifactWindow()
    {
        ArtifactWindow? created = null;
        try
        {
            var frame = WindowPosition.FrameBounds(Hwnd) ?? ScreenList.WindowRect(Hwnd)
                        ?? new PixelRect(Placement.Left, Placement.Top, Placement.Left + Placement.Width, Placement.Top + Placement.Height);
            var (placement, rule) = ArtifactWindowPlacement.Choose(
                _sessionArtifactPlacement ?? WindowPlacementStore.Load(WindowPlacementStore.DefaultCentralArtifactWindowPath, Log),
                ScreenList.Query(), frame);
            var context = new ArtifactWindowContext(
                Log, () => UnusedViewStatus, () => FrontTabHandle,
                Dock: null,   // kein Andocken; die Kopfseite lädt mit #central
                Browser: (window, _) => FromArtifactWindow(window, "artifact-view-browser", OpenFrontTabInBrowser),
                Reload: window => FromArtifactWindow(window, "artifact-view-reload", ReloadFrontTab),
                Consent: window => FromArtifactWindow(window, "artifact-view-consent", ConsentArtifactView),
                Folder: CentralArtifactFolder,
                PlacementPath: WindowPlacementStore.DefaultCentralArtifactWindowPath,
                Tabs: () => _tabs.View,   // Handschlag und Stand mit artifact-tabs, die Kopfseite über beiden Zeilen
                Tab: (window, tab) => FromArtifactWindow(window, "artifact-tab", () => OnHeadTab(tab)));
            created = new ArtifactWindow(Config, placement, context);
            var opened = created;
            created.Closing += (_, _) => OnArtifactWindowClosing(opened);
            created.Closed += (_, _) => OnArtifactWindowClosed(opened);
            created.StateChanged += (_, _) => OnArtifactWindowStateChanged(opened);
            created.HeadRebuilt += OnArtifactHeadRebuilt;
            created.Deactivated += OnArtifactWindowDeactivated;   // ein offenes Menü der Reiter gibt die Anzeige frei
            _artifactWindow = created;
            created.ShowByHand();   // aktiviert; den Fokus legt FocusAfterActivation des Fensters
            Log.Info($"{LogPrefix}{ArtifactLine}Fenster geöffnet ({rule}, {placement.Left},{placement.Top} {placement.Width}×{placement.Height}{(placement.Maximized ? ", maximiert" : "")}).");
            return created;
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}Fenster nicht geöffnet: {ex.GetType().Name}\n{ex.StackTrace}");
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
                    Log.Warn($"{LogPrefix}{ArtifactLine}Fenster nach einem Fehler nicht geschlossen ({closeEx.GetType().Name}).");
                }
            }
            return null;
        }
    }

    /// <summary>Rückruf des Fensters (Kopf): nur vom aktuellen, offenen Fenster, sonst je Aufruf eine Zeile. Wirft nie.</summary>
    private void FromArtifactWindow(ArtifactWindow window, string type, Action action)
    {
        try
        {
            if (!ReferenceEquals(_artifactWindow, window) || !window.IsOpen || ArtifactViewClosing)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}„{type}“ aus einem geschlossenen Fenster verworfen.");
                return;
            }
            action();
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}„{type}“ aus dem Fenster nicht ausgeführt: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Das Fenster schließen, ohne dass sein Closed etwas an der Anzeige tut: erst abmelden, dann Close (Einstellung aus,
    /// Abmelden). Wirft nie.</summary>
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
            Log.Error($"{LogPrefix}{ArtifactLine}Fenster nicht geschlossen: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Closing des Fensters: alle Steuerelemente darin freigeben – vor dem Abbau seines Fensters. Wirft nie.</summary>
    private void OnArtifactWindowClosing(ArtifactWindow window)
    {
        try
        {
            _tabsMenuOpen = false;
            ReleaseTabsIn(window);
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}Steuerelemente beim Schließen des Fensters nicht freigegeben ({ex.GetType().Name}).");
        }
    }

    /// <summary>Closed des Fensters (Kopf, „Fenster zu“): abmelden, eigene Lage dieser Sitzung, dann ArtifactWindowRules.Closed
    /// ohne Schublade. Wirft nie.</summary>
    private void OnArtifactWindowClosed(ArtifactWindow window)
    {
        try
        {
            window.HeadRebuilt -= OnArtifactHeadRebuilt;
            window.Deactivated -= OnArtifactWindowDeactivated;
            _tabsMenuOpen = false;
            var listed = ReferenceEquals(_artifactWindow, window);
            if (listed)
                _artifactWindow = null;
            ReleaseTabsIn(window);   // normal schon in Closing
            var closing = ArtifactViewClosing;
            if (!closing && window.ClosedPlacement is { } placement && !window.ClosedAfterError)
                _sessionArtifactPlacement = placement;
            switch (ArtifactWindowRules.Closed(closing, listed, detached: true, window.FailedBeforeReady, mainPageLoaded: false))
            {
                case PreviewWindowClosedAction.WithCockpit:
                    _tabs.ReleaseAll();
                    Log.Info($"{LogPrefix}{ArtifactLine}Fenster mit der Zentrale geschlossen.");
                    break;
                case PreviewWindowClosedAction.CloseTab:
                    _tabs.ReleaseAll();
                    Log.Info($"{LogPrefix}{ArtifactLine}geschlossen.");
                    TabsChanged(focusWasInTab: false);
                    break;
                // DockBack gibt es ohne Schublade nicht (mainPageLoaded: false); None: Einstellung aus, Abmelden – schon zu.
            }
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}Abmelden nach dem Schließen des Fensters gescheitert: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    /// <summary>Minimiert oder zurück: Speicherziel neu. Wirft nie.</summary>
    private void OnArtifactWindowStateChanged(ArtifactWindow window)
    {
        if (ReferenceEquals(_artifactWindow, window) && !ArtifactViewClosing)
            Guarded("Speicherziel der Reiter", ApplyTabsVisibility);   // de: Protokoll
    }

    /// <summary>Die Kopfseite ist neu aufgebaut: das sichtbare Steuerelement wieder darüber. Wirft nie.</summary>
    private void OnArtifactHeadRebuilt(ArtifactWindow window)
    {
        if (ReferenceEquals(_artifactWindow, window) && !ArtifactViewClosing)
        {
            _tabsMenuOpen = false;   // die neue Seite kennt das Menü nicht mehr
            Guarded("Reiter über der Kopfseite", ApplyTabsVisibility);   // de: Protokoll
        }
    }

    /// <summary>Das Fenster der Anzeige verliert die Aktivierung: ein offenes Menü der Reiter ist zu, der vordere Reiter wieder
    /// sichtbar, auch wenn die Kopfseite nichts mehr meldet. Wirft nie.</summary>
    private void OnArtifactWindowDeactivated(object? sender, EventArgs e)
    {
        if (sender is ArtifactWindow window && ReferenceEquals(_artifactWindow, window) && !ArtifactViewClosing)
            SetTabsMenu(open: false);
    }

    // ── Steuerelemente der Reiter ──────────────────────────────────────────────────────────────────────

    /// <summary>Lädt den Reiter <paramref name="key"/> im offenen Fenster (Kopf, „Steuerelement je Reiter“); nur, wenn das Modell
    /// es gesagt hat. Ohne Fenster kein Ort: der Reiter fällt auf „nicht geladen“ zurück.</summary>
    private void LoadTab(string key)
    {
        if (_tabs.UrlOf(key) is not { } url) return;
        using var section = UiActivity.Enter(UiSections.TabLoad);
        if (ArtifactViewClosing || _artifactWindow is not { IsOpen: true } window)
        {
            _tabs.Unload(key);
            return;
        }
        if (_tabViews.Get(key) is { } view)
        {
            if (ReferenceEquals(view.Window, window))
            {
                if (view.Ready)
                    NavigateTab(key, view, url);
                return;   // richtet sich noch ein: das Ende des Einrichtens lädt den Link
            }
            ReleaseTab(key);   // in einem anderen Fenster (nicht zu erwarten): dort frei, hier neu
        }
        using (UiActivity.Enter(UiSections.TabControl))   // nur der synchrone Teil (nie ein Scope über ein await)
            _ = StartArtifactViewAsync(window, key);
    }

    /// <summary>Link im eingerichteten Steuerelement laden; ein Fehler endet in „Fehler“ (ohne Wiederholen).</summary>
    private void NavigateTab(string key, TabView view, string url)
    {
        try
        {
            view.Host.Navigate(url);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Reiter nicht geladen ({ex.GetType().Name}).");
            _tabs.Failed(key, ArtifactViewReasons.LoadFailed);
        }
    }

    /// <summary>Gibt das Steuerelement eines Reiters frei (Kopf). Wirft nie.</summary>
    private void ReleaseTab(string key)
    {
        if (_tabViews.Remove(key) is { } view)
            DisposeTabView(view);
    }

    /// <summary>Gibt alle Steuerelemente frei. Wirft nie.</summary>
    private void ReleaseAllTabs()
    {
        foreach (var view in _tabViews.RemoveAll())
            DisposeTabView(view);
    }

    /// <summary>Gibt alle Steuerelemente frei, die in <paramref name="window"/> liegen. Wirft nie.</summary>
    private void ReleaseTabsIn(ArtifactWindow window)
    {
        foreach (var (key, view) in _tabViews.All)
        {
            if (ReferenceEquals(view.Window, window))
                ReleaseTab(key);
        }
    }

    /// <summary>Host zu (gibt das WebView2 frei, während des Einrichtens nach dessen Ende), Steuerelement aus dem Fenster.</summary>
    private void DisposeTabView(TabView view)
    {
        if (ReferenceEquals(_focusWhenReady, view))
            _focusWhenReady = null;
        view.Host.Close();   // wirft nie
        try
        {
            if (view.Control.Parent is Panel panel)
                panel.Children.Remove(view.Control);
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Steuerelement nicht aus dem Fenster genommen ({ex.GetType().Name}).");
        }
    }

    /// <summary>Neues WPF-WebView2 der Anzeige: die Zeile füllend, sichtbar beim Anlegen (sein Fenster entsteht so sicher; die
    /// Sichtbarkeit setzt ApplyTabsVisibility gleich danach), Hintergrund des Farbschemas.</summary>
    private WebView2 NewArtifactControl()
    {
        var control = new WebView2
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            Visibility = Visibility.Visible,
        };
        try
        {
            WindowTheme.ApplyBackground(control, Config.Theme);
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Farbschema nicht angewendet ({ex.GetType().Name}).");
        }
        return control;
    }

    /// <summary>Neues Steuerelement für den Reiter <paramref name="key"/> im Fenster einrichten und laden (Kopf, „Steuerelement je
    /// Reiter“). Ein Fehler endet in „Fehler“ ohne Wiederholen. Wirft nie.</summary>
    private async Task StartArtifactViewAsync(ArtifactWindow window, string key)
    {
        TabView? view = null;
        var added = false;
        try
        {
            var control = NewArtifactControl();
            var host = new ArtifactViewHost(control, ArtifactViewData, Dispatcher, Log, OpenFromArtifactView);
            view = new TabView(control, host, window);
            var created = view;
            host.Loaded += () => OnTabLoaded(created);
            host.Failed += reason => OnTabFailed(created, reason);
            host.BackKey += shift => OnTabBackKey(created, shift);
            // Erst merken, dann einhängen: Scheitert das Einhängen, gibt der Fehlerweg unten Host und Steuerelement frei.
            _tabViews.Add(key, created);
            added = true;
            window.AddView(control);   // zweite Zeile, über der Kopfseite (BringChildToTop in ApplyTabsVisibility)
            ApplyTabsVisibility();

            var result = await host.InitializeAsync();
            if (_tabViews.KeyOf(created) is not { } current) return;   // inzwischen freigegeben
            if (result != ArtifactViewGuardResult.Ok)
            {
                // Die Zeile „gesperrt (…)“ schreibt der Host; das Steuerelement hat er schon freigegeben.
                var blockedFocus = CaptureTabFocus();
                ReleaseTab(current);
                _tabs.Blocked(current, ArtifactViewReasons.ForGuard(result) ?? ArtifactViewReasons.Unreadable);
                TabsChanged(blockedFocus);
                return;
            }
            created.Ready = true;
            if (PhaseOf(current) == ArtifactTabPhase.Loading && _tabs.UrlOf(current) is { } url)
                NavigateTab(current, created, url);
            TabsChanged(focusWasInTab: false);   // jetzt mit dem Fenster des Browsers: Speicherziel, nach oben
            FocusTabWhenReady(created);          // der Fokus wartete in der Kopfseite auf dieses Steuerelement
        }
        catch (Exception ex)
        {
            var current = !added ? key : view is null ? null : _tabViews.KeyOf(view);
            if (current is null) return;   // abgelöst: endet still
            // abweichende Optionen eines anderen Prozesses am selben Datenordner → COMException 0x8007139F; nur Typ und HRESULT.
            Log.Warn($"{LogPrefix}{ArtifactLine}Einrichten gescheitert ({ex.GetType().Name}, 0x{ex.HResult:X8}).");
            var focus = CaptureTabFocus();
            if (added)
                ReleaseTab(current);
            else if (view is not null)
                DisposeTabView(view);   // angelegt, aber nicht gemerkt: hier frei
            _tabs.Failed(current, ArtifactViewReasons.LoadFailed);   // die Kopfseite zeigt den Fehler mit „Neu laden“
            TabsChanged(focus);
        }
    }

    private void OnTabLoaded(TabView view)
    {
        if (_tabViews.KeyOf(view) is not { } key) return;
        _tabs.Loaded(key);
        TabsChanged(focusWasInTab: false);
    }

    private void OnTabFailed(TabView view, string reason)
    {
        if (_tabViews.KeyOf(view) is not { } key) return;
        var focus = CaptureTabFocus();
        _tabs.Failed(key, reason);
        if (reason == ArtifactViewReasons.Crashed)
        {
            ReleaseTab(key);   // nicht mehr bedienbar: „Neu laden“ legt ein neues an; nichts lädt von selbst
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter abgestürzt ({TabCounts()}).");
        }
        TabsChanged(focus);
    }

    /// <summary>F6 bzw. Umschalt+F6 in der Anzeige: erst nach dem Loslassen von F6 in den Kopf des Fensters.</summary>
    private void OnTabBackKey(TabView view, bool shift)
    {
        if (_tabViews.KeyOf(view) is null) return;
        _ = WaitForKeysThenAsync("Fokus nicht zurückgegeben", () =>   // de: Protokoll
        {
            if (ArtifactViewClosing || _tabViews.KeyOf(view) is null || !ReferenceEquals(view.Window, _artifactWindow)) return;
            view.Window.FocusHeadAfterBackKey(shift);   // prüft selbst „aktiv“; wirft nie
        }, f6: true);
    }

    /// <summary>Sichtbarkeit und Speicherziel aller Steuerelemente (Kopf, „Sichtbarkeit und Speicher“), danach das sichtbare über
    /// die Kopfseite. Wirft nie.</summary>
    private void ApplyTabsVisibility()
    {
        using var section = UiActivity.Enter(UiSections.TabVisibility);
        var minimized = _artifactWindow is { } window && window.WindowState == WindowState.Minimized;
        var view = _tabs.View;
        nint top = 0;
        foreach (var (key, tab) in _tabViews.All)
        {
            try
            {
                var phase = view.Tabs.FirstOrDefault(t => t.Key == key)?.Phase ?? ArtifactTabPhase.NotLoaded;
                var visible = ArtifactTabLayout.Visible(key == view.Front, phase);
                var shown = ArtifactTabLayout.Shown(visible, _tabsMenuOpen);   // das Speicherziel bleibt an visible gebunden
                tab.Control.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                tab.Host.SetMemoryTarget(ArtifactTabLayout.LowMemory(visible, minimized));   // ohne Kern still
                if (shown)
                    top = tab.Host.Handle;
            }
            catch (Exception ex)
            {
                Log.Warn($"{LogPrefix}{ArtifactLine}Sichtbarkeit nicht gesetzt ({ex.GetType().Name}).");
            }
        }
        try
        {
            if (top != 0)
                WindowPosition.BringChildToTop(top);   // über die Kopfseite, ohne Aktivieren
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Reiter nicht nach oben gelegt ({ex.GetType().Name}).");
        }
    }

    /// <summary>Weg nach außen der Anzeige (openInBrowser des Hosts): über den Dispatcher, dann LinkOpener.OpenInBrowser.</summary>
    private void OpenFromArtifactView(string uri) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (IsClosed) return;
                LinkOpener.OpenInBrowser(uri, Log);
            }
            catch (Exception ex)
            {
                Log.Error($"{LogPrefix}{ArtifactLine}Link nicht an den Browser gegeben ({ex.GetType().Name}).");
            }
        }));

    // ── Einstellung und Konfiguration ──────────────────────────────────────────────────────────────────

    /// <summary>artifacts.inApp wirkt sofort (Kopf, „Einstellung“): aus → alle Steuerelemente frei, Fenster zu; die Reiter bleiben
    /// gemerkt.</summary>
    private void ApplyArtifactsInApp()
    {
        if (!Config.ArtifactsInApp && (_tabViews.Count > 0 || _artifactWindow is not null))
            CloseArtifactView();
    }

    /// <summary>Einstellung aus und Schließen der Zentrale (Kopf): alle Steuerelemente frei, Reiter „nicht geladen“, Fenster zu
    /// (erst abgemeldet, dann tut sein Closed nichts mehr). Reihenfolge, vorderer Reiter und Datei bleiben.</summary>
    private void CloseArtifactView()
    {
        var had = _tabViews.Count > 0 || _artifactWindow is not null;
        ReleaseAllTabs();
        _tabs.ReleaseAll();
        CloseArtifactWindow();
        if (had && !ArtifactViewClosing)
            Log.Info($"{LogPrefix}{ArtifactLine}geschlossen ({_tabs.View.Tabs.Count} Reiter gemerkt).");
        TabsChanged(focusWasInTab: false);
    }

    /// <summary>Neue Konfiguration (Menü ⚙, config.json): Thema und config an das Fenster, Hintergrund jedes Steuerelements, Frist
    /// neu bewerten. Wirft nie.</summary>
    private void ApplyArtifactViewConfig()
    {
        try
        {
            _artifactWindow?.ApplyConfig(Config);   // wirft nie
            foreach (var (_, tab) in _tabViews.All)
                WindowTheme.ApplyBackground(tab.Control, Config.Theme);
            UpdateUnloadTimer();
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Farbschema nicht angewendet ({ex.GetType().Name}).");
        }
    }

    // ── Lebenszyklus ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Closing der Zentrale:
    /// erst das Fenster (Closing gibt die Steuerelemente dort frei, Closed: „… Fenster mit der Zentrale geschlossen.“), dann alles
    /// frei. Wirft nie.</summary>
    internal void CloseArtifactViewForExit()
    {
        try
        {
            _artifactWindow?.Close();
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}Fenster beim Schließen der Zentrale nicht geschlossen ({ex.GetType().Name}).");
        }
        try
        {
            CloseArtifactView();
        }
        catch (Exception ex)
        {
            Log.Error($"{LogPrefix}{ArtifactLine}beim Schließen nicht freigegeben ({ex.GetType().Name}).");
        }
    }

    /// <summary>Closed der Zentrale: übrige Steuerelemente frei (normal schon in Closing), Zeitgeber der Frist aus, höchstens 1 s
    /// auf die Speicherkette der Reiterdatei warten. Wirft nie.</summary>
    private void ReleaseArtifactViewAtExit()
    {
        ReleaseAllTabs();
        StopUnloadTimer();
        WaitTabsSavedAtExit();
    }
}
