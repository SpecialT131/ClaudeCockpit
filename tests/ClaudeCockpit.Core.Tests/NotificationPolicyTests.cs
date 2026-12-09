// NotificationPolicyTests.cs – Regeln der Windows-Benachrichtigungen (NotificationPolicy): wann ein Toast kommt, welcher
//                              Toast ersetzt oder entfernt wird, wann die Taskleiste blinkt und wann ein Hinweis im
//                              Cockpit erscheint
// Stand: 2026-11-20
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Notifications;
using ClaudeCockpit.Core.Session;
using static ClaudeCockpit.Core.Tests.SnapshotBuilder;

namespace ClaudeCockpit.Core.Tests;

public sealed class NotificationPolicyTests
{
    private const int Pid = 4711;
    private const string Folder = "proj";
    private readonly NotificationPolicy _policy = new();

    private static NotificationContext Ctx(bool foreground = false, bool toastsAvailable = true, CockpitConfig? config = null,
                                           bool mainWorking = false) =>
        new(foreground, toastsAvailable, Folder, Pid, config ?? CockpitConfig.Default, mainWorking);

    private static CockpitConfig With(Func<CockpitConfig, CockpitConfig> change) => change(CockpitConfig.Default);

    private static SessionEvent Started(AttentionItem w) =>
        new(SessionEventKind.WaitStarted, T0, AgentId: w.AgentId, Name: w.Name, WaitKind: w.Kind, Tool: w.Tool, Summary: w.Summary);

    private static SessionEvent Ended(AttentionItem w) =>
        new(SessionEventKind.WaitEnded, T0, AgentId: w.AgentId, Name: w.Name, WaitKind: w.Kind, Tool: w.Tool, Summary: w.Summary,
            DurationMs: 1000);

    private static SessionEvent AgentEnded(string id, string state, string? name = null, string? reason = null) =>
        new(SessionEventKind.AgentEnded, T0, AgentId: id, Name: name ?? id, AgentKind: "subagent", State: state, Reason: reason);

    private static SessionEvent GateDone(string runKey, int index, string title, string? next = null) =>
        new(SessionEventKind.GateDone, T0, RunKey: runKey, RunName: "review", GateIndex: index, GateTitle: title, Done: 4, Total: 4,
            NextGate: next);

    private static SessionEvent RunEnded(string runKey, string state = "done") =>
        new(SessionEventKind.RunEnded, T0, State: state, RunKey: runKey, RunName: "review", Done: 12, Total: 12,
            DurationMs: 17 * 60_000);

    private static readonly SessionEvent MainDone = new(SessionEventKind.MainDone, T0);

    private static SessionEvent MainFailed(string? reason) => new(SessionEventKind.MainFailed, T0, Reason: reason);

    private NotificationPlan Plan(params SessionEvent[] events) => _policy.Plan(events, NoAttention, Ctx());

    /// <summary>Tags der gezeigten Toasts, sortiert, mit Leerzeichen getrennt.</summary>
    private static string Tags(NotificationPlan plan) => string.Join(" ", plan.Show.Select(t => t.Tag).Order(StringComparer.Ordinal));

    [Fact]
    public void Im_Vordergrund_kein_Toast()
    {
        var w = Waiting("a1");
        var plan = _policy.Plan([AgentEnded("a2", "error"), RunEnded("wf-1"), Started(w), MainDone], Attention(w), Ctx(foreground: true));

        Assert.Empty(plan.Show);
        Assert.Null(plan.Flash);
        Assert.Empty(plan.Banners);

        // RemoveTags gelten auch im Vordergrund: der im Hintergrund gezeigte Toast „wait“ geht, wenn niemand mehr wartet
        var shown = new NotificationPolicy();
        var main = Waiting(null);
        Assert.Equal(ToastTags.Wait, Assert.Single(shown.Plan([Started(main)], Attention(main), Ctx()).Show).Tag);
        plan = shown.Plan([Ended(main)], NoAttention, Ctx(foreground: true));
        Assert.Empty(plan.Show);
        Assert.Equal(ToastTags.Wait, Assert.Single(plan.RemoveTags));

        // notifications.onlyWhenUnfocused = false: auch im Vordergrund, geblinkt wird dort trotzdem nicht
        var always = new NotificationPolicy();
        var ctx = Ctx(foreground: true, config: With(c => c with { NotificationsOnlyWhenUnfocused = false }));
        plan = always.Plan([AgentEnded("a2", "error"), RunEnded("wf-1"), Started(w), MainDone], Attention(w), ctx);
        Assert.Equal("agent-a2 main-done run-wf-1 wait", Tags(plan));
        Assert.Null(plan.Flash);
    }

