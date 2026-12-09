// CentralArtifactsSourceTests.cs – Quelltext-Tests der Verdrahtung des Bereichs „Artefakte“ der Zentrale im Host (App)
// Stand: 2026-12-07
using System.Text.RegularExpressions;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class CentralArtifactsSourceTests
{
    [GeneratedRegex(@"^\s*//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    /// <summary>Quelltext ohne Zeilenkommentare (Kommentare dürfen die Namen nennen).</summary>
    private static string Code(string text) => LineComment().Replace(text, "");

    /// <summary>Rumpf der Methode, deren Kopf <paramref name="head"/> enthält: bis zur nächsten Zeile, die mit vier Leerzeichen und
    /// einem Zugriffswort oder „///“ beginnt.</summary>
    private static string Body(string text, string head)
    {
        var from = text.IndexOf(head, StringComparison.Ordinal);
        Assert.True(from >= 0, $"„{head}“ nicht gefunden");
        var next = Regex.Match(text[(from + head.Length)..], @"\n    (private|public|internal|///)");
        return next.Success ? text.Substring(from, head.Length + next.Index) : text[from..];
    }

    [Fact]
    public void Nur_die_Zentrale_baut_den_Dienst_mit_Uebersicht_und_Drossel()
    {
        var central = Code(App("CentralWindow.Sessions.cs"));
        Assert.Contains("overview: OnCatalogOverview", central);
        Assert.Contains("threadCpu: ThreadCpuClock.Current", central);
        Assert.Contains("maxCores: CatalogThrottle.DefaultMaxCores", central);

        // Das Cockpit (Stufe C) bleibt ungedrosselt und ohne Übersicht.
        var cockpit = Code(App("MainWindow.ArtifactCatalog.cs"));
        Assert.Contains("new ArtifactCatalogService(", cockpit);
        Assert.DoesNotContain("threadCpu", cockpit);
        Assert.DoesNotContain("maxCores", cockpit);
        Assert.DoesNotContain("overview:", cockpit);
    }

    [Fact]
    public void ThreadCpuClock_wird_nur_als_Uhr_an_den_Dienst_gegeben()
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        var call = new Regex(@"ThreadCpuClock\.Current\s*\(");
        var users = new List<string>();
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            var code = Code(File.ReadAllText(file));
            if (Path.GetFileName(file) == "ThreadCpuClock.cs") continue;
            Assert.False(call.IsMatch(code), $"{Path.GetFileName(file)} ruft ThreadCpuClock.Current direkt auf");
            if (code.Contains("ThreadCpuClock", StringComparison.Ordinal)) users.Add(Path.GetFileName(file));
        }
        Assert.Equal(["CentralWindow.Sessions.cs"], users);
        Assert.Contains("GetThreadTimes", Code(App("Hosting", "ThreadCpuClock.cs")));
    }

    [Fact]
    public void Im_Browser_oeffnen_nie_ueber_die_Anzeige()
    {
        var artifacts = Code(App("CentralWindow.Artifacts.cs"));
        var open = Body(artifacts, "private void OpenArtifactInBrowser(");
        Assert.Contains("ArtifactViewRules.BrowserLink(", open);
        Assert.Contains(".Lookup(key)", open);
        Assert.Contains("LinkOpener.OpenInBrowser(", open);
        Assert.Contains("HostTexts.CentralArtifactUnknown", open);
        Assert.Contains("RequestOverview()", open);
        Assert.Contains("Artefakt im Browser nicht geöffnet (unbekannt oder gelöscht).", open);
        // nie über die Anzeige oder den Weg von open-link
        Assert.DoesNotContain("LinkOpener.Open(", open);
        Assert.DoesNotContain("TryShowArtifactLink", open);
        Assert.DoesNotContain("RequestArtifactView", open);
        Assert.DoesNotContain("OpenArtifactInView", open);
        Assert.DoesNotContain("ArtifactsInApp", open);

        var router = Code(App("CentralWindow.xaml.cs"));
        Assert.Matches(@"case ArtifactOpenBrowserMessage \w+:\s*\n\s*WithReply\(reply => OpenArtifactInBrowser\(", router);
    }


    [Fact]
    public void Anzeigen_geht_ueber_den_Router_in_das_Fenster_der_Zentrale()
    {
        var router = Code(App("CentralWindow.xaml.cs"));
        Assert.Matches(@"case ArtifactViewOpenMessage \w+:\s*\n\s*OpenArtifactInView\(\w+\.Key\);", router);
        Assert.Matches(@"case ArchiveAgentRequest \w+:\s*\n\s*OpenArchiveAt\(", router);

        var view = Code(App("CentralWindow.ArtifactView.cs"));
        Assert.Contains("new ArtifactTabs()", view);   // Reiter statt einer Anzeige
        var open = Body(view, "internal void OpenArtifactInView(");
        Assert.Contains("ArtifactOpenRefusal()", open);
        // Öffnen und Nach-vorn erst nach dem Loslassen von Eingabe und Leertaste (Thread-Pool, dann Dispatcher)
        Assert.Contains("AfterKeysReleased(", open);
        Assert.Contains("HeldKeys.WaitForEnterAndSpaceRelease(", Body(view, "private async Task WaitForKeysThenAsync("));
        // nur aus der Tabelle der Übersicht; unbekannt → Hinweis und neue Übersicht, gelöscht → nichts
        var after = Body(view, "private void OpenArtifactInViewAfterWait(");
        Assert.Contains("_catalog?.Lookup(key)", after);
        Assert.Contains("HostTexts.CentralArtifactUnknown", after);
        Assert.Contains("RequestOverview()", after);
        Assert.Contains("Deleted: true", after);
        Assert.Contains("RequestArtifactView(", after);
        Assert.DoesNotContain("LinkOpener", after);
    }

    [Fact]
    public void Links_der_Zentrale_nur_mit_ArtifactsInApp_in_die_Anzeige()
    {
        var settings = Code(App("CentralWindow.Settings.cs"));
        var link = Body(settings, "private void OpenCentralLink(");
        Assert.Contains("LinkOpener.Open(uri, _files, reply, Log, TryShowArtifactLink);", link);

        var show = Body(Code(App("CentralWindow.ArtifactView.cs")), "internal bool TryShowArtifactLink(");
        var normalize = show.IndexOf("ArtifactLinks.TryNormalize(", StringComparison.Ordinal);
        var off = show.IndexOf("if (!Config.ArtifactsInApp) return false;", StringComparison.Ordinal);
        var request = show.IndexOf("RequestArtifactView(", StringComparison.Ordinal);
        Assert.True(normalize >= 0 && off > normalize, "erst normalisieren, dann ohne Anzeige wie Stufe A in den Browser");
        Assert.True(request > off, "die Anzeige nur mit artifacts.inApp");
        // mit eingeschalteter Anzeige nie still in den Browser: jede andere Ablehnung nimmt den Link an und öffnet nichts
        var refusal = show.IndexOf("ArtifactOpenRefusal()", StringComparison.Ordinal);
        Assert.True(refusal > off && refusal < request, "Ablehnung nach der Einstellung, vor dem Anzeigen");
        Assert.Contains("nichts geöffnet", show);
        Assert.Contains("ArtifactLinks.ExternalKey(", show);   // ohne Eintrag nie der Link als Schlüssel
        Assert.DoesNotContain("LinkOpener", show);
    }

    [Fact]
    public void O3_ist_entfallen()   // kein Zurückhalten mit Hinweis mehr, die Zentrale hat eine Anzeige
    {
        var src = Path.Combine(Repository.Root(), "src");
        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            var code = Code(File.ReadAllText(file));   // Kommentare dürfen die Geschichte nennen
            Assert.DoesNotContain("CentralArtifactInCockpit", code);
            Assert.DoesNotContain("CentralArtifactNoView", code);
            Assert.DoesNotContain("HoldsArtifactLink", code);
            Assert.DoesNotContain("HoldArtifactLink", code);
        }
    }

    [Fact]
    public void Anzeige_der_Zentrale_nur_im_eigenen_Fenster_ohne_Andocken()
    {
        var window = Code(App("ArtifactWindow.xaml.cs"));
        Assert.Contains("Action<ArtifactWindow>? Dock", window);
        Assert.Contains("string PlacementPath", window);
        Assert.DoesNotContain("ThrowIfNull(context.Dock)", window);
        Assert.Contains("context.PlacementPath", window);
        Assert.Contains("CockpitOrigin.ArtifactWindowPage + CentralFragment", window);
        Assert.Contains("private const string CentralFragment = \"#central\";", window);
        var router = Body(window, "private protected override void RouteCore(");
        Assert.Contains("_context.Dock is not { } dock", router);
        Assert.Contains("Ignore(WebMessageParser.TypeName(message), NoDockReason)", router);

        // Das Cockpit gibt Andocken und seine Lage wie bisher.
        var cockpit = Code(App("MainWindow.ArtifactWindow.cs"));
        Assert.Contains("Dock: window => FromArtifactWindow(window, \"artifact-view-dock\", DockArtifactView)", cockpit);
        Assert.Contains("PlacementPath: WindowPlacementStore.DefaultArtifactWindowPath", cockpit);

        var central = Code(App("CentralWindow.ArtifactView.cs"));
        Assert.Contains("Dock: null", central);
        Assert.Contains("PlacementPath: WindowPlacementStore.DefaultCentralArtifactWindowPath", central);
        Assert.Contains("WindowPlacementStore.Load(WindowPlacementStore.DefaultCentralArtifactWindowPath", central);
        Assert.Contains("ArtifactWindowPlacement.Choose(", central);
        Assert.Contains("_sessionArtifactPlacement ??", central);
        Assert.Contains("HostTexts.ArtifactWindowTitle(", Code(App("ArtifactWindow.xaml.cs")));
        Assert.Contains("Folder: CentralArtifactFolder", central);
        Assert.Contains("private static string CentralArtifactFolder => WindowTexts.Current.Hub;", central);   // de: „Zentrale“, en: „Hub“
        // Datenordner wie im Cockpit, samt Prüf-Option (--cockpit-artifact-view-data)
        Assert.Contains("_startup.Options?.ArtifactViewData ?? ArtifactViewEnvironment.DefaultFolder", central);

        var store = Code(App("Platform", "WindowPlacementStore.cs"));
        Assert.Contains("public static string DefaultCentralArtifactWindowPath", store);
        Assert.Contains("\"central-artifact-window.json\"", store);
    }

    [Fact]
    public void Zentrale_schliesst_Nebenfenster_vor_dem_Watcher()
    {
        var closing = Body(Code(App("CentralWindow.xaml.cs")), "private void OnCentralClosing(");
        var merker = closing.IndexOf("_closingSideWindows = true;", StringComparison.Ordinal);
        var view = closing.IndexOf("CloseArtifactViewForExit", StringComparison.Ordinal);
        var watcher = closing.IndexOf("_watcher.Dispose", StringComparison.Ordinal);
        Assert.True(merker >= 0 && view > merker, "Merker vor dem Schließen der Anzeige");
        Assert.True(watcher > view, "Anzeige vor dem Ende der Beobachtung von config.json zu");

        var exit = Body(Code(App("CentralWindow.ArtifactView.cs")), "internal void CloseArtifactViewForExit(");
        Assert.True(exit.IndexOf("_artifactWindow?.Close()", StringComparison.Ordinal)
                    < exit.IndexOf("CloseArtifactView()", StringComparison.Ordinal), "erst das Fenster, dann die Anzeige");
        Assert.Contains("ReleaseArtifactViewAtExit", Body(Code(App("CentralWindow.xaml.cs")), "private protected override void ReleaseOwnResources("));
    }

    [Fact]
    public void Abmelden_der_Zentrale_leert_vor_EraseAsync()
    {
        var signOut = Body(Code(App("CentralWindow.Settings.cs")), "private async Task SignOutArtifactViewAsync(");
        var clear = signOut.IndexOf("ClearDataAsync()", StringComparison.Ordinal);
        var forget = signOut.IndexOf("ForgetTabsForSignOut()", StringComparison.Ordinal);
        var save = signOut.IndexOf("await SaveTabsAsync(force: true)", StringComparison.Ordinal);
        var erase = signOut.IndexOf("ArtifactDataEraser.EraseAsync(", StringComparison.Ordinal);
        Assert.True(clear >= 0 && forget > clear && save > forget && erase > save,
                    "Leeren über ein eingerichtetes Steuerelement, alle frei samt SignedOut und Fenster zu, leere Reiterdatei abwarten, dann EraseAsync");
        Assert.Contains(".Ready)", signOut);   // nur ein eingerichtetes leert (sonst der Ersatzweg)
        Assert.DoesNotContain("cleared: false", signOut);

        // Alle Steuerelemente frei, bevor SignedOut gilt und das Fenster zugeht (Datei in Kopf, CentralWindow.ArtifactTabs.cs).
        var forgetBody = Body(Code(App("CentralWindow.ArtifactTabs.cs")), "private int ForgetTabsForSignOut(");
        var release = forgetBody.IndexOf("ReleaseAllTabs()", StringComparison.Ordinal);
        var signedOut = forgetBody.IndexOf("_tabs.SignedOut()", StringComparison.Ordinal);
        var window = forgetBody.IndexOf("CloseArtifactWindow()", StringComparison.Ordinal);
        Assert.True(release >= 0 && signedOut > release && window > signedOut, "alle frei, SignedOut, dann Fenster zu");
        Assert.Contains("_tabsEpoch++", forgetBody);   // ein noch laufendes Lesen der Datei stellt die Reiter nicht wieder her
    }

    [Fact]
    public void Einstellung_aus_schliesst_die_Anzeige_der_Zentrale()
    {
        var settings = Code(App("CentralWindow.Settings.cs"));
        Assert.Contains("ApplyArtifactsInApp();", Body(settings, "private void SetArtifactsInApp("));
        Assert.Contains("ApplyArtifactsInApp();", Body(settings, "private void OnConfigChanged("));
        var apply = Body(Code(App("CentralWindow.ArtifactView.cs")), "private void ApplyArtifactsInApp(");
        Assert.Contains("!Config.ArtifactsInApp", apply);
        Assert.Contains("CloseArtifactView()", apply);
    }

    [Fact]
    public void Einrichten_der_Anzeige_scheitert_ohne_Wiederholen()   // 0x8007139F, Fehler mit Hinweis im Kopf, kein Schleife
    {
        var start = Body(Code(App("CentralWindow.ArtifactView.cs")), "private async Task StartArtifactViewAsync(");
        Assert.Contains("_tabs.Failed(current, ArtifactViewReasons.LoadFailed)", start);   // „Mehrere Artefakte“: je Reiter
        Assert.Contains("0x{ex.HResult:X8}", start);   // Typ und HRESULT, sonst nichts
        Assert.DoesNotContain("StartArtifactViewAsync(", start[(start.IndexOf('{') + 1)..]);   // kein Neuversuch aus sich selbst
        Assert.DoesNotContain("LoadTab(", start);
    }

    [Fact]
    public void Modus_der_Zentrale_steht_in_der_Teildatei()
    {
        var main = Code(App("Hosting", "ArtifactCatalogService.cs"));
        var central = Code(App("Hosting", "ArtifactCatalogService.Central.cs"));
        Assert.Contains("internal sealed partial class ArtifactCatalogService", main);
        Assert.Contains("internal sealed partial class ArtifactCatalogService", central);
        foreach (var member in new[] { "private TimeSpan? StepCentral(", "private bool Sweep(", "private bool ServiceOverview(", "private bool TryOverview(",
                                       "private void SerializeOverview(", "private bool TakeScope(", "public void SetOverviewStage(", "public void RequestOverview(" })
        {
            Assert.Contains(member, central);
            Assert.DoesNotContain(member, main);
        }
        Assert.Contains("private TimeSpan? Step(", main);   // der Weg des Cockpits bleibt in der Hauptdatei
        Assert.Contains("private bool Scan(", main);
    }

    [Fact]
    public void Nach_dem_Durchgang_beim_Schliessen_nichts_mehr_und_minimiert_keine_Sitzungen()
    {
        var step = Body(Code(App("Hosting", "ArtifactCatalogService.Central.cs")), "private TimeSpan? StepCentral(");
        var sweep = step.IndexOf("ok = Sweep(", StringComparison.Ordinal);
        var stop = step.IndexOf("if (stop.IsCancellationRequested) return null;", sweep, StringComparison.Ordinal);
        var sessions = step.IndexOf("TrySessions()", StringComparison.Ordinal);
        var overview = step.LastIndexOf("ServiceOverview()", StringComparison.Ordinal);
        Assert.True(sweep > 0, "kein Sweep in StepCentral");
        Assert.True(stop > sweep && stop < sessions && stop < overview, "nach dem Durchgang fehlt die Prüfung auf stop vor Sitzungen und Übersicht");
        // minimiert (Off) bleibt der Wunsch nach den Sitzungen stehen: die Stufe wird vor dem Verbrauchen des Merkers geprüft
        Assert.Contains("OverviewStage != ArtifactsStage.Off && Interlocked.Exchange(ref _sessionsWanted, 0) == 1", step);
    }

    [Fact]
    public void Grosse_Uebersicht_wird_auf_dem_Relay_serialisiert_und_verglichen()
    {
        var service = Code(App("Hosting", "ArtifactCatalogService.cs")) + Code(App("Hosting", "ArtifactCatalogService.Central.cs"));
        Assert.Contains("new SerialRelay<OverviewOut>(SerializeOverview)", service);
        Assert.Single(Regex.Matches(service, @"HostMessages\.CentralArtifacts\("));
        var serialize = Body(service, "private void SerializeOverview(");
        Assert.Contains("HostMessages.CentralArtifacts(", serialize);
        Assert.Contains("string.Equals(json, _overviewJson, StringComparison.Ordinal)", serialize);
        // auf dem UI-Thread nur noch die fertige Zeichenkette
        var show = Body(service, "private void ShowOverview(");
        Assert.DoesNotContain("HostMessages", show);
    }
}
