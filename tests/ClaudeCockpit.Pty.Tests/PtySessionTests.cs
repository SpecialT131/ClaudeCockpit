// PtySessionTests.cs – Tests für PtySession mit echten Prozessen in der ConPTY (cmd.exe, powershell.exe)
// Zweck: Start, Lesen ab Run(), Exit-Code, natürliches Ende mit Release und über den Rückfall
//        ohne Release, Arbeitsordner und Umgebungsblock (CREATE_UNICODE_ENVIRONMENT), Startfehler 267,
//        Größenänderung, Schließen, Freigeben, ClosePseudoConsole höchstens einmal und Schreiben/Größenänderung nach
//        dem Ende bzw. im Wettlauf damit ohne Wurf. Jede Wartestelle ist begrenzt; „genau einmal“ prüfen die
//        Tests 500 ms nach Exited. Dazu der Startplan beim Rückfall über cmd.exe mit echtem cmd.exe.
// Stand: 2026-10-21
using System.ComponentModel;
using System.Diagnostics;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Session;
using ClaudeCockpit.Pty.Native;

namespace ClaudeCockpit.Pty.Tests;

public sealed class PtySessionTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AfterExit = TimeSpan.FromMilliseconds(500);

    private static readonly string System32 =
        Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "System32");
    private static readonly string Cmd = Path.Combine(System32, "cmd.exe");
    private static readonly string PowerShell = Path.Combine(System32, "WindowsPowerShell", "v1.0", "powershell.exe");

    private const string EchoAndExit = "/d /c \"echo hallo & exit 7\"";

    [Fact]
    public async Task Ausgabe_und_Exitcode_kommen_an()
    {
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine("/d /c \"echo hallo äöü & exit 7\""));

        Assert.Equal(7, await recorder.WaitForExitAsync(Limit));
        Assert.Contains("\u001b[?9001h", recorder.Text);
        Assert.Contains("hallo äöü", recorder.PlainText);
    }

    [Fact]
    public async Task Rückfall_über_cmd_reicht_Argumente_bei_Leerzeichen_und_Klammern_im_Pfad_durch()
    {
        // Ohne /s entfernte cmd.exe bei mehr als zwei Anführungszeichen (oder mit
        // Klammern im Pfad) das erste und das letzte (cmd /?, Regeln 1 und 2); statt Claude kam „Der Befehl
        // "…\Max" ist entweder falsch geschrieben …“. Der Starter gibt %* aus, also das, was der npm-Starter
        // an claude.exe weitergibt.
        using var temp = new TempDir();
        var folder = temp.Combine("Max Muster (x86)", "npm");
        Directory.CreateDirectory(folder);
        var starter = Path.Combine(folder, "claude.cmd");
        File.WriteAllText(starter, "@echo off\r\necho ARGS=[%*]\r\n");
        var claude = ClaudeLocator.Find(starter, null, null, Environment.GetEnvironmentVariable("ComSpec") ?? Cmd)!;
        Assert.True(claude.ViaCmd);
        var options = new LaunchOptions(Path.GetTempPath(), ["-p", "Hallo Welt", "--continue"]);
        var plan = LaunchPlanner.Create(options, options.ClaudeArgs, claude, CockpitConfig.Default,
            ChildEnvironment.FromCurrentProcess(), Guid.NewGuid);

        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, plan.CommandLine, environment: plan.Environment);

        Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
        Assert.Contains("ARGS=[-p \"Hallo Welt\" --continue]", recorder.PlainText);
    }

    [Fact]
    public async Task Vor_Run_kommt_nichts()
    {
        var recorder = new PtyRecorder();
        await using var session = PtySession.Start(Info(CmdLine(EchoAndExit)), Api());
        recorder.Attach(session);

        // Der Prozess ist nach dieser Zeit meist schon beendet; trotzdem feuert vor Run() nichts.
        await Task.Delay(AfterExit);
        Assert.Equal(0, recorder.OutputCount);
        Assert.Equal(0, recorder.ExitedCount);

        session.Run();
        Assert.Equal(7, await recorder.WaitForExitAsync(Limit));
        Assert.Contains("\u001b[?9001h", recorder.Text);
        Assert.Contains("hallo", recorder.PlainText);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Natürliches_Ende_ohne_CloseAsync(bool preferBundled)
    {
        var api = Api(preferBundled);
        Assert.Equal(preferBundled, api.Variant.Bundled);
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine(EchoAndExit), api);

        Assert.Equal(7, await recorder.WaitForExitAsync(ExitLimit));
        Assert.Contains("hallo", recorder.PlainTextAtExit);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mit_Release_kommt_das_Ende_ohne_Rückfall(bool preferBundled)
    {
        // Ohne Release käme EOF erst über den Rückfall 3 s nach Prozessende (Vorklärungen Abschnitt 3).
        var api = Api(preferBundled);
        Assert.True(api.HasRelease);
        var recorder = new PtyRecorder();
        var watch = Stopwatch.StartNew();
        await using var session = StartAndRun(recorder, CmdLine(EchoAndExit), api);

        Assert.Equal(7, await recorder.WaitForExitAsync(ExitLimit));
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2.5),
            $"Exited erst nach {watch.Elapsed.TotalMilliseconds:0} ms – kam das Ende über den Rückfall statt über Release?");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Natürliches_Ende_über_den_Rückfall_ohne_Release(bool preferBundled)
    {
        var api = Api(preferBundled, useRelease: false);
        Assert.False(api.HasRelease);
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine(EchoAndExit), api);

        Assert.Equal(7, await recorder.WaitForExitAsync(ExitLimit));
        Assert.Contains("hallo", recorder.PlainTextAtExit);

        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
        Assert.Equal(0, recorder.OutputsAfterExit);
    }

    [Fact]
    public async Task Arbeitsordner_und_Umgebung_kommen_an()
    {
        using var temp = new TempDir();
        var folder = temp.Combine("Ordner mit Leerzeichen äöü");
        Directory.CreateDirectory(folder);
        var parent = new Dictionary<string, string?>(ChildEnvironment.FromCurrentProcess(), StringComparer.OrdinalIgnoreCase)
        {
            ["COCKPIT_TEST"] = "wert-ß-42",
        };
        var environment = ChildEnvironment.Build(parent, emulateWindowsTerminal: true, Guid.NewGuid);
        var recorder = new PtyRecorder();

        // 220 Spalten: Der lange Pfad bricht nicht um.
        await using var session = StartAndRun(recorder, CmdLine("/d /c \"cd & echo ENV=%COCKPIT_TEST%\""),
            workingDirectory: folder, environment: environment, cols: 220);

        Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
        var lines = Vt.Lines(recorder.Text);
        Assert.Contains(folder, lines);
        Assert.Contains("ENV=wert-ß-42", lines);
        Assert.DoesNotContain("ENV=%COCKPIT_TEST%", recorder.PlainText);
    }

    [Fact]
    public async Task WT_SESSION_kommt_an_SSE_Port_nicht()
    {
        var before = Environment.GetEnvironmentVariable("CLAUDE_CODE_SSE_PORT");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_SSE_PORT", "1234");
        try
        {
            var environment = ChildEnvironment.Build(ChildEnvironment.FromCurrentProcess(), emulateWindowsTerminal: true,
                () => new Guid("0c0c0c0c-1111-2222-3333-444444444444"));
            var recorder = new PtyRecorder();
            await using var session = StartAndRun(recorder,
                CmdLine("/d /c \"echo WT=%WT_SESSION% SSE=%CLAUDE_CODE_SSE_PORT%\""), environment: environment);

            Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
            Assert.Contains("WT=0c0c0c0c-1111-2222-3333-444444444444 SSE=%CLAUDE_CODE_SSE_PORT%", Vt.Lines(recorder.Text));
            Assert.DoesNotContain("SSE=1234", recorder.PlainText);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDE_CODE_SSE_PORT", before);
        }
    }

    [Fact]
    public void Fehlender_Arbeitsordner_wirft_Win32Exception()
    {
        var missing = Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid().ToString("N"));

        var error = Assert.Throws<Win32Exception>(() =>
            PtySession.Start(Info(CmdLine("/d /c \"exit 0\""), workingDirectory: missing), Api()));

        Assert.Equal(Kernel32.ERROR_DIRECTORY, error.NativeErrorCode);
    }

    [Fact]
    public async Task Größenänderung_kommt_an()
    {
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder,
            $"\"{PowerShell}\" -NoProfile -Command \"$null=[Console]::ReadLine(); [Console]::WindowWidth\"",
            cols: 100, rows: 30);

        // Größe über die Signal-Pipe, Enter über die Eingabe-Pipe: erst Ausgabe abwarten, dann ändern, kurz
        // warten, dann Enter.
        await recorder.WaitForAsync(_ => recorder.OutputCount > 0, Limit, "Erste Ausgabe");
        session.Resize(120, 30);
        await Task.Delay(300);
        session.Write("\r");

        Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
        Assert.Contains("120", Vt.Lines(recorder.Text).Select(line => line.Trim()));
    }

    [Fact]
    public async Task Schließen_beendet_den_laufenden_Prozess()
    {
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine("/d /k"));
        await recorder.WaitForAsync(text => text.Contains('>'), Limit, "Eingabeaufforderung");

        var close = session.CloseAsync(TimeSpan.FromSeconds(3));

        await recorder.WaitForExitAsync(ExitLimit);
        Assert.Same(close, await Task.WhenAny(close, Task.Delay(Limit)));
        Assert.True(HasExited(session.ProcessId));
        Assert.False(session.WasTerminated);
        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
        Assert.Equal(0, recorder.OutputsAfterExit);
    }

    [Fact]
    public async Task Schließen_ohne_Wartezeit_beendet_den_Prozess_hart()
    {
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine("/d /k"));
        await recorder.WaitForAsync(text => text.Contains('>'), Limit, "Eingabeaufforderung");

        var close = session.CloseAsync(TimeSpan.Zero);
        Assert.Same(close, await Task.WhenAny(close, Task.Delay(Limit)));

        Assert.True(session.WasTerminated);
        Assert.Equal(1, await recorder.WaitForExitAsync(ExitLimit));
        Assert.True(HasExited(session.ProcessId));
        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
    }

    [Fact]
    public async Task Freigeben_beendet_den_laufenden_Prozess_und_ist_mehrfach_aufrufbar()
    {
        var recorder = new PtyRecorder();
        // await using: Scheitert eine Wartestelle, wird die Sitzung trotzdem freigegeben (sonst überlebte cmd /k samt
        // OpenConsole.exe den Testhost). Die ausdrücklichen Aufrufe unten prüfen das mehrfache Freigeben.
        await using var session = StartAndRun(recorder, CmdLine("/d /k"));
        await recorder.WaitForAsync(text => text.Contains('>'), Limit, "Eingabeaufforderung");
        var processId = session.ProcessId;

        var dispose = session.DisposeAsync().AsTask();
        Assert.Same(dispose, await Task.WhenAny(dispose, Task.Delay(Limit)));
        await session.DisposeAsync();

        // Die Sitzung endet im Hintergrund wie nach CloseAsync(TimeSpan.Zero): Exited kommt noch.
        await recorder.WaitForExitAsync(ExitLimit);
        Assert.True(session.WasTerminated);
        Assert.True(HasExited(processId));
        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
    }

    [Fact]
    public async Task Freigeben_ohne_Run_beendet_den_Prozess()
    {
        var recorder = new PtyRecorder();
        var session = PtySession.Start(Info(CmdLine("/d /k")), Api());
        recorder.Attach(session);
        var processId = session.ProcessId;

        await session.DisposeAsync();

        // DisposeAsync startet das Lesen selbst (ClosePseudoConsole nur bei laufendem Lesen) und beendet den Prozess.
        await recorder.WaitForExitAsync(ExitLimit);
        Assert.True(HasExited(processId));
        Assert.Throws<ObjectDisposedException>(session.Run);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Schreiben_und_Größenänderung_nach_dem_Ende_werfen_nicht(bool useRelease)
    {
        var api = Api(preferBundled: true, useRelease);
        Assert.Equal(useRelease, api.HasRelease);
        var recorder = new PtyRecorder();
        var session = StartAndRun(recorder, CmdLine("/d /c \"exit 7\""), api);

        Assert.Equal(7, await recorder.WaitForExitAsync(ExitLimit));
        session.Write("x");
        session.Write(new byte[] { 0x78 });
        session.Resize(100, 30);

        await session.DisposeAsync();
        session.Write("x");
        session.Write(new byte[] { 0x78 });
        session.Resize(100, 30);
        await session.DisposeAsync();
    }

    [Fact]
    public async Task Schreiben_im_Wettlauf_mit_dem_Ende_wirft_nicht()
    {
        // Schreiben, während der Prozess endet: Die ConPTY kann ihr Leseende schon geschlossen haben, bevor die Sitzung
        // das Ende bemerkt; dann liefert WriteFile 232 bzw. 109, und Write schluckt das. Große Blöcke halten WriteFile
        // länger in der Pipe fest, so trifft das Ende eher einen laufenden Aufruf. Ob ein Lauf genau dieses Fenster
        // trifft, hängt trotzdem vom Zeitablauf ab; der Test schreibt deshalb in mehreren Sitzungen bis Exited.
        var block = new byte[16 * 1024];
        Array.Fill(block, (byte)'x');
        for (var round = 0; round < 5; round++)
        {
            var recorder = new PtyRecorder();
            await using var session = PtySession.Start(Info(CmdLine("/d /c \"exit 3\"")), Api());
            recorder.Attach(session);
            var writer = Task.Factory.StartNew(() =>
            {
                while (recorder.ExitedCount == 0)
                {
                    session.Write(block);
                    session.Write("y");
                }
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            session.Run();
            Assert.Equal(3, await recorder.WaitForExitAsync(ExitLimit));
            Assert.Same(writer, await Task.WhenAny(writer, Task.Delay(Limit)));
            await writer; // eine Ausnahme beim Schreiben käme hier an
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Schließen_gleichzeitig_mit_dem_natürlichen_Ende(bool useRelease)
    {
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine("/d /c \"exit 7\""), Api(useRelease: useRelease));

        var close = session.CloseAsync(TimeSpan.FromSeconds(3));

        await recorder.WaitForExitAsync(ExitLimit);
        Assert.Same(close, await Task.WhenAny(close, Task.Delay(Limit)));
        await close;
        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
        Assert.Equal(0, recorder.OutputsAfterExit);
        Assert.Equal(1, session.ClosePseudoConsoleCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosePseudoConsole_läuft_höchstens_einmal(bool useRelease)
    {
        // Mehrere CloseAsync von verschiedenen Threads zugleich (jeder fordert das Schließen an), ohne Release dazu das
        // Prozessende, danach zweimal DisposeAsync: Angestoßen wird ClosePseudoConsole trotzdem genau einmal.
        var recorder = new PtyRecorder();
        await using var session = StartAndRun(recorder, CmdLine("/d /k"), Api(useRelease: useRelease));
        await recorder.WaitForAsync(text => text.Contains('>'), Limit, "Eingabeaufforderung");

        using var go = new ManualResetEventSlim(false);
        var callers = Enumerable.Range(0, 4).Select(_ => Task.Factory.StartNew(async () =>
        {
            go.Wait();
            await session.CloseAsync(TimeSpan.FromSeconds(3));
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap()).ToArray();
        go.Set();

        await recorder.WaitForExitAsync(ExitLimit);
        var all = Task.WhenAll(callers);
        Assert.Same(all, await Task.WhenAny(all, Task.Delay(Limit)));
        await all;
        await session.DisposeAsync();
        await session.DisposeAsync();
        await Task.Delay(AfterExit);
        Assert.Equal(1, recorder.ExitedCount);
        Assert.Equal(1, session.ClosePseudoConsoleCount);
    }

    private static string CmdLine(string arguments) => $"\"{Cmd}\" {arguments}";

    private static ConPtyApi Api(bool preferBundled = true, bool useRelease = true) =>
        ConPtyApi.Load(AppContext.BaseDirectory, preferBundled, useRelease);

    /// <summary>Umgebung des Testprozesses über ChildEnvironment.Build (wie das Cockpit sie baut).</summary>
    private static IReadOnlyDictionary<string, string> TestEnvironment() =>
        ChildEnvironment.Build(ChildEnvironment.FromCurrentProcess(), emulateWindowsTerminal: true, Guid.NewGuid);

    private static PtyStartInfo Info(string commandLine, string? workingDirectory = null,
        IReadOnlyDictionary<string, string>? environment = null, short cols = 120, short rows = 30) =>
        new(commandLine, workingDirectory ?? Path.GetTempPath(), environment ?? TestEnvironment(), cols, rows);

    /// <summary>Start, abonnieren, Run() – in dieser Reihenfolge (sonst gingen frühe Sequenzen verloren).</summary>
    private static PtySession StartAndRun(PtyRecorder recorder, string commandLine, ConPtyApi? api = null,
        string? workingDirectory = null, IReadOnlyDictionary<string, string>? environment = null,
        short cols = 120, short rows = 30)
    {
        var session = PtySession.Start(Info(commandLine, workingDirectory, environment, cols, rows), api ?? Api());
        recorder.Attach(session);
        session.Run();
        return session;
    }

    private static bool HasExited(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