    [Fact]
    public void Gate_und_Ende_eines_Laufs()
    {
        var plan = Plan(GateDone("wf-1", 0, "Analyse", next: "Umsetzung"));
        Assert.Equal(new ToastContent("run-wf-1", "proj · Workflow review · Gate „Analyse“ abgeschlossen",
                                      "4/4 Agenten · weiter mit „Umsetzung“", "cockpit=4711;target=run:wf-1"),
                     Assert.Single(plan.Show));
        Assert.Null(plan.Flash);   // Gate und Ende blinken nicht

        // Gate und Ende desselben Laufs im selben Schub: nur der Toast des Endes
        plan = Plan(GateDone("wf-1", 1, "Umsetzung"), RunEnded("wf-1"));
        Assert.Equal(new ToastContent("run-wf-1", "proj · Workflow review fertig", "12 Agenten · 17 min", "cockpit=4711;target=run:wf-1"),
                     Assert.Single(plan.Show));
        Assert.Null(plan.Flash);
        Assert.Equal("proj · Workflow review fertig", Assert.Single(Plan(RunEnded("wf-1"), GateDone("wf-1", 1, "Umsetzung")).Show).Title);   // unabhängig von der Reihenfolge

        // verschiedene Läufe im selben Schub: beide
        plan = Plan(GateDone("wf-2", 0, "Analyse"), RunEnded("wf-1", "error"));
        Assert.Equal(["run-wf-2", "run-wf-1"], plan.Show.Select(t => t.Tag));
        Assert.Equal("proj · Workflow review mit Fehler beendet", plan.Show[1].Title);

        // zwei Gates desselben Laufs in einem Schub: nur das letzte (gleicher Tag)
        plan = Plan(GateDone("wf-3", 0, "Analyse"), GateDone("wf-3", 1, "Umsetzung"));
        Assert.Equal("proj · Workflow review · Gate „Umsetzung“ abgeschlossen", Assert.Single(plan.Show).Title);

        // gestoppt, Schlüssel mit „:“ (im launch kodiert)
        plan = Plan(RunEnded("wf:4", "stopped"));
        var stopped = Assert.Single(plan.Show);
        Assert.Equal("run-wf:4", stopped.Tag);
        Assert.Equal("proj · Workflow review gestoppt", stopped.Title);
        Assert.Equal("cockpit=4711;target=run:wf%3A4", stopped.Launch);
    }

    [Fact]
    public void Workflow_mit_12_Agenten_und_3_Gates_höchstens_4_Toasts()
    {
        var shown = new List<ToastContent>();
        for (var gate = 0; gate < 3; gate++)
        {
            var batch = new List<SessionEvent>();
            for (var i = 0; i < 4; i++)
                batch.Add(AgentEnded($"wa-{gate * 4 + i}", "done") with { AgentKind = "workflow-agent", RunKey = "wf-1", RunName = "review" });
            batch.Add(GateDone("wf-1", gate, $"Gate {gate}", next: gate < 2 ? $"Gate {gate + 1}" : null));
            shown.AddRange(Plan([.. batch]).Show);
        }
        shown.AddRange(Plan(RunEnded("wf-1")).Show);

        Assert.Equal(4, shown.Count);
        Assert.All(shown, t => Assert.Equal("run-wf-1", t.Tag));
        Assert.All(shown, t => Assert.Equal("cockpit=4711;target=run:wf-1", t.Launch));
        Assert.Equal("proj · Workflow review · Gate „Gate 2“ abgeschlossen", shown[2].Title);
        Assert.Equal("proj · Workflow review fertig", shown[3].Title);
    }

