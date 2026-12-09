// CentralSessionActionsTests.cs – „⧉ Cockpit nach vorn“ und „▶ Fortsetzen“ der Zentrale in der richtigen Reihenfolge
// Stand: 2026-12-04
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Windowing;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralSessionActionsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private const string S1 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d51";

    private static CockpitStatus Cockpit(int pid, string? sessionId, string state = CockpitStates.Working) => new(
        Kind: CockpitStatusKinds.Session, Pid: pid, Started: T0.AddHours(-1).ToUnixTimeMilliseconds(), Hwnd: 1000 + pid,
        Cwd: @"C:\proj", ProjectDir: "C--proj", SessionId: sessionId, Title: null, State: state, WaitingFor: null,
        Since: T0, Seen: null, Model: null, Effort: null, Context: null, Agents: null, Background: 0, Quota: null, EndHint: null,
        Updated: T0, ClaudePid: pid + 1);

    /// <summary>Attrappen aller Schritte; jeder Aufruf landet mit Namen in <see cref="Calls"/>.</summary>
    private sealed class Script
    {
        public List<string> Calls { get; } = [];
        public List<(string Text, string? Scope)> Scopes { get; } = [];   // scope jedes Hinweises
        public IReadOnlyList<CockpitStatus> Cockpits { get; set; } = [];
        public IReadOnlyList<ClaudeAgentEntry>? Agents { get; set; } = [];
        public CentralAgentsResult? Fresh { get; set; }          // sonst ok mit Agents bzw. off ohne
        public CentralAgentsList? LastGood { get; set; }
        public bool FrontWorks { get; set; } = true;
        public bool StartWorks { get; set; } = true;
        public int? StartedPid { get; set; } = 4800;            // Prozess des im Rahmen gestarteten Cockpits
        public bool StartAllowed { get; set; } = true;          // Startsperre (CentralStartGate) frei
        public bool FrameWorks { get; set; } = true;
        public bool ReleaseWorks { get; set; } = true;
        public HashSet<long> Minimized { get; } = [];
        public HashSet<int> DeadPids { get; } = [];             // Prozessabfrage: diese Cockpits leben nicht mehr
        public Action<FrameSend>? OnFrame { get; set; }         // läuft nach jedem Frame

        private static string Rect(PixelRect r) => $"{r.Left},{r.Top},{r.Right},{r.Bottom}";

        public CentralActionSteps Steps => new(
            WaitForEnterRelease: async _ =>
            {
                await Task.Yield();   // wie der Thread-Pool: der nächste Schritt darf nicht vorher laufen
                Calls.Add("wait");
            },
            ReadCockpits: _ =>
            {
                Calls.Add("cockpits");
                return Task.FromResult(Cockpits);
            },
            FreshAgents: _ =>
            {
                Calls.Add("agents");
                return Task.FromResult(Fresh ?? (Agents is null ? CentralAgentsResult.Off : new CentralAgentsResult(Agents, CentralAgentsStates.Ok)));
            },
            BringToFront: (hwnd, pid, _) =>
            {
                Calls.Add($"front {pid}/{hwnd}");
                return Task.FromResult(FrontWorks);
            },
            Start: _ =>
            {
                Calls.Add("start");
                return Task.FromResult(StartWorks);
            },
            CloseEnded: (hwnd, pid, _) =>
            {
                Calls.Add($"close {pid}/{hwnd}");
                return Task.CompletedTask;
            },
            LastGoodAgents: () =>
            {
                Calls.Add("last");
                return LastGood;
            },
            WaitForCtrlRelease: async _ =>
            {
                await Task.Yield();
                Calls.Add("ctrl");
            },
            Frame: (send, _) =>
            {
                // „frame“ = Code 3 (legen und heben), „stay“ = FrameStay, Code 6.
                Calls.Add($"{(send.Raise ? "frame" : "stay")} {send.Key.Pid}/{send.Hwnd} {Rect(send.Rect)}");
                OnFrame?.Invoke(send);
                return Task.FromResult(FrameWorks);
            },
            Release: (hwnd, pid, _) =>
            {
                Calls.Add($"release {pid}/{hwnd}");
                return Task.FromResult(ReleaseWorks);
            },
            StartFramed: (rect, _) =>
            {
                Calls.Add($"startFramed {Rect(rect)}");
                return Task.FromResult(StartWorks ? StartedPid : null);
            },
            BeginStart: () =>
            {
                Calls.Add("begin");
                return StartAllowed;
            },
            EndStart: () => Calls.Add("end"),
            IsMinimized: hwnd => Minimized.Contains(hwnd),
            Notice: (level, text, scope) =>
            {
                Calls.Add($"notice {level} {text}");
                Scopes.Add((text, scope));   // scope je Hinweis
            },
            WaitForSpaceRelease: async _ =>
            {
                await Task.Yield();
                Calls.Add("space");
            },
            IsAlive: (pid, _) => !DeadPids.Contains(pid));
    }

    /// <summary>Für Aufrufe von CentralFrameBook.Reconcile ohne Ablauf: wer in der Lesung fehlt, lebt nicht mehr.</summary>
    private static readonly Func<int, long, bool> Dead = (_, _) => false;

    // ---- Rahmen der Zentrale

    private static readonly long Started = T0.AddHours(-1).ToUnixTimeMilliseconds();
    private const string S2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d52";
    private const string S3 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d53";
    private const string S9 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d59";

    private static CockpitKey Key(int pid) => new(pid, Started);

    /// <summary>Rahmen 2100 × 1200 ab (100, 100): drei Spalten zu 700.</summary>
    private static CentralFrameArea Wide => new(new PixelRect(100, 100, 2200, 1300), FrameRectCheck.Ok, 3);

    /// <summary>Rahmen 1500 × 1200 ab (100, 100): zwei Spalten zu 750.</summary>
    private static CentralFrameArea Narrow => new(new PixelRect(100, 100, 1600, 1300), FrameRectCheck.Ok, 2);

    private static CentralFrameBook Book(CentralFrameArea? area = null)
    {
        var book = new CentralFrameBook(() => TimeSpan.Zero);
        book.SetArea(area ?? Wide);
        return book;
    }

    /// <summary>Entscheidung wie gesendet übernehmen (der Host meldet jede gelungene Sendung mit Sent).</summary>
    private static void Apply(CentralFrameBook book, FrameDecision decision)
    {
        foreach (var send in decision.Sends) book.Sent(send);
    }

    [Fact]
    public async Task Klick_auf_laufende_Sitzung_Frame_vor_Front()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1)] };
        var book = Book();

        var outcome = await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None, book);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4711/5711 100,100,2200,1300", "front 4711/5711"], script.Calls);
        Assert.Equal(Key(4711), book.Plan.Front);

        // Ein zweiter Klick auf ein anderes Cockpit: es kommt vorn in den Rahmen, das erste bleibt dahinter.
        script.Cockpits = [Cockpit(4711, S1), Cockpit(4712, S2)];
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(null, 4712, null, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4712/5712 100,100,2200,1300", "front 4712/5712"], script.Calls);
        Assert.Equal([Key(4711), Key(4712)], book.Plan.Framed);

        // Gelöst: nach vorn an seiner Lage, ohne Frame.
        script.Cockpits = [Cockpit(4713, S3) with { Frame = CockpitFrameStates.Detached }];
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(S3, null, null, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "front 4713/5713"], script.Calls);
        Assert.DoesNotContain(Key(4713), book.Plan.Framed);

        var noArea = new CentralFrameBook(() => TimeSpan.Zero);
        script.Cockpits = [Cockpit(4711, S1)];
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None, noArea));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Klick_auf_eine_andere_laufende_Sitzung_beendet_das_Nebeneinander_K11()
    {
        // die bisherigen Spalten liegen dahinter im ganzen Rahmen – ohne Heben –, das Ziel hebt.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));

        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(S3, null, null, script.Steps, CancellationToken.None, book));

        Assert.Equal(["wait", "space", "ctrl", "cockpits",
                      "stay 4711/5711 100,100,2200,1300", "stay 4712/5712 100,100,2200,1300", "frame 4713/5713 100,100,2200,1300",
                      "front 4713/5713"], script.Calls);
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4713), book.Plan.Front);
    }

    [Fact]
    public async Task Alle_Spalten_nach_vorn_Fokusspalte_zuletzt_und_nur_sie_Front()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));
        Assert.Equal([Key(4711), Key(4712), Key(4713)], book.Plan.Columns);

        var outcome = await CentralSessionActions.SideFrontAsync(null, 4712, null, book, script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        Assert.Equal(["wait", "space", "ctrl", "cockpits",
                      "frame 4711/5711 100,100,800,1300", "frame 4713/5713 1500,100,2200,1300", "frame 4712/5712 800,100,1500,1300",
                      "front 4712/5712"], script.Calls);
        Assert.Single(script.Calls, c => c.StartsWith("front", StringComparison.Ordinal));

        // F1 a: ein Klick (central-front) auf eine Spalte holt ebenso alle Spalten, die geklickte zuletzt; das Nebeneinander bleibt.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "cockpits",
                      "frame 4712/5712 800,100,1500,1300", "frame 4713/5713 1500,100,2200,1300", "frame 4711/5711 100,100,800,1300",
                      "front 4711/5711"], script.Calls);
        Assert.Equal(3, book.Plan.Columns.Count);

        // Ohne Nebeneinander und ohne Zeile: nichts zu tun (keine Zeile „kein lebendes Cockpit“).
        var empty = Book();
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.NothingToDo,
                     await CentralSessionActions.SideFrontAsync(null, null, null, empty, script.Steps, CancellationToken.None));
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("frame", StringComparison.Ordinal) || c.StartsWith("front", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Klick_laesst_minimierte_liegen_alle_nach_vorn_holt_minimierte_Spalten_K4()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        script.Minimized.Add(5711);

        // „Alle nach vorn“: auch die minimierte Spalte kommt wieder.
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.SideFrontAsync(null, null, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4711/5711 100,100,1150,1300", "frame 4712/5712 1150,100,2200,1300",
                      "front 4712/5712"], script.Calls);

        // Klick auf eine andere Sitzung: die minimierte Spalte ist nicht das Ziel und bleibt liegen.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(S3, null, null, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4712/5712 100,100,2200,1300", "frame 4713/5713 100,100,2200,1300",
                      "front 4713/5713"], script.Calls);

        // Strg+Leertaste auf die minimierte: sie ist das Ziel und kommt als Spalte zurück (ohne Heben).
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Arranged,
                     await CentralSessionActions.SideToggleAsync(S1, null, raise: false, folderKnown: true, agents: null, book,
                                                                 script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4713/5713 100,100,1150,1300", "stay 4711/5711 1150,100,2200,1300"],
                     script.Calls);
    }

    [Fact]
    public async Task Strg_Klick_holt_auch_minimierte_Spalten_Strg_Leertaste_nicht_R5_12()
    {
        // wie „Alle nach vorn“ und F1 a bekommen minimierte
        // Spalten bei Strg+Klick ihr Frame; Strg+Leertaste („holt nichts nach vorn“) lässt sie liegen.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        script.Minimized.Add(5711);

        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.SideToggleAsync(S3, null, raise: true, folderKnown: true, agents: null, book,
                                                                 script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4711/5711 100,100,800,1300", "frame 4712/5712 800,100,1500,1300",
                      "frame 4713/5713 1500,100,2200,1300", "front 4713/5713"], script.Calls);

        // Strg+Leertaste nimmt Spalte 3 wieder heraus: die minimierte Spalte 1 bleibt liegen.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Arranged,
                     await CentralSessionActions.SideToggleAsync(S3, null, raise: false, folderKnown: true, agents: null, book,
                                                                 script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4713/5713 100,100,2200,1300", "stay 4712/5712 1150,100,2200,1300"],
                     script.Calls);

        // Strg+Klick auf eine ruhende Sitzung: meldet sich das neue Cockpit, heben die Spalten – auch die minimierte.
        var single = Book();
        single.Observe([cockpits[0]]);
        Apply(single, single.Front(Key(4711)));
        script.Cockpits = [cockpits[0]];
        Assert.Equal(CentralActionOutcome.Started,
                     await CentralSessionActions.SideToggleAsync(S9, null, raise: true, folderKnown: true, agents: null, single,
                                                                 script.Steps, CancellationToken.None));
        script.Calls.Clear();
        await CentralSessionActions.ReconcileAsync([cockpits[0] with { Frame = CockpitFrameStates.Framed },
                                                    Cockpit(4800, S9) with { Frame = CockpitFrameStates.Framed }],
                                                   single, script.Steps, CancellationToken.None);
        Assert.Equal(["frame 4711/5711 100,100,1150,1300", "frame 4800/5800 1150,100,2200,1300"], script.Calls);
    }

    [Fact]
    public async Task Strg_Klick_wartet_auf_Strg_vor_jedem_Befehl()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));

        var outcome = await CentralSessionActions.SideToggleAsync(S2, null, raise: true, folderKnown: true, agents: null, book,
                                                                  script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4711/5711 100,100,1150,1300", "frame 4712/5712 1150,100,2200,1300",
                      "front 4712/5712"], script.Calls);
        // vor jedem Befehl sind Eingabe, Leertaste und Strg los.
        var keysReleased = Math.Max(script.Calls.IndexOf("ctrl"), script.Calls.IndexOf("space"));
        Assert.All(script.Calls.Where(c => c.StartsWith("frame", StringComparison.Ordinal) || c.StartsWith("front", StringComparison.Ordinal)),
                   c => Assert.True(script.Calls.IndexOf(c) > keysReleased));

        // Strg+Leertaste (raise false): wieder heraus, die übrige liegt vorn im Rahmen, nichts kommt nach vorn, nichts hebt.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Arranged,
                     await CentralSessionActions.SideToggleAsync(null, 4712, raise: false, folderKnown: true, agents: null, book,
                                                                 script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4712/5712 100,100,2200,1300", "stay 4711/5711 100,100,2200,1300"],
                     script.Calls);
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4711), book.Plan.Front);
    }

    [Fact]
    public async Task Refused_bewegt_nichts_und_meldet_Hinweis()
    {
        // Voll: zwei Spalten in einem Rahmen für zwei; eine dritte Sitzung mit Strg+Klick.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book(Narrow);
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        var before = book.Plan;

        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideToggleAsync(S3, null, true, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "notice info " + HostTexts.CentralSideFull(2)], script.Calls);
        Assert.Equal("Mehr passt nicht nebeneinander – höchstens 2 Spalten im Rahmen.", HostTexts.CentralSideFull(2));
        Assert.Same(before, book.Plan);

        // Rechteck abgelehnt (zu klein): ein Klick bewegt nichts und holt nichts nach vorn.
        var small = Book(new CentralFrameArea(new PixelRect(100, 100, 500, 400), FrameRectCheck.TooSmall, 1));
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None, small));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "notice warn " + HostTexts.CentralFrameRefused], script.Calls);
        Assert.Equal("Das Cockpit passt nicht in den Rahmen – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.",
                     HostTexts.CentralFrameRefused);
        Assert.Empty(small.Plan.Framed);

        // Terminal, Hintergrund, ohne Ordner: nur der Hinweis.
        script.Calls.Clear();
        script.Agents = [new ClaudeAgentEntry(null, S9, "interactive", null, 9001)];
        Assert.Equal(CentralActionOutcome.Elsewhere,
                     await CentralSessionActions.SideToggleAsync(S9, null, true, true, script.Agents, book, script.Steps, CancellationToken.None));
        Assert.Equal("notice info " + HostTexts.CentralSideTerminal, script.Calls[^1]);
        script.Agents = [new ClaudeAgentEntry("a1b2c3d4", S9, "background", "working", 9001)];
        Assert.Equal(CentralActionOutcome.InBackground,
                     await CentralSessionActions.SideToggleAsync(S9, null, true, true, script.Agents, book, script.Steps, CancellationToken.None));
        Assert.Equal("notice info " + HostTexts.CentralSideBackground, script.Calls[^1]);
        script.Agents = [new ClaudeAgentEntry("a1b2c3d4", S9, "background", "blocked", null, Gone: true)];   // verwaist: nie ein Start
        Assert.Equal(CentralActionOutcome.Gone,
                     await CentralSessionActions.SideToggleAsync(S9, null, true, true, script.Agents, book, script.Steps, CancellationToken.None));
        Assert.Equal("notice info " + HostTexts.CentralSessionGone, script.Calls[^1]);
        script.Agents = [];
        Assert.Equal(CentralActionOutcome.NotStarted,
                     await CentralSessionActions.SideToggleAsync(S9, null, true, folderKnown: false, script.Agents, book, script.Steps, CancellationToken.None));
        Assert.Equal("notice info " + HostTexts.CentralSideNoFolder, script.Calls[^1]);
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("frame", StringComparison.Ordinal) || c.StartsWith("stay", StringComparison.Ordinal)
                                                 || c.StartsWith("front", StringComparison.Ordinal) || c.StartsWith("start", StringComparison.Ordinal));
        Assert.Same(before, book.Plan);
    }

    [Fact]
    public async Task Hoechstens_eine_Spalte_meldet_zu_schmal_K8()
    {
        // Ein Rahmen für nur eine Spalte (unter 1400 DIP) meldet „zu schmal“ statt „höchstens 1 Spalten“.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book(new CentralFrameArea(new PixelRect(100, 100, 1300, 1000), FrameRectCheck.Ok, 1));
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        var before = book.Plan;

        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideToggleAsync(S2, null, true, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "notice info " + HostTexts.CentralSideTooNarrow], script.Calls);
        Assert.Equal("Der Rahmen ist zu schmal für ein Nebeneinander.", HostTexts.CentralSideTooNarrow);

        // Ebenso eine ruhende Sitzung, die als Spalte starten sollte: kein Start.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideToggleAsync(S9, null, true, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "agents", "cockpits", "notice info " + HostTexts.CentralSideTooNarrow],
                     script.Calls);
        Assert.Same(before, book.Plan);
    }

    [Fact]
    public async Task Ruhende_Sitzung_im_Nebeneinander_startet_mit_Spaltenrechteck_und_StartGate()
    {
        var cockpits = new[] { Cockpit(4711, S1) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));

        var outcome = await CentralSessionActions.SideToggleAsync(S9, null, true, true, null, book, script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.Started, outcome);
        // Erst der Abgleich „doppelt offen“ wie bei „Fortsetzen“ (frische Liste, Statusdateien), dann die Startsperre, dann der
        // Start in Spalte 2 von 2; die Spalte 1 wird erst gelegt, wenn das neue Cockpit da ist.
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "agents", "cockpits", "begin", "startFramed 1150,100,2200,1300", "end"],
                     script.Calls);

        // Das neue Cockpit (Prozess 4800) meldet sich gerahmt: es wird Spalte 2, Spalte 1 rückt ohne Aktivieren zusammen; nach
        // Strg+Klick heben beide Spalten.
        var started = Cockpit(4800, S9) with { Frame = CockpitFrameStates.Framed };
        var decision = book.Reconcile([cockpits[0] with { Frame = CockpitFrameStates.Framed }, started], Dead);
        Assert.Equal([Key(4711), Key(4800)], book.Plan.Columns);
        Assert.Equal(["4711 100,100,1150,1300 True", "4800 1150,100,2200,1300 True"],
                     decision.Sends.Select(s => $"{s.Key.Pid} {s.Rect.Left},{s.Rect.Top},{s.Rect.Right},{s.Rect.Bottom} {s.Raise}"));

        // Startsperre belegt: kein Start.
        script.Calls.Clear();
        script.StartAllowed = false;
        Assert.Equal(CentralActionOutcome.NotStarted,
                     await CentralSessionActions.SideToggleAsync(S2, null, true, true, null, book, script.Steps, CancellationToken.None));
        Assert.Contains("begin", script.Calls);
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("start", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Fortsetzen_startet_mit_Rahmenrechteck()
    {
        var script = new Script();
        var book = Book();

        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "agents", "cockpits", "startFramed 100,100,2200,1300"], script.Calls);

        // Das neue Cockpit meldet sich gerahmt: es liegt vorn im Rahmen (erwarteter Start), ohne weiteren Befehl.
        var decision = book.Reconcile([Cockpit(4800, S1) with { Frame = CockpitFrameStates.Framed }], Dead);
        Assert.Equal(Key(4800), book.Plan.Front);
        Assert.Empty(decision.Sends);

        // Ohne gültigen Rahmen startet „Fortsetzen“ wie bisher an der Lage aus window.json, mit Hinweis.
        script.Calls.Clear();
        var off = Book(new CentralFrameArea(new PixelRect(-5000, -5000, -4000, -4000), FrameRectCheck.OffScreen, 1));
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None, off));
        Assert.Equal(["wait", "space", "ctrl", "agents", "cockpits", "start", "notice info " + HostTexts.CentralFrameStartOutside],
                     script.Calls);
        Assert.Equal("Das Cockpit startet außerhalb des Rahmens – die Zentrale ist zu klein oder liegt auf keinem Bildschirm.",
                     HostTexts.CentralFrameStartOutside);

        // Scheitert der Start, kein Hinweis zum Rahmen; ohne gemeldetes Rechteck der Seite ebenso keiner.
        script.Calls.Clear();
        script.StartWorks = false;
        Assert.Equal(CentralActionOutcome.NotStarted, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None, off));
        script.StartWorks = true;
        Assert.Equal(CentralActionOutcome.Started,
                     await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None, new CentralFrameBook(() => TimeSpan.Zero)));
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("notice", StringComparison.Ordinal));

        // „Anhängen“ ebenso.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None, off));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "start", "notice info " + HostTexts.CentralFrameStartOutside], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_offen_wartet_vor_dem_Nach_vorn_noch_einmal_auf_alle_Tasten_K11()
    {
        // die frische Abfrage kann bis 5 s dauern – vor Frame und Front noch einmal Eingabe, Leertaste, Strg.
        var script = new Script { Cockpits = [Cockpit(4711, S1)] };
        var book = Book();

        Assert.Equal(CentralActionOutcome.BroughtToFront, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None, book));

        Assert.Equal(["wait", "space", "ctrl", "agents", "cockpits", "wait", "space", "ctrl", "frame 4711/5711 100,100,2200,1300",
                      "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_waehrend_eines_Nebeneinanders_beendet_es_K11()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));

        // „Fortsetzen“ einer ruhenden Sitzung startet im ganzen Rahmen; das neue Cockpit wird vorn (Expect).
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(S9, script.Steps, CancellationToken.None, book));
        Assert.Equal(["wait", "space", "ctrl", "agents", "cockpits", "startFramed 100,100,2200,1300"], script.Calls);
        Assert.Equal(2, book.Plan.Columns.Count);   // bis es sich meldet, bleibt das Nebeneinander

        // Es meldet sich gerahmt: das Nebeneinander endet, die Spalten liegen ohne Heben dahinter.
        script.Calls.Clear();
        script.Cockpits = [.. cockpits.Select(c => c with { Frame = CockpitFrameStates.Framed }),
                           Cockpit(4800, S9) with { Frame = CockpitFrameStates.Framed }];
        await CentralSessionActions.ReconcileAsync(script.Cockpits, book, script.Steps, CancellationToken.None);
        Assert.Equal(["stay 4711/5711 100,100,2200,1300", "stay 4712/5712 100,100,2200,1300"], script.Calls);
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4800), book.Plan.Front);
    }

    [Fact]
    public async Task Schmaler_Rahmen_Shrink_mit_Hinweis_ohne_Aktivieren()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));

        await CentralSessionActions.FollowAsync(Narrow, book, script.Steps, CancellationToken.None);

        Assert.Equal(["notice info " + HostTexts.CentralFrameShrunk(3),
                      "stay 4713/5713 100,100,1600,1300", "stay 4711/5711 100,100,850,1300", "stay 4712/5712 850,100,1600,1300"],
                     script.Calls);
        Assert.Equal("Der Rahmen ist schmaler geworden – Spalte 3 liegt jetzt dahinter im Rahmen.", HostTexts.CentralFrameShrunk(3));
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("front", StringComparison.Ordinal) || c.StartsWith("wait", StringComparison.Ordinal)
                                                 || c.StartsWith("frame", StringComparison.Ordinal));
        Assert.Equal([Key(4711), Key(4712)], book.Plan.Columns);
    }

    [Fact]
    public async Task Schmaler_Rahmen_von_3_auf_1_nennt_beide_Spalten_dahinter()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));

        await CentralSessionActions.FollowAsync(Narrow with { MaxColumns = 1 }, book, script.Steps, CancellationToken.None);

        Assert.Equal("notice info " + HostTexts.CentralFrameShrunk(2, 3), script.Calls[0]);
        Assert.Equal("notice info Der Rahmen ist schmaler geworden – Spalten 2 und 3 liegen jetzt dahinter im Rahmen.", script.Calls[0]);
        Assert.Empty(book.Plan.Columns);
    }

    [Fact]
    public async Task Folgen_und_Neuverteilen_lassen_ein_minimiertes_Cockpit_liegen_R4_1()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Front(Key(4712)));
        script.Minimized.Add(5711);

        // Die Zentrale zieht um 50 px nach rechts: nur das nicht minimierte Cockpit folgt, ohne Heben.
        await CentralSessionActions.FollowAsync(Wide with { Rect = new PixelRect(150, 100, 2250, 1300) }, book, script.Steps, CancellationToken.None);
        Assert.Equal(["stay 4712/5712 150,100,2250,1300"], script.Calls);

        script.Calls.Clear();
        await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None, book);
        Assert.Contains("frame 4711/5711 150,100,2250,1300", script.Calls);
    }

    [Fact]
    public async Task Abgleich_im_Ablauf_fragt_nach_fehlenden_und_minimiert_ohne_Befehle_R5_4_R5_5()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        var framed = cockpits.Select(c => c with { Frame = CockpitFrameStates.Framed }).ToArray();

        // 4712 fehlt in der Lesung, lebt aber (Datei gerade nicht lesbar): nichts ändert sich.
        await CentralSessionActions.ReconcileAsync([framed[0]], book, script.Steps, CancellationToken.None);
        Assert.Empty(script.Calls);
        Assert.Equal(2, book.Plan.Columns.Count);

        // 4712 lebt nicht mehr, die Zentrale ist minimiert: der Plan folgt, kein Befehl...
        script.DeadPids.Add(4712);
        await CentralSessionActions.ReconcileAsync([framed[0]], book, script.Steps, CancellationToken.None, centralMinimized: true);
        Assert.Empty(script.Calls);
        Assert.Empty(book.Plan.Columns);

        // ... ein Folgen mit derselben Fläche ohne Wiederherstellen legt nichts nach...
        await CentralSessionActions.FollowAsync(Wide, book, script.Steps, CancellationToken.None);
        Assert.Empty(script.Calls);

        // ... erst das Folgen beim Wiederherstellen legt die übrige Spalte in den ganzen Rahmen, ohne Heben.
        await CentralSessionActions.FollowAsync(Wide, book, script.Steps, CancellationToken.None, restored: true);
        Assert.Equal(["stay 4711/5711 100,100,2200,1300"], script.Calls);
    }

    [Fact]
    public async Task In_den_Rahmen_nimmt_das_Rechteck_des_Ziels_nach_Reframe_N2()
    {
        // Fällt ein Folgen zwischen den ersten Befehl an das Ziel und Reframe, bekommt das Ziel danach das Rechteck
        // der neuen Fläche (hebend, zuletzt), statt im alten Rechteck zu bleiben.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        var moved = false;
        script.OnFrame = _ =>
        {
            if (moved) return;
            moved = true;   // die Zentrale wurde eben um 50 px verschoben; das Folgen sendet seine Befehle
            Apply(book, book.SetArea(Wide with { Rect = new PixelRect(150, 100, 2250, 1300) }));
        };

        Assert.Equal(CentralActionOutcome.Arranged, await CentralSessionActions.ReframeAsync(null, 4712, null, book, script.Steps, CancellationToken.None));

        Assert.Equal(["cockpits", "frame 4712/5712 100,100,2200,1300", "frame 4712/5712 150,100,2250,1300"], script.Calls);
        Assert.Equal(Key(4712), book.Plan.Front);
    }

    [Fact]
    public async Task Loesen_und_In_den_Rahmen_aus_der_Zentrale()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));

        // Lösen einer Spalte: Release, dann liegt die übrige allein vorn im ganzen Rahmen (ohne Aktivieren, ohne Heben).
        Assert.Equal(CentralActionOutcome.Arranged, await CentralSessionActions.ReleaseAsync(S2, null, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "release 4712/5712", "stay 4711/5711 100,100,2200,1300"], script.Calls);
        Assert.Equal(Key(4711), book.Plan.Front);
        Assert.DoesNotContain(Key(4712), book.Plan.Framed);

        // In den Rahmen (Kontextmenü oder Bitte des Cockpits): Frame (hebt) ohne Front.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Arranged, await CentralSessionActions.ReframeAsync(null, 4712, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "frame 4712/5712 100,100,2200,1300"], script.Calls);
        Assert.Equal(Key(4712), book.Plan.Front);
    }

    [Fact]
    public async Task Loesen_ohne_Antwort_bewegt_nichts_solange_das_Cockpit_lebt_K7()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits, ReleaseWorks = false };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        var before = book.Plan;

        // Das Cockpit lebt, hat aber nicht geantwortet: Hinweis, der Plan bleibt, nichts bewegt sich.
        Assert.Equal(CentralActionOutcome.NotFound, await CentralSessionActions.ReleaseAsync(S2, null, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "release 4712/5712", "notice warn " + HostTexts.CentralFrameNoAnswer], script.Calls);
        Assert.Same(before, book.Plan);
        Assert.Equal("Das Cockpit hat nicht geantwortet – es ist vielleicht schon geschlossen.", HostTexts.CentralFrameNoAnswer);

        // Es lebt nicht mehr: still aus dem Plan, die übrige Spalte liegt allein vorn (ohne Hinweis, ohne Heben).
        script.Calls.Clear();
        script.DeadPids.Add(4712);
        Assert.Equal(CentralActionOutcome.NotFound, await CentralSessionActions.ReleaseAsync(S2, null, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "release 4712/5712", "stay 4711/5711 100,100,2200,1300"], script.Calls);
        Assert.DoesNotContain(Key(4712), book.Plan.Framed);
    }

    [Fact]
    public async Task In_den_Rahmen_zuerst_das_Ziel_ohne_Antwort_bewegt_sich_nichts_K7()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var script = new Script { Cockpits = cockpits, FrameWorks = false };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        var before = book.Plan;

        // Das Ziel antwortet nicht: genau ein Versuch, Hinweis, das Nebeneinander bleibt, keine andere Spalte bewegt sich.
        Assert.Equal(CentralActionOutcome.NotFound, await CentralSessionActions.ReframeAsync(null, 4711, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "frame 4711/5711 100,100,2200,1300", "notice warn " + HostTexts.CentralFrameNoAnswer], script.Calls);
        Assert.Same(before, book.Plan);

        // Antwortet es, kommen danach die übrigen ohne Heben dahinter; das Nebeneinander endet.
        script.Calls.Clear();
        script.FrameWorks = true;
        Assert.Equal(CentralActionOutcome.Arranged, await CentralSessionActions.ReframeAsync(null, 4711, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["cockpits", "frame 4711/5711 100,100,2200,1300", "stay 4712/5712 100,100,2200,1300"], script.Calls);
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4711), book.Plan.Front);
    }

    [Fact]
    public async Task Nebeneinander_beenden_als_Ablauf_K10()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);

        // Ohne Nebeneinander: nichts zu tun, kein Befehl, kein Neulesen der Statusdateien.
        Assert.Equal(CentralActionOutcome.NothingToDo, await CentralSessionActions.SideEndAsync(book, script.Steps, CancellationToken.None));
        Assert.Empty(script.Calls);

        // Mit Nebeneinander: die vordere Spalte bleibt vorn, alle liegen ohne Heben im ganzen Rahmen; nichts kommt nach vorn.
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.Toggle(Key(4713), raise: true));
        Assert.Equal(CentralActionOutcome.Arranged, await CentralSessionActions.SideEndAsync(book, script.Steps, CancellationToken.None));
        Assert.Equal(["stay 4711/5711 100,100,2200,1300", "stay 4712/5712 100,100,2200,1300", "stay 4713/5713 100,100,2200,1300"],
                     script.Calls);
        Assert.Empty(book.Plan.Columns);
        Assert.Equal(Key(4713), book.Plan.Front);
    }

    [Fact]
    public async Task Nach_vorn_erst_nach_dem_Loslassen_der_Eingabetaste()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1)] };

        var outcome = await CentralSessionActions.FrontAsync(S1, null, agents: null, script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        Assert.Equal(["wait", "cockpits", "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Nach_vorn_ueber_die_Prozessnummer_auch_ein_beendetes_Cockpit()
    {
        var script = new Script { Cockpits = [Cockpit(4711, null, CockpitStates.Ended), Cockpit(4800, S1)] };

        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.FrontAsync(null, 4711, null, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Nach_vorn_ohne_lebendes_Cockpit_geschieht_nichts()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1, CockpitStates.Ended)] };

        Assert.Equal(CentralActionOutcome.NotFound,
                     await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None));
        Assert.Equal(CentralActionOutcome.NotFound,
                     await CentralSessionActions.FrontAsync(null, 99, null, script.Steps, CancellationToken.None));
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("front", StringComparison.Ordinal));

        script.Cockpits = [Cockpit(4711, S1)];
        script.FrontWorks = false;
        Assert.Equal(CentralActionOutcome.FrontFailed,
                     await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, CancellationToken.None));
    }

    [Fact]
    public async Task Fortsetzen_im_Cockpit_offen_holt_es_nach_vorn_statt_zu_starten()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1)] };

        var outcome = await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        // die frische Abfrage kann bis 5 s dauern – vor dem Nach-vorn-Holen noch einmal das Loslassen der Eingabetaste.
        Assert.Equal(["wait", "agents", "cockpits", "wait", "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_erkennt_das_eigene_Claude_vor_SessionStart_ueber_die_frische_Liste()
    {
        // Die Statusdatei kennt die Kennung noch nicht; claude agents meldet sie für das claude.exe des Cockpits.
        var script = new Script
        {
            Cockpits = [Cockpit(4711, null)],
            Agents = [new ClaudeAgentEntry(null, S1, "interactive", null, 4712, Status: "idle")],
        };

        Assert.Equal(CentralActionOutcome.BroughtToFront, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal("front 4711/5711", script.Calls[^1]);
    }

    [Theory]
    [InlineData("interactive", null, CentralActionOutcome.Elsewhere)]
    [InlineData("background", "working", CentralActionOutcome.InBackground)]
    [InlineData("background", "blocked", CentralActionOutcome.InBackground)]
    public async Task Fortsetzen_woanders_offen_startet_nichts(string kind, string? state, CentralActionOutcome expected)
    {
        var script = new Script { Agents = [new ClaudeAgentEntry("a1b2c3d4", S1, kind, state, 9001)] };

        Assert.Equal(expected, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "cockpits"], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_einer_verwaisten_Hintergrund_Sitzung_startet_nichts()
    {
        var script = new Script { Agents = [new ClaudeAgentEntry("a1b2c3d4", S1, "background", "blocked", null, Gone: true)] };

        Assert.Equal(CentralActionOutcome.Gone, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "cockpits"], script.Calls);
        Assert.Equal(("info", HostTexts.CentralSessionGone), CentralSessionActions.ContinueRunHint(CentralActionOutcome.Gone));
    }

    [Fact]
    public async Task Fortsetzen_startet_nach_dem_Loslassen_und_schliesst_danach_das_beendete_Cockpit()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1, CockpitStates.Ended), Cockpit(4800, "anders", CockpitStates.Ended)] };

        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "cockpits", "start", "close 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_ohne_Liste_gleicht_nur_mit_Cockpits_ab_und_ohne_Start_kein_close()
    {
        // central.agentsPoll = 0: keine Liste, auch keine alte.
        var script = new Script { Agents = null, Cockpits = [Cockpit(4711, S1, CockpitStates.Ended)], StartWorks = false };

        Assert.Equal(CentralActionOutcome.NotStarted, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "cockpits", "start"], script.Calls);
    }

    [Theory]
    [InlineData(4.0, CentralActionOutcome.Elsewhere)]   // höchstens 5 min alt: gilt, die Sitzung ist woanders offen
    [InlineData(5.0, CentralActionOutcome.Elsewhere)]
    [InlineData(5.5, CentralActionOutcome.Started)]     // älter: nur die Cockpits
    public async Task Frische_Abfrage_gescheitert_dann_die_letzte_gelungene_Liste_bis_5_min(double minutes, CentralActionOutcome expected)
    {
        var script = new Script
        {
            Fresh = new CentralAgentsResult(null, CentralAgentsStates.Failed),
            LastGood = new CentralAgentsList([new ClaudeAgentEntry(null, S1, "interactive", null, 9001)], TimeSpan.FromMinutes(minutes)),
        };

        Assert.Equal(expected, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "last", "cockpits"], script.Calls.Take(4));
    }

    [Fact]
    public async Task Frische_Abfrage_gescheitert_ohne_alte_Liste_gleicht_mit_den_Cockpits_ab()
    {
        var script = new Script { Fresh = new CentralAgentsResult(null, CentralAgentsStates.Failed), Cockpits = [Cockpit(4711, S1)] };

        Assert.Equal(CentralActionOutcome.BroughtToFront, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        script.Cockpits = [];
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(S1, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "last", "cockpits", "start"], script.Calls);
    }

    [Fact]
    public async Task Fortsetzen_der_alten_Sitzung_nach_clear_startet_trotz_veralteter_Liste()
    {
        const string alt = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5a";
        var stale = new ClaudeAgentEntry(null, alt, "interactive", null, 4712, Status: "busy");   // claude.exe des Cockpits 4711
        var script = new Script
        {
            Cockpits = [Cockpit(4711, S1)],
            Fresh = new CentralAgentsResult(null, CentralAgentsStates.Failed),
            LastGood = new CentralAgentsList([stale], TimeSpan.FromMinutes(1)),   // die letzte gelungene Liste von vor /clear
        };

        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(alt, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "last", "cockpits", "start"], script.Calls);

        // Dieselbe veraltete Kennung in einer gelungenen Liste (falls Claude sie nach /clear nicht nachführt): ebenso Start.
        script.Calls.Clear();
        script.Fresh = null;
        script.Agents = [stale];
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.ResumeAsync(alt, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "agents", "cockpits", "start"], script.Calls);
    }

    [Fact]
    public void Agenten_fuer_den_Abgleich_und_juengste_Sitzung_eines_Ordners_in_einer_Liste()
    {
        var old = new CentralAgentsList([new ClaudeAgentEntry(null, S1, "interactive", null, 9001)], TimeSpan.FromMinutes(1));
        var fresh = new List<ClaudeAgentEntry>();
        Assert.Same(fresh, CentralSessionActions.AgentsForCheck(new CentralAgentsResult(fresh, CentralAgentsStates.Ok), old));
        Assert.Same(old.Agents, CentralSessionActions.AgentsForCheck(new CentralAgentsResult(null, CentralAgentsStates.Failed), old));
        Assert.Null(CentralSessionActions.AgentsForCheck(CentralAgentsResult.Off, old));
        Assert.Null(CentralSessionActions.AgentsForCheck(CentralAgentsResult.Pending, old));
        Assert.Null(CentralSessionActions.AgentsForCheck(new CentralAgentsResult(null, CentralAgentsStates.Failed), null));
        Assert.Null(CentralSessionActions.AgentsForCheck(new CentralAgentsResult(null, CentralAgentsStates.Failed),
                                                         old with { Age = TimeSpan.FromMinutes(-1) }));   // Uhr zurück: nicht trauen

        const string s2 = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d52";
        IReadOnlyList<ClaudeAgentEntry> list =
        [
            new(null, S1, "interactive", null, 9001, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-30)),
            new(null, s2, "interactive", null, 9002, Cwd: @"c:\PROJ\", StartedAt: T0.AddMinutes(-5)),
            new(null, "kein-guid", "interactive", null, 9003, Cwd: @"C:\proj", StartedAt: T0),
            new("a1b2c3d4", "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d53", "background", "working", null, Cwd: @"D:\anders", StartedAt: T0),
        ];
        Assert.Equal(s2, CentralSessionActions.LatestInAgents(list, @"C:\proj"));
        Assert.Equal("0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d53", CentralSessionActions.LatestInAgents(list, @"D:\anders"));
        Assert.Null(CentralSessionActions.LatestInAgents(list, @"E:\leer"));
        Assert.Null(CentralSessionActions.LatestInAgents(list, "relativ"));

        // eine offene Sitzung (interaktiv, laufender Hintergrund) vor einer jüngeren fertigen Hintergrund-Sitzung.
        IReadOnlyList<ClaudeAgentEntry> mixed =
        [
            new(null, S1, "interactive", null, 9001, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-30)),
            new("e5f6a7b8", s2, "background", "done", null, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-1)),
        ];
        Assert.Equal(S1, CentralSessionActions.LatestInAgents(mixed, @"C:\proj"));
        Assert.Equal(s2, CentralSessionActions.LatestInAgents([mixed[1]], @"C:\proj"));   // ohne offene die jüngste

        // Eine verwaiste Hintergrund-Sitzung lässt sich nicht fortsetzen: nie die letzte.
        var gone = new ClaudeAgentEntry("a1b2c3d4", "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d54", "background", "blocked", null, Cwd: @"C:\proj",
            StartedAt: T0, Gone: true);
        Assert.Equal(s2, CentralSessionActions.LatestInAgents([gone, mixed[1]], @"C:\proj"));
        Assert.Null(CentralSessionActions.LatestInAgents([gone], @"C:\proj"));
    }

    [Fact]
    public void Juengste_Sitzung_in_einer_Liste_ueberspringt_Laeufe_automatischer_Aufgaben()
    {
        const string run = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5a";
        IReadOnlyList<ClaudeAgentEntry> list =
        [
            new(null, S1, "interactive", null, 9001, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-30)),
            new(null, run, "interactive", null, 9002, Cwd: @"C:\proj", StartedAt: T0.AddMinutes(-1)),
        ];
        Assert.Equal(run, CentralSessionActions.LatestInAgents(list, @"C:\proj"));   // ohne Ausschluss wie bisher
        Assert.Equal(S1, CentralSessionActions.LatestInAgents(list, @"C:\proj", id => id == run));
        Assert.Null(CentralSessionActions.LatestInAgents([list[1]], @"C:\proj", id => id == run));
    }

    [Fact]
    public async Task Abbruch_vor_dem_Loslassen_tut_nichts()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1)] };
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CentralSessionActions.ResumeAsync(S1, script.Steps, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CentralSessionActions.FrontAsync(S1, null, null, script.Steps, cancelled.Token));
        Assert.Empty(script.Calls);
        await Assert.ThrowsAsync<ArgumentException>(() => CentralSessionActions.ResumeAsync("", script.Steps, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => CentralSessionActions.FrontAsync(S1, 4711, null, script.Steps, CancellationToken.None));
    }

    [Fact]
    public async Task Hinweise_der_Ablaeufe_des_Rahmens_tragen_scope_frame_Folgen_keinen_R6_8()
    {
        // Die Seite erkennt die Antwort auf ihre Handlung am scope „frame“, nicht mehr
        // am Textanfang. Jeder Hinweis eines Ablaufs des Rahmens trägt ihn, der Hinweis des Folgens (ohne Handlung) nicht.
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits, ReleaseWorks = false, FrameWorks = false };
        var narrow = Book(Narrow);
        narrow.Observe(cockpits);
        Apply(narrow, narrow.Front(Key(4711)));
        Apply(narrow, narrow.Toggle(Key(4712), raise: true));
        var one = Book(new CentralFrameArea(new PixelRect(100, 100, 1300, 1000), FrameRectCheck.Ok, 1));
        one.Observe(cockpits);
        Apply(one, one.Front(Key(4711)));
        var small = Book(new CentralFrameArea(new PixelRect(100, 100, 500, 400), FrameRectCheck.TooSmall, 1));
        var off = Book(new CentralFrameArea(new PixelRect(-5000, -5000, -4000, -4000), FrameRectCheck.OffScreen, 1));
        var ct = CancellationToken.None;

        await CentralSessionActions.FrontAsync(S1, null, null, script.Steps, ct, small);                          // Refused
        await CentralSessionActions.SideToggleAsync(S3, null, true, true, null, narrow, script.Steps, ct);         // voll
        await CentralSessionActions.SideToggleAsync(S9, null, true, false, null, narrow, script.Steps, ct);        // ohne Ordner
        await CentralSessionActions.SideToggleAsync(S2, null, true, true, null, one, script.Steps, ct);            // zu schmal
        await CentralSessionActions.SideWithAsync(S3, null, S2, null, true, null, one, script.Steps, ct);          // zu schmal
        await CentralSessionActions.SideFrontAsync(null, null, null, small, script.Steps, ct);                     // (nichts)
        await CentralSessionActions.ReleaseAsync(S2, null, null, narrow, script.Steps, ct);                        // keine Antwort
        await CentralSessionActions.ReframeAsync(null, 4713, null, narrow, script.Steps, ct);                      // keine Antwort
        var actions = script.Scopes.ToList();

        Assert.Equal([HostTexts.CentralFrameRefused, HostTexts.CentralSideFull(2), HostTexts.CentralSideNoFolder,
                      HostTexts.CentralSideTooNarrow, HostTexts.CentralSideTooNarrow, HostTexts.CentralFrameNoAnswer,
                      HostTexts.CentralFrameNoAnswer],
                     actions.Select(s => s.Text));
        Assert.All(actions, s => Assert.Equal(HostMessages.FrameScope, s.Scope));
        Assert.Equal("frame", HostMessages.FrameScope);
        // Form der Nachricht an die Seite (der Host gibt den scope an HostMessages.Banner weiter).
        Assert.Equal("""{"type":"banner","level":"info","text":"x","scope":"frame"}""", HostMessages.Banner("info", "x", HostMessages.FrameScope));

        // „Fortsetzen“ und „Anhängen“ laufen nicht in den Abläufen des
        // Rahmens (_frameFlows) – ihre Hinweise tragen keinen scope, sonst beendete die Seite damit das Warten einer anderen
        // Handlung des Rahmens. Start außerhalb (ungültige Fläche) und ein offenes Cockpit bei ungültiger Fläche.
        script.Scopes.Clear();
        await CentralSessionActions.ResumeAsync(S9, script.Steps, ct, off);                                        // Start außerhalb
        await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, ct, off);                                // Start außerhalb
        await CentralSessionActions.ResumeAsync(S1, script.Steps, ct, small);                                      // offen, Refused
        Assert.Equal([(HostTexts.CentralFrameStartOutside, (string?)null), (HostTexts.CentralFrameStartOutside, null),
                      (HostTexts.CentralFrameRefused, null)], script.Scopes);

        // Folgen: der Hinweis „schmaler geworden“ ohne scope.
        script.Scopes.Clear();
        var wide = Book();
        wide.Observe(cockpits);
        Apply(wide, wide.Front(Key(4711)));
        Apply(wide, wide.Toggle(Key(4712), raise: true));
        Apply(wide, wide.Toggle(Key(4713), raise: true));
        await CentralSessionActions.FollowAsync(Narrow, wide, script.Steps, ct);
        Assert.Equal([(HostTexts.CentralFrameShrunk(3), (string?)null)], script.Scopes);
    }

    // ---- „Nebeneinander mit“

    [Fact]
    public async Task Nebeneinander_mit_zwei_lebenden_legt_nur_stay_und_holt_nichts_nach_vorn_R6_1()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        var book = Book();
        book.Observe(cockpits);
        Apply(book, book.Front(Key(4713)));   // eine dritte Sitzung liegt vorn im Rahmen
        script.Minimized.Add(5712);           // die gewählte ist minimiert: sie bekommt ihr stay trotzdem

        var outcome = await CentralSessionActions.SideWithAsync(S1, null, null, 4712, folderKnown: true, agents: null, book,
                                                                script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.Arranged, outcome);
        // Spalte 1 = diese, Spalte 2 = die gewählte; nur FrameStay, kein frame, kein front; 4713 bleibt unverändert dahinter.
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4711/5711 100,100,1150,1300", "stay 4712/5712 1150,100,2200,1300"],
                     script.Calls);
        Assert.Equal([Key(4711), Key(4712)], book.Plan.Columns);
        Assert.Contains(Key(4713), book.Plan.Framed);

        // Liegt die gewählte vorn und ist diese minimiert (die Seite nennt sie hier mit pid, die gewählte mit Kennung): die Spalten
        // kehren sich nicht um, beide bekommen stay.
        var second = Book();
        second.Observe(cockpits);
        Apply(second, second.Front(Key(4712)));
        script.Calls.Clear();
        script.Minimized.Clear();
        script.Minimized.Add(5711);
        Assert.Equal(CentralActionOutcome.Arranged,
                     await CentralSessionActions.SideWithAsync(null, 4711, S2, null, folderKnown: false, agents: null, second,
                                                               script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "stay 4711/5711 100,100,1150,1300", "stay 4712/5712 1150,100,2200,1300"],
                     script.Calls);
        Assert.Equal([Key(4711), Key(4712)], second.Plan.Columns);
    }

    [Fact]
    public async Task Nebeneinander_mit_ruhender_Sitzung_setzt_sie_in_Spalte_1_fort_R6_1()
    {
        var chosen = Cockpit(4712, S2);
        var ended = Cockpit(4790, S9, CockpitStates.Ended);   // Ende-Anzeige dieser Sitzung
        var script = new Script { Cockpits = [chosen, ended] };
        var book = Book();
        book.Observe(script.Cockpits);
        Apply(book, book.Front(Key(4712)));
        script.Minimized.Add(5712);

        var outcome = await CentralSessionActions.SideWithAsync(S9, null, S2, null, folderKnown: true, agents: null, book,
                                                                script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.Started, outcome);
        // Tasten, Statusdateien, dann wie Strg+Klick auf eine ruhende: frischer Abgleich „doppelt offen“, Startsperre, Start mit dem
        // Rechteck von Spalte 1; das beendete Fenster der Sitzung schließt erst nach dem Start; die gewählte bleibt bis zur Meldung
        // des neuen Cockpits liegen (nichts gehoben, nichts nach vorn).
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "agents", "cockpits", "begin", "startFramed 100,100,1150,1300", "end",
                      "close 4790/5790"], script.Calls);
        var keysReleased = Math.Max(script.Calls.IndexOf("space"), script.Calls.IndexOf("ctrl"));
        Assert.True(script.Calls.IndexOf("begin") > keysReleased);

        // Das neue Cockpit meldet sich gerahmt: es ist Spalte 1, die minimierte gewählte rückt mit stay in Spalte 2.
        script.Calls.Clear();
        await CentralSessionActions.ReconcileAsync([chosen with { Frame = CockpitFrameStates.Framed }, Cockpit(4800, S9) with { Frame = CockpitFrameStates.Framed }],
                                                   book, script.Steps, CancellationToken.None);
        Assert.Equal(["stay 4712/5712 1150,100,2200,1300"], script.Calls);
        Assert.Equal([Key(4800), Key(4712)], book.Plan.Columns);

        // Startsperre belegt: kein Start, nichts bewegt.
        var busy = Book();
        busy.Observe(script.Cockpits);
        script.Calls.Clear();
        script.StartAllowed = false;
        Assert.Equal(CentralActionOutcome.NotStarted,
                     await CentralSessionActions.SideWithAsync(S9, null, S2, null, true, null, busy, script.Steps, CancellationToken.None));
        Assert.Contains("begin", script.Calls);
        Assert.DoesNotContain(script.Calls, c => c.StartsWith("start", StringComparison.Ordinal) || c.StartsWith("stay", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Nebeneinander_mit_ruhender_die_doch_offen_ist_wartet_noch_einmal_auf_alle_Tasten_R6_1()
    {
        // Die frische Liste zeigt die Sitzung im Cockpit 4711 (vor SessionStart, ohne Kennung in der Statusdatei): kein Start, erst
        // noch einmal alle Tasten, dann wie zwei lebende.
        var script = new Script
        {
            Cockpits = [Cockpit(4711, null), Cockpit(4712, S2)],
            Agents = [new ClaudeAgentEntry(null, S1, "interactive", null, 4712, Status: "idle")],   // das claude.exe von 4711
        };
        var book = Book();

        Assert.Equal(CentralActionOutcome.Arranged,
                     await CentralSessionActions.SideWithAsync(S1, null, S2, null, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "agents", "cockpits", "wait", "space", "ctrl",
                      "stay 4711/5711 100,100,1150,1300", "stay 4712/5712 1150,100,2200,1300"], script.Calls);
    }

    [Fact]
    public async Task Nebeneinander_mit_Grenzen_bewegen_nichts_R6_1()
    {
        var cockpits = new[] { Cockpit(4711, S1), Cockpit(4712, S2), Cockpit(4713, S3) };
        var script = new Script { Cockpits = cockpits };
        bool Moved() => script.Calls.Any(c => c.StartsWith("frame", StringComparison.Ordinal) || c.StartsWith("stay", StringComparison.Ordinal)
                                              || c.StartsWith("front", StringComparison.Ordinal) || c.StartsWith("start", StringComparison.Ordinal)
                                              || c.StartsWith("begin", StringComparison.Ordinal));

        // Zu schmal: „zu schmal“, auch für eine ruhende – ohne claude agents und ohne Start.
        var narrow = Book(new CentralFrameArea(new PixelRect(100, 100, 1300, 1000), FrameRectCheck.Ok, 1));
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideWithAsync(S1, null, S2, null, true, null, narrow, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "notice info " + HostTexts.CentralSideTooNarrow], script.Calls);
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideWithAsync(S9, null, S2, null, true, null, narrow, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "notice info " + HostTexts.CentralSideTooNarrow], script.Calls);
        Assert.Empty(narrow.Plan.Framed);

        // Ungültige Fläche bzw. noch keine: abgelehnt, nichts bewegt.
        var small = Book(new CentralFrameArea(new PixelRect(100, 100, 500, 400), FrameRectCheck.TooSmall, 1));
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideWithAsync(S1, null, S2, null, true, null, small, script.Steps, CancellationToken.None));
        Assert.Equal("notice warn " + HostTexts.CentralFrameRefused, script.Calls[^1]);
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideWithAsync(S1, null, S2, null, true, null, new CentralFrameBook(() => TimeSpan.Zero),
                                                               script.Steps, CancellationToken.None));
        Assert.Equal("notice warn " + HostTexts.CentralFrameRefused, script.Calls[^1]);
        Assert.False(Moved());

        // Es besteht schon ein Nebeneinander (die Seite böte „Zum Nebeneinander hinzufügen“): nichts, nicht einmal Tasten oder Lesen.
        var side = Book();
        side.Observe(cockpits);
        Apply(side, side.Front(Key(4711)));
        Apply(side, side.Toggle(Key(4712), raise: true));
        var plan = side.Plan;
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.SideExists,
                     await CentralSessionActions.SideWithAsync(S3, null, S1, null, true, null, side, script.Steps, CancellationToken.None));
        Assert.Empty(script.Calls);
        Assert.Same(plan, side.Plan);

        // Dieselbe Sitzung über Kennung und Nummer: verworfen, nichts bewegt, kein Hinweis.
        var book = Book();
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.NothingToDo,
                     await CentralSessionActions.SideWithAsync(S1, null, null, 4711, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits"], script.Calls);
        Assert.Empty(book.Plan.Framed);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CentralSessionActions.SideWithAsync(S1, null, S1.ToUpperInvariant(), null, true, null, book, script.Steps, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CentralSessionActions.SideWithAsync(null, 4711, null, 4711, true, null, book, script.Steps, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CentralSessionActions.SideWithAsync(S1, 4711, null, 4712, true, null, book, script.Steps, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            CentralSessionActions.SideWithAsync(S1, null, null, null, true, null, book, script.Steps, CancellationToken.None));
    }

    [Fact]
    public async Task Nebeneinander_mit_einer_gewaehlten_die_nicht_lebt_bewegt_nichts_R6_1()
    {
        var script = new Script { Cockpits = [Cockpit(4711, S1), Cockpit(4712, S2, CockpitStates.Ended), Cockpit(4713, S3) with { Cwd = null }] };
        var book = Book();
        string[] Notice(string level, string text) => ["wait", "space", "ctrl", "cockpits", $"notice {level} {text}"];

        // Weg (kein Cockpit mit dieser Nummer bzw. Kennung) oder beendet: „hat nicht geantwortet“.
        foreach (var (withId, withPid) in new (string?, int?)[] { (null, 4799), (S9, null), (null, 4712), (S2, null) })
        {
            script.Calls.Clear();
            Assert.Equal(CentralActionOutcome.NotFound,
                         await CentralSessionActions.SideWithAsync(S1, null, withId, withPid, true, null, book, script.Steps, CancellationToken.None));
            Assert.Equal(Notice("warn", HostTexts.CentralFrameNoAnswer), script.Calls);
        }
        // Ohne Ordner: „Ordner unbekannt“.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.FrameRefused,
                     await CentralSessionActions.SideWithAsync(S1, null, null, 4713, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSideNoFolder), script.Calls);
        // In einem anderen Programm bzw. im Hintergrund (nach der bekannten Liste claude agents): die Hinweise von Strg+Klick.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Elsewhere,
                     await CentralSessionActions.SideWithAsync(S1, null, S9, null, true, [new ClaudeAgentEntry(null, S9, "interactive", null, 9001)],
                                                               book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSideTerminal), script.Calls);
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.InBackground,
                     await CentralSessionActions.SideWithAsync(S1, null, S9, null, true, [new ClaudeAgentEntry("a1b2c3d4", S9, "background", "working", 9001)],
                                                               book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSideBackground), script.Calls);
        IReadOnlyList<ClaudeAgentEntry> goneList = [new ClaudeAgentEntry("a1b2c3d4", S9, "background", "blocked", null, Gone: true)];
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Gone,
                     await CentralSessionActions.SideWithAsync(S1, null, S9, null, true, goneList, book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSessionGone), script.Calls);
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Gone,
                     await CentralSessionActions.SideWithAsync(S9, null, S1, null, true, goneList, book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSessionGone), script.Calls);

        // Diese Sitzung: ohne Ordner, in einem anderen Programm, Nummer ohne lebendes Cockpit.
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.NotStarted,
                     await CentralSessionActions.SideWithAsync(S9, null, S1, null, folderKnown: false, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSideNoFolder), script.Calls);
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.Elsewhere,
                     await CentralSessionActions.SideWithAsync(S9, null, S1, null, true, [new ClaudeAgentEntry(null, S9, "interactive", null, 9001)],
                                                               book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("info", HostTexts.CentralSideTerminal), script.Calls);
        script.Calls.Clear();
        Assert.Equal(CentralActionOutcome.NotFound,
                     await CentralSessionActions.SideWithAsync(null, 4712, S1, null, true, null, book, script.Steps, CancellationToken.None));
        Assert.Equal(Notice("warn", HostTexts.CentralFrameNoAnswer), script.Calls);

        // Stirbt die gewählte während der frischen Abfrage für eine ruhende: kein Start.
        var dying = new Script { Cockpits = [Cockpit(4711, S1)] };
        var reads = 0;
        var steps = dying.Steps with
        {
            ReadCockpits = _ =>
            {
                dying.Calls.Add("cockpits");
                return Task.FromResult<IReadOnlyList<CockpitStatus>>(++reads == 1 ? dying.Cockpits : []);
            },
        };
        var dyingBook = Book();
        Assert.Equal(CentralActionOutcome.NotFound,
                     await CentralSessionActions.SideWithAsync(S9, null, S1, null, true, null, dyingBook, steps, CancellationToken.None));
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "agents", "cockpits", "notice warn " + HostTexts.CentralFrameNoAnswer], dying.Calls);
        Assert.Empty(dyingBook.Plan.Framed);
        Assert.Empty(book.Plan.Framed);
    }

    // ---- Anhängen

    [Fact]
    public async Task Anhaengen_an_eine_schon_angehaengte_Sitzung_holt_das_Cockpit_nach_vorn()
    {
        var attached = Cockpit(4711, null, CockpitStates.Waiting) with { AttachedTo = "ab12cd34" };
        var script = new Script { Cockpits = [Cockpit(4800, S1), attached] };

        Assert.Equal(CentralActionOutcome.BroughtToFront,
                     await CentralSessionActions.AttachAsync("AB12CD34", script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "front 4711/5711"], script.Calls);   // nie ein zweites „attach“, nie vor dem Loslassen

        script.Calls.Clear();
        script.FrontWorks = false;
        Assert.Equal(CentralActionOutcome.FrontFailed, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));
        Assert.DoesNotContain("start", script.Calls);

        // „Cockpit nach vorn“ der zusammengeführten Zeile (Kennung der Hintergrund-Sitzung) findet es über die Liste.
        script.Calls.Clear();
        script.FrontWorks = true;
        const string bgSession = "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d59";
        Assert.Equal(CentralActionOutcome.BroughtToFront, await CentralSessionActions.FrontAsync(bgSession, null,
            [new ClaudeAgentEntry("ab12cd34", bgSession, "background", "blocked", 4444)], script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "front 4711/5711"], script.Calls);
    }

    [Fact]
    public async Task Anhaengen_ohne_angehaengtes_Cockpit_startet_nach_dem_Loslassen()
    {
        // Ein anderes Kürzel zählt nicht; ohne beendetes angehängtes Cockpit kein close.
        var script = new Script { Cockpits = [Cockpit(4712, null) with { AttachedTo = "ff00ff00" }, Cockpit(4800, S1, CockpitStates.Ended)] };
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "start"], script.Calls);

        script.Calls.Clear();
        script.StartWorks = false;
        Assert.Equal(CentralActionOutcome.NotStarted, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));

        // Ungültige Kurzkennung, fehlende Schritte, Abbruch: nichts geschieht.
        script.Calls.Clear();
        foreach (var bad in new[] { "", "-rf", "a b", null! })
            await Assert.ThrowsAsync<ArgumentException>(() => CentralSessionActions.AttachAsync(bad, script.Steps, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentNullException>(() => CentralSessionActions.AttachAsync("ab12cd34", null!, CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CentralSessionActions.AttachAsync("ab12cd34", script.Steps, cancelled.Token));
        Assert.Empty(script.Calls);
    }

    [Fact]   // wie „Fortsetzen“ bei einem beendeten Cockpit
    public async Task Erneutes_Anhaengen_schliesst_das_beendete_angehaengte_Cockpit_nach_gelungenem_Start()
    {
        // Beendet (Client getrennt) und an derselben Hintergrund-Sitzung (Groß/Klein egal): erst der Start, dann close. Nicht:
        // ein anderes Kürzel, eins ohne Fenster, ein beendetes Cockpit ohne attachedTo, ein lebendes einer anderen Sitzung.
        var script = new Script
        {
            Cockpits =
            [
                Cockpit(4711, null, CockpitStates.Ended) with { AttachedTo = "ab12cd34" },
                Cockpit(4712, null, CockpitStates.Ended) with { AttachedTo = "ff00ff00" },
                Cockpit(4713, null, CockpitStates.Ended) with { AttachedTo = "AB12CD34", Hwnd = 0 },
                Cockpit(4714, S1, CockpitStates.Ended),
                Cockpit(4715, null) with { AttachedTo = "ff00ff00" },
                Cockpit(4716, null, CockpitStates.Ended) with { AttachedTo = "AB12CD34" },
            ],
        };
        Assert.Equal(CentralActionOutcome.Started, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "start", "close 4711/5711", "close 4716/5716"], script.Calls);

        // Scheitert der Start, kein close: Das alte Fenster bleibt samt Ende-Anzeige stehen.
        script.Calls.Clear();
        script.StartWorks = false;
        Assert.Equal(CentralActionOutcome.NotStarted, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "start"], script.Calls);

        // Hängt schon ein lebendes Cockpit daran, kommt es nach vorn – kein close, kein Start.
        script.Calls.Clear();
        script.Cockpits = [.. script.Cockpits, Cockpit(4720, null) with { AttachedTo = "ab12cd34" }];
        Assert.Equal(CentralActionOutcome.BroughtToFront, await CentralSessionActions.AttachAsync("ab12cd34", script.Steps, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "front 4720/5720"], script.Calls);

        // Ohne Schritt CloseEnded nur der Start.
        script.Calls.Clear();
        script.Cockpits = [Cockpit(4711, null, CockpitStates.Ended) with { AttachedTo = "ab12cd34" }];
        script.StartWorks = true;
        Assert.Equal(CentralActionOutcome.Started,
                     await CentralSessionActions.AttachAsync("ab12cd34", script.Steps with { CloseEnded = null }, CancellationToken.None));
        Assert.Equal(["wait", "cockpits", "start"], script.Calls);

        // Die Auswahl allein (EndedAttachedCockpitsOf).
        Assert.Equal([4711], CentralSessionActions.EndedAttachedCockpitsOf("AB12CD34",
            [.. script.Cockpits, Cockpit(4720, null) with { AttachedTo = "ab12cd34" }]).Select(c => c.Pid));   // nie ein lebendes
        Assert.Empty(CentralSessionActions.EndedAttachedCockpitsOf("-rf", [Cockpit(1, null, CockpitStates.Ended) with { AttachedTo = "-rf" }]));
        Assert.Throws<ArgumentNullException>(() => CentralSessionActions.EndedAttachedCockpitsOf("ab12cd34", null!));
    }

    // ---- eine Spalte, deren Cockpit beendet ist (Zeile ohne pid, nur die Kennung)

    /// <summary>Nebeneinander [4711, 4712] im Rahmen <paramref name="area"/>, Fokus <paramref name="focus"/>; danach ist
    /// Claude in 4712 beendet (Ende-Anzeige, das Fenster lebt).</summary>
    private static (CentralFrameBook Book, Script Script) EndedColumn(CentralFrameArea area, int focus)
    {
        var live = new[] { Cockpit(4711, S1), Cockpit(4712, S2) };
        var book = Book(area);
        book.Observe(live);
        Apply(book, book.Front(Key(4711)));
        Apply(book, book.Toggle(Key(4712), raise: true));
        Apply(book, book.SideFront(Key(focus)));
        var script = new Script { Cockpits = [live[0], Cockpit(4712, S2, CockpitStates.Ended)] };
        return (book, script);
    }

    [Theory]
    [InlineData(false)]   // Strg+Leertaste
    [InlineData(true)]    // Strg+Klick
    public async Task Strg_auf_eine_beendete_Spalte_nimmt_sie_heraus_und_setzt_nie_fort_R10_6(bool raise)
    {
        // Die Zeile der beendeten Spalte kommt mit ihrer Kennung (sie hat keine pid). Vorher war sie für den Ablauf eine
        // ruhende Sitzung – frisch claude agents, Start --resume als nächste Spalte, close an die Ende-Anzeige; bei vollem Rahmen
        // der Hinweis „Mehr passt nicht“. Jetzt nimmt der Ablauf sie heraus wie eine lebende Spalte.
        foreach (var area in new[] { Wide, Narrow })
        {
            var (book, script) = EndedColumn(area, focus: 4711);
            var outcome = await CentralSessionActions.SideToggleAsync(S2, null, raise, folderKnown: true, null, book, script.Steps,
                                                                      CancellationToken.None);

            Assert.Equal(raise ? CentralActionOutcome.BroughtToFront : CentralActionOutcome.Arranged, outcome);
            Assert.Empty(book.Plan.Columns);
            Assert.Equal(Key(4711), book.Plan.Front);
            Assert.Contains(Key(4712), book.Plan.Framed);   // liegt dahinter im Rahmen, wie eine herausgenommene lebende Spalte
            Assert.DoesNotContain(script.Calls, c => c is "agents" or "begin" || c.StartsWith("startFramed", StringComparison.Ordinal)
                                                     || c.StartsWith("close", StringComparison.Ordinal) || c.StartsWith("notice", StringComparison.Ordinal));
            Assert.Contains("stay 4712/5712 100,100,", string.Join(" | ", script.Calls), StringComparison.Ordinal);
            if (raise) Assert.Equal("front 4711/5711", script.Calls[^1]);
        }
    }

    [Fact]
    public async Task Nach_vorn_auf_der_Karte_einer_beendeten_Spalte_macht_sie_zur_Fokusspalte_R10_6()
    {
        // Die Karte schickt central-side-front mit der Kennung der beendeten Spalte; ihr Fenster lebt. Vorher fand der Ablauf
        // kein lebendes Cockpit und holte die vordere Spalte (4711) nach vorn.
        var (book, script) = EndedColumn(Wide, focus: 4711);
        var outcome = await CentralSessionActions.SideFrontAsync(S2, null, null, book, script.Steps, CancellationToken.None);

        Assert.Equal(CentralActionOutcome.BroughtToFront, outcome);
        Assert.Equal(Key(4712), book.Plan.Front);
        Assert.Equal([Key(4711), Key(4712)], book.Plan.Columns);
        Assert.Equal(["wait", "space", "ctrl", "cockpits", "frame 4711/5711 100,100,1150,1300", "frame 4712/5712 1150,100,2200,1300",
                      "front 4712/5712"], script.Calls);
    }

    // ── Hinweise von „Im Gespräch fortsetzen“ im Bereich „Aufgaben“ ───────────────

    [Fact]
    public void ContinueRunHint_Elsewhere_nennt_das_Gespraech()
    {
        var hint = CentralSessionActions.ContinueRunHint(CentralActionOutcome.Elsewhere);
        Assert.Equal(("info", HostTexts.CentralTaskElsewhere), hint);
        Assert.NotEqual(HostTexts.CentralSessionElsewhere, hint!.Value.Text);   // nicht der Satz der Sitzungen
    }

    [Fact]
    public void ContinueRunHint_InBackground()
    {
        // bewusst der Satz der Sitzungen (eine -p-Sitzung als laufende Hintergrund-Sitzung ist selten).
        Assert.Equal(("info", HostTexts.CentralSessionInBackground), CentralSessionActions.ContinueRunHint(CentralActionOutcome.InBackground));
    }

    [Theory]
    [InlineData(CentralActionOutcome.Started)]
    [InlineData(CentralActionOutcome.BroughtToFront)]
    [InlineData(CentralActionOutcome.NotStarted)]
    [InlineData(CentralActionOutcome.FrontFailed)]
    [InlineData(CentralActionOutcome.NotFound)]
    [InlineData(CentralActionOutcome.FrameRefused)]
    [InlineData(CentralActionOutcome.Arranged)]
    [InlineData(CentralActionOutcome.NothingToDo)]
    [InlineData(CentralActionOutcome.SideExists)]
    public void ContinueRunHint_sonst_kein_Hinweis(CentralActionOutcome outcome)
    {
        // Started/NotStarted melden der Start selbst, nach vorn geholt ist kein Hinweis (wie „Fortsetzen“); FrameRefused hat
        // seinen Hinweis schon aus dem Ablauf.
        Assert.Null(CentralSessionActions.ContinueRunHint(outcome));
    }

    [Fact]
    public void ContinueRunHint_kennt_jeden_Ausgang()
    {
        // Ein neuer Ausgang muss hier bewusst eingeordnet werden: genau drei mit Hinweis.
        var withHint = Enum.GetValues<CentralActionOutcome>().Where(o => CentralSessionActions.ContinueRunHint(o) is not null).ToList();
        Assert.Equal([CentralActionOutcome.Elsewhere, CentralActionOutcome.InBackground, CentralActionOutcome.Gone], withHint);
        Assert.Equal(12, Enum.GetValues<CentralActionOutcome>().Length);
    }
}