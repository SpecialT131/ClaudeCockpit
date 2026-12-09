// MainWindow.ArtifactView.cs – Anzeige claude.ai im Hauptfenster: Nachrichten der Hauptseite, Lage über der gemeldeten
//                              Fläche, Artefakt-Links, Fokus mit F6, Lebenszyklus
// Stand: 2026-12-06
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Diagnostics;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;
using Microsoft.Web.WebView2.Wpf;

namespace ClaudeCockpit.App;

public partial class MainWindow
{
    private const string ArtifactKeyWait = "Anzeige claude.ai"; // de: Protokoll

    // Nur UI-Thread (Kopf).
    private readonly ArtifactViewSession _artifactSession = new();
    private readonly ConfigSaveQueue _artifactsInAppSaves;      // im Konstruktor (MainWindow.xaml.cs)
    private WebView2? _artifactControl;          // Steuerelement der Anzeige (Kind von WebViewContainer oder der Zeile des Fensters)
    private ArtifactViewHost? _artifactView;     // sein Host; null = kein Steuerelement
    private ArtifactWindow? _artifactControlWindow;   // Fenster, in dem das Steuerelement liegt; null = Schublade
    private bool _artifactViewReady;             // InitializeAsync des aktuellen Hosts bestanden: Navigate geht
    private ArtifactViewBoundsMessage? _artifactBounds;   // zuletzt gemeldete Fläche der Hauptseite; null = keine

    /// <summary>Das Cockpit schließt (Kopf).</summary>
    private bool ArtifactViewClosing => _closeState != CloseState.Open || _closed;

    /// <summary>Datenordner der Anzeige: Prüf-Option, sonst der Standardordner.</summary>
    private string ArtifactViewData => _startup.Options?.ArtifactViewData ?? ArtifactViewEnvironment.DefaultFolder;

    /// <summary>Fenster des aktuellen Steuerelements (in der Schublade oder im Fenster der Anzeige); 0 ohne.</summary>
    private nint ArtifactViewHandle => _artifactView?.Handle ?? 0;

    // ── Nachrichten der Hauptseite (je eine Methode von IRouterWindow) ───────────────────────────────────────────

    void IRouterWindow.ArtifactViewOpen(string key) => OpenArtifactFromList(key);

    void IRouterWindow.ArtifactOpenBrowser(string key, IBridgeSink reply) => OpenArtifactFromListInBrowser(key, reply);

    void IRouterWindow.ArtifactViewBounds(ArtifactViewBoundsMessage bounds)
    {
        _artifactBounds = bounds;
        ApplyArtifactPlacement();
    }

    void IRouterWindow.ArtifactViewClose() => CloseArtifactView();

    void IRouterWindow.ArtifactViewConsent() => ConsentArtifactView();

    void IRouterWindow.ArtifactViewBrowser(IBridgeSink reply) => OpenArtifactInBrowser(reply);

    void IRouterWindow.ArtifactViewReload() => ReloadArtifactView();

    // Abdocken und Andocken.
    void IRouterWindow.ArtifactViewUndock() => UndockArtifactView();

    void IRouterWindow.ArtifactViewDock() => DockArtifactView();

    void IRouterWindow.ArtifactViewSignOut() => _ = SignOutArtifactViewAsync();

    void IRouterWindow.ArtifactsInApp(bool on) => SetArtifactsInApp(on);

    bool IRouterWindow.TryShowArtifactLink(string link) => TryShowArtifactLink(link);

    /// <summary>Warum gerade nichts angezeigt wird (fester Text für das Protokoll), null = es geht.</summary>
    private string? ArtifactOpenRefusal() =>
        ArtifactViewClosing ? "das Cockpit schließt" // de: Protokoll
        : !_config.ArtifactsInApp ? "Einstellung aus" // de: Protokoll
        : _recoveryFailed ? "Ersatzanzeige"
        : _artifactSigningOut ? "Abmelden läuft" // de: Protokoll
        : null;

    /// <summary>artifact-view-open (Kopf): Eintrag im Tracker nachschlagen, dann wie jedes Anzeigen.</summary>
    private void OpenArtifactFromList(string key)
    {
        if (ArtifactOpenRefusal() is { } refusal)
        {
            _log.Info($"Anzeige claude.ai: Öffnen verworfen ({refusal}).");
            return;
        }
        if (LookupArtifact(key) is not { Deleted: false } entry)   // Tracker, dann Verzeichnis
        {
            _log.Info("Anzeige claude.ai: Eintrag unbekannt oder gelöscht; nichts geöffnet.");
            return;
        }
        RequestArtifactView(entry.Key, entry.Url, entry.Title);
    }