    [Fact]
    public void Einzelne_fertige_Agenten_ohne_Toast()
    {
        var plan = Plan(AgentEnded("a1", "done"), AgentEnded("a2", "stopped"), AgentEnded("t1", "ended") with { AgentKind = "teammate" },
                        AgentEnded("wa-1", "done") with { AgentKind = "workflow-agent", RunKey = "wf-1" });
        Assert.True(plan.IsEmpty);

        plan = Plan(AgentEnded("a3", "error", name: "Prüfer", reason: "Rate limit"));
        Assert.Equal(new ToastContent("agent-a3", "proj · Agent „Prüfer“ mit Fehler beendet", "Rate limit", "cockpit=4711;target=agent:a3"),
                     Assert.Single(plan.Show));
        Assert.Null(plan.Flash);

        // auch ein Workflow-Agent mit Fehler; ohne Grund kein Text
        var wa = Assert.Single(Plan(AgentEnded("wa-2", "error") with { AgentKind = "workflow-agent", RunKey = "wf-1" }).Show);
        Assert.Equal("agent-wa-2", wa.Tag);
        Assert.Null(wa.Body);

        // Kennung, die kein gültiges Ziel ist (über 200 Zeichen): Tag mit Prüfsumme, Ziel „window“
        var longId = new string('x', 300);
        var t = Assert.Single(Plan(AgentEnded(longId, "error")).Show);
        Assert.Equal(ToastTags.For(ToastTags.AgentPrefix, longId), t.Tag);
        Assert.Equal("cockpit=4711;target=window", t.Launch);
    }

    [Fact]
    public void Wartende_teilen_sich_einen_Toast()
    {
        var main = Waiting(null, since: At(1));
        var a = Waiting("a1", tool: "Write", summary: "x.txt", since: At(2));
        var b = Waiting("b1", kind: "question", summary: "Welche Variante?", since: At(3), name: "Planer");

        var plan = _policy.Plan([Started(main), Started(a), Started(b)], Attention(main, a, b), Ctx());
        Assert.Equal(new ToastContent("wait", "proj · Agent „Planer“ hat eine Frage", "Welche Variante? · + 2 weitere",
                                      "cockpit=4711;target=main"),
                     Assert.Single(plan.Show));

        // ein neues Warten: der Jüngste wechselt, der Toast poppt wieder auf
        var c = Waiting("c1", summary: "npm test", since: At(4));
        plan = _policy.Plan([Started(c)], Attention(main, a, b, c), Ctx());
        Assert.Equal(new ToastContent("wait", "proj · Agent „c1“ wartet auf deine Freigabe", "Bash npm test · + 3 weitere",
                                      "cockpit=4711;target=main"),
                     Assert.Single(plan.Show));

        // das Warten des Jüngsten endet, andere warten weiter: still ersetzt
        plan = _policy.Plan([Ended(c)], Attention(main, a, b), Ctx());
        Assert.Equal(new ToastContent("wait", "proj · Agent „Planer“ hat eine Frage", "Welche Variante? · + 2 weitere",
                                      "cockpit=4711;target=main", SuppressPopup: true),
                     Assert.Single(plan.Show));
        Assert.Empty(plan.RemoveTags);
        Assert.Null(plan.Flash);

        // ein älteres endet: der Jüngste bleibt, die Zahl ändert sich, still ersetzt
        plan = _policy.Plan([Ended(a)], Attention(main, b), Ctx());
        var t = Assert.Single(plan.Show);
        Assert.Equal("Welche Variante? · + 1 weitere", t.Body);
        Assert.True(t.SuppressPopup);

        // endet eines und beginnt eines im selben Schub: neues Aufpoppen
        var d = Waiting("d1", since: At(5));
        plan = _policy.Plan([Ended(b), Started(d)], Attention(main, d), Ctx());
        t = Assert.Single(plan.Show);
        Assert.Equal("proj · Agent „d1“ wartet auf deine Freigabe", t.Title);
        Assert.False(t.SuppressPopup);

        // ohne neues Ereignis: kein Toast, auch kein stiller
        Assert.Empty(_policy.Plan([], Attention(main, d), Ctx()).Show);

        // ohne gezeigten Toast ersetzt das Ende eines Wartens nichts (die Wartenden begannen im Vordergrund)
        var front = new NotificationPolicy();
        Assert.Empty(front.Plan([Started(main), Started(a)], Attention(main, a), Ctx(foreground: true)).Show);
        Assert.True(front.Plan([Ended(a)], Attention(main), Ctx()).IsEmpty);
    }

