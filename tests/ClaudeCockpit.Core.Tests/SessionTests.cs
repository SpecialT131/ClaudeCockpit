// SessionTests.cs – Sitzungssteuerung eines Terminals (TerminalSessionController) und Startplan (LaunchPlanner)
// Zweck: Thread-Vertrag (gesendet wird nur auf dem UI-Thread – hier dem Test-Thread –, Pty-Ereignisse kommen auf
//        fremden Threads), gebündelte Ausgabe mit höchstens vier Nachrichten je Flush, Ende, Neustart mit
//        Startnummer, Freigeben beendeter Prozesse, Startfehler, Ereignis Launched nur nach einem erfolgreichen Start, Ereignis EndSent nach
//        dem gesendeten exit, auch nach einem Startfehler, erzwungenes
//        Neuzeichnen bei ready einer neu verbundenen Seite und die Befehlszeile für Claude.
// Stand: 2026-12-09
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionTests
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(10);
    private static readonly Guid FixedGuid = new("0c0c0c0c-1111-2222-3333-444444444444");

    private static readonly LaunchPlan TestPlan = new(
        @"C:\Programme\Claude\claude.exe",
        @"""C:\Programme\Claude\claude.exe"" --continue",
        @"F:\Meine Projekte\Mein Projekt",
        new Dictionary<string, string> { ["CLAUDE_COCKPIT"] = "1" });

    // --- Start und Weiterreichen ---

    [Fact]
    public void Erstes_Ready_startet_Claude_mit_dieser_Größe()
    {
        var r = new Rig();
        Assert.False(r.Controller.IsRunning);

        var p = r.Ready(100, 40);

        var start = Assert.Single(r.Launcher.Starts);
        Assert.Same(r.Plan, start.Plan);
        Assert.Equal((100, 40), (start.Cols, start.Rows));
        Assert.True(p.RunCalled);
        Assert.True(p.SubscribedBeforeRun, "Run() erst nach dem Abonnieren von Output und Exited.");
        Assert.True(r.Controller.IsRunning);
        Assert.Empty(r.Sink.Sent);
    }

    [Fact]
    public void Zweites_Ready_startet_nicht_neu()
    {
        var r = new Rig();
        var p = r.Ready(100, 40);

        r.Controller.Handle(new ReadyMessage("main", 110, 35));

        Assert.Single(r.Launcher.Starts);
        // Ein späteres ready (neu verbundene Seite) trägt die aktuelle Größe; eine andere Größe geht einmal hinaus.
        Assert.Equal([(110, 35)], p.Resizes);
    }

    // --- Neu verbundene Seite: Neuzeichnen erzwingen ---

    [Fact]
    public void Erstes_Ready_erzwingt_kein_Neuzeichnen()
    {
        var r = new Rig();

        var p = r.Ready(100, 40);

        Assert.Empty(p.Resizes); // Claude startet mit dieser Größe und zeichnet ohnehin
        Assert.Empty(r.Pauses);
    }

    [Fact]
    public void Neu_verbundene_Seite_mit_gleicher_Größe_erzwingt_Neuzeichnen()
    {
        // ResizePseudoConsole mit unveränderter Größe zeichnet nichts, die neue Seite bliebe leer.
        var r = new Rig();
        var p = r.Ready(100, 40);

        r.Controller.Handle(new ReadyMessage("main", 100, 40));

        Assert.Single(r.Launcher.Starts);
        Assert.Equal([(100, 39), (100, 40)], p.Resizes); // erst eine Zeile weniger, zuletzt die gemeldete Größe
        Assert.Empty(p.Writes);                          // keine Taste, kein Text, keine Steuerfolge an Claude
        Assert.Empty(p.ByteWrites);
        Assert.Empty(r.Sink.Sent);
    }

    [Fact]
    public void Neu_verbundene_Seite_mit_einer_Zeile_zeichnet_über_eine_Zeile_mehr_neu()
    {
        var r = new Rig();
        var p = r.Ready(100, 1);

        r.Controller.Handle(new ReadyMessage("main", 100, 1));

        Assert.Equal([(100, 2), (100, 1)], p.Resizes); // 0 Zeilen gibt es nicht
    }

    [Fact]
    public void Neu_verbundene_Seite_vergleicht_mit_der_zuletzt_weitergereichten_Größe()
    {
        var r = new Rig();
        var p = r.Ready(100, 40);
        r.Controller.Handle(new ResizeMessage("main", 80, 24));

        r.Controller.Handle(new ReadyMessage("main", 80, 24));

        Assert.Equal([(80, 24), (80, 23), (80, 24)], p.Resizes);
    }

    [Theory]
    [InlineData(110, 35)]
    [InlineData(100, 41)] // eine Zeile mehr
    [InlineData(100, 39)] // genau die Zwischengröße des Neuzeichnens
    [InlineData(90, 40)]  // nur die Spalten
    public void Neu_verbundene_Seite_mit_anderer_Größe_ändert_die_Größe_einmal(int cols, int rows)
    {
        // Eine echte Größenänderung zeichnet neu; eine
        // Zwischengröße brächte nur ein zweites Neuzeichnen.
        var r = new Rig();
        var p = r.Ready(100, 40);

        r.Controller.Handle(new ReadyMessage("main", cols, rows));

        Assert.Equal([(cols, rows)], p.Resizes);
        Assert.Empty(r.Pauses);
    }

    [Fact]
    public void Neu_verbundene_Seite_nach_dem_Ende_zeichnet_nicht_neu()
    {
        var r = new Rig();
        var p = r.Ready(100, 40);
        p.EmitExited(0);

        r.Controller.Handle(new ReadyMessage("main", 100, 40)); // Ende vorgemerkt
        r.Controller.Flush();
        r.Controller.Handle(new ReadyMessage("main", 90, 30));  // exit gesendet

        Assert.Empty(p.Resizes);
        Assert.Single(r.Launcher.Starts);
        r.Controller.Restart();
        Assert.Equal((90, 30), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows)); // Größe trotzdem gemerkt
    }

    [Fact]
    public void Neuzeichnen_nach_der_Pause_läuft_im_Kontext_des_Aufrufers()
    {
        // Ohne Pause verschmelzen Zwischengröße und gemeldete Größe, und Claude zeichnet nicht (Kurzprobe des Fixes).
        // Der zweite Schritt liest Größe und Prozess (Zustand des UI-Threads): Er läuft erst, wenn der Kontext des
        // Aufrufers (hier wie ein Dispatcher) ihn abarbeitet, auch wenn die Pause auf einem fremden Thread endet.
        var r = new Rig();
        var p = r.Ready(100, 40);
        var pause = new TaskCompletionSource();
        r.Delay = _ => pause.Task;
        var context = new QueueingSynchronizationContext();

        InContext(context, () => r.Controller.Handle(new ReadyMessage("main", 100, 40)));

        Assert.Equal([(100, 39)], p.Resizes);
        Assert.Equal([TimeSpan.FromMilliseconds(100)], r.Pauses);
        Assert.Equal(TerminalSessionController.RedrawPause, r.Pauses[0]);
        CompleteOnForeignThread(pause);
        Assert.Equal([(100, 39)], p.Resizes);

        context.RunAll();

        Assert.Equal([(100, 39), (100, 40)], p.Resizes);
    }

    [Fact]
    public void Neuzeichnen_entfällt_nach_einer_anderen_Größe_in_der_Pause()
    {
        var r = new Rig();
        var p = r.Ready(100, 40);
        var pause = new TaskCompletionSource();
        r.Delay = _ => pause.Task;
        var context = new QueueingSynchronizationContext();

        InContext(context, () => r.Controller.Handle(new ReadyMessage("main", 100, 40)));
        r.Controller.Handle(new ResizeMessage("main", 80, 24)); // gilt sofort und bleibt
        CompleteOnForeignThread(pause);
        context.RunAll();

        Assert.Equal([(100, 39), (80, 24)], p.Resizes);
    }

    [Fact]
    public void Zwei_neu_verbundene_Seiten_in_der_Pause_enden_mit_der_gemeldeten_Größe()
    {
        var r = new Rig();
        var p = r.Ready(100, 40);
        var pause = new TaskCompletionSource();
        r.Delay = _ => pause.Task;
        var context = new QueueingSynchronizationContext();

        InContext(context, () =>
        {
            r.Controller.Handle(new ReadyMessage("main", 100, 40));
            r.Controller.Handle(new ReadyMessage("main", 100, 40)); // gemerkt ist schon die gemeldete Größe
        });
        CompleteOnForeignThread(pause);
        context.RunAll();

        Assert.Equal([(100, 39), (100, 39), (100, 40)], p.Resizes); // der erste zweite Schritt entfällt
    }

    [Fact]
    public void Neuzeichnen_entfällt_nach_Neustart_oder_Ende_in_der_Pause()
    {
        // Neustart: Der alte Prozess bekommt keine Größe mehr, der neue startet mit der gemerkten.
        var r = new Rig();
        var a = r.Ready(100, 40);
        var pause = new TaskCompletionSource();
        r.Delay = _ => pause.Task;
        var context = new QueueingSynchronizationContext();
        InContext(context, () => r.Controller.Handle(new ReadyMessage("main", 100, 40)));
        r.Controller.Restart();
        CompleteOnForeignThread(pause);
        context.RunAll();
        Assert.Equal([(100, 39)], a.Resizes);
        Assert.Empty(r.Process.Resizes);
        Assert.Equal((100, 40), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows));

        // Ende vorgemerkt: keine Größe mehr.
        var e = new Rig();
        var b = e.Ready(100, 40);
        var endPause = new TaskCompletionSource();
        e.Delay = _ => endPause.Task;
        var endContext = new QueueingSynchronizationContext();
        InContext(endContext, () => e.Controller.Handle(new ReadyMessage("main", 100, 40)));
        b.EmitExited(0);
        CompleteOnForeignThread(endPause);
        endContext.RunAll();
        Assert.Equal([(100, 39)], b.Resizes);
    }

    [Fact]
    public void Eingabe_und_Größe_werden_weitergereicht()
    {
        var r = new Rig();
        var p = r.Ready();

        r.Controller.Handle(new InputMessage("main", "hallo\r"));
        r.Controller.Handle(new ResizeMessage("main", 80, 24));

        Assert.Equal(["hallo\r"], p.Writes);
        Assert.Equal([(80, 24)], p.Resizes);
        Assert.Empty(p.ByteWrites);
    }

    [Fact]
    public void Binary_wird_als_Latin1_Bytes_geschrieben()
    {
        var r = new Rig();
        var p = r.Ready();

        r.Controller.Handle(new BinaryMessage("main", "\u00ff"));
        r.Controller.Handle(new BinaryMessage("main", "\u001b[M \u0080!"));

        Assert.Equal(2, p.ByteWrites.Count);
        Assert.Equal(new byte[] { 0xFF }, p.ByteWrites[0]);
        Assert.Equal(new byte[] { 0x1B, 0x5B, 0x4D, 0x20, 0x80, 0x21 }, p.ByteWrites[1]);
        Assert.Empty(p.Writes);
    }

    [Fact]
    public void Nachrichten_anderer_Terminals_werden_ignoriert()
    {
        var r = new Rig("main");

        r.Controller.Handle(new ReadyMessage("t2", 100, 40));
        Assert.Empty(r.Launcher.Starts);

        var p = r.Ready();
        r.Controller.Handle(new ReadyMessage("t2", 50, 20));
        r.Controller.Handle(new ReadyMessage("Main", 50, 20)); // Kennung genau, mit Groß-/Kleinschreibung
        SendAllInputs(r.Controller, "t2");
        r.Controller.Handle(new BellMessage("main")); // geht den Controller nichts an

        Assert.Single(r.Launcher.Starts);
        Assert.True(p.ReceivedNothing);
        Assert.Empty(r.Sink.Sent);
    }

    // --- Ausgabe und Ende ---

    [Fact]
    public void Ausgabe_wird_gebündelt_mit_Terminal_Kennung_gesendet()
    {
        var r = new Rig("t-2");
        var p = r.Ready();

        p.EmitOutput("Hallo ");
        p.EmitOutput("Welt");

        Assert.Equal(1, r.FlushRequests);
        Assert.Empty(r.Sink.Sent);

        r.Controller.Flush();

        Assert.Equal([@"{""type"":""output"",""term"":""t-2"",""data"":""Hallo Welt""}"], r.Sink.Sent);
    }

    [Fact]
    public void Ende_sendet_erst_Ausgabe_dann_Exit()
    {
        var r = new Rig();
        var p = r.Ready();

        p.EmitOutput("tschüss");
        p.EmitExited(0);
        r.Controller.Flush();

        Assert.Equal(["output", "exit"], r.Sink.Types);
        Assert.Equal("tschüss", Field(r.Sink.Sent[0], "data"));
        Assert.Equal(0, Code(r.Sink.Sent[1]));
        Assert.False(r.Controller.IsRunning);
        // Die beendete Sitzung wird freigegeben: genau einmal, auf dem UI-Thread.
        Assert.Equal(1, p.DisposeCount);
        Assert.Equal(r.UiThread, p.DisposeThread);

        r.Controller.Flush();
        Assert.Equal(2, r.Sink.Sent.Count);
    }

    [Fact]
    public void Exited_auf_fremdem_Thread_sendet_erst_im_Flush()
    {
        var r = new Rig();
        var p = r.Ready();

        p.OnPtyThread(() =>
        {
            p.RaiseOutput("a");
            p.RaiseExited(3);
        });

        Assert.Empty(r.Sink.Sent);
        Assert.Equal(1, r.FlushRequests);
        Assert.NotEqual(r.UiThread, r.FlushRequestThreads[0]); // angefordert auf dem Pty-Thread
        Assert.True(r.Controller.IsRunning); // exit ist noch nicht gesendet

        r.Controller.Flush();

        Assert.Equal(["output", "exit"], r.Sink.Types);
        Assert.Equal("a", Field(r.Sink.Sent[0], "data"));
        Assert.Equal(3, Code(r.Sink.Sent[1]));
        Assert.False(r.Controller.IsRunning);
    }

    [Fact]
    public void FlushRequested_feuert_einmal_je_Flush()
    {
        var r = new Rig();
        var p = r.Ready();

        p.EmitOutput("a");
        p.EmitOutput("b");
        Assert.Equal(1, r.FlushRequests);

        r.Controller.Flush();
        Assert.Equal(1, r.FlushRequests);

        p.EmitOutput("c");
        Assert.Equal(2, r.FlushRequests);

        r.Controller.Flush();
        Assert.Equal(["ab", "c"], r.Sink.Sent.Select(j => Field(j, "data")));
    }

    [Fact]
    public void Flush_sendet_höchstens_vier_Nachrichten_und_fordert_den_Rest_an()
    {
        var r = new Rig();
        var p = r.Ready();
        var text = string.Concat(Enumerable.Range(0, 300_000).Select(i => (char)('a' + i % 26)));

        p.OnPtyThread(() =>
        {
            p.RaiseOutput(text);
            p.RaiseExited(0);
        });
        Assert.Equal(1, r.FlushRequests);

        r.Controller.Flush();

        Assert.Equal(["output", "output", "output", "output"], r.Sink.Types);
        Assert.All(r.Sink.Sent, j => Assert.Equal(65_536, Field(j, "data").Length));
        Assert.Equal(2, r.FlushRequests);
        Assert.Equal(r.UiThread, r.FlushRequestThreads[1]); // den Rest fordert Flush selbst an

        r.Controller.Flush();

        Assert.Equal(["output", "output", "output", "output", "output", "exit"], r.Sink.Types);
        Assert.Equal(300_000 - 4 * 65_536, Field(r.Sink.Sent[4], "data").Length);
        Assert.Equal(text, string.Concat(r.Sink.Sent.Take(5).Select(j => Field(j, "data"))));
        Assert.Equal(0, Code(r.Sink.Sent[5]));
        Assert.Equal(2, r.FlushRequests);
    }

    [Fact]
    public void Ende_nach_genau_vier_vollen_Nachrichten_geht_nicht_verloren()
    {
        var r = new Rig();
        var p = r.Ready();

        p.OnPtyThread(() =>
        {
            p.RaiseOutput(new string('x', 4 * 65_536));
            p.RaiseExited(7);
        });

        r.Controller.Flush();
        Assert.Equal(["output", "output", "output", "output"], r.Sink.Types);
        Assert.Equal(2, r.FlushRequests); // exit wäre die fünfte Nachricht → nächster Flush

        r.Controller.Flush();
        Assert.Equal("exit", r.Sink.Types[^1]);
        Assert.Equal(7, Code(r.Sink.Sent[^1]));
    }

    // --- Ohne laufenden Prozess ---

    [Fact]
    public void Eingabe_nach_dem_Ende_wird_verworfen()
    {
        var r = new Rig();
        SendAllInputs(r.Controller, "main"); // vor dem ersten Start: kein Prozess, kein Wurf

        var p = r.Ready(100, 40);
        p.EmitExited(0);

        SendAllInputs(r.Controller, "main"); // Ende vorgemerkt
        Assert.True(p.ReceivedNothing);

        r.Controller.Flush();
        Assert.Equal(["exit"], r.Sink.Types);

        SendAllInputs(r.Controller, "main"); // exit gesendet
        Assert.True(p.ReceivedNothing);

        // Nach einem Startfehler gibt es keinen Prozess; nichts wirft.
        var f = new Rig();
        f.Launcher.FailWith = new Win32Exception(267);
        f.Controller.Handle(new ReadyMessage("main", 100, 40));
        SendAllInputs(f.Controller, "main");
        Assert.Equal(["banner", "exit"], f.Sink.Types);
        Assert.Empty(f.Launcher.Processes);
    }

    [Fact]
    public void Größe_nach_dem_Ende_gilt_für_den_Neustart()
    {
        var r = new Rig();
        var a = r.Ready(100, 30);
        a.EmitExited(0);

        r.Controller.Handle(new ResizeMessage("main", 120, 40));
        Assert.Empty(a.Resizes);

        r.Controller.Restart();

        Assert.Equal(2, r.Launcher.Starts.Count);
        Assert.Equal((120, 40), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows));
    }

    [Fact]
    public void Ungültige_Größe_wird_weder_weitergereicht_noch_gemerkt()
    {
        var r = new Rig();
        var a = r.Ready(100, 40);

        r.Controller.Handle(new ResizeMessage("main", 0, 30));
        r.Controller.Handle(new ResizeMessage("main", 80, -1));
        r.Controller.Handle(new ResizeMessage("main", 10_000, 30));
        Assert.Empty(a.Resizes);

        r.Controller.Restart();
        Assert.Equal((100, 40), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows));
    }

    // --- Neustart ---

    [Fact]
    public void Neustart_nutzt_die_letzte_Größe()
    {
        var r = new Rig();
        var a = r.Ready(100, 40);
        r.Controller.Handle(new ResizeMessage("main", 90, 33));

        r.Controller.Restart();

        Assert.Equal(2, r.Launcher.Starts.Count);
        Assert.Equal((90, 33), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows));
        Assert.Same(r.Plan, r.Launcher.Starts[1].Plan);
        Assert.Single(a.CloseCalls);
        Assert.Equal(1, a.DisposeCount); // alter Prozess freigegeben, nachdem CloseAsync fertig war

        var b = r.Process;
        Assert.NotSame(a, b);
        Assert.True(b.RunCalled);
        Assert.True(b.SubscribedBeforeRun);
        Assert.True(r.Controller.IsRunning);

        r.Controller.Handle(new InputMessage("main", "x"));
        Assert.Empty(a.Writes);
        Assert.Equal(["x"], b.Writes);
    }

    [Fact]
    public void Neustart_ohne_Ready_startet_mit_120_mal_30()
    {
        var r = new Rig();

        r.Controller.Restart();

        var start = Assert.Single(r.Launcher.Starts);
        Assert.Equal((120, 30), (start.Cols, start.Rows));
        Assert.True(r.Controller.IsRunning);
    }

    [Fact]
    public void Neustart_gibt_den_alten_Prozess_erst_nach_dem_Schließen_frei()
    {
        var r = new Rig();
        var a = r.Ready();
        var closing = new TaskCompletionSource();
        a.CloseResult = closing.Task;

        r.Controller.Restart();

        Assert.Single(a.CloseCalls);
        Assert.Equal(0, a.DisposeCount); // DisposeAsync beendete sofort und nähme Claude die Wartezeit
        Assert.Equal(2, r.Launcher.Processes.Count);

        closing.SetResult();
        Assert.True(SpinWait.SpinUntil(() => a.DisposeCount == 1, WaitLimit), "Der alte Prozess wurde nicht freigegeben.");
    }

    [Fact]
    public void Fehler_beim_Schließen_des_alten_Prozesses_werden_verworfen()
    {
        var r = new Rig();
        var a = r.Ready();
        a.CloseResult = Task.FromException(new InvalidOperationException("Schließen gescheitert"));

        var error = Record.Exception(() => r.Controller.Restart());

        Assert.Null(error);
        Assert.Equal(1, a.DisposeCount);
        Assert.Equal(2, r.Launcher.Processes.Count);
        Assert.True(r.Controller.IsRunning);
    }

    [Fact]
    public void Spätes_Exited_des_alten_Prozesses_wird_ignoriert()
    {
        var r = new Rig();
        var a = r.Ready();

        r.Controller.Restart();
        Assert.Single(a.CloseCalls);
        var b = r.Process;
        Assert.NotSame(a, b);

        a.EmitOutput("alt");
        a.EmitExited(1);
        Assert.Equal(0, r.FlushRequests);
        r.Controller.Flush();
        Assert.Empty(r.Sink.Sent);
        Assert.True(r.Controller.IsRunning);

        b.EmitExited(0);
        r.Controller.Flush();

        Assert.Equal(["exit"], r.Sink.Types);
        Assert.Equal(0, Code(r.Sink.Sent[0]));
        Assert.Equal(1, a.DisposeCount);
        Assert.Equal(1, b.DisposeCount);
    }

    // --- Startfehler und Schließen ---

    [Fact]
    public void Startfehler_wird_gemeldet_statt_geworfen()
    {
        var r = new Rig();
        var failure = new Win32Exception(267);
        r.Launcher.FailWith = failure;

        var error = Record.Exception(() => r.Controller.Handle(new ReadyMessage("main", 100, 40)));

        Assert.Null(error);
        Assert.Equal(["banner", "exit"], r.Sink.Types);
        var banner = Parse(r.Sink.Sent[0]);
        Assert.Equal("error", banner.GetProperty("level").GetString());
        var text = banner.GetProperty("text").GetString();
        Assert.Contains(failure.Message, text);
        Assert.Contains(r.Plan.WorkingDirectory, text);
        Assert.Contains(r.Plan.Executable, text);
        Assert.Equal(-1, Code(r.Sink.Sent[1]));
        Assert.False(r.Controller.IsRunning);
        Assert.Equal(0, r.FlushRequests);

        r.Launcher.FailWith = null;
        r.Controller.Restart();

        Assert.Equal(2, r.Launcher.Starts.Count);
        Assert.Equal((100, 40), (r.Launcher.Starts[1].Cols, r.Launcher.Starts[1].Rows));
        Assert.True(r.Process.RunCalled);
        Assert.True(r.Controller.IsRunning);
        Assert.Equal(2, r.Sink.Sent.Count);
    }

    [Fact]
    public void Fehler_in_Run_wird_wie_ein_Startfehler_gemeldet()
    {
        var r = new Rig();
        r.Launcher.RunFailure = new Win32Exception(6);

        var error = Record.Exception(() => r.Controller.Handle(new ReadyMessage("main", 100, 40)));

        Assert.Null(error);
        Assert.Equal(["banner", "exit"], r.Sink.Types);
        Assert.Contains(r.Launcher.RunFailure.Message, Field(r.Sink.Sent[0], "text"));
        Assert.Equal(-1, Code(r.Sink.Sent[1]));
        Assert.False(r.Controller.IsRunning);
        Assert.Equal(1, r.Process.DisposeCount); // gestarteter Prozess wird freigegeben

        r.Controller.Handle(new InputMessage("main", "x"));
        Assert.True(r.Process.ReceivedNothing);
    }

    // --- Ereignis Launched ---

    [Fact]
    public void Launched_kommt_nach_erfolgreichem_Start()
    {
        var r = new Rig();
        var calls = new List<(int Thread, bool RunCalled, bool Running)>();
        r.Controller.Launched += () =>
            calls.Add((Environment.CurrentManagedThreadId, r.Launcher.Processes[^1].RunCalled, r.Controller.IsRunning));

        r.Ready(100, 40);

        // Einmal, nach Run, auf dem Thread von Launch (hier dem UI-Thread des Tests); Claude läuft dann schon.
        Assert.Equal([(r.UiThread, true, true)], calls);
        Assert.Empty(r.Sink.Sent);

        r.Controller.Handle(new ReadyMessage("main", 110, 35));   // neu verbundene Seite: kein neuer Start
        r.Process.EmitExited(0);
        r.Controller.Flush();                                      // Ende: kein Start
        Assert.Single(calls);

        r.Controller.Restart();                                    // jeder Start zählt
        Assert.Equal([(r.UiThread, true, true), (r.UiThread, true, true)], calls);
        Assert.Equal(2, r.Launcher.Processes.Count);
    }

    [Fact]
    public void Launched_kommt_nicht_bei_Startfehler()
    {
        var r = new Rig();
        var launched = 0;
        r.Controller.Launched += () => launched++;

        r.Launcher.FailWith = new Win32Exception(267);   // Arbeitsordner fehlt (ERROR_DIRECTORY)
        r.Controller.Handle(new ReadyMessage("main", 100, 40));
        Assert.Equal(0, launched);
        Assert.Equal(["banner", "exit"], r.Sink.Types);

        r.Launcher.FailWith = null;
        r.Launcher.RunFailure = new Win32Exception(6);   // gestartet, aber Run scheitert
        r.Controller.Restart();
        Assert.Equal(0, launched);
        Assert.Equal(["banner", "exit", "banner", "exit"], r.Sink.Types);

        r.Launcher.RunFailure = null;
        r.Controller.Restart();
        Assert.Equal(1, launched);
        Assert.True(r.Controller.IsRunning);
    }

    // --- Ereignis EndSent ---

    [Fact]
    public void EndSent_kommt_nach_dem_gesendeten_exit()
    {
        var r = new Rig();
        var seen = new List<(int Thread, string[] Types, bool Running)>();
        r.Controller.EndSent += () =>
            seen.Add((Environment.CurrentManagedThreadId, [.. r.Sink.Types], r.Controller.IsRunning));

        var p = r.Ready();
        Assert.Empty(seen);                                        // Start allein ist kein Ende
        p.EmitExited(3);
        Assert.Empty(seen);                                        // nur vorgemerkt: exit noch nicht gesendet
        r.Controller.Flush();

        // Einmal, nach dem Senden von exit, auf dem UI-Thread (Flush); Claude läuft dann nicht mehr.
        var first = Assert.Single(seen);
        Assert.Equal(r.UiThread, first.Thread);
        Assert.Equal(["exit"], first.Types);
        Assert.False(first.Running);

        r.Controller.Flush();                                      // nichts mehr offen
        r.Controller.ReplayEnd();                                  // die Wiederholung beim Neuladen meldet der Host selbst
        Assert.Single(seen);

        r.Controller.Restart();                                    // neuer Start, neues Ende
        r.Process.EmitExited(0);
        r.Controller.Flush();
        Assert.Equal(2, seen.Count);
        Assert.Equal(["exit", "exit", "exit"], seen[1].Types);     // nach dem exit des zweiten Starts
    }

    [Fact]
    public void EndSent_kommt_auch_nach_einem_Startfehler()
    {
        var r = new Rig();
        var seen = new List<string[]>();
        r.Controller.EndSent += () => seen.Add([.. r.Sink.Types]);

        r.Launcher.FailWith = new Win32Exception(267);              // Arbeitsordner fehlt
        r.Controller.Handle(new ReadyMessage("main", 100, 40));
        Assert.Equal(["banner", "exit"], Assert.Single(seen));      // nach banner und exit -1

        r.Launcher.FailWith = null;
        r.Launcher.RunFailure = new Win32Exception(6);              // gestartet, aber Run scheitert
        r.Controller.Restart();
        Assert.Equal(2, seen.Count);
        Assert.Equal(["banner", "exit", "banner", "exit"], seen[1]);
    }

    [Fact]
    public void EndSent_kommt_nicht_beim_Neustart_eines_laufenden_Claude()
    {
        var r = new Rig();
        var ends = 0;
        r.Controller.EndSent += () => ends++;

        var a = r.Ready();
        r.Controller.Restart();                                    // a wird geschlossen, ohne exit an die Seite
        a.EmitExited(1);                                           // spätes Ende des alten Prozesses
        r.Controller.Flush();

        Assert.Equal(0, ends);
        Assert.DoesNotContain("exit", r.Sink.Types);
        Assert.True(r.Controller.IsRunning);
    }

    // --- Neu geladene Seite ---

    [Fact]
    public void Neu_geladene_Seite_bekommt_das_gesendete_Ende_noch_einmal()
    {
        // Nachprüfung der Carry-Wellen: War Claude beim Absturz schon beendet, fehlte nach dem Neuladen die
        // Ende-Anzeige mit „Neu starten“. Der Start-Handschlag ruft ReplayEnd.
        var r = new Rig();
        var p = r.Ready();
        p.EmitExited(3);
        r.Controller.Flush();
        Assert.Equal(["exit"], r.Sink.Types);

        Assert.True(r.Controller.ReplayEnd());        // true: das Ende ging noch einmal hinaus

        Assert.Equal(["exit", "exit"], r.Sink.Types);
        Assert.Equal(r.Sink.Sent[0], r.Sink.Sent[1]); // derselbe Code, dieselbe Kennung
        Assert.Equal(3, Code(r.Sink.Sent[1]));
        Assert.Equal(1, p.DisposeCount);              // kein zweites Freigeben
        Assert.False(r.Controller.IsRunning);
    }

    [Fact]
    public void Neu_geladene_Seite_bekommt_nach_einem_Startfehler_Hinweis_und_Ende_noch_einmal()
    {
        var r = new Rig();
        r.Launcher.FailWith = new Win32Exception(267);
        r.Controller.Handle(new ReadyMessage("main", 100, 40));
        Assert.Equal(["banner", "exit"], r.Sink.Types);

        Assert.True(r.Controller.ReplayEnd());

        Assert.Equal(["banner", "exit", "banner", "exit"], r.Sink.Types);
        Assert.Equal(r.Sink.Sent[0], r.Sink.Sent[2]); // derselbe Fehlertext
        Assert.Equal(-1, Code(r.Sink.Sent[3]));
    }

    [Fact]
    public void Ohne_gesendetes_Ende_sendet_ReplayEnd_nichts()
    {
        var r = new Rig();
        Assert.False(r.Controller.ReplayEnd()); // vor dem ersten Start
        Assert.Empty(r.Sink.Sent);

        var p = r.Ready();
        Assert.False(r.Controller.ReplayEnd()); // Claude läuft
        Assert.Empty(r.Sink.Sent);

        p.EmitExited(0);          // Ende vorgemerkt: das sendet Flush, genau einmal
        Assert.False(r.Controller.ReplayEnd());
        Assert.Empty(r.Sink.Sent);
        r.Controller.Flush();
        Assert.Equal(["exit"], r.Sink.Types);

        r.Controller.Restart();   // neuer Start läuft wieder
        Assert.False(r.Controller.ReplayEnd());
        Assert.Equal(["exit"], r.Sink.Types);
    }

    [Fact]
    public void Schließen_reicht_die_Wartezeit_weiter_und_gibt_den_Prozess_frei()
    {
        var r = new Rig();
        var a = r.Ready();

        var closing = r.Controller.CloseAsync(TimeSpan.FromSeconds(3));

        Assert.True(closing.IsCompletedSuccessfully);
        Assert.Equal([TimeSpan.FromSeconds(3)], a.CloseCalls);
        Assert.Equal(1, a.DisposeCount);

        a.EmitExited(1);
        r.Controller.Flush();
        Assert.Equal(["exit"], r.Sink.Types);
        Assert.Equal(1, a.DisposeCount);
        Assert.False(r.Controller.IsRunning);

        Assert.True(r.Controller.CloseAsync(TimeSpan.FromSeconds(3)).IsCompletedSuccessfully);
        Assert.Single(a.CloseCalls); // ohne laufenden Prozess sofort fertig

        r.Controller.Handle(new InputMessage("main", "x"));
        Assert.True(a.ReceivedNothing); // nach dem Schließen keine Eingabe mehr an den Prozess
    }

    [Fact]
    public void Fehler_beim_Schließen_gehen_an_den_Aufrufer_und_der_Prozess_wird_trotzdem_freigegeben()
    {
        var r = new Rig();
        var a = r.Ready();
        var failure = new InvalidOperationException("Schließen gescheitert");
        a.CloseResult = Task.FromException(failure);

        var closing = r.Controller.CloseAsync(TimeSpan.FromSeconds(3));

        Assert.True(closing.IsFaulted);
        Assert.Same(failure, closing.Exception!.InnerException);
        Assert.Equal(1, a.DisposeCount);
        r.Controller.Handle(new InputMessage("main", "x"));
        Assert.True(a.ReceivedNothing);
    }

    [Fact]
    public void Werfende_Senke_beim_Exit_gibt_den_Prozess_trotzdem_frei()
    {
        // IBridgeSink.Send darf nicht werfen (Kopf des Controllers); tut es doch, bleibt wenigstens kein Prozess liegen.
        var r = new Rig();
        var a = r.Ready();
        a.EmitExited(0);
        r.Sink.ThrowOnType = "exit";

        Assert.Throws<InvalidOperationException>(r.Controller.Flush);

        Assert.Equal(1, a.DisposeCount);
        Assert.False(r.Controller.IsRunning);
    }

    [Fact]
    public void Freigabe_nach_dem_Schließen_läuft_im_Kontext_des_Aufrufers()
    {
        // Wächter für die Ausnahme ConfigureAwait(true) (Kopf des Controllers): DisposeAsync gehört auf den startenden
        // Thread. Ein eigener SynchronizationContext sammelt die Fortsetzungen; erst wenn der Test ihn abarbeitet, wird
        // freigegeben, und zwar auf dem Test-Thread (hier dem UI-Thread). Mit ConfigureAwait(false) liefe die
        // Freigabe sofort auf dem fremden Thread, der CloseAsync beendet.
        var r = new Rig();
        var restarted = r.Ready();
        var restartClose = new TaskCompletionSource();
        restarted.CloseResult = restartClose.Task;
        var context = new QueueingSynchronizationContext();
        var previous = SynchronizationContext.Current;
        Task windowClose;
        TaskCompletionSource closeOfCurrent;
        FakeProcess current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            r.Controller.Restart();                     // alter Prozess: CloseAsync offen
            current = r.Process;
            closeOfCurrent = new TaskCompletionSource();
            current.CloseResult = closeOfCurrent.Task;
            windowClose = r.Controller.CloseAsync(TimeSpan.FromSeconds(3)); // wie beim Schließen des Fensters
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        CompleteOnForeignThread(restartClose);
        CompleteOnForeignThread(closeOfCurrent);
        Assert.Equal(0, restarted.DisposeCount);
        Assert.Equal(0, current.DisposeCount);
        Assert.False(windowClose.IsCompleted);

        context.RunAll();

        Assert.Equal(1, restarted.DisposeCount);
        Assert.Equal(1, current.DisposeCount);
        Assert.Equal(r.UiThread, restarted.DisposeThread);
        Assert.Equal(r.UiThread, current.DisposeThread);
        Assert.True(windowClose.IsCompletedSuccessfully);
    }

    /// <summary>Führt <paramref name="action"/> aus, während <paramref name="context"/> gilt (wie Handle im Dispatcher).</summary>
    private static void InContext(SynchronizationContext context, Action action)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Beendet die Aufgabe auf einem eigenen Thread (wie die Pty, wenn Claude endet).</summary>
    private static void CompleteOnForeignThread(TaskCompletionSource source)
    {
        var thread = new Thread(() => source.SetResult()) { IsBackground = true, Name = "Fälschung: Prozessende" };
        thread.Start();
        Assert.True(thread.Join(WaitLimit), "Der fremde Thread hängt.");
    }

    // --- Startplan ---

    [Fact]
    public void Befehlszeile_enthält_Nutzerargumente_unverändert()
    {
        var options = LaunchOptions.Parse(["--cockpit-cwd", @"F:\Meine Projekte\Mein Projekt", "-p", "Hallo & 100%"], @"C:\x");
        var claude = new ClaudeLaunch(@"C:\Users\Anna Muster\.local\bin\claude.exe", null, "nativer Installer");

        var plan = LaunchPlanner.Create(options, options.ClaudeArgs, claude, CockpitConfig.Default, ParentEnvironment(),
            () => FixedGuid);

        Assert.Equal(@"""C:\Users\Anna Muster\.local\bin\claude.exe"" -p ""Hallo & 100%""", plan.CommandLine);
        Assert.Equal([claude.Executable, "-p", "Hallo & 100%"], WindowsCommandLine.Split(plan.CommandLine));
        Assert.Equal(claude.Executable, plan.Executable);
        Assert.Equal(@"F:\Meine Projekte\Mein Projekt", plan.WorkingDirectory);

        // Rückfall über cmd.exe: cmd zerlegt hinter /c nach eigenen Regeln (cmd /?). Mit /s und einem äußeren Paar
        // Anführungszeichen kommt die Zeile beim Starter unverändert an, auch mit Leerzeichen im Pfad. Den Lauf mit echtem cmd.exe prüft PtySessionTests.Rückfall_über_cmd_….
        var viaCmd = new ClaudeLaunch(@"C:\Windows\system32\cmd.exe", @"C:\Users\Max Muster\npm\claude.cmd", "PATH (npm)");
        var cmdPlan = LaunchPlanner.Create(options, options.ClaudeArgs, viaCmd, CockpitConfig.Default, ParentEnvironment(),
            () => FixedGuid);
        Assert.Equal(@"C:\Windows\system32\cmd.exe /d /s /c """"C:\Users\Max Muster\npm\claude.cmd"" -p ""Hallo & 100%""""",
            cmdPlan.CommandLine);
    }

    [Fact]
    public void Argumente_für_Claude_kommen_von_außen()
    {
        const string hooks = @"C:\Users\Max Muster\AppData\Local\ClaudeCockpit\sessions\0c0c0c0c\hooks.json";
        var options = new LaunchOptions(@"C:\x", ["-p", "x"]);
        var claudeArgs = SettingsMerge.Plan(options.ClaudeArgs, T.CockpitSettings(), @"C:\x",
            _ => throw new InvalidOperationException()).ArgsWith(hooks);
        var claude = new ClaudeLaunch(@"C:\c\claude.exe", null, "PATH");

        var plan = LaunchPlanner.Create(options, claudeArgs, claude, CockpitConfig.Default, ParentEnvironment(), () => FixedGuid);

        Assert.Equal([claude.Executable, "--settings", hooks, "-p", "x"], WindowsCommandLine.Split(plan.CommandLine));
        Assert.Contains($@"--settings ""{hooks}"" -p x", plan.CommandLine);
        Assert.Equal(@"C:\x", plan.WorkingDirectory);
    }

    [Fact]
    public void Umgebung_folgt_der_Einstellung_emulateWindowsTerminal()
    {
        var options = new LaunchOptions(@"C:\x", []);
        var claude = new ClaudeLaunch(@"C:\c\claude.exe", null, "PATH");

        var plan = LaunchPlanner.Create(options, options.ClaudeArgs, claude, CockpitConfig.Default, ParentEnvironment(),
            () => FixedGuid);

        Assert.Equal(FixedGuid.ToString(), plan.Environment["WT_SESSION"]);
        Assert.Equal("1", plan.Environment["CLAUDE_COCKPIT"]);
        Assert.Equal(@"C:\Windows", plan.Environment["Path"]);
        Assert.False(plan.Environment.ContainsKey("TERM_PROGRAM"));

        var calls = 0;
        var noEmulation = CockpitConfig.Default with { EmulateWindowsTerminal = false };
        var plain = LaunchPlanner.Create(options, options.ClaudeArgs, claude, noEmulation, ParentEnvironment(),
            () => { calls++; return FixedGuid; });

        Assert.False(plain.Environment.ContainsKey("WT_SESSION"));
        Assert.Equal(0, calls);
    }

    // --- Hilfen ---

    private static IReadOnlyDictionary<string, string?> ParentEnvironment() =>
        new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Path"] = @"C:\Windows",
            ["TERM_PROGRAM"] = "vscode",
            ["WT_SESSION"] = "geerbt",
        };

    private static void SendAllInputs(TerminalSessionController controller, string term)
    {
        controller.Handle(new InputMessage(term, "x"));
        controller.Handle(new BinaryMessage(term, "\u00ff"));
        controller.Handle(new ResizeMessage(term, 80, 24));
    }

    [Fact]
    public void Ende_mit_Hinweis_der_Regel_und_Laufzeit()
    {
        var r = new Rig();
        TimeSpan? seenRuntime = null;
        r.Controller.ExitHint = (runtime, code) =>
        {
            seenRuntime = runtime;
            return code == 1 ? "no-conversation" : null;
        };
        var p = r.Ready();
        p.EmitExited(1);
        r.Controller.Flush();

        Assert.Equal("no-conversation", Parse(r.Sink.Sent[^1]).GetProperty("hint").GetString());
        Assert.Equal("no-conversation", r.Controller.EndHint);
        Assert.True(seenRuntime is { } t && t >= TimeSpan.Zero && t < TimeSpan.FromSeconds(5));
        Assert.True(r.Controller.ReplayEnd());   // die Wiederholung nach dem Neuladen trägt ihn mit
        Assert.Equal("no-conversation", Parse(r.Sink.Sent[^1]).GetProperty("hint").GetString());
    }

    [Fact]
    public void Ende_ohne_Hinweis_hat_kein_Feld_hint()
    {
        var r = new Rig();
        r.Controller.ExitHint = (_, _) => null;
        var p = r.Ready();
        p.EmitExited(0);
        r.Controller.Flush();

        Assert.False(Parse(r.Sink.Sent[^1]).TryGetProperty("hint", out _));
        Assert.Null(r.Controller.EndHint);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static string Field(string json, string name) => Parse(json).GetProperty(name).GetString()!;

    private static int Code(string json) => Parse(json).GetProperty("code").GetInt32();

    /// <summary>Controller mit Fälschungen; der Thread, der ihn anlegt, gilt als UI-Thread.</summary>
    private sealed class Rig
    {
        private readonly List<int> _requestThreads = [];
        private readonly List<TimeSpan> _pauses = [];

        public Rig(string term = "main")
        {
            Term = term;
            Sink = new FakeSink(UiThread);
            Controller = new TerminalSessionController(term, Plan, Launcher, Sink, pause =>
            {
                _pauses.Add(pause);
                return Delay(pause);
            });
            Controller.FlushRequested += () =>
            {
                lock (_requestThreads) _requestThreads.Add(Environment.CurrentManagedThreadId);
            };
        }

        public int UiThread { get; } = Environment.CurrentManagedThreadId;
        public string Term { get; }
        public LaunchPlan Plan { get; } = TestPlan;
        public FakeLauncher Launcher { get; } = new();
        public FakeSink Sink { get; }
        public TerminalSessionController Controller { get; }

        public int FlushRequests
        {
            get { lock (_requestThreads) return _requestThreads.Count; }
        }

        public IReadOnlyList<int> FlushRequestThreads
        {
            get { lock (_requestThreads) return [.. _requestThreads]; }
        }

        /// <summary>Pause des Neuzeichnens; ohne Angabe sofort fertig (der zweite Schritt folgt dann im selben Aufruf).</summary>
        public Func<TimeSpan, Task> Delay { get; set; } = _ => Task.CompletedTask;

        /// <summary>Die angeforderten Pausen.</summary>
        public IReadOnlyList<TimeSpan> Pauses => _pauses;

        /// <summary>Der zuletzt gestartete Prozess.</summary>
        public FakeProcess Process => Launcher.Processes[^1];

        public FakeProcess Ready(int cols = 120, int rows = 30)
        {
            Controller.Handle(new ReadyMessage(Term, cols, rows));
            return Process;
        }
    }

    /// <summary>Senke, die sich den Thread jedes Send merkt und auf einem fremden Thread wirft.</summary>
    private sealed class FakeSink(int uiThread) : IBridgeSink
    {
        private readonly List<(string Json, int Thread)> _sent = [];

        /// <summary>Nachrichten dieses Typs lösen nach dem Merken eine Ausnahme aus (Senke, die gegen den Vertrag wirft).</summary>
        public string? ThrowOnType { get; set; }

        public void Send(string json)
        {
            var thread = Environment.CurrentManagedThreadId;
            lock (_sent) _sent.Add((json, thread));
            if (thread != uiThread)
                throw new InvalidOperationException($"Send auf Thread {thread} statt auf dem UI-Thread {uiThread}: {json}");
            if (ThrowOnType is { } type && Field(json, "type") == type)
                throw new InvalidOperationException($"Senke wirft bei „{type}“ (Test).");
        }

        public IReadOnlyList<string> Sent
        {
            get
            {
                lock (_sent)
                {
                    Assert.All(_sent, s => Assert.Equal(uiThread, s.Thread));
                    return [.. _sent.Select(s => s.Json)];
                }
            }
        }

        public IReadOnlyList<string> Types => [.. Sent.Select(j => Field(j, "type"))];
    }

    private sealed class FakeLauncher : IPtyLauncher
    {
        public List<(LaunchPlan Plan, int Cols, int Rows)> Starts { get; } = [];
        public List<FakeProcess> Processes { get; } = [];
        public Exception? FailWith { get; set; }

        /// <summary>Ausnahme, die <c>Run()</c> der nächsten gestarteten Prozesse wirft.</summary>
        public Exception? RunFailure { get; set; }

        public IPtyProcess Start(LaunchPlan plan, int cols, int rows)
        {
            Starts.Add((plan, cols, rows));
            if (FailWith is { } failure) throw failure;
            var process = new FakeProcess { RunFailure = RunFailure };
            Processes.Add(process);
            return process;
        }
    }

    /// <summary>
    /// Sammelt Fortsetzungen (<see cref="Post"/>) statt sie auszuführen; <see cref="RunAll"/> arbeitet sie auf dem
    /// aufrufenden Thread ab, mit sich selbst als aktuellem Kontext (wie ein Dispatcher).
    /// </summary>
    private sealed class QueueingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_queue) _queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new NotSupportedException("Der Controller wartet nie blockierend auf den UI-Thread.");

        public void RunAll()
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                while (true)
                {
                    (SendOrPostCallback Callback, object? State) item;
                    lock (_queue)
                    {
                        if (_queue.Count == 0) return;
                        item = _queue.Dequeue();
                    }
                    item.Callback(item.State);
                }
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }
    }

    /// <summary>Prozess-Fälschung; Emit… löst das Ereignis auf einem eigenen Thread aus (wie der Lese-Thread).</summary>
    private sealed class FakeProcess : IPtyProcess
    {
        private int _disposeCount;

        public event Action<ReadOnlyMemory<byte>>? Output;
        public event Action<int>? Exited;

        public bool RunCalled { get; private set; }
        public bool SubscribedBeforeRun { get; private set; }
        public List<string> Writes { get; } = [];
        public List<byte[]> ByteWrites { get; } = [];
        public List<(int Cols, int Rows)> Resizes { get; } = [];
        public List<TimeSpan> CloseCalls { get; } = [];
        public Task CloseResult { get; set; } = Task.CompletedTask;
        public int DisposeCount => Volatile.Read(ref _disposeCount);
        public int? DisposeThread { get; private set; }
        public bool ReceivedNothing => Writes.Count == 0 && ByteWrites.Count == 0 && Resizes.Count == 0;

        public Exception? RunFailure { get; init; }

        public void Run()
        {
            if (RunFailure is { } failure) throw failure; // wie PtySession.Run: dann läuft nichts
            SubscribedBeforeRun = Output is not null && Exited is not null;
            RunCalled = true;
        }

        public void Write(string text) => Writes.Add(text);
        public void WriteBytes(ReadOnlySpan<byte> data) => ByteWrites.Add(data.ToArray());
        public void Resize(int cols, int rows) => Resizes.Add((cols, rows));

        public Task CloseAsync(TimeSpan wait)
        {
            CloseCalls.Add(wait);
            return CloseResult;
        }

        public ValueTask DisposeAsync()
        {
            DisposeThread = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref _disposeCount);
            return ValueTask.CompletedTask;
        }

        /// <summary>Löst Output auf dem aktuellen Thread aus (nur innerhalb von <see cref="OnPtyThread"/>).</summary>
        public void RaiseOutput(string text) => Output?.Invoke(Encoding.UTF8.GetBytes(text));

        /// <summary>Löst Exited auf dem aktuellen Thread aus (nur innerhalb von <see cref="OnPtyThread"/>).</summary>
        public void RaiseExited(int code) => Exited?.Invoke(code);

        public void EmitOutput(string text) => OnPtyThread(() => RaiseOutput(text));
        public void EmitExited(int code) => OnPtyThread(() => RaiseExited(code));

        /// <summary>Führt <paramref name="raise"/> auf einem eigenen Thread aus, wartet darauf und wirft dessen Fehler hier.</summary>
        public void OnPtyThread(Action raise)
        {
            Assert.True(RunCalled, "Vor Run() feuert nichts (Vertrag von IPtyProcess).");
            ExceptionDispatchInfo? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    raise();
                }
                catch (Exception e)
                {
                    failure = ExceptionDispatchInfo.Capture(e);
                }
            })
            { IsBackground = true, Name = "Fälschung: Pty" };
            thread.Start();
            Assert.True(thread.Join(WaitLimit), "Der Pty-Thread der Fälschung hängt.");
            failure?.Throw();
        }
    }
}
