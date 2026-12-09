// CentralArtifactTabsSourceTests.cs – Quelltext-Wächter der Reiter der Anzeige claude.ai im Fenster der Zentrale (App)
// Stand: 2026-11-25
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralArtifactTabsSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    /// <summary>Rumpf der Methode, deren Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort oder „///“ beginnt (wie CentralArtifactsSourceTests).</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal|///)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    private static int Count(string text, string word) => Regex.Matches(text, Regex.Escape(word)).Count;

    /// <summary>Quelltext aller C#-Dateien der App ohne obj und bin, ohne Zeilenkommentare.</summary>
    private static IEnumerable<(string Name, string Code)> AppFiles()
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            yield return (Path.GetFileName(file), Code(File.ReadAllText(file)));
        }
    }

    [Fact]
    public void Ereignisse_gelten_nur_fuer_den_aktuellen_Host_seines_Schluessels()
    {
        var view = Code(App("CentralWindow.ArtifactView.cs"));
        Assert.Contains("private readonly ArtifactTabSlots<TabView> _tabViews", view);
        foreach (var head in new[] { "private void OnTabLoaded(", "private void OnTabFailed(", "private void OnTabBackKey(" })
            Assert.Contains("_tabViews.KeyOf(view)", Body(view, head));

        // Nach dem Einrichten zuerst die Prüfung, dann alles andere; der Fehlerweg endet still für ein abgelöstes Steuerelement.
        var start = Body(view, "private async Task StartArtifactViewAsync(");
        var init = start.IndexOf("await host.InitializeAsync()", StringComparison.Ordinal);
        var current = start.IndexOf("_tabViews.KeyOf(created) is not { } current) return;", StringComparison.Ordinal);
        var ready = start.IndexOf("created.Ready = true", StringComparison.Ordinal);
        Assert.True(init >= 0 && current > init && ready > current, "erst prüfen, ob der Host noch der des Schlüssels ist");
        Assert.Contains("_tabViews.KeyOf(view)", start[start.IndexOf("catch (Exception ex)", StringComparison.Ordinal)..]);
        // Die Ereignisse binden die Instanz des Steuerelements, nicht den Schlüssel.
        Assert.Contains("host.Loaded += () => OnTabLoaded(created);", start);
        Assert.Contains("host.Failed += reason => OnTabFailed(created, reason);", start);
        Assert.Contains("host.BackKey += shift => OnTabBackKey(created, shift);", start);
    }

    [Fact]
    public void Befehle_13_und_14_vor_dem_allgemeinen_BringToFront_ueber_den_Dispatcher()
    {
        var command = Body(Code(App("CentralWindow.xaml.cs")), "private void OnCentralCommand(");
        var show = command.IndexOf("command == CentralCommand.CentralShowArtifact", StringComparison.Ordinal);
        var signOut = command.IndexOf("command == CentralCommand.CentralArtifactSignOut", StringComparison.Ordinal);
        var front = command.IndexOf("BringToFront();", StringComparison.Ordinal);
        Assert.True(show >= 0 && signOut >= 0 && front > show && front > signOut, "13 und 14 vor dem BringToFront des Hauptfensters");
        Assert.Contains("Dispatcher.BeginInvoke(new Action(() => Guarded(\"Sprung aus dem Cockpit\", OnShowArtifactCommand)));", command);
        Assert.Contains("Dispatcher.BeginInvoke(new Action(() => Guarded(\"Abmelden aus einem Cockpit\", OnArtifactSignOutCommand)));", command);

        var tabs = Code(App("CentralWindow.ArtifactTabs.cs"));
        // 14: alle frei, vergessen, leere Datei – das Löschen macht das Cockpit, die Zentrale holt nichts nach vorn.
        var sign = Body(tabs, "private void OnArtifactSignOutCommand(");
        Assert.Contains("ForgetTabsForSignOut()", sign);
        Assert.Contains("SaveTabsAsync(force: true)", sign);
        Assert.DoesNotContain("ArtifactDataEraser", sign);
        Assert.DoesNotContain("ClearDataAsync", sign);
        Assert.DoesNotContain("BringToFront", sign);
        // 13: erst nach dem Lesen der Datei, Wunsch im Thread-Pool, Ablehnung vor dem Öffnen, Ziel nach dem Verzeichnis.
        Assert.Contains("WhenTabsRestored(", Body(tabs, "private void OnShowArtifactCommand("));
        var take = Body(tabs, "private async Task TakeArtifactRequestAsync(");
        var run = take.IndexOf("await Task.Run(() => CentralArtifactRequest.TryTake(", StringComparison.Ordinal);
        var refusal = take.IndexOf("ArtifactOpenRefusal()", StringComparison.Ordinal);
        var target = take.IndexOf("CentralArtifactTabTarget.FromRequest(", StringComparison.Ordinal);
        var open = take.IndexOf("OpenTab(", StringComparison.Ordinal);
        Assert.True(run >= 0 && refusal > run && target > refusal && open > target, "TryTake im Thread-Pool, Ablehnung, Ziel, Öffnen");
        Assert.DoesNotContain("BringToFront", take);   // nach vorn holt OpenTab nur das Fenster der Anzeige
        var openTab = Body(tabs, "private void OpenTab(");
        Assert.Contains("window?.BringToFront()", openTab);
        Assert.DoesNotContain("this.BringToFront", openTab);
    }

    [Fact]
    public void Reiterdatei_nur_im_Thread_Pool_und_Restore_vor_dem_Wunsch()
    {
        var tabs = Code(App("CentralWindow.ArtifactTabs.cs"));
        var restore = Body(tabs, "private async Task RestoreArtifactTabsAsync(");
        var run = restore.IndexOf("await Task.Run(", StringComparison.Ordinal);
        var load = restore.IndexOf("CentralArtifactTabsFile.Load(", StringComparison.Ordinal);
        var apply = restore.IndexOf("_tabs.Restore(", StringComparison.Ordinal);
        var count = restore.IndexOf("SendTabCount(", StringComparison.Ordinal);
        var waiting = restore.IndexOf("foreach (var action in waiting)", StringComparison.Ordinal);
        var take = restore.IndexOf("TakeArtifactRequestAsync(atStart: true)", StringComparison.Ordinal);
        Assert.True(run >= 0 && load > run, "Lesen im Thread-Pool");
        Assert.True(apply > load && count > apply && waiting > count && take > waiting,
                    "Restore, Zahl an die Seite, wartende Handlungen, zuletzt der Wunsch eines Cockpits");
        Assert.Contains("epoch == _tabsEpoch", restore);   // ein Abmelden währenddessen gewinnt

        var save = Body(tabs, "private Task SaveTabsAsync(");
        var chain = save.IndexOf("_tabsWrite = _tabsWrite.ContinueWith(", StringComparison.Ordinal);
        var write = save.IndexOf("CentralArtifactTabsFile.Save(", StringComparison.Ordinal);
        Assert.True(chain >= 0 && write > chain, "Schreiben hinter dem vorigen, im Thread-Pool");
        Assert.Contains("TaskScheduler.Default", save);
        Assert.Contains("Reiter: Datei zu groß, nicht geschrieben.", save);
        Assert.True(save.IndexOf("var data = Snapshot();", StringComparison.Ordinal) < chain, "Schnappschuss auf dem Dispatcher");

        // In der Zentrale fassen nur diese Stellen Reiterdatei und Wunsch an; das Öffnen wartet auf das Lesen.
        var central = AppFiles().Where(f => f.Name.StartsWith("CentralWindow", StringComparison.Ordinal)).ToList();
        Assert.Equal(1, central.Sum(f => Count(f.Code, "CentralArtifactTabsFile.Load(")));
        Assert.Equal(1, central.Sum(f => Count(f.Code, "CentralArtifactTabsFile.Save(")));
        Assert.Equal(1, central.Sum(f => Count(f.Code, "CentralArtifactRequest.TryTake(")));
        Assert.Contains("WhenTabsRestored(() => OpenTab(", Body(Code(App("CentralWindow.ArtifactView.cs")), "private void RequestArtifactView("));
        Assert.Contains("WhenTabsRestored(", Body(tabs, "internal void OpenTabsWindow("));
        Assert.Contains("_ = RestoreArtifactTabsAsync();", Body(Code(App("CentralWindow.xaml.cs")), "private void OnCentralSourceInitialized("));
    }

    [Fact]
    public void Tueren_der_Reiter_im_Router()
    {
        var router = Body(Code(App("CentralWindow.xaml.cs")), "private void RouteCentral(");
        var page = router[router.IndexOf("case ArtifactTabMessage tab:", StringComparison.Ordinal)..];
        Assert.True(page.IndexOf("ArtifactTabDoors.CentralPageAccepts(tab.Action)", StringComparison.Ordinal)
                    < page.IndexOf("OpenTabsWindow();", StringComparison.Ordinal), "erst die Tür, dann das Fenster");
        Assert.DoesNotContain("Platzhalter", router);

        var window = Body(Code(App("ArtifactWindow.xaml.cs")), "private protected override void RouteCore(");
        var tab = window[window.IndexOf("case ArtifactTabMessage tab:", StringComparison.Ordinal)..];
        var noTabs = tab.IndexOf("_context.Tab is not { } handler", StringComparison.Ordinal);
        var head = tab.IndexOf("ArtifactTabDoors.HeadAccepts(tab.Action)", StringComparison.Ordinal);
        var post = tab.IndexOf("Post(\"Reiter\", () => handler(this, tab));", StringComparison.Ordinal);
        Assert.True(noTabs >= 0 && head > noTabs && post > head, "ohne Reiter verworfen, dann nur die Aktionen der Kopfseite");

        // Das Fenster des Cockpits gibt keine Reiter (Dock gesetzt, ohne Tabs und Tab) und bleibt unverändert.
        var cockpit = Code(App("MainWindow.ArtifactWindow.cs"));
        Assert.DoesNotMatch(@"\bTabs?:", cockpit);   // keine benannten Argumente Tabs/Tab (CloseTab: trifft das nicht)
        var central = Code(App("CentralWindow.ArtifactView.cs"));
        Assert.Contains("Tabs: () => _tabs.View", central);
        Assert.Contains("Tab: (window, tab) => FromArtifactWindow(window, \"artifact-tab\", () => OnHeadTab(tab))", central);
    }

    [Fact]
    public void Kopfseite_ueber_beiden_Zeilen_und_artifact_tabs_nur_mit_Reitern()
    {
        var window = Code(App("ArtifactWindow.xaml.cs"));
        Assert.Contains("if (context.Tabs is not null)\n            Grid.SetRowSpan(HeadContainer, 2);", window.Replace("\r\n", "\n"));
        var handshake = Body(window, "private void SendHandshake(");
        Assert.Contains("_context.Tabs is { } tabs ? HostMessages.ArtifactTabs(tabs()) : HostMessages.ArtifactView(_context.Status())", handshake);
        var status = Body(window, "internal void ShowStatus(");
        Assert.True(status.IndexOf("ShowTabs(tabs())", StringComparison.Ordinal) < status.IndexOf("HostMessages.ArtifactView(status)", StringComparison.Ordinal));
    }

    [Fact]
    public void Speicherziel_nur_im_Host_kein_Anhalten_und_nach_dem_Neuaufbau_wieder_darueber()
    {
        foreach (var (name, code) in AppFiles())
        {
            Assert.DoesNotContain("TrySuspendAsync", code);   // kein Anhalten: Zeitgeber der Artefakte laufen weiter
            if (name != "ArtifactViewHost.cs")
                Assert.DoesNotContain("MemoryUsageTargetLevel", code);   // Kern nur im Host
        }
        var host = Body(Code(App("Hosting", "ArtifactViewHost.cs")), "public void SetMemoryTarget(");
        Assert.Contains("if (_closed || _core is not { } core || _memoryLow == low) return;", host);
        Assert.Contains("CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal", host);

        var view = Code(App("CentralWindow.ArtifactView.cs"));
        var apply = Body(view, "private void ApplyTabsVisibility(");
        Assert.Contains("ArtifactTabLayout.Visible(key == view.Front, phase)", apply);
        Assert.Contains("tab.Host.SetMemoryTarget(ArtifactTabLayout.LowMemory(visible, minimized))", apply);
        Assert.Contains("WindowPosition.BringChildToTop(top)", apply);
        // Nach dem Neuaufbau der Kopfseite und beim Minimieren erneut (HeadRebuilt, StateChanged).
        Assert.Contains("created.HeadRebuilt += OnArtifactHeadRebuilt;", view);
        Assert.Contains("created.StateChanged += (_, _) => OnArtifactWindowStateChanged(opened);", view);
        Assert.Contains("ApplyTabsVisibility", Body(view, "private void OnArtifactHeadRebuilt("));
        var rebuilt = Body(Code(App("ArtifactWindow.xaml.cs")), "internal new async Task RebuildWebViewAsync(");
        Assert.True(rebuilt.IndexOf("await base.RebuildWebViewAsync()", StringComparison.Ordinal)
                    < rebuilt.IndexOf("HeadRebuilt?.Invoke(this)", StringComparison.Ordinal));
    }

    [Fact]
    public void Kontextmenue_der_Reiter_verbirgt_den_vorderen_und_jeder_Weg_gibt_ihn_frei()
    {
        var tabs = Code(App("CentralWindow.ArtifactTabs.cs"));
        var view = Code(App("CentralWindow.ArtifactView.cs"));
        // menu-open/menu-close ohne Schlüssel gleich zu Beginn des Routers, vor der Suche nach dem Reiter.
        var router = Body(tabs, "private void OnHeadTab(");
        Assert.True(router.IndexOf("ArtifactTabActions.MenuOpen or ArtifactTabActions.MenuClose", StringComparison.Ordinal)
                    < router.IndexOf("tab.Key is not { } key", StringComparison.Ordinal));
        Assert.Contains("SetTabsMenu(tab.Action == ArtifactTabActions.MenuOpen)", router);
        Assert.Contains("SetTabsMenu(open: false)", router);   // auch der Stand an die Kopfseite bei einem unbekannten Reiter
        // Sichtbarkeit über Shown, Speicherziel weiter über Visible.
        var apply = Body(view, "private void ApplyTabsVisibility(");
        Assert.Contains("ArtifactTabLayout.Shown(visible, _tabsMenuOpen)", apply);
        Assert.Contains("ArtifactTabLayout.LowMemory(visible, minimized)", apply);
        // Freigabewege: jeder Stand der Reiter, Neuaufbau der Kopfseite, Deaktivieren, Schließen, Abmelden.
        Assert.Contains("_tabsMenuOpen = false;", Body(tabs, "private void TabsChanged("));
        Assert.Contains("_tabsMenuOpen = false;", Body(tabs, "private int ForgetTabsForSignOut("));
        Assert.Contains("_tabsMenuOpen = false;", Body(view, "private void OnArtifactHeadRebuilt("));
        Assert.Contains("_tabsMenuOpen = false;", Body(view, "private void OnArtifactWindowClosing("));
        Assert.Contains("_tabsMenuOpen = false;", Body(view, "private void OnArtifactWindowClosed("));
        Assert.Contains("SetTabsMenu(open: false)", Body(view, "private void OnArtifactWindowDeactivated("));
        Assert.Contains("created.Deactivated += OnArtifactWindowDeactivated;", view);
        Assert.Contains("window.Deactivated -= OnArtifactWindowDeactivated;", Body(view, "private void OnArtifactWindowClosed("));
        // Öffnen ohne Fenster oder ohne vorderen Reiter tut nichts.
        var set = Body(tabs, "private void SetTabsMenu(");
        Assert.Contains("_artifactWindow is not { IsOpen: true } || _tabs.Front is null", set);
    }

    [Fact]
    public void Frist_liest_die_Einstellung_bei_jeder_Pruefung_und_laeuft_nur_mit_verdeckten_geladenen()
    {
        var tabs = Code(App("CentralWindow.ArtifactTabs.cs"));
        var update = Body(tabs, "private void UpdateUnloadTimer(");
        Assert.Contains("_artifactWindow is { IsOpen: true }", update);
        Assert.Contains("Config.CentralArtifactTabsUnloadMinutes > 0", update);
        Assert.Contains("ArtifactTabLayout.HasHiddenLoaded(_tabs.View)", update);
        Assert.Contains("StopUnloadTimer()", update);
        var tick = Body(tabs, "private void OnTabsUnloadTick(");
        Assert.Contains("var minutes = Config.CentralArtifactTabsUnloadMinutes;", tick);
        Assert.Contains("_tabs.DueForUnload(TabsNow(), TimeSpan.FromMinutes(minutes))", tick);
        Assert.True(tick.IndexOf("ReleaseTab(key)", StringComparison.Ordinal) < tick.IndexOf("_tabs.Unload(key)", StringComparison.Ordinal));
        Assert.DoesNotContain("SaveTabs", tick);   // Entladen ändert die Datei nicht
        Assert.Contains("TimeSpan.FromSeconds(60)", tabs);
    }

    [Fact]
    public void Abmelden_im_Cockpit_folgt_dem_Plan_und_loescht_die_Datei_nur_ohne_erreichbare_Zentrale()
    {
        var main = Code(App("MainWindow.CentralArtifact.cs"));
        var body = Body(main, "private void SignOutCentralArtifacts(");
        Assert.Contains("CentralArtifactSignOutPlan.Decide(", body);
        Assert.Contains("CentralArtifactTabsFile.Delete(folder)", body);
        // vor dem Löschen noch einmal suchen, und gelöscht wird nur im Zweig DeleteFile
        Assert.True(body.IndexOf("FindRunningCentral(folder)", StringComparison.Ordinal)
                    < body.IndexOf("step == CentralArtifactSignOutStep.DeleteFile", StringComparison.Ordinal));
        Assert.Equal(1, Count(main, "CentralArtifactTabsFile.Delete("));
        // das Cockpit schreibt die Reiterdatei nie (nur löschen); die Zentrale bleibt die einzige Schreiberin
        Assert.DoesNotContain("CentralArtifactTabsFile.Save(", main);
        // Das Abmelden läuft im Thread-Pool, nie auf dem UI-Thread.
        Assert.Contains("await Task.Run(() => SignOutCentralArtifacts(folder));", Body(main, "private async Task SignOutCentralArtifactsAsync("));
    }}