    [Fact]
    public void Toast_der_wartenden_Hintergrund_Sitzung_zielt_auf_den_Rahmen()
    {
        var bg = Waiting("bg:e111df78", since: At(2));
        var a = Waiting("a1", since: At(1));
        var plan = _policy.Plan([Started(a), Started(bg)], Attention(a, bg), Ctx());
        Assert.Equal("cockpit=4711;target=agent:bg%3Ae111df78", Assert.Single(plan.Show).Launch);
        Assert.True(ToastLaunch.TryParse(plan.Show[0].Launch, out _, out var target));
        Assert.True(ToastTarget.IsBackground(target));

        // ein Jüngerer, der kein Hintergrund ist: wie bisher Hauptfenster
        var policy = new NotificationPolicy();
        var plan2 = policy.Plan([Started(bg), Started(Waiting("a1", since: At(3)))], Attention(bg, Waiting("a1", since: At(3))), Ctx());
        Assert.Equal("cockpit=4711;target=main", Assert.Single(plan2.Show).Launch);

        // ungültige Kennung (über 200 Zeichen): Hauptfenster
        var longBg = Waiting("bg:" + new string('k', 250), since: At(2));
        Assert.Equal("cockpit=4711;target=main", Assert.Single(new NotificationPolicy().Plan([Started(longBg)], Attention(longBg), Ctx()).Show).Launch);
        Assert.False(ToastTarget.IsBackground(ToastTarget.Agent("a1")));
        Assert.False(ToastTarget.IsBackground(ToastTarget.Main));
    }

    [Fact]
    public void Ende_des_Wartens_entfernt_und_stoppt_Blinken()
    {
        var w = Waiting(null);
        var plan = _policy.Plan([Started(w)], Attention(w), Ctx());
        Assert.Equal(ToastTags.Wait, Assert.Single(plan.Show).Tag);
        Assert.True(plan.Flash);

        plan = _policy.Plan([Ended(w)], NoAttention, Ctx());
        Assert.Empty(plan.Show);
        Assert.Equal(ToastTags.Wait, Assert.Single(plan.RemoveTags));
        Assert.False(plan.Flash);

        // danach nichts mehr
        Assert.True(_policy.Plan([], NoAttention, Ctx()).IsEmpty);
    }

    [Fact]
    public void Blinken_nur_bei_neuem_Warten_im_Hintergrund()
    {
        var w = Waiting("a0");
        Assert.Null(_policy.Plan([Started(w)], Attention(w), Ctx(foreground: true)).Flash);      // im Vordergrund nicht
        Assert.Null(_policy.Plan([MainDone, GateDone("wf-1", 0, "A"), RunEnded("wf-2"), AgentEnded("a9", "error")], Attention(w), Ctx())
                           .Flash);                                                              // fertig, Gate, Ende, Fehler: nicht
        Assert.Null(_policy.Plan([], Attention(w), Ctx()).Flash);                                // Warten ohne neues: nicht

        var a = Waiting("a1", since: At(1));
        Assert.True(_policy.Plan([Started(a)], Attention(w, a), Ctx()).Flash);                   // neues Warten im Hintergrund
        Assert.Null(_policy.Plan([Ended(a)], Attention(w), Ctx()).Flash);                        // eines endet, eines wartet weiter
        var b = Waiting("b1", since: At(2));
        Assert.True(_policy.Plan([Started(b)], Attention(w, b), Ctx()).Flash);                   // noch ein neues: wieder starten

        // ohne Toasts wird trotzdem geblinkt
        Assert.True(new NotificationPolicy().Plan([Started(w)], Attention(w), Ctx(toastsAvailable: false)).Flash);
        Assert.True(new NotificationPolicy().Plan([Started(w)], Attention(w), Ctx(config: With(c => c with { NotificationsWindows = false })))
                                            .Flash);
    }