    /// <summary>artifact-open-browser: Eintrag im Tracker nachschlagen, den Link über LinkOpener ohne
    /// Anzeige öffnen (UrlPolicy, Browser). Unabhängig von Einstellung und Zustand der Anzeige; unbekannt oder gelöscht →
    /// verworfen, Protokollzeile ohne Link und Titel.</summary>
    private void OpenArtifactFromListInBrowser(string key, IBridgeSink reply)
    {
        if (ArtifactViewRules.BrowserLink(LookupArtifact(key)) is not { } url)
        {
            _log.Info("Anzeige claude.ai: Eintrag unbekannt oder gelöscht; im Browser nichts geöffnet.");
            return;
        }
        LinkOpener.Open(url, _files, reply, _log);
    }

    /// <summary>
    /// Ein Artefakt-Link aus open-link (Kopf, „Links“): true, wenn die Anzeige ihn übernimmt; false = LinkOpener öffnet wie
    /// Stufe A. Wirft nie.
    /// </summary>
    internal bool TryShowArtifactLink(string link) => TryShowArtifactLink(link, null);

    /// <param name="afterLocal">Läuft nach dem Anzeigen im Cockpit selbst (UI-Thread), nicht beim Sprung in die Zentrale.</param>
    private bool TryShowArtifactLink(string link, Action? afterLocal)
    {
        try
        {
            if (!ArtifactLinks.TryNormalize(link, out var normalized)) return false;
            if (ArtifactOpenRefusal() is { } refusal)
            {
                if (_config.ArtifactsInApp)   // aus ist der gewöhnliche Weg (Stufe A): ohne Zeile
                    _log.Info($"Anzeige claude.ai: Link nicht angezeigt ({refusal}); öffnet im Browser.");
                return false;
            }
            // Ohne Eintrag ist der Schlüssel link:‹Hex›, nie der Link selbst; den Link hält nur die Session.
            var known = LookupArtifact(normalized);   // Tracker, dann Verzeichnis
            RequestArtifactView(known?.Key ?? ArtifactLinks.ExternalKey(normalized), normalized, known?.Title, afterLocal);
            return true;
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Link nicht angezeigt ({ex.GetType().Name}); öffnet im Browser.");
            return false;
        }
    }

    /// <summary>showArtifact des Agenten- und der Vorschaufenster (Kopf, „Links“): wie <see cref="TryShowArtifactLink"/>,
    /// danach das Hauptfenster nach vorn – erst nach dem Loslassen der Eingabetaste; abgedockt holt RequestArtifactView
    /// statt dessen das Fenster der Anzeige nach vorn. Steht das Artefakt schon als Reiter in der Zentrale, geht der
    /// Sprung dorthin und das Hauptfenster bleibt (MainWindow.CentralArtifact.cs). Wirft nie.</summary>
    private bool ShowArtifactLinkFromSideWindow(string link) =>
        TryShowArtifactLink(link, () =>
        {
            if (!_artifactSession.Status.Detached)
                _ = WaitForEnterThenAsync(ArtifactKeyWait, "Hauptfenster nicht nach vorn geholt", BringMainToFront); // de: Protokoll
        });

    /// <summary>Ein Artefakt anzeigen (Liste, „Anzeigen“, Link): steht es schon als Reiter in der Zentrale, dorthin springen, sonst im Cockpit selbst, danach
    /// <paramref name="afterLocal"/>.</summary>
    private void RequestArtifactView(string key, string url, string? title, Action? afterLocal = null) =>
        ShowArtifactJumpingOrLocal(key, url, title, afterLocal);

    /// <summary>Ein Artefakt im Cockpit selbst anzeigen: Request, bei true laden, dann der neue Stand; abgedockt danach das
    /// Fenster der Anzeige nach vorn, angedockt für dasselbe schon offene Artefakt „reveal“
    /// (Mehrfachklick, 2026-12-01); zuletzt <paramref name="afterLocal"/>.</summary>
    private void ShowArtifactLocal(string key, string url, string? title, Action? afterLocal)
    {
        using var section = UiActivity.Enter(UiSections.ArtifactShow);
        var before = _artifactSession.Status;
        if (_artifactSession.Request(key, url, title, Directory.Exists(ArtifactViewData)))
            LoadIntoCurrentTarget();
        ArtifactStateChanged(before);
        if (_artifactSession.Status.Detached)
            BringArtifactWindowToFront();
        else if (ArtifactViewRules.RevealAfterRequest(before, _artifactSession.Status))
            SendArtifactReveal();
        afterLocal?.Invoke();
    }

