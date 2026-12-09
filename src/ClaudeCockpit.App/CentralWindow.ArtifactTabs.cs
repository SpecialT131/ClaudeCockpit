// CentralWindow.ArtifactTabs.cs – Reiter der Anzeige claude.ai in der Zentrale: Öffnen, Bedienen, Reiterdatei, Frist zum Entladen,
//                                 Befehle 13 und 14 aus den Cockpits, Fokus nach einem Wechsel
// Stand: 2026-12-07
using System.IO;
using System.Windows.Threading;
using ClaudeCockpit.App.Hosting;
using ClaudeCockpit.App.Platform;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.App;

public partial class CentralWindow
{
    private static readonly TimeSpan TabsUnloadCheck = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TabsSaveExitWait = TimeSpan.FromSeconds(1);

    // Nur UI-Thread.
    private bool _tabsRestored;                         // die Reiterdatei ist gelesen
    private List<Action> _tabsWaiting = [];             // Handlungen, die auf das Lesen warten
    private int _tabsEpoch;                             // zählt jedes Abmelden: ein Restore danach entfällt
    private Task _tabsWrite = Task.CompletedTask;       // letztes Schreiben der Reiterdatei (Thread-Pool)
    private CentralArtifactTabsData? _tabsSaved;        // zuletzt geschriebener Schnappschuss; null = keiner
    private int _tabsCountSent = -1;                    // zuletzt an die Seite gemeldete Zahl der Reiter
    private DispatcherTimer? _tabsUnloadTimer;          // Frist zum Entladen verdeckter Reiter
    private TabView? _focusWhenReady;                   // Fokus nach dem Einrichten in dieses Steuerelement
    private bool _tabsMenuOpen;                         // Kontextmenü der Reiter offen – der vordere Reiter ist verborgen

    private static DateTimeOffset TabsNow() => TimeProvider.System.GetUtcNow();

    /// <summary>„‹n› Reiter, ‹m› geladen“ für die Protokollzeilen.</summary>
    private string TabCounts()
    {
        var view = _tabs.View;
        return $"{view.Tabs.Count} Reiter, {ArtifactTabLayout.LoadedCount(view)} geladen";   // de: Protokoll
    }

    // ── Start ───────────────────────────────────────────────────────────────────────────────────

    /// <summary>Liest die Reiterdatei einmal beim Start im Thread-Pool (aus SourceInitialized). Wirft nie.</summary>
    private async Task RestoreArtifactTabsAsync()
    {
        var epoch = _tabsEpoch;
        CentralArtifactTabsData? data = null;
        var unreadable = false;
        if (_startup.CockpitsFolder is { } folder)
        {
            try
            {
                (data, unreadable) = await Task.Run(() =>
                {
                    var read = CentralArtifactTabsFile.Load(folder);
                    return (read, read is null && File.Exists(Path.Combine(folder, CentralArtifactTabsFile.FileName)));
                });
            }
            catch (Exception ex)
            {
                Log.Warn($"{LogPrefix}{ArtifactLine}Reiter: Datei nicht gelesen ({ex.GetType().Name}).");
                unreadable = true;
            }
        }
        try
        {
            if (IsClosed || _closing) return;
            if (data is not null && epoch == _tabsEpoch)
            {
                _tabs.Restore(data.Tabs, data.Front);   // alle „nicht geladen“, nichts lädt
                Log.Info($"{LogPrefix}{ArtifactLine}Reiter: wiederhergestellt ({_tabs.View.Tabs.Count} Reiter).");
            }
            else if (unreadable)
            {
                Log.Warn($"{LogPrefix}{ArtifactLine}Reiter: Datei unlesbar; keine Reiter.");
            }
            _tabsSaved ??= Snapshot();   // so steht es in der Datei: nichts neu schreiben
            _tabsRestored = true;
            SendTabCount(force: false);
            var waiting = _tabsWaiting;
            _tabsWaiting = [];
            foreach (var action in waiting)
                Guarded("Reiter nach dem Lesen der Datei", action);   // de: Protokoll
            if (_startup.CockpitsFolder is not null)
                _ = TakeArtifactRequestAsync(atStart: true);   // Wunsch eines Cockpits, das die Zentrale gestartet hat
        }
        catch (Exception ex)
        {
            LogFailure("Wiederherstellen der Reiter", ex);   // de: Protokoll
        }
        finally
        {
            _tabsRestored = true;   // auch beim Schließen: nichts wartet mehr
        }
    }