    [Fact]
    public void Vordergrund_stoppt_das_Blinken()   // „bis zum Vordergrund“ (Haupt- oder Agentenfenster, 5.3)
    {
        var w = Waiting("a1");
        Assert.True(_policy.Plan([Started(w)], Attention(w), Ctx()).Flash);
        Assert.False(_policy.Plan([], Attention(w), Ctx(foreground: true)).Flash);
        Assert.Null(_policy.Plan([], Attention(w), Ctx(foreground: true)).Flash);
        Assert.Null(_policy.Plan([], Attention(w), Ctx()).Flash);   // wieder im Hintergrund, aber kein neues Warten
        Assert.Null(_policy.Plan([Ended(w)], NoAttention, Ctx()).Flash);   // nichts mehr zu stoppen
    }

    [Fact]
    public void Fertig_und_Fehler_der_Hauptsitzung()
    {
        var plan = _policy.Plan([MainDone], NoAttention, Ctx());
        Assert.Equal(new ToastContent("main-done", "proj · Claude ist fertig", null, "cockpit=4711;target=main"), Assert.Single(plan.Show));
        Assert.Empty(plan.RemoveTags);

        // neues Arbeiten (MainWorking false → true) entfernt main-done, einmal je Flanke
        plan = _policy.Plan([], NoAttention, Ctx(mainWorking: true));
        Assert.Equal(ToastTags.MainDone, Assert.Single(plan.RemoveTags));
        Assert.Empty(plan.Show);
        Assert.Empty(_policy.Plan([], NoAttention, Ctx(mainWorking: true)).RemoveTags);

        plan = _policy.Plan([MainFailed("API Error: Rate limit reached")], NoAttention, Ctx());
        Assert.Equal(new ToastContent("main-done", "proj · Claude: Fehler", "API Error: Rate limit reached", "cockpit=4711;target=main"),
                     Assert.Single(plan.Show));
        Assert.Empty(plan.RemoveTags);   // fallende Flanke entfernt nichts

        // ein Warten eines Agenten entfernt main-done nicht, ein Warten der Hauptsitzung schon
        var a = Waiting("a1");
        Assert.Empty(_policy.Plan([Started(a)], Attention(a), Ctx()).RemoveTags);
        var main = Waiting(null, since: At(1));
        plan = _policy.Plan([Started(main)], Attention(a, main), Ctx());
        Assert.Equal(ToastTags.MainDone, Assert.Single(plan.RemoveTags));
        Assert.Equal(ToastTags.Wait, Assert.Single(plan.Show).Tag);

        // ohne gezeigten Toast gibt es nichts zu entfernen
        var fresh = new NotificationPolicy();
        Assert.Empty(fresh.Plan([], NoAttention, Ctx(mainWorking: true)).RemoveTags);
        Assert.Empty(fresh.Plan([Started(main)], Attention(main), Ctx()).RemoveTags);

        // Flanke und neues „fertig“ im selben Schub: der neue Toast gilt, nichts wird entfernt
        var both = new NotificationPolicy();
        both.Plan([MainDone], NoAttention, Ctx());
        plan = both.Plan([MainDone], NoAttention, Ctx(mainWorking: true));
        Assert.Equal(ToastTags.MainDone, Assert.Single(plan.Show).Tag);
        Assert.Empty(plan.RemoveTags);
    }