    /// <summary>artifact-view-focus „reveal“ an die Hauptseite (Kopf, „Reaktion“): Schublade auf, Reiter „Artefakte“ vorn, der Kopf
    /// der Anzeige leuchtet kurz auf; der Fokus bleibt. Nur bei geladener Seite und nicht beim Schließen; wirft nie (Senke).</summary>
    private void SendArtifactReveal()
    {
        if (!ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
            sink.Send(HostMessages.ArtifactViewFocus(ArtifactViewFocusTargets.Reveal));
    }

    private void ConsentArtifactView()
    {
        var before = _artifactSession.Status;
        if (_artifactSession.Consent())
            LoadIntoCurrentTarget();
        ArtifactStateChanged(before);
    }

    /// <summary>„Im Browser öffnen ↗“: der Link der Session über LinkOpener ohne Anzeige (UrlPolicy, Browser).</summary>
    private void OpenArtifactInBrowser(IBridgeSink reply)
    {
        if (_artifactSession.Url is not { } url)
        {
            _log.Info("Anzeige claude.ai: „Im Browser öffnen“ ohne Artefakt verworfen.");
            return;
        }
        LinkOpener.Open(url, _files, reply, _log);
    }

    /// <summary>„Neu laden“ (Kopf): nur aus „Fehler“; Request mit demselben Schlüssel, dann im bestehenden oder einem neuen
    /// Steuerelement laden.</summary>
    private void ReloadArtifactView()
    {
        var status = _artifactSession.Status;
        if (status.Phase != ArtifactViewPhase.Failed || status.Key is not { } key || _artifactSession.Url is not { } url) return;
        if (ArtifactViewClosing || _artifactSigningOut) return;
        if (_artifactSession.Request(key, url, status.Title, Directory.Exists(ArtifactViewData)))
            LoadIntoCurrentTarget();
        ArtifactStateChanged(status);
    }

    /// <summary>„← Liste“, artifacts.inApp aus: Steuerelement frei, zu; abgedockt auch das Fenster.</summary>
    private void CloseArtifactView()
    {
        var before = _artifactSession.Status;
        ReleaseCurrentTarget();
        _artifactSession.Close();
        CloseArtifactWindow();
        ArtifactStateChanged(before);
    }

    /// <summary>Nach jeder Änderung des Zustands (Kopf): Zeile beim Öffnen und Schließen, Lage, Stand an Hauptseite und Fenster.</summary>
    private void ArtifactStateChanged(ArtifactViewStatus before)
    {
        var now = _artifactSession.Status;
        if (before.Phase == ArtifactViewPhase.Closed && now.Phase != ArtifactViewPhase.Closed)
            _log.Info("Anzeige claude.ai: geöffnet.");
        else if (before.Phase != ArtifactViewPhase.Closed && now.Phase == ArtifactViewPhase.Closed)
            _log.Info("Anzeige claude.ai: geschlossen.");
        ApplyArtifactPlacement();
        SendArtifactViewStatus();
    }

    /// <summary>artifact-view an die Hauptseite (bei geladener Seite) und an das Fenster der Anzeige, solange das Cockpit nicht schließt. Wirft nie.</summary>
    private void SendArtifactViewStatus()
    {
        if (ArtifactViewClosing) return;
        var status = _artifactSession.Status;
        try
        {
            if (_host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.ArtifactView(status));
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Stand nicht gesendet ({ex.GetType().Name}).");
        }
        _artifactWindow?.ShowStatus(status);   // wirft nie
    }

    // ── Steuerelement ────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Legt das Steuerelement am aktuellen Ort an und lädt <see cref="ArtifactViewSession.Url"/> (Kopf, „Steuerelement“);
    /// nur in der Phase Laden. Der Ort ist die Schublade oder, abgedockt, das offene Fenster der Anzeige.
    /// </summary>
    private void LoadIntoCurrentTarget()
    {
        var status = _artifactSession.Status;
        if (status.Phase != ArtifactViewPhase.Loading || _artifactSession.Url is not { } url) return;
        using var section = UiActivity.Enter(UiSections.ArtifactLoad);
        var window = status.Detached ? _artifactWindow : null;
        if (status.Detached && window is not { IsOpen: true }) return;   // ohne Fenster kein Ort (Ab- und Andocken sorgen dafür)
        if (_artifactView is not null && !ReferenceEquals(_artifactControlWindow, window))
            ReleaseCurrentTarget();   // am falschen Ort (nicht zu erwarten): dort frei, hier neu
        if (_artifactView is { } host)
        {
            if (_artifactViewReady)
                host.Navigate(url);
            return;   // richtet sich noch ein: das Ende des Einrichtens lädt den dann aktuellen Link
        }
        using (UiActivity.Enter(UiSections.ArtifactControl))   // nur der synchrone Teil (nie ein Scope über ein await)
            _ = StartArtifactViewAsync(window);
    }

    /// <summary>Gibt das Steuerelement am aktuellen Ort frei – Schublade oder Fenster (Kopf). Wirft nie.</summary>
    private void ReleaseCurrentTarget()
    {
        var host = _artifactView;
        var control = _artifactControl;
        _artifactView = null;
        _artifactControl = null;
        _artifactControlWindow = null;
        _artifactViewReady = false;
        host?.Close();   // wirft nie; gibt das WebView2 frei (während des Einrichtens nach dessen Ende)
        if (control is not null)
            RemoveArtifactControl(control);
    }

    /// <summary>Nimmt ein Steuerelement der Anzeige aus seinem Behälter – WebViewContainer oder die Zeile des Fensters (auch
    /// für das Abmelden). Wirft nie.</summary>
    private void RemoveArtifactControl(WebView2 control)
    {
        try
        {
            if (control.Parent is Panel panel)
                panel.Children.Remove(control);
        }
        catch (Exception ex)
        {
            _log.Warn($"Anzeige claude.ai: Steuerelement nicht aus dem Fenster genommen ({ex.GetType().Name}).");
        }
    }

    /// <summary>Neues WPF-WebView2 der Anzeige: in der Schublade eingeklappt, links oben ausgerichtet (Lage setzt
    /// ApplyArtifactPlacement); im Fenster sichtbar und die Zeile füllend – die Phase
    /// ist beim Anlegen Laden, und so entsteht sein Fenster sicher.</summary>
    private WebView2 NewArtifactControl(bool inWindow = false)
    {
        var control = inWindow
            ? new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Visibility = Visibility.Visible,
            }
            : new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Visibility = Visibility.Collapsed,   // bis die Seite eine Fläche meldet
            };
        // Hintergrund des Farbschemas wie bei den übrigen WebView2; ApplyTheme zieht ihn bei einem Wechsel nach.
        try
        {
            WindowTheme.ApplyBackground(control, _config.Theme);
        }
        catch (Exception ex)
        {
            _log.Warn($"Farbschema der Anzeige nicht angewendet ({ex.GetType().Name}).");
        }
        return control;
    }

    /// <summary>Neues Steuerelement am Ort einrichten und laden (Kopf, „Steuerelement“): <paramref name="window"/> null = die
    /// Schublade, sonst die Zeile des Fensters der Anzeige. Wirft nie.</summary>
    private async Task StartArtifactViewAsync(ArtifactWindow? window)
    {
        ArtifactViewHost? host = null;
        try
        {
            var control = NewArtifactControl(inWindow: window is not null);
            host = new ArtifactViewHost(control, ArtifactViewData, Dispatcher, _log, OpenFromArtifactView);
            var created = host;
            host.Loaded += () => OnArtifactViewLoaded(created);
            host.Failed += reason => OnArtifactViewFailed(created, reason);
            host.BackKey += shift => OnArtifactViewBackKey(created, shift);
            // Erst merken, dann einhängen: Scheitert das Einhängen, gibt der Fehlerweg unten Host und Steuerelement frei.
            _artifactControl = control;
            _artifactView = host;
            _artifactControlWindow = window;
            _artifactViewReady = false;
            if (window is null)
                WebViewContainer.Children.Add(control);   // letztes Kind; darüber erst mit HWND_TOP
            else
                window.AddView(control);                  // eigene Zeile unter dem Kopf; dort überlappt nichts
            ApplyArtifactPlacement();

            var result = await host.InitializeAsync();
            if (!ReferenceEquals(_artifactView, host)) return;   // inzwischen freigegeben
            if (result != ArtifactViewGuardResult.Ok)
            {
                // Die Zeile „gesperrt (…)“ schreibt der Host; das Steuerelement hat er schon freigegeben.
                var before = _artifactSession.Status;
                ReleaseCurrentTarget();
                _artifactSession.Blocked(ArtifactViewReasons.ForGuard(result) ?? ArtifactViewReasons.Unreadable);
                ArtifactStateChanged(before);
                return;
            }
            _artifactViewReady = true;
            ApplyArtifactPlacement();   // jetzt mit dem Fenster des Browsers: nach oben
            if (_artifactSession.Status is { Phase: ArtifactViewPhase.Loading } status && status.Detached == (window is not null)
                && _artifactSession.Url is { } url)
                host.Navigate(url);
        }
        catch (Exception ex)
        {
            if (host is not null && !ReferenceEquals(_artifactView, host)) return;   // abgelöst: endet still
            _log.Warn($"Anzeige claude.ai: Einrichten gescheitert ({ex.GetType().Name}).");
            var before = _artifactSession.Status;
            ReleaseCurrentTarget();
            _artifactSession.Failed(ArtifactViewReasons.LoadFailed);
            ArtifactStateChanged(before);
        }
    }

    private void OnArtifactViewLoaded(ArtifactViewHost host)
    {
        if (!ReferenceEquals(host, _artifactView)) return;
        var before = _artifactSession.Status;
        _artifactSession.Loaded();
        ArtifactStateChanged(before);
    }

    private void OnArtifactViewFailed(ArtifactViewHost host, string reason)
    {
        if (!ReferenceEquals(host, _artifactView)) return;
        var before = _artifactSession.Status;
        _artifactSession.Failed(reason);
        if (reason == ArtifactViewReasons.Crashed)
            ReleaseCurrentTarget();   // nicht mehr bedienbar: „Neu laden“ legt ein neues an
        ArtifactStateChanged(before);
    }

    /// <summary>Weg nach außen der Anzeige (openInBrowser des Hosts): über den Dispatcher, nicht im Ereignis des WebView2,
    /// dann LinkOpener.OpenInBrowser (UrlPolicy, Browser nach dem Loslassen der Eingabetaste).</summary>
    private void OpenFromArtifactView(string uri) =>
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (_closed) return;
                LinkOpener.OpenInBrowser(uri, _log);
            }
            catch (Exception ex)
            {
                _log.Error($"Anzeige claude.ai: Link nicht an den Browser gegeben ({ex.GetType().Name}).");
            }
        }));

    // ── Lage ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Lage des Steuerelements nach ArtifactViewRules.Place (Kopf, „Lage“); im Fenster nur sichtbar oder eingeklappt
    /// nach ArtifactWindowRules.ShowInWindow. Wirft nie.</summary>
    private void ApplyArtifactPlacement()
    {
        if (_artifactControl is not { } control) return;
        using var section = UiActivity.Enter(UiSections.ArtifactPlacement);
        try
        {
            if (_artifactControlWindow is not null)
            {
                control.Visibility = ArtifactWindowRules.ShowInWindow(_artifactSession.Status) ? Visibility.Visible : Visibility.Collapsed;
                return;
            }
            var placement = ArtifactViewRules.Place(_artifactBounds, _webView.ZoomFactor, _artifactSession.Status);
            if (!placement.Visible)
            {
                control.Visibility = Visibility.Collapsed;
                return;
            }
            control.Margin = new Thickness(placement.Left, placement.Top, 0, 0);
            control.Width = placement.Width;
            control.Height = placement.Height;
            control.Visibility = Visibility.Visible;
            // Ein- und Ausblenden ändert die Reihenfolge der Kindfenster nicht – nach jedem Einblenden nach oben.
            WindowPosition.BringChildToTop(ArtifactViewHandle);
        }
        catch (Exception ex)
        {
            _log.Warn($"Anzeige claude.ai: Lage nicht gesetzt ({ex.GetType().Name}).");
        }
    }

    /// <summary>PageUnloading der Hauptseite (Kopf, „Lage“): Fläche vergessen, eingeklappt bis zur nächsten Meldung.</summary>
    private void HideArtifactViewForNewPage()
    {
        _artifactBounds = null;
        ApplyArtifactPlacement();
    }

    // ── Gesehen ───────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Agenten-Takt nach Poll, vor dem Senden (Kopf, „Gesehen“). Wirft nicht (Takt fängt).</summary>
    private void MarkShownArtifactSeen(AgentTracker tracker)
    {
        if (_artifactSession.Status.Key is { } key && _artifactSession.ShowsKey(key))
            tracker.MarkArtifactSeen(key);
    }

    // ── Fokus ────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Activated (Kopf, „Fokus“): focus an die Seite – ohne Anzeige sofort wie bisher; mit Anzeige erst nach
    /// WM_ACTIVATE und nur, wenn der Fokus nicht in ihr liegt.</summary>
    private void SendPageFocusOnActivation()
    {
        if (!_host.IsPageLoaded) return;
        if (_artifactView is null)
        {
            _sink?.Send(HostMessages.Focus());
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try
            {
                if (ArtifactViewClosing || !IsActive || !_host.IsPageLoaded) return;
                if (WebViewFocus.IsWithin(ArtifactViewHandle)) return;   // der Fokus bleibt in der Anzeige
                _sink?.Send(HostMessages.Focus());
            }
            catch (Exception ex)
            {
                _log.Error($"focus nach dem Aktivieren nicht gesendet: {ex.GetType().Name}");
            }
        }));
    }

    /// <summary>F6 bzw. Umschalt+F6 in der Anzeige (Kopf, „Fokus“): erst nach dem Loslassen von F6.</summary>
    private void OnArtifactViewBackKey(ArtifactViewHost host, bool shift)
    {
        if (!ReferenceEquals(host, _artifactView)) return;
        _ = WaitForKeyThenAsync(KeyRelease.F6, ArtifactKeyWait, "Fokus nicht zurückgegeben", // de: Protokoll
                                () => FocusBackFromArtifactView(host, shift));
    }

    /// <summary>Fokus aus der Anzeige zurück: Hauptfenster-WebView2 (nur, wenn der Fokus nicht schon darin liegt),
    /// dann focus bzw. artifact-view-focus „back“; abgedockt in den Kopf des Fensters, „head“ bzw. „back“. Nur für
    /// das aktuelle Steuerelement und bei aktivem Fenster. Wirft nie.</summary>
    private void FocusBackFromArtifactView(ArtifactViewHost host, bool shift)
    {
        try
        {
            if (ArtifactViewClosing || !ReferenceEquals(host, _artifactView)) return;
            if (_artifactControlWindow is { } window)
            {
                window.FocusHeadAfterBackKey(shift);   // prüft selbst „aktiv“; wirft nie
                return;
            }
            if (_rebuilding || _recoveryFailed || !IsActive) return;
            // nie Focus(), wenn der Fokus schon im Browser des Hauptfensters liegt.
            if (!WebViewFocus.IsWithin(_webView.Handle))
                _webView.Focus();
            if (_host.IsPageLoaded && _sink is { } sink)
                sink.Send(ArtifactViewRules.BackKeyMessage(shift, detached: false));
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: Fokus nicht zurückgegeben ({ex.GetType().Name}).");
        }
    }

    // ── Einstellung artifacts.inApp ──────────────────────────────────────────────────────────────────────────────

    /// <summary>artifacts-in-app aus dem Menü ⚙ (Kopf): sofort anwenden, config an die Seite, im Hintergrund speichern.</summary>
    private void SetArtifactsInApp(bool on)
    {
        if (ArtifactViewClosing)
        {
            _log.Info("Einstellung „artifacts.inApp“ ignoriert: Das Fenster schließt gerade.");
            return;
        }
        _log.Info($"Einstellung „artifacts.inApp“ gewählt ({OnOff(on)}).");
        // Kein Zustand neben _config: Das Neuladen nach dem Speichern findet dieselbe Konfiguration.
        _config = _config with { ArtifactsInApp = on };
        ApplyArtifactsInApp();
        if (_sink is { } sink && _host.IsPageLoaded)
            sink.Send(HostMessages.Config(_config));   // ohne die Warnungen: an der Datei hat sich noch nichts geändert
        // Auch bei gleichem Wert: Eine gescheiterte Wahl lässt sich so wiederholen.
        _artifactsInAppSaves.Request(on ? "true" : "false");
    }

    /// <summary>artifacts.inApp wirkt sofort: Publisher; aus →
    /// Anzeige zu, abgedockt auch das Fenster. Beim Start, aus dem Menü ⚙ und nach einer Änderung von config.json.</summary>
    private void ApplyArtifactsInApp()
    {
        if (_publisher is { } publisher)
            publisher.ArtifactsInApp = _config.ArtifactsInApp;
        if (!_config.ArtifactsInApp && (_artifactSession.Status.Phase != ArtifactViewPhase.Closed || _artifactView is not null
                                        || _artifactWindow is not null))
            CloseArtifactView();
    }

    private static string OnOff(bool on) => on ? "an" : "aus"; // de: Protokoll

    /// <summary>Speichert artifacts.inApp (Thread-Pool, aus <see cref="ConfigSaveQueue"/>); ein Programmfehler kommt mit Typ
    /// und Aufrufliste ins Protokoll und geht weiter an die Schlange.</summary>
    private string? SaveArtifactsInApp(string value)
    {
        try
        {
            return ConfigStore.SaveJsonValues(StartupState.ConfigPath, [new("artifacts.inApp", JsonValue.Create(value == "true"))]);
        }
        catch (Exception ex)
        {
            _log.Error($"Einstellung „artifacts.inApp“ speichern fehlgeschlagen: {ex.GetType().Name}\n{ex.StackTrace}");
            throw;
        }
    }

    private void OnArtifactsInAppSaved(string value, string? reason, bool superseded) =>
        Dispatcher.BeginInvoke(new Action(() => ReportArtifactsInAppSaved(value, reason, superseded)));

    /// <summary>Protokoll; banner „warn“ nur, wenn die gescheiterte Wahl die neueste war und die Seite steht.</summary>
    private void ReportArtifactsInAppSaved(string value, string? reason, bool superseded)
    {
        try
        {
            var shown = OnOff(value == "true");
            if (reason is null)
            {
                _log.Info($"Einstellung „artifacts.inApp“ gespeichert ({shown}).");
                return;
            }
            _log.Warn($"Einstellung „artifacts.inApp“ nicht gespeichert ({reason}).");   // Gründe ohne Pfad (ConfigStore)
            if (!superseded && !ArtifactViewClosing && _host.IsPageLoaded && _sink is { } sink)
                sink.Send(HostMessages.Banner("warn", HostTexts.ArtifactsInAppNotSaved(reason)));
        }
        catch (Exception ex)
        {
            _log.Error($"Ergebnis des Speicherns von „artifacts.inApp“ nicht gemeldet: {ex.GetType().Name}\n{ex.StackTrace}");
        }
    }

    // ── Lebenszyklus ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>ReleaseDisplay: eine angedockte Anzeige schließen, die Fläche vergessen; abgedockt bleibt das Fenster
    /// mit seiner Anzeige (eigene Umgebung; seine Kopfseite baut der Rahmen neu auf). Mehrfach aufrufbar; wirft nie.</summary>
    private void CloseArtifactViewForRebuild()
    {
        try
        {
            _artifactBounds = null;
            if (_artifactSession.Status.Detached) return;   // das Fenster bleibt offen
            if (_artifactSession.Status.Phase == ArtifactViewPhase.Closed && _artifactView is null) return;
            CloseArtifactView();   // die Seite ist weg: der Handschlag der neuen Seite bringt den Stand „zu“
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: beim Abbau der Anzeige nicht geschlossen ({ex.GetType().Name}).");
        }
    }

    /// <summary>Erstes Closing (Kopf): erst das Fenster der Anzeige – Merker vor dem ersten Close, ohne Neuaufbau in der
    /// Schublade –, dann Anzeige zu, Steuerelement frei. Wirft nie.</summary>
    private void CloseArtifactViewForExit()
    {
        _closingArtifactWindow = true;
        try
        {
            _artifactWindow?.Close();   // Closing gibt die Anzeige dort frei, Closed: „Fenster mit dem Cockpit geschlossen.“
        }
        catch (Exception ex)
        {
            _log.Error($"Fenster der Anzeige claude.ai beim Beenden nicht geschlossen ({ex.GetType().Name}).");
        }
        try
        {
            CloseArtifactView();
        }
        catch (Exception ex)
        {
            _log.Error($"Anzeige claude.ai: beim Schließen nicht freigegeben ({ex.GetType().Name}).");
        }
    }

    /// <summary>OnClosed: ein übriges Steuerelement freigeben (normal schon in OnClosing geschehen). Wirft nie.</summary>
    private void ReleaseArtifactViewAtExit() => ReleaseCurrentTarget();
}