    /// <summary>Handlung nach dem Lesen der Reiterdatei: sofort oder danach.</summary>
    private void WhenTabsRestored(Action action)
    {
        if (_tabsRestored)
            action();
        else
            _tabsWaiting.Add(action);
    }

    // ── Öffnen ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Artefakt als Reiter zeigen (Kopf, „Öffnen“): vorhandener Reiter oder neuer, Fenster öffnen oder nach vorn,
    /// laden, wenn das Modell es sagt.</summary>
    private void OpenTab(string key, string url, string? title)
    {
        using var section = UiActivity.Enter(UiSections.TabOpen);
        if (ArtifactOpenRefusal() is { } refusal)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Öffnen verworfen ({refusal}).");
            return;
        }
        if (string.IsNullOrEmpty(key) || !ArtifactLinks.TryNormalize(url, out var link))
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: kein Artefakt-Link; nichts geöffnet.");
            return;
        }
        var focus = CaptureTabFocus();
        var count = _tabs.View.Tabs.Count;
        // Derselbe Artefakt über einen Alias des Verzeichnisses (Speicher-Tabelle) ist derselbe Reiter: Schlüssel und Link des
        // Reiters bleiben, nur der Titel kommt aus dem Verzeichnis.
        var existing = _catalog is null ? null
            : ArtifactTabMatch.Existing(_tabs.Entries, key, link, x => _catalog.Lookup(x)?.Key);
        if (existing is not null && existing != key)
        {
            key = existing;
            if (_catalog?.Lookup(existing)?.Title is { } known && !string.IsNullOrWhiteSpace(known))
                title = known;
        }
        var load = _tabs.Open(key, link, title, Directory.Exists(ArtifactViewData), TabsNow());
        if (_tabs.Front is { } front && !string.IsNullOrWhiteSpace(title))
            _tabs.SetTitle(front, title);   // Titel des Eintrags von jetzt
        Log.Info($"{LogPrefix}{ArtifactLine}Reiter {(_tabs.View.Tabs.Count > count ? "neu" : "gewählt")} ({TabCounts()}).");
        var wasOpen = _artifactWindow is { IsOpen: true };
        var window = EnsureArtifactWindow();
        if (window is not null && load is not null)
            LoadTab(load);
        else if (load is not null)
            _tabs.Unload(load);
        SaveTabs();
        TabsChanged(focus);
        if (wasOpen)
            window?.BringToFront();   // auch für denselben Reiter; die Tasten sind schon los (wirft nie)
    }

    /// <summary>Das offene Fenster oder ein neues; ein neues zieht die Titel aller Reiter aus dem Verzeichnis nach.</summary>
    private ArtifactWindow? EnsureArtifactWindow()
    {
        if (_artifactWindow is { IsOpen: true } open) return open;
        var created = OpenArtifactWindow();
        if (created is not null)
            RefreshTabTitles(_tabs.View.Tabs.Select(t => t.Key));
        return created;
    }

    /// <summary>Titel aus der Tabelle des Verzeichnisses (Speicher, jeder Thread; nie der Titel der Seite) übernehmen, wo es einen
    /// kennt.</summary>
    private void RefreshTabTitles(IEnumerable<string> keys)
    {
        foreach (var key in keys.ToList())
        {
            if (_catalog?.Lookup(key)?.Title is { } title && !string.IsNullOrWhiteSpace(title))
                _tabs.SetTitle(key, title);
        }
    }

    /// <summary>UI-Thread, nach einer neuen Übersicht des Verzeichnisses: ein später eingetragener Titel (Name gelesener Artefakte)
    /// erreicht die schon offenen Reiter. Nur Speicher-Tabelle, kein Store; Kopf und Reiterdatei nur bei einer echten Änderung.
    /// Wirft nie.</summary>
    internal void RefreshTitlesFromCatalog()
    {
        try
        {
            if (_catalog is null || !_tabsRestored || _tabs.View.Tabs.Count == 0) return;
            var before = _tabs.Entries.Select(e => e.Title).ToList();
            RefreshTabTitles(_tabs.View.Tabs.Select(t => t.Key));
            if (before.SequenceEqual(_tabs.Entries.Select(e => e.Title))) return;
            if (!ArtifactViewClosing)
                _artifactWindow?.ShowTabs(_tabs.View);
            SaveTabs();
        }
        catch (Exception ex)
        {
            LogFailure("Titel der Reiter", ex);   // de: Protokoll
        }
    }

    /// <summary>artifact-tab window der Seite: Fenster ohne bestimmtes Artefakt öffnen bzw.
    /// nach vorn, nichts lädt. Wirft nie.</summary>
    internal void OpenTabsWindow()
    {
        try
        {
            if (ArtifactOpenRefusal() is { } refusal)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Fenster nicht geöffnet ({refusal}).");
                return;
            }
            AfterKeysReleased("Fenster der Reiter nicht mehr geöffnet", () => WhenTabsRestored(() =>   // de: Protokoll
            {
                if (ArtifactOpenRefusal() is { } late)
                {
                    Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Fenster nicht geöffnet ({late}).");
                    return;
                }
                if (_artifactWindow is { IsOpen: true } open)
                {
                    open.BringToFront();
                    return;
                }
                if (EnsureArtifactWindow() is null) return;
                Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Fenster ohne Artefakt geöffnet ({TabCounts()}).");
                SaveTabs();   // nur bei nachgezogenen Titeln
                TabsChanged(focusWasInTab: false);
            }));
        }
        catch (Exception ex)
        {
            LogFailure("Öffnen des Fensters der Reiter", ex);   // de: Protokoll
        }
    }

    // ── Bedienen aus der Kopfseite ─────────────────────────────────────────────────────────────────────

    /// <summary>artifact-tab der Kopfseite (Kopf, „Bedienen aus der Kopfseite“); die Aktion hat das Fenster schon geprüft.</summary>
    private void OnHeadTab(ArtifactTabMessage tab)
    {
        if (tab.Action is ArtifactTabActions.MenuOpen or ArtifactTabActions.MenuClose)
        {
            SetTabsMenu(tab.Action == ArtifactTabActions.MenuOpen);
            return;
        }
        if (tab.Key is not { } key || _tabs.UrlOf(key) is not { } url)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Bedienung eines unbekannten Reiters verworfen.");
            SetTabsMenu(open: false);   // jeder Stand an die Kopfseite gibt die Anzeige frei
            _artifactWindow?.ShowTabs(_tabs.View);   // die Leiste bekommt den Stand von jetzt
            return;
        }
        switch (tab.Action)
        {
            case ArtifactTabActions.Browser:
                LinkOpener.OpenInBrowser(url, Log);
                return;
            case ArtifactTabActions.Close:
                CloseTab(key);
                return;
            case ArtifactTabActions.CloseOthers:
                CloseOtherTabs(key);
                return;
        }
        if (ArtifactOpenRefusal() is { } refusal)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Laden verworfen ({refusal}).");
            return;
        }
        switch (tab.Action)
        {
            case ArtifactTabActions.Select:
                SelectTab(key);
                return;
            case ArtifactTabActions.Load:
            case ArtifactTabActions.Reload:
                LoadOrReloadTab(key);
                return;
        }
    }

    /// <summary>Merker „Menü offen“ setzen oder löschen und die Sichtbarkeit nachziehen. Öffnen ohne offenes Fenster oder
    /// ohne vorderen Reiter tut nichts; Schließen ohne Merker auch nichts. Wirft nie.</summary>
    private void SetTabsMenu(bool open)
    {
        try
        {
            if (open && (ArtifactViewClosing || _artifactWindow is not { IsOpen: true } || _tabs.Front is null)) return;
            if (_tabsMenuOpen == open) return;
            _tabsMenuOpen = open;
            ApplyTabsVisibility();   // legt den vorderen nach dem Einblenden wieder nach oben
        }
        catch (Exception ex)
        {
            LogFailure("Menü der Reiter", ex);   // de: Protokoll
        }
    }

    /// <summary>Einen Reiter wählen: nach vorn, Titel nachziehen, laden nur, wenn er nicht geladen ist.</summary>
    private void SelectTab(string key)
    {
        var focus = CaptureTabFocus();
        var load = SelectFront(key);
        if (load is not null)
            LoadTab(load);
        TabsChanged(focus);
    }

    /// <summary>„Laden“ bzw. „Neu laden“ – ein anderer Reiter wird zuerst gewählt; gibt das einen Schlüssel, lädt der, sonst
    /// ArtifactTabs.Load (nur für den vorderen).</summary>
    private void LoadOrReloadTab(string key)
    {
        var focus = CaptureTabFocus();
        var load = _tabs.Front == key ? null : SelectFront(key);
        load ??= _tabs.Load(key, Directory.Exists(ArtifactViewData));
        if (load is not null)
            LoadTab(load);
        TabsChanged(focus);
    }

    /// <summary>Den Reiter nach vorn holen (Titel nachziehen, Zeile, Datei); Rückgabe wie ArtifactTabs.Select.</summary>
    private string? SelectFront(string key)
    {
        var changed = _tabs.Front != key;
        RefreshTabTitles([key]);
        var load = _tabs.Select(key, Directory.Exists(ArtifactViewData), TabsNow());
        if (changed)
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter gewählt ({TabCounts()}).");
        SaveTabs();
        return load;
    }

    /// <summary>✕ an einem Reiter: Steuerelement frei, der rechte Nachbar (am Ende der linke) wird vorn, ohne zu laden.</summary>
    private void CloseTab(string key)
    {
        var focus = CaptureTabFocus();
        ReleaseTab(key);
        if (!_tabs.Close(key)) return;
        Log.Info($"{LogPrefix}{ArtifactLine}Reiter geschlossen ({TabCounts()}).");
        SaveTabs();
        TabsChanged(focus);
    }

    /// <summary>„Andere schließen“: alle übrigen frei und zu; dieser wird vorn, ohne zu laden.</summary>
    private void CloseOtherTabs(string key)
    {
        var focus = CaptureTabFocus();
        var closed = _tabs.CloseOthers(key);
        foreach (var other in closed)
            ReleaseTab(other);
        if (closed.Count > 0)
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter geschlossen ({closed.Count} andere; {TabCounts()}).");
        SaveTabs();
        TabsChanged(focus);
    }

    /// <summary>„Weiter“ im Hinweis vor der ersten Anmeldung (artifact-view-consent): der vordere Reiter lädt.</summary>
    private void ConsentArtifactView()
    {
        if (ArtifactOpenRefusal() is { } refusal)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Laden verworfen ({refusal}).");
            return;
        }
        var focus = CaptureTabFocus();
        if (_tabs.Consent() is { } load)
            LoadTab(load);
        TabsChanged(focus);
    }

    /// <summary>artifact-view-reload (älterer Typ der Kopfseite): „Neu laden“ des vorderen Reiters.</summary>
    private void ReloadFrontTab()
    {
        if (_tabs.Front is not { } front) return;
        if (ArtifactOpenRefusal() is { } refusal)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Laden verworfen ({refusal}).");
            return;
        }
        LoadOrReloadTab(front);
    }

    /// <summary>artifact-view-browser (älterer Typ der Kopfseite): „Im Browser öffnen ↗“ für den vorderen Reiter.</summary>
    private void OpenFrontTabInBrowser()
    {
        if (_tabs.Front is not { } front || _tabs.UrlOf(front) is not { } url)
        {
            Log.Info($"{LogPrefix}{ArtifactLine}„Im Browser öffnen“ ohne Artefakt verworfen.");
            return;
        }
        LinkOpener.OpenInBrowser(url, Log);
    }

    // ── Befehle 13 und 14 aus den Cockpits ─────────────────────────────────────────────────────────────

    /// <summary>Befehl 13 CentralShowArtifact (Kopf, „Befehl 13“; über den Dispatcher, nie im Hook). Wirft nie.</summary>
    private void OnShowArtifactCommand() => WhenTabsRestored(() => _ = TakeArtifactRequestAsync(atStart: false));

    /// <summary>Wunsch holen (Thread-Pool), dann wie „Anzeigen“. Wirft nie.</summary>
    private async Task TakeArtifactRequestAsync(bool atStart)
    {
        try
        {
            if (_startup.CockpitsFolder is not { } folder)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Sprung aus dem Cockpit ohne Ordner der Statusdateien verworfen.");
                return;
            }
            var request = await Task.Run(() => CentralArtifactRequest.TryTake(folder, TabsNow()));
            if (IsClosed || _closing) return;
            if (request is null)
            {
                if (!atStart)
                    Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Sprung aus dem Cockpit ohne gültigen Wunsch; nichts geöffnet.");
                return;
            }
            if (ArtifactOpenRefusal() is { } refusal)
            {
                Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Sprung aus dem Cockpit verworfen ({refusal}).");
                return;
            }
            // Schlüssel bzw. Link im Verzeichnis (Speicher-Tabelle): dessen Schlüssel und Titel, sonst die des Wunsches.
            var known = _catalog?.Lookup(request.Key) ?? _catalog?.Lookup(request.Url);
            var target = CentralArtifactTabTarget.FromRequest(request, known);
            Log.Info($"{LogPrefix}{ArtifactLine}Reiter: Sprung aus dem Cockpit{(atStart ? " (beim Start)" : "")}.");
            OpenTab(target.Key, target.Url, target.Title);
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Reiter: Sprung aus dem Cockpit gescheitert ({ex.GetType().Name}).");
        }
    }

    /// <summary>Befehl 14 CentralArtifactSignOut: ein Cockpit hat sich abgemeldet – alle frei, vergessen,
    /// Fenster zu, leere Datei; das Cockpit löscht den Datenordner danach selbst. Wirft nie.</summary>
    private void OnArtifactSignOutCommand()
    {
        if (IsClosed || _closing) return;
        var forgotten = ForgetTabsForSignOut();
        Log.Info($"{LogPrefix}{ArtifactLine}Reiter: abgemeldet aus einem Cockpit ({forgotten} Reiter vergessen).");
        _ = SaveTabsAsync(force: true);
    }

    /// <summary>Abmelden: alle Steuerelemente frei, dann SignedOut (der Hinweis vor der Anmeldung
    /// gilt wieder), Fenster zu (erst danach, damit sein Closed ohne Wirkung bleibt), Stand an die Seite. Rückgabe: Zahl der
    /// vergessenen Reiter. Die leere Datei schreibt der Aufrufer (SaveTabsAsync).</summary>
    private int ForgetTabsForSignOut()
    {
        var forgotten = _tabs.View.Tabs.Count;
        _tabsMenuOpen = false;
        ReleaseAllTabs();
        _tabs.SignedOut();
        _tabsEpoch++;   // ein Restore, das noch liest, entfällt
        CloseArtifactWindow();
        TabsChanged(focusWasInTab: false);
        return forgotten;
    }

    // ── Nach jeder Änderung ────────────────────────────────────────────────────────────────────────────

    /// <summary>Ob der Fokus gerade in einem Steuerelement eines Reiters liegt.</summary>
    private bool CaptureTabFocus()
    {
        foreach (var (_, view) in _tabViews.All)
        {
            if (WebViewFocus.IsWithin(view.Host.Handle))
                return true;
        }
        return false;
    }

    /// <summary>Nach jeder Änderung der Reiter (Kopf, „Nach jeder Änderung“). <paramref name="focusWasInTab"/> aus
    /// CaptureTabFocus vor der Änderung. Wirft nie.</summary>
    private void TabsChanged(bool focusWasInTab)
    {
        using var section = UiActivity.Enter(UiSections.TabChanged);
        try
        {
            _tabsMenuOpen = false;   // jeder neue Stand der Reiter schließt das Menü der Kopfseite
            ApplyTabsVisibility();
            MoveFocusAfterTabsChange(focusWasInTab);
            if (!ArtifactViewClosing)
                _artifactWindow?.ShowTabs(_tabs.View);   // erst nach dem Handschlag der Kopfseite; wirft nie
            SendTabCount(force: false);
            UpdateUnloadTimer();
        }
        catch (Exception ex)
        {
            LogFailure("Stand der Reiter", ex);   // de: Protokoll
        }
    }

    /// <summary>Fokus nach einer Änderung.</summary>
    private void MoveFocusAfterTabsChange(bool focusWasInTab)
    {
        var front = _tabs.Front is { } key ? _tabViews.Get(key) : null;
        if (_focusWhenReady is { } pending && !ReferenceEquals(pending, front))
            _focusWhenReady = null;   // ein anderer Reiter ist vorn
        if (ArtifactViewClosing || _artifactWindow is not { IsOpen: true } window) return;
        var visible = front is not null && ArtifactTabLayout.Visible(true, PhaseOf(_tabs.Front!));
        var move = ArtifactTabLayout.FocusAfterChange(window.IsActive, focusWasInTab,
                                                      visible && WebViewFocus.IsWithin(front!.Host.Handle), visible,
                                                      front?.Ready == true);
        switch (move)
        {
            case ArtifactTabFocusMove.Control:
                _focusWhenReady = null;
                window.FocusView(front!.Control);
                break;
            case ArtifactTabFocusMove.Head:
                _focusWhenReady = null;
                window.FocusHeadAfterBackKey(shift: false);   // Kopfseite, dort der vordere Reiter
                break;
            case ArtifactTabFocusMove.HeadUntilReady:
                window.FocusHeadAfterBackKey(shift: false);
                _focusWhenReady = front;
                break;
        }
    }

    /// <summary>Das Steuerelement ist eingerichtet: wartete der Fokus darauf (HeadUntilReady), jetzt hinein – nur, wenn es noch vorn
    /// und sichtbar ist und der Fokus nicht inzwischen in einem anderen Steuerelement liegt.</summary>
    private void FocusTabWhenReady(TabView view)
    {
        if (!ReferenceEquals(_focusWhenReady, view)) return;
        _focusWhenReady = null;
        if (_tabs.Front is not { } front || !_tabViews.IsCurrent(front, view) || !ArtifactTabLayout.Visible(true, PhaseOf(front))
            || CaptureTabFocus())
            return;
        view.Window.FocusView(view.Control);   // prüft selbst „aktiv“
    }

    /// <summary>central-artifact-tabs { count } an die geladene Seite der Zentrale; ohne <paramref name="force"/> nur bei geänderter
    /// Zahl.</summary>
    private void SendTabCount(bool force)
    {
        var count = _tabs.View.Tabs.Count;
        if ((!force && count == _tabsCountSent) || IsClosed || _closing || !Ready || Sink is not { } sink) return;
        sink.Send(HostMessages.CentralArtifactTabs(count));
        _tabsCountSent = count;
    }

    /// <summary>Handschlag der Seite der Zentrale: die Zahl der Reiter (vor dem Lesen der Datei 0, danach kommt die echte).</summary>
    private void SendArtifactTabsHandshake() => SendTabCount(force: true);

    // ── Datei ───────────────────────────────────────────────────────────────────────────────────

    private CentralArtifactTabsData Snapshot() => new(_tabs.Entries, _tabs.Front);

    /// <summary>Reiterdatei schreiben, wenn sich etwas geändert hat (Kopf, „Datei“).</summary>
    private void SaveTabs() => _ = SaveTabsAsync(force: false);

    /// <summary>Schnappschuss auf dem Dispatcher, Schreiben im Thread-Pool hinter dem vorigen; die Aufgabe endet nach diesem
    /// Schreiben. Ohne <paramref name="force"/> nichts bei gleichem Schnappschuss. Wirft nie.</summary>
    private Task SaveTabsAsync(bool force)
    {
        if (_startup.CockpitsFolder is not { } folder) return Task.CompletedTask;
        var data = Snapshot();
        if (!force && _tabsSaved is { } last && last.Front == data.Front && last.Tabs.SequenceEqual(data.Tabs))
            return _tabsWrite;
        _tabsSaved = data;
        var log = Log;
        var prefix = LogPrefix;
        _tabsWrite = _tabsWrite.ContinueWith(_ =>
        {
            try
            {
                if (!CentralArtifactTabsFile.Save(folder, data))
                {
                    if (CentralArtifactTabsFile.IsTooLarge(data))
                        log.Warn($"{prefix}{ArtifactLine}Reiter: Datei zu groß, nicht geschrieben.");
                    else
                        log.Warn($"{prefix}{ArtifactLine}Reiter: Datei nicht geschrieben (Schreibfehler).");
                }
            }
            catch (Exception ex)
            {
                log.Warn($"{prefix}{ArtifactLine}Reiter: Datei nicht geschrieben ({ex.GetType().Name}).");
            }
        }, CancellationToken.None, TaskContinuationOptions.DenyChildAttach, TaskScheduler.Default);
        return _tabsWrite;
    }

    /// <summary>Beim Beenden (Closed der Zentrale): höchstens 1 s auf die Kette warten (wie die Statusdatei). Wirft nie.</summary>
    private void WaitTabsSavedAtExit()
    {
        try
        {
            if (!_tabsWrite.Wait(TabsSaveExitWait))
                Log.Warn($"{LogPrefix}{ArtifactLine}Reiter: Datei beim Beenden nicht rechtzeitig geschrieben.");
        }
        catch (Exception ex)
        {
            Log.Warn($"{LogPrefix}{ArtifactLine}Reiter: Warten auf die Datei gescheitert ({ex.GetType().Name}).");
        }
    }

    // ── Frist ─────────────────────────────────────────────────────────────────────────

    /// <summary>Zeitgeber an nur bei offenem Fenster, Frist > 0 und einem geladenen verdeckten Reiter; sonst aus.</summary>
    private void UpdateUnloadTimer()
    {
        var run = !ArtifactViewClosing && _artifactWindow is { IsOpen: true } && Config.CentralArtifactTabsUnloadMinutes > 0
                  && ArtifactTabLayout.HasHiddenLoaded(_tabs.View);
        if (!run)
        {
            StopUnloadTimer();
            return;
        }
        if (_tabsUnloadTimer is null)
        {
            _tabsUnloadTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TabsUnloadCheck };
            _tabsUnloadTimer.Tick += OnTabsUnloadTick;
        }
        if (!_tabsUnloadTimer.IsEnabled)
            _tabsUnloadTimer.Start();
    }

    private void StopUnloadTimer() => _tabsUnloadTimer?.Stop();

    /// <summary>Einmal je Minute: verdeckte Reiter über der Frist entladen (Frist frisch aus Config). Wirft nie.</summary>
    private void OnTabsUnloadTick(object? sender, EventArgs e) => Guarded("Entladen der Reiter", () =>   // de: Protokoll
    {
        var minutes = Config.CentralArtifactTabsUnloadMinutes;
        if (ArtifactViewClosing || minutes <= 0)
        {
            UpdateUnloadTimer();
            return;
        }
        var due = _tabs.DueForUnload(TabsNow(), TimeSpan.FromMinutes(minutes));
        if (due.Count == 0)
        {
            UpdateUnloadTimer();
            return;
        }
        var focus = CaptureTabFocus();
        foreach (var key in due)
        {
            ReleaseTab(key);
            _tabs.Unload(key);   // Name und Platz bleiben; keine Datei
        }
        Log.Info($"{LogPrefix}{ArtifactLine}Reiter entladen ({due.Count}; {TabCounts()}).");
        TabsChanged(focus);
    });
}