    [Fact]
    public void Warten_auf_Agenten_zeigt_keinen_Toast()
    {
        // Der Weg der App: Hinweise → SessionEventDetector → NotificationPolicy, hier im Hintergrund mit allen Schaltern an.
        var detector = new SessionEventDetector();
        var snapshot = Snapshot(agents: [Agent("a1")], at: At(1));
        detector.Next(snapshot, NoAttention, NoNotices);
        var events = detector.Next(snapshot with { At = At(2) }, NoAttention,
                                   [new TrackerNotice("agents-running", null, null, null) { Count = 1 }]);

        var plan = _policy.Plan(events, NoAttention, Ctx());
        Assert.Empty(plan.Show);
        Assert.Null(plan.Flash);
        Assert.Empty(plan.RemoveTags);
    }

    [Fact]
    public void Schalter_aus_unterdrücken_ihre_Klasse()
    {
        var w = Waiting("w1");
        SessionEvent[] events = [AgentEnded("a1", "error"), GateDone("wf-1", 0, "A"), RunEnded("wf-2"), Started(w), MainDone];
        NotificationPlan Run(CockpitConfig config, params SessionEvent[] batch) =>
            new NotificationPolicy().Plan(batch, Attention(w), Ctx(config: config));

        var all = Run(CockpitConfig.Default, events);
        Assert.Equal("agent-a1 main-done run-wf-1 run-wf-2 wait", Tags(all));
        Assert.True(all.Flash);

        var permission = Run(With(c => c with { NotificationsPermission = false }), events);
        Assert.Equal("agent-a1 main-done run-wf-1 run-wf-2", Tags(permission));
        Assert.Null(permission.Flash);   // der Schalter gilt auch fürs Blinken

        var done = With(c => c with { NotificationsDone = false });
        Assert.Equal("agent-a1 run-wf-1 run-wf-2 wait", Tags(Run(done, events)));
        Assert.Equal("main-done", Tags(Run(done, MainFailed("x"))));   // Fehler der Runde hängt an notifications.error

        var error = With(c => c with { NotificationsError = false });
        Assert.Equal("main-done run-wf-1 run-wf-2 wait", Tags(Run(error, events)));
        Assert.Equal("", Tags(Run(error, MainFailed("x"))));

        var workflow = Run(With(c => c with { NotificationsWorkflow = false }), events);
        Assert.Equal("agent-a1 main-done wait", Tags(workflow));
        Assert.True(workflow.Flash);
    }

