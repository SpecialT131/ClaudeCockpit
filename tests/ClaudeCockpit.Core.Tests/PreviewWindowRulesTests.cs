// PreviewWindowRulesTests.cs – Entscheidungen des Hauptfensters über Vorschaufenster (PreviewWindowRules)
// Stand: 2026-11-08
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Files;

namespace ClaudeCockpit.Core.Tests;

public sealed class PreviewWindowRulesTests
{
    private static PreviewWindowEntry Entry(string tab, string path) => new(tab, path, "doc", PreviewViewState.Default);

    [Fact]
    public void Gruende_wie_in_den_Protokollzeilen()
    {
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.CockpitClosing);
        Assert.Equal("schon abgedockt", PreviewWindowRules.AlreadyDetached);
        Assert.Equal("zu viele Vorschaufenster", PreviewWindowRules.TooMany);
        Assert.Equal("Pfad gesperrt", PreviewWindowRules.PathDenied);
        Assert.Equal("Fenster schon zu", PreviewWindowRules.WindowGone);
        Assert.Equal("Hauptseite nicht geladen", PreviewWindowRules.MainPageNotLoaded);
        Assert.Equal("Seite neu geladen", PreviewWindowRules.PageReloaded);
    }

    [Fact]
    public void Abdocken_nach_einem_Neuladen_der_Hauptseite_verworfen()
    {
        // Lädt die Hauptseite während des Wartens auf das Loslassen der Eingabetaste neu, zählt die neue Seite ab p1; das
        // Fenster des alten Reiters bekäme sonst eine Kennung, die die neue Seite selbst vergibt.
        var registry = new PreviewWindowRegistry();
        Assert.Null(PreviewWindowRules.UndockRefusal(false, registry, "p1", @"C:\w\a.md", samePage: true));
        Assert.Equal("Seite neu geladen", PreviewWindowRules.UndockRefusal(false, registry, "p1", @"C:\w\a.md", samePage: false));
        // Das Beenden geht vor; sonst vor jedem anderen Grund (kein Fenster nach vorn für eine Seite, die es nicht mehr gibt).
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.UndockRefusal(true, registry, "p1", @"C:\w\a.md", samePage: false));
        Assert.Equal("Seite neu geladen", PreviewWindowRules.UndockRefusal(false, registry, "p1", null, samePage: false));
        Assert.True(registry.TryAdd(Entry("p1", @"C:\w\a.md")));
        Assert.Equal("Seite neu geladen", PreviewWindowRules.UndockRefusal(false, registry, "p1", @"C:\w\a.md", samePage: false));
        Assert.Equal("Seite neu geladen", PreviewWindowRules.UndockRefusal(false, registry, "p2", @"C:\w\a.md", samePage: false));
        for (var i = 2; i <= PreviewWindowRegistry.MaxWindows; i++)
            Assert.True(registry.TryAdd(Entry($"p{i}", $@"C:\w\{i}.md")));
        Assert.Equal("Seite neu geladen", PreviewWindowRules.UndockRefusal(false, registry, "p13", @"C:\w\x.md", samePage: false));
        // Dieselbe Seite: alles wie ohne Angabe.
        Assert.Equal("zu viele Vorschaufenster", PreviewWindowRules.UndockRefusal(false, registry, "p13", @"C:\w\x.md", samePage: true));
    }

    [Fact]
    public void Abdocken_prueft_in_dieser_Reihenfolge()
    {
        var registry = new PreviewWindowRegistry();
        Assert.Null(PreviewWindowRules.UndockRefusal(false, registry, "p1", @"C:\w\a.md"));
        // Das Cockpit schließt: vor allem anderen, auch bei gesperrtem Pfad.
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.UndockRefusal(true, registry, "p1", null));
        Assert.True(registry.TryAdd(Entry("p1", @"C:\w\a.md")));
        // Schon abgedockt: dieselbe Kennung (vor dem Pfad) oder dieselbe Datei unter anderer Kennung (Schreibweise egal).
        Assert.Equal("schon abgedockt", PreviewWindowRules.UndockRefusal(false, registry, "p1", null));
        Assert.Equal("schon abgedockt", PreviewWindowRules.UndockRefusal(false, registry, "p2", "c:/W/A.md"));
        Assert.Equal("Pfad gesperrt", PreviewWindowRules.UndockRefusal(false, registry, "p2", null));
        Assert.Equal("Pfad gesperrt", PreviewWindowRules.UndockRefusal(false, registry, "p2", "  "));
        Assert.Null(PreviewWindowRules.UndockRefusal(false, registry, "p2", @"C:\w\b.md"));
        for (var i = 2; i <= PreviewWindowRegistry.MaxWindows; i++)
            Assert.True(registry.TryAdd(Entry($"p{i}", $@"C:\w\{i}.md")));
        Assert.Equal(12, registry.Count);
        // Zwölf offen: zu viele, vor dem Pfad; die eigene Kennung bleibt „schon abgedockt“, das Beenden geht vor.
        Assert.Equal("zu viele Vorschaufenster", PreviewWindowRules.UndockRefusal(false, registry, "p13", null));
        Assert.Equal("zu viele Vorschaufenster", PreviewWindowRules.UndockRefusal(false, registry, "p13", @"C:\w\5.md"));
        Assert.Equal("schon abgedockt", PreviewWindowRules.UndockRefusal(false, registry, "p5", @"C:\w\x.md"));
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.UndockRefusal(true, registry, "p5", @"C:\w\x.md"));
        registry.Remove("p12");
        Assert.Null(PreviewWindowRules.UndockRefusal(false, registry, "p13", @"C:\w\x.md"));
        Assert.Throws<ArgumentNullException>(() => PreviewWindowRules.UndockRefusal(false, null!, "p1", @"C:\w\a.md"));
    }

    [Fact]
    public void Andocken_prueft_in_dieser_Reihenfolge()
    {
        // DockRefusal(cockpitClosing, windowOpen, windowDocked, registered, mainPageLoaded)
        Assert.Null(PreviewWindowRules.DockRefusal(false, true, false, true, true));
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.DockRefusal(true, true, false, true, true));
        Assert.Equal("das Cockpit schließt", PreviewWindowRules.DockRefusal(true, false, true, false, false));
        Assert.Equal("Fenster schon zu", PreviewWindowRules.DockRefusal(false, false, false, true, true));    // Fenster zu
        Assert.Equal("Fenster schon zu", PreviewWindowRules.DockRefusal(false, true, true, true, true));     // schon angedockt
        Assert.Equal("Fenster schon zu", PreviewWindowRules.DockRefusal(false, true, false, false, true));   // nicht mehr im Register
        Assert.Equal("Fenster schon zu", PreviewWindowRules.DockRefusal(false, false, false, false, false)); // vor „Hauptseite …“
        Assert.Equal("Fenster schon zu", PreviewWindowRules.DockRefusal(false, true, true, false, false));
        Assert.Equal("Hauptseite nicht geladen", PreviewWindowRules.DockRefusal(false, true, false, true, false));
    }

    [Fact]
    public void Fenster_zu_schliesst_den_Reiter_nur_wenn_er_noch_abgedockt_ist()
    {
        // Closed(closingPreviews, windowDocked, registered)
        Assert.Equal(PreviewWindowClosedAction.CloseTab, PreviewWindowRules.Closed(false, false, true));
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, PreviewWindowRules.Closed(true, false, true));
        // Angedockt: Die Hauptseite hat den Reiter, auch beim Beenden und auch, wenn die Kennung schon wieder abgedockt ist.
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(false, true, false));
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(true, true, false));
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(false, true, true));
        // Nicht (mehr) im Register: schon geschlossen oder Abdocken gescheitert (die Hauptseite behält den Reiter).
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(false, false, false));
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(true, false, false));
    }

    [Fact]
    public void Fehler_vor_dem_ersten_Handschlag_dockt_den_Reiter_zurueck()
    {
        // Scheitert das Einrichten des WebView2 nach dem Abdocken, geht der Reiter an
        // die Hauptseite zurück (preview-docked), statt ganz zu schließen – die Datei bleibt offen.
        // Closed(closingPreviews, windowDocked, registered, failedBeforeReady, mainPageLoaded)
        Assert.Equal(PreviewWindowClosedAction.DockBack, PreviewWindowRules.Closed(false, false, true, failedBeforeReady: true, mainPageLoaded: true));
        // Ohne geladene Hauptseite gibt es niemanden, der den Reiter nimmt: zu wie bisher.
        Assert.Equal(PreviewWindowClosedAction.CloseTab, PreviewWindowRules.Closed(false, false, true, failedBeforeReady: true, mainPageLoaded: false));
        // Ein Fehler nach dem ersten Handschlag (Fenster lief schon) schließt wie bisher den Reiter.
        Assert.Equal(PreviewWindowClosedAction.CloseTab, PreviewWindowRules.Closed(false, false, true, failedBeforeReady: false, mainPageLoaded: true));
        // Beenden, angedockt und „nicht mehr im Register“ gehen vor.
        Assert.Equal(PreviewWindowClosedAction.WithCockpit, PreviewWindowRules.Closed(true, false, true, failedBeforeReady: true, mainPageLoaded: true));
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(false, true, true, failedBeforeReady: true, mainPageLoaded: true));
        Assert.Equal(PreviewWindowClosedAction.None, PreviewWindowRules.Closed(false, false, false, failedBeforeReady: true, mainPageLoaded: true));
    }

    /// <summary>
    /// Ein Vorschaufenster mit Reiter p1, Schritt für Schritt wie im Cockpit: Die Seite schickt preview-dock bzw.
    /// command close; der Router des Fensters (PreviewWindow.RouteCore) fragt die Tür und stellt beides auf den Dispatcher.
    /// preview-dock ruft dort, wenn das Fenster noch nicht angedockt ist, MainWindow.DockPreview: Warten auf das
    /// Loslassen der Eingabetaste (Thread-Pool), danach über den Dispatcher DockAfterWait mit
    /// <see cref="PreviewWindowRules.DockRefusal"/>; angedockt heißt: aus dem Register, MarkDocked, preview-docked an die
    /// Hauptseite, Close über den Dispatcher. Close → Closed → OnPreviewWindowClosed mit
    /// <see cref="PreviewWindowRules.Closed"/>. Beenden: ClosingPreviews, dann Close.
    /// </summary>
    private sealed class Flow
    {
        private readonly Queue<Action> _dispatcher = new();
        private readonly Queue<Action> _waits = new();   // Warten auf das Loslassen (Thread-Pool), endet mit EndWaits

        public Flow() => Assert.True(Registry.TryAdd(Entry("p1", @"C:\w\a.md")));

        public PreviewWindowRegistry Registry { get; } = new();
        public PreviewWindowGate Gate { get; } = new("p1");
        public bool Open { get; private set; } = true;
        public bool ClosingPreviews { get; private set; }
        public bool PageLoaded { get; set; } = true;
        public int Docked { get; private set; }        // preview-docked an die Hauptseite
        public int TabClosed { get; private set; }     // PreviewService.Close und preview-windows (Reiter zu)
        public int WithCockpit { get; private set; }   // mit dem Cockpit geschlossen
        public List<string> Log { get; } = [];

        /// <summary>Genau ein Ausgang: angedockt, Reiter zu oder mit dem Cockpit zu – und nichts mehr im Register.</summary>
        public void AssertOneOutcome()
        {
            Assert.Equal(1, Docked + TabClosed + WithCockpit);
            Assert.False(Open);
            Assert.False(Registry.Contains("p1"));
        }

        public void FromPage(WebMessage message)
        {
            if (!Gate.Accepts(message, out var reason))
            {
                Log.Add($"ignoriert ({reason})");
                return;
            }
            switch (message)
            {
                case PreviewDockMessage:
                    _dispatcher.Enqueue(() =>
                    {
                        if (Gate.Docked)
                        {
                            Log.Add("ignoriert (angedockt)");
                            return;
                        }
                        _waits.Enqueue(() => _dispatcher.Enqueue(DockAfterWait));   // MainWindow.DockPreview
                    });
                    break;
                case CommandMessage { Name: "close" }:
                    _dispatcher.Enqueue(Close);
                    break;
            }
        }

        public void CockpitCloses()
        {
            ClosingPreviews = true;
            Close();
        }

        /// <summary>Die Aufgaben des Dispatchers bis jetzt (ohne die, die dabei neu entstehen).</summary>
        public void RunDispatcher()
        {
            for (var n = _dispatcher.Count; n > 0; n--)
                _dispatcher.Dequeue()();
        }

        /// <summary>Alle wartenden Aufgaben enden (die Eingabetaste ist los).</summary>
        public void EndWaits()
        {
            while (_waits.Count > 0)
                _waits.Dequeue()();
        }

        public void RunAll()
        {
            while (_dispatcher.Count > 0 || _waits.Count > 0)
            {
                RunDispatcher();
                EndWaits();
            }
        }

        private void DockAfterWait()
        {
            var refusal = PreviewWindowRules.DockRefusal(ClosingPreviews, Open, Gate.Docked, Open && Registry.Contains("p1"), PageLoaded);
            if (refusal is not null)
            {
                Log.Add($"Andocken verworfen ({refusal}).");
                return;
            }
            Registry.Remove("p1");
            Gate.MarkDocked();
            Docked++;
            Log.Add("Vorschaufenster p1 angedockt.");
            _dispatcher.Enqueue(Close);
        }

        private void Close()
        {
            if (!Open) return;   // Window.Close auf ein geschlossenes Fenster tut nichts (CloseQuietly)
            Open = false;
            switch (PreviewWindowRules.Closed(ClosingPreviews, Gate.Docked, Registry.Contains("p1")))
            {
                case PreviewWindowClosedAction.CloseTab:
                    Registry.Remove("p1");
                    TabClosed++;
                    Log.Add("Vorschaufenster p1 geschlossen (Reiter zu).");
                    break;
                case PreviewWindowClosedAction.WithCockpit:
                    Registry.Remove("p1");
                    WithCockpit++;
                    Log.Add("Vorschaufenster p1 mit dem Cockpit geschlossen.");
                    break;
            }
        }
    }

    private static PreviewDockMessage DockMessage() => new("p1", PreviewViewState.Default);

    [Fact]
    public void Doppeltes_preview_dock_waehrend_des_Wartens_dockt_genau_einmal_an()
    {
        // Beide preview-dock kommen durch die Tür, weil MarkDocked erst nach dem Warten kommt; das zweite verwirft
        // DockRefusal nach seinem Warten („Fenster schon zu“).
        var flow = new Flow();
        flow.FromPage(DockMessage());
        flow.FromPage(DockMessage());
        flow.RunAll();
        flow.AssertOneOutcome();
        Assert.Equal(1, flow.Docked);
        Assert.Equal(["Vorschaufenster p1 angedockt.", "Andocken verworfen (Fenster schon zu)."], flow.Log);
    }

    [Fact]
    public void Zweites_preview_dock_nach_dem_Andocken_verwirft_die_Tuer()
    {
        var flow = new Flow();
        flow.FromPage(DockMessage());
        flow.RunDispatcher();
        flow.EndWaits();
        flow.RunDispatcher();   // DockAfterWait: angedockt, Close ist bestellt
        flow.FromPage(DockMessage());
        flow.FromPage(new CommandMessage("close"));
        flow.RunAll();
        flow.AssertOneOutcome();
        Assert.Equal(1, flow.Docked);
        Assert.Equal(["Vorschaufenster p1 angedockt.", "ignoriert (angedockt)", "ignoriert (angedockt)"], flow.Log);
    }

    [Fact]
    public void Andocken_und_Schliessen_im_selben_Takt_ein_Ausgang()
    {
        var dockFirst = new Flow();
        dockFirst.FromPage(DockMessage());
        dockFirst.FromPage(new CommandMessage("close"));
        dockFirst.RunAll();
        dockFirst.AssertOneOutcome();
        Assert.Equal(1, dockFirst.TabClosed);
        Assert.Equal(["Vorschaufenster p1 geschlossen (Reiter zu).", "Andocken verworfen (Fenster schon zu)."], dockFirst.Log);

        // command close vor preview-dock: Dock wird für ein schon geschlossenes Fenster gerufen.
        var closeFirst = new Flow();
        closeFirst.FromPage(new CommandMessage("close"));
        closeFirst.FromPage(DockMessage());
        closeFirst.RunAll();
        closeFirst.AssertOneOutcome();
        Assert.Equal(1, closeFirst.TabClosed);
        Assert.Equal(["Vorschaufenster p1 geschlossen (Reiter zu).", "Andocken verworfen (Fenster schon zu)."], closeFirst.Log);

        // Das Warten endet vor dem command close: angedockt, das spätere close verwirft die Tür.
        var dockDone = new Flow();
        dockDone.FromPage(DockMessage());
        dockDone.RunDispatcher();
        dockDone.EndWaits();
        dockDone.RunDispatcher();
        dockDone.FromPage(new CommandMessage("close"));
        dockDone.RunAll();
        dockDone.AssertOneOutcome();
        Assert.Equal(1, dockDone.Docked);
    }

    [Fact]
    public void Andocken_waehrend_das_Cockpit_schliesst_verworfen()
    {
        var flow = new Flow();
        flow.FromPage(DockMessage());
        flow.RunDispatcher();   // wartet auf das Loslassen
        flow.CockpitCloses();
        flow.RunAll();
        flow.AssertOneOutcome();
        Assert.Equal(1, flow.WithCockpit);
        Assert.Equal(["Vorschaufenster p1 mit dem Cockpit geschlossen.", "Andocken verworfen (das Cockpit schließt)."], flow.Log);
    }

    [Fact]
    public void Hauptseite_nicht_geladen_laesst_das_Fenster_offen()
    {
        var flow = new Flow { PageLoaded = false };
        flow.FromPage(DockMessage());
        flow.RunAll();
        Assert.True(flow.Open);
        Assert.True(flow.Registry.Contains("p1"));
        Assert.False(flow.Gate.Docked);
        Assert.Equal(["Andocken verworfen (Hauptseite nicht geladen)."], flow.Log);
        // Später, mit geladener Seite, geht es.
        flow.PageLoaded = true;
        flow.FromPage(DockMessage());
        flow.RunAll();
        flow.AssertOneOutcome();
        Assert.Equal(1, flow.Docked);
    }

    [Fact]
    public void Schliessen_nach_dem_Andocken_schliesst_den_Reiter_nicht()
    {
        // Den Eintrag im PreviewService schließt das Hauptfenster genau einmal und nur für einen abgedockten Reiter.
        var flow = new Flow();
        flow.FromPage(DockMessage());
        flow.RunAll();
        Assert.Equal(1, flow.Docked);
        Assert.Equal(0, flow.TabClosed);
        Assert.Equal(0, flow.WithCockpit);
        flow.CockpitCloses();
        Assert.Equal(0, flow.WithCockpit);
        flow.AssertOneOutcome();
    }
}