    [Fact]
    public void Windows_aus_meldet_einmal_im_Cockpit()
    {
        var off = Ctx(toastsAvailable: false);
        var plan = _policy.Plan([MainDone], NoAttention, off);
        Assert.Empty(plan.Show);
        Assert.Equal(("info", HostTexts.NotificationsOffBanner), Assert.Single(plan.Banners));

        plan = _policy.Plan([RunEnded("wf-1"), AgentEnded("a1", "error")], NoAttention, off);
        Assert.Empty(plan.Show);
        Assert.Empty(plan.Banners);

        // der Hinweis kommt erst, wenn ein Toast fällig gewesen wäre (nicht ohne Ereignis, nicht im Vordergrund)
        var later = new NotificationPolicy();
        Assert.True(later.Plan([], NoAttention, off).IsEmpty);
        Assert.Empty(later.Plan([MainDone], NoAttention, Ctx(foreground: true, toastsAvailable: false)).Banners);
        Assert.Single(later.Plan([MainDone], NoAttention, off).Banners);

        // notifications.windows = false wirkt wie „nicht verfügbar“, aber ohne Hinweis
        var silent = new NotificationPolicy();
        var windowsOff = With(c => c with { NotificationsWindows = false });
        plan = silent.Plan([MainDone, RunEnded("wf-1")], NoAttention, Ctx(config: windowsOff));
        Assert.True(plan.IsEmpty);
        plan = silent.Plan([MainDone], NoAttention, Ctx(toastsAvailable: false, config: windowsOff));
        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void Texte_gekürzt_ohne_Steuerzeichen()
    {
        const string name = "Prüfer\nzwei\u001b[31m rot";
        var question = new string('f', 500);
        var w = Waiting("a1", kind: "question", summary: question, name: name);
        var longKey = new string('k', 80);
        var ctx = new NotificationContext(false, true, "Ordner\u0007" + new string('o', 200), Pid, CockpitConfig.Default, false);

        var plan = new NotificationPolicy().Plan(
            [AgentEnded("a2", "error", name: name, reason: new string('r', 500)),
             GateDone(longKey, 0, name, next: name) with { RunName = name },
             Started(w)],
            Attention(w), ctx);

        Assert.Equal(3, plan.Show.Count);
        foreach (var t in plan.Show)
        {
            Assert.InRange(t.Title.Length, 1, HostTexts.MaxToastTitle);
            Assert.InRange(t.Body?.Length ?? 0, 0, HostTexts.MaxToastBody);
            Assert.DoesNotContain(t.Title + t.Body, c => char.IsControl(c));
            Assert.InRange(t.Tag.Length, 1, ToastTags.MaxLength);
            Assert.True(ToastLaunch.TryParse(t.Launch, out var pid, out _));
            Assert.Equal(Pid, pid);
        }
        Assert.Contains("Agent „Prüfer zwei[31m rot“", plan.Show[0].Title);
        Assert.Equal(ToastTags.For(ToastTags.RunPrefix, longKey), plan.Show[1].Tag);
        Assert.Equal("cockpit=4711;target=run:" + longKey, plan.Show[1].Launch);
        Assert.EndsWith("…", plan.Show[2].Body);
    }

    [Fact]
    public void Fenster_bereit_als_Banner_oder_Toast()
    {
        // im Vordergrund ein Hinweis im Cockpit (der Knopf „⧉“ der Statusleiste holt das Fenster)
        var plan = _policy.WindowReady(3, "wf-1", Ctx(foreground: true));
        Assert.Empty(plan.Show);
        Assert.Equal(("info", "Agentenfenster bereit – 3 Agenten laufen."), Assert.Single(plan.Banners));
        Assert.Equal(("info", "Agentenfenster bereit – 1 Agent läuft."), Assert.Single(_policy.WindowReady(1, null, Ctx(foreground: true)).Banners));

        // im Hintergrund ein Toast „window“, Ziel der Lauf
        plan = _policy.WindowReady(3, "wf-1", Ctx());
        Assert.Equal(new ToastContent("window", "proj · Agentenfenster bereit", "3 Agenten laufen", "cockpit=4711;target=run:wf-1"),
                     Assert.Single(plan.Show));
        Assert.Empty(plan.Banners);
        Assert.Null(plan.Flash);

        // ohne Lauf oder mit ungültigem Schlüssel: das Agentenfenster ohne Ziel
        Assert.Equal("cockpit=4711;target=window", Assert.Single(_policy.WindowReady(5, null, Ctx()).Show).Launch);
        Assert.Equal("cockpit=4711;target=window", Assert.Single(_policy.WindowReady(5, "kein;Schlüssel", Ctx()).Show).Launch);

        var off = new NotificationPolicy();
        plan = off.WindowReady(5, "wf-1", Ctx(toastsAvailable: false));
        Assert.Empty(plan.Show);
        Assert.Equal([("info", "Agentenfenster bereit – 5 Agenten laufen."), ("info", HostTexts.NotificationsOffBanner)], plan.Banners);
        Assert.Equal(("info", "Agentenfenster bereit – 5 Agenten laufen."), Assert.Single(off.WindowReady(5, "wf-1", Ctx(toastsAvailable: false)).Banners));
        Assert.True(off.Plan([MainDone], NoAttention, Ctx(toastsAvailable: false)).IsEmpty);

        var windowsOff = Ctx(config: With(c => c with { NotificationsWindows = false }));
        Assert.Equal(("info", "Agentenfenster bereit – 5 Agenten laufen."), Assert.Single(new NotificationPolicy().WindowReady(5, "wf-1", windowsOff).Banners));
    }

    [Fact]
    public void Fenster_bereit_ohne_Toasts_als_Banner()
    {
        var plan = new NotificationPolicy().WindowReady(2, null, Ctx(toastsAvailable: false));
        Assert.Empty(plan.Show);
        Assert.Contains(("info", "Agentenfenster bereit – 2 Agenten laufen."), plan.Banners);
    }
}
