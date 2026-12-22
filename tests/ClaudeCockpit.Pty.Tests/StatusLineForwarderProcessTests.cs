// StatusLineForwarderProcessTests.cs – Prozess-Tests des Weiterleiters cockpit-statusline.exe
// Zweck: Startet die gebaute exe (src\ClaudeCockpit.StatusLine\bin\<Konfiguration>\net10.0\, Build-Reihenfolge über
//        die Projektdatei) über cmd.exe /d /s /c – der Elternprozess ist dann cmd.exe, der Weiterleiter führt den
//        Nutzerbefehl also wie cmd /d /s /c aus – mit einer statusline.json im Temp-Ordner
//        (%TEMP%\Cockpit Prüfung\statusline-tests\‹kennung›, danach gelöscht) und einem eigenen TcpListener auf
//        127.0.0.1 statt des HookServers. Ist Git Bash installiert, laufen die Vergleiche „wie bei Claude“ zusätzlich so,
//        wie Claude die Statuszeile aufruft: "…\Git\bin\bash.exe" -c "‹CommandFor›". Ein Test
//        mit dem echten HookServer prüft, dass die leere Kopfzeile X-Cockpit-Job ankommt. Kein echtes
//        Claude, kein Netz außer 127.0.0.1, keine Fenster (CreateNoWindow). Ein
//        HookServer, der die Verbindung nach der 200 offen hält, verzögert nichts; einer, der nie antwortet, höchstens
//        um die 300 ms der Grenze FinalWait. Seit 2026-11-13: Ohne_HookServer_verzoegert_nichts vergleicht mit einer
//        Grundlinie im selben Lauf statt mit der Wanduhr des Befehls (unter Last schwankte der Start des Weiterleiters).
//        Seit 2026-11-30: Echter_HookServer_sieht_die_leere_Job_Kopfzeile ruft den Weiterleiter bis zu fünfmal, bis eine
//        Statuszeile ankommt (scheiterte im vollen Gate gelegentlich mit „keine Statuszeile am HookServer“). Ursache,
//        gemessen 2026-11-30 ohne Last: Ohne Nutzerbefehl wartet der Weiterleiter nur FinalWait (300 ms) auf die 200 und
//        endet dann; der echte HookServer meldet erst nach gesendeter 200 und verwirft die Statuszeile still, wenn der
//        Weiterleiter schon fort ist (beides gewollt: die Statuszeile des Nutzers geht vor). Ohne Last braucht die Anfrage
//        ≈ 40–50 ms (Weiterleiter ohne Konfiguration ≈ 80 ms, mit Anfrage ≈ 130 ms); eine Probe, die 400 ms braucht,
//        verliert die Statuszeile jedes Mal, mit 250 ms kommt sie an. Die Tests mit FakeHookServer trifft das nicht: Er
//        merkt sich die Anfrage vor seiner Antwort. Seit dem Nachtrag
//        meldet der HookServer eine ganz gelesene Statuszeile auch ohne gesendete 200 (mit der Probe von 400 ms kommt sie
//        jetzt im ersten Lauf an); die Läufe bleiben für den Fall, dass der Weiterleiter unter Last gar nicht erst sendet.
//        Seit 2026-12-22: Die beiden Zeitvergleiche (Ohne_HookServer_verzoegert_nichts, Wartet_nur_auf_die_Statuszeile_
//        der_Antwort) messen unter Last weitere Runden, bis ihre Grenzen gelten, höchstens MaxRounds (MeasureAsync). Anlass:
//        Der erste Versuch des Release 1.9.0 scheiterte an 2149 ms gegen 1944 ms (erlaubt 150 ms Abstand), während auf dem
//        Rechner anderes lief; vier Runden reichten nicht für ein ruhiges Minimum. Die Grenzen sind unverändert.
//        Gegenprobe am selben Tag: Wartet der Weiterleiter vor dem Befehl und ohne SIO_TCP_INITIAL_RTO auf die Verbindung,
//        bleibt der erste Vergleich über alle zwölf Runden rot (1434 gegen 1232 ms, schneller Befehl 396 gegen 207 ms);
//        mit der Einstellung kommt die Abweisung sofort, dann kostet auch das Warten vor dem Befehl nichts. Der zweite
//        Vergleich bleibt rot, wenn der Weiterleiter vor dem Befehl auf die Antwort wartet (698 gegen 218 ms).
// Stand: 2026-12-22
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Usage;
using ClaudeCockpit.Pty.Native;
using Xunit.Abstractions;

namespace ClaudeCockpit.Pty.Tests;

public sealed class StatusLineForwarderProcessTests : IDisposable
{
    private const string Token = "tok-7";
    private static readonly TimeSpan RunTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Höchstzahl der Messrunden eines Zeitvergleichs (<see cref="MeasureAsync"/>).</summary>
    private const int MaxRounds = 12;

    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
    private static readonly string TestsRoot = Path.Combine(Path.GetTempPath(), "Cockpit Prüfung", "statusline-tests");

    private readonly ITestOutputHelper _output;
    private readonly string _dir = Path.Combine(TestsRoot, Guid.NewGuid().ToString("N"));

    public StatusLineForwarderProcessTests(ITestOutputHelper output)
    {
        _output = output;
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
            if (!Directory.EnumerateFileSystemEntries(TestsRoot).Any()) Directory.Delete(TestsRoot);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>„cmd“ immer, „bash“ nur mit Git Bash (sonst fehlt die Zeile, statt still zu bestehen).</summary>
    public static TheoryData<string> Shells()
    {
        var data = new TheoryData<string> { "cmd" };
        if (StatusLineForwarding.FindGitBash() is not null) data.Add("bash");
        return data;
    }

    [Fact]
    public async Task Schickt_die_Eingabe_mit_Token_an_den_HookServer()
    {
        using var server = new FakeHookServer();
        var input = Encoding.UTF8.GetBytes("{\"session_id\":\"s-1\",\"text\":\"ä ü € 😀\",\"esc\":\"\\u001b[0m\"}\n");

        var result = await RunForwarderAsync("cmd", WriteConfig(server.Port, "echo x"), input);

        var request = await server.NextAsync();
        Assert.Equal("POST /statusline HTTP/1.1", request.RequestLine);
        Assert.Equal(Token, request.Headers[StatusLineForwarding.TokenHeader]);
        Assert.Equal(input, request.Body);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task Sendet_X_Cockpit_Job_aus_CLAUDE_JOB_DIR()
    {
        using var server = new FakeHookServer();
        var config = WriteConfig(server.Port, null);
        const string jobDir = @"C:\Users\x\.claude\jobs\abc123";

        await RunForwarderAsync("cmd", config, "{}"u8.ToArray(), env => env[StatusLineForwarding.JobDirVariable] = jobDir);
        var withJob = await server.NextAsync();
        await RunForwarderAsync("cmd", config, "{}"u8.ToArray());
        var withoutJob = await server.NextAsync();

        Assert.Equal(jobDir, withJob.Headers[StatusLineForwarding.JobHeader]);
        // ohne CLAUDE_JOB_DIR eine leere Kopfzeile, keine fehlende (die gälte im HookServer immer als eigen).
        Assert.True(withoutJob.Headers.TryGetValue(StatusLineForwarding.JobHeader, out var empty));
        Assert.Equal("", empty);
    }

    [Fact]
    public async Task Ausgabe_byte_genau()
    {
        using var server = new FakeHookServer();
        var expected = Encoding.UTF8.GetBytes(
            "SL ä \u001b[31mrot \u001b[0m\nzweite Zeile \u001b]8;;https://example.com/a?b=c\u001b\\Link\u001b]8;;\u001b\\ ü\n");
        var file = Path.Combine(_dir, "ausgabe.bin");
        File.WriteAllBytes(file, expected);

        var result = await RunForwarderAsync("cmd", WriteConfig(server.Port, $"type \"{file}\""), "{}"u8.ToArray());

        Assert.Equal(expected, result.Stdout);
        Assert.Empty(result.Stderr);
        Assert.Equal(0, result.ExitCode);
    }

    [Fact]
    public async Task Reicht_Ausgabe_stderr_und_ExitCode_durch()
    {
        using var server = new FakeHookServer();
        const string command = "echo aus& echo fehler 1>&2& exit /b 3";

        var direct = await RunDirectAsync("cmd", command, "{}"u8.ToArray());
        var forwarded = await RunForwarderAsync("cmd", WriteConfig(server.Port, command), "{}"u8.ToArray());

        Assert.Equal(3, forwarded.ExitCode);
        Assert.Contains("fehler", Encoding.UTF8.GetString(forwarded.Stderr));
        Assert.Equal(direct.Stdout, forwarded.Stdout);
        Assert.Equal(direct.Stderr, forwarded.Stderr);
        Assert.Equal(direct.ExitCode, forwarded.ExitCode);
    }

    [Theory]
    [MemberData(nameof(Shells))]
    public async Task Befehl_mit_Sonderzeichen_laeuft_wie_bei_Claude(string shell)
    {
        using var server = new FakeHookServer();
        var command = shell == "bash"
            ? "echo \"a b\" ~ $HOME ä 'x y' \"$PWD\" \"$COLUMNS\" \\$x"
            : "echo \"a b\" ~ $HOME ä 'x y' %CD%& echo %COLUMNS%";
        void Env(IDictionary<string, string?> env) => env["COLUMNS"] = "123";
        // Konfiguration in einem Ordner, dessen Name bash ersetzen würde, stünde er nicht in einfachen Anführungszeichen: Fände der Weiterleiter sie nicht, gäbe er nichts aus.
        var config = WriteConfig(server.Port, command, Path.Combine("d $HOME `echo x` 'q'", StatusLineForwarding.ConfigFileName));

        var direct = await RunDirectAsync(shell, command, "{}"u8.ToArray(), Env);
        var forwarded = await RunForwarderAsync(shell, config, "{}"u8.ToArray(), Env);

        _output.WriteLine($"{shell}: {Encoding.UTF8.GetString(forwarded.Stdout)}");
        Assert.Contains(shell == "bash" ? "a b " : "\"a b\" ~ $HOME", forwarded.Text);
        Assert.Contains("123", forwarded.Text);
        Assert.Equal(direct.Stdout, forwarded.Stdout);
        Assert.Equal(direct.Stderr, forwarded.Stderr);
        Assert.Equal(direct.ExitCode, forwarded.ExitCode);
    }

    [Theory]
    [MemberData(nameof(Shells))]
    public async Task Gibt_dem_Befehl_dieselbe_Eingabe(string shell)
    {
        using var server = new FakeHookServer();
        var input = Encoding.UTF8.GetBytes("{\"a\":\"ä ü € 😀\"}\nzweite Zeile\n");
        var command = shell == "bash" ? "cat" : "findstr \"^\"";

        var direct = await RunDirectAsync(shell, command, input);
        var forwarded = await RunForwarderAsync(shell, WriteConfig(server.Port, command), input);

        Assert.NotEmpty(forwarded.Stdout);
        Assert.Equal(direct.Stdout, forwarded.Stdout);
        if (shell == "bash") Assert.Equal(input, forwarded.Stdout);
    }

    [Fact]
    public async Task Ohne_HookServer_verzoegert_nichts()
    {
        using var server = new FakeHookServer();
        var closedPort = ClosedPort();
        const string slow = "ping -n 2 127.0.0.1 >nul& echo x";   // ≈ 1 s, wie eine echte Statuszeile eher länger als kürzer
        var slowClosed = WriteConfig(closedPort, slow, "langsam-zu.json");
        var slowOpen = WriteConfig(server.Port, slow, "langsam-offen.json");
        var quickClosed = WriteConfig(closedPort, "echo x", "schnell-zu.json");
        var quickOpen = WriteConfig(server.Port, "echo x", "schnell-offen.json");
        var times = new Dictionary<string, List<TimeSpan>> { ["direkt"] = [], ["zu"] = [], ["offen"] = [], ["schnell zu"] = [], ["schnell offen"] = [] };

        // Grenze aus dem Plan: Gesamtzeit ≤ Laufzeit des Befehls + Start des Weiterleiters. Der Start (Debug-exe mit JIT,
        // ≈ 150 ms, unter Last bis ≈ 400 ms) und die Laufzeit von cmd und ping schwanken mit der Last und sind keine Aussage
        // über den Port; deshalb nicht gegen die Wanduhr des Befehls, sondern gegen dieselbe Kette mit offenem Port
        // (gleicher Start, gleicher Befehl, nur der Port unterscheidet sich). Ein Rückfall (Warten auf die Abweisung oder
        // Verbindungsversuch vor dem Befehl) kostet ohne SIO_TCP_INITIAL_RTO ≥ 200 ms (Kappung, s. u.), bis ≈ 2 s ohne
        // Kappung; mit der Einstellung kommt die Abweisung sofort (Gegenprobe im Kopf der Datei). Die Zeit direkt
        // dient nur als grobe Obergrenze gegen etwas ganz anderes (600 ms Spielraum, gemessen ≈ 140 ms, unter Last bis ≈ 320 ms).
        bool SlowLikeOpen() => times["zu"].Min() <= times["offen"].Min() + TimeSpan.FromMilliseconds(150);
        bool SlowLikeDirect() => times["zu"].Min() <= times["direkt"].Min() + TimeSpan.FromMilliseconds(600);
        // Auch bei einem schnellen Befehl kostet der geschlossene Port nichts: Windows meldete die Abweisung sonst erst
        // nach ≈ 2 s, gekappt bei 200 ms (Kopf von Forwarder.cs, SIO_TCP_INITIAL_RTO).
        bool QuickLikeOpen() => times["schnell zu"].Min() <= times["schnell offen"].Min() + TimeSpan.FromMilliseconds(100);

        // Abwechselnd und das Minimum je Art: robust gegen andere Last (das Gate lässt die Testprojekte parallel laufen).
        await MeasureAsync(4, async () =>
        {
            var direct = await RunDirectAsync("cmd", slow, "{}"u8.ToArray());
            var closed = await RunForwarderAsync("cmd", slowClosed, "{}"u8.ToArray());
            Assert.Equal(direct.Stdout, closed.Stdout);
            Assert.Equal(0, closed.ExitCode);
            times["direkt"].Add(direct.Elapsed);
            times["zu"].Add(closed.Elapsed);
            times["offen"].Add((await RunForwarderAsync("cmd", slowOpen, "{}"u8.ToArray())).Elapsed);
            times["schnell zu"].Add((await RunForwarderAsync("cmd", quickClosed, "{}"u8.ToArray())).Elapsed);
            times["schnell offen"].Add((await RunForwarderAsync("cmd", quickOpen, "{}"u8.ToArray())).Elapsed);
        }, () => SlowLikeOpen() && SlowLikeDirect() && QuickLikeOpen());

        _output.WriteLine(string.Join("; ", times.Select(t => $"{t.Key}: {Ms(t.Value)}")));
        Assert.True(SlowLikeOpen(),
            $"Port zu {times["zu"].Min().TotalMilliseconds:F0} ms, Port offen {times["offen"].Min().TotalMilliseconds:F0} ms");
        Assert.True(SlowLikeDirect(),
            $"Weiterleiter {times["zu"].Min().TotalMilliseconds:F0} ms, Befehl {times["direkt"].Min().TotalMilliseconds:F0} ms");
        Assert.True(QuickLikeOpen(),
            $"Port zu {times["schnell zu"].Min().TotalMilliseconds:F0} ms, Port offen {times["schnell offen"].Min().TotalMilliseconds:F0} ms");
    }

    [Fact]
    public async Task Wartet_nur_auf_die_Statuszeile_der_Antwort()
    {
        // Der echte HookServer schreibt die 200 und verarbeitet danach unter _applyGate, erst
        // dann schließt er. Ein Server, der sofort antwortet und die Verbindung 2 s offen hält, darf nichts kosten; einer,
        // der nie antwortet, höchstens die 300 ms von FinalWait.
        using var closing = new FakeHookServer();
        using var holding = new FakeHookServer(holdOpen: TimeSpan.FromSeconds(2));
        using var silent = new FakeHookServer(holdOpen: TimeSpan.FromSeconds(2), answer: false);
        var configs = new Dictionary<string, string>
        {
            ["schließt"] = WriteConfig(closing.Port, "echo x", "schliesst.json"),
            ["hält offen"] = WriteConfig(holding.Port, "echo x", "haelt.json"),
            ["antwortet nie"] = WriteConfig(silent.Port, "echo x", "stumm.json"),
        };
        var times = configs.Keys.ToDictionary(k => k, _ => new List<TimeSpan>());
        bool HoldingLikeClosing() => times["hält offen"].Min() <= times["schließt"].Min() + TimeSpan.FromMilliseconds(100);
        bool SilentWithinFinalWait() =>
            times["antwortet nie"].Min() <= times["schließt"].Min() + StatusLineForwarding.FinalWait + TimeSpan.FromMilliseconds(150);
        await MeasureAsync(3, async () =>
        {
            foreach (var (name, config) in configs)
            {
                var result = await RunForwarderAsync("cmd", config, "{}"u8.ToArray());
                Assert.Equal("x\r\n"u8.ToArray(), result.Stdout);
                times[name].Add(result.Elapsed);
            }
        }, () => HoldingLikeClosing() && SilentWithinFinalWait());
        _output.WriteLine(string.Join("; ", times.Select(t => $"{t.Key}: {Ms(t.Value)}")));
        Assert.Equal("{}"u8.ToArray(), (await holding.NextAsync()).Body);
        Assert.True(HoldingLikeClosing(),
            $"hält offen {times["hält offen"].Min().TotalMilliseconds:F0} ms, schließt {times["schließt"].Min().TotalMilliseconds:F0} ms");
        Assert.True(SilentWithinFinalWait(),
            $"antwortet nie {times["antwortet nie"].Min().TotalMilliseconds:F0} ms, schließt {times["schließt"].Min().TotalMilliseconds:F0} ms");
        Assert.True(times["antwortet nie"].Min() < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Ohne_Nutzerbefehl_keine_Ausgabe_Exit_0()
    {
        using var server = new FakeHookServer();

        var result = await RunForwarderAsync("cmd", WriteConfig(server.Port, null), "{\"x\":1}"u8.ToArray());

        Assert.Empty(result.Stdout);
        Assert.Empty(result.Stderr);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("{\"x\":1}"u8.ToArray(), (await server.NextAsync()).Body);
    }

    [Fact]
    public async Task Ohne_Konfiguration_keine_Ausgabe_Exit_0()
    {
        var missing = await RunForwarderAsync("cmd", Path.Combine(_dir, "fehlt.json"), "{}"u8.ToArray());
        var none = await RunAsync(Cmd, "/d /s /c \"\"" + ForwarderPath() + "\"\"", "{}"u8.ToArray());

        foreach (var result in new[] { missing, none })
        {
            Assert.Empty(result.Stdout);
            Assert.Empty(result.Stderr);
            Assert.Equal(0, result.ExitCode);
        }
    }

    [Fact]
    public async Task Abbruch_beendet_den_Nutzerbefehl_mit()
    {
        using var server = new FakeHookServer();
        var config = WriteConfig(server.Port, "ping -n 60 127.0.0.1 >nul");
        using var outer = Process.Start(StartInfo(Cmd, $"/d /s /c \"\"{ForwarderPath()}\" \"{config}\"\""))!;
        outer.StandardInput.Close();
        Process? forwarder = null;
        Process? ping = null;
        try
        {
            // Kette: cmd → cockpit-statusline → cmd (Shell des Nutzerbefehls) → ping
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
            while (ping is null && DateTime.UtcNow < deadline)
            {
                var parents = ProcessNetwork.ReadParents();
                foreach (var fwd in ChildrenOf(parents, outer.Id).Where(pid => NameIs(pid, "cockpit-statusline")))
                {
                    foreach (var pid in ChildrenOf(parents, fwd).SelectMany(shell => ChildrenOf(parents, shell)))
                    {
                        if (!NameIs(pid, "ping")) continue;
                        forwarder = Process.GetProcessById(fwd);
                        ping = Process.GetProcessById(pid);
                    }
                }
                if (ping is null) await Task.Delay(50);
            }
            Assert.NotNull(ping);

            forwarder!.Kill();   // nur der Weiterleiter (TerminateProcess), wie ein Abbruch von außen

            Assert.True(ping.WaitForExit(5000), "ping lief nach dem Ende des Weiterleiters weiter");
        }
        finally
        {
            try { outer.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            try { ping?.Kill(); } catch (InvalidOperationException) { }
            forwarder?.Dispose();
            ping?.Dispose();
        }
    }

    [Fact]
    public async Task Echter_HookServer_sieht_die_leere_Job_Kopfzeile()
    {
        var reports = new ConcurrentQueue<StatusLineReport>();
        using var arrived = new SemaphoreSlim(0);
        // Probe meldet einen fremden Prozess: Mit leerer Kopfzeile ergibt das „fremd, Widerspruch“, ohne Kopfzeile
        // gälte der Absender als eigen.
        await using var server = new HookServer(Token, _ => { }, probe: _ => new HookProbeResult(new HookPeer(4242, false)),
            onStatusLine: report => { reports.Enqueue(report); arrived.Release(); });
        server.Start();
        var config = WriteConfig(server.BaseUrl, null);

        // Bis zu fünf Läufe (Kopf der Datei): Unter Last endet der Weiterleiter gelegentlich nach FinalWait, bevor der
        // HookServer den Body gelesen hat, oder sendet gar nicht erst; dann ist die Statuszeile verloren (eine gelesene
        // meldet der HookServer seit dem Nachtrag auch ohne gesendete 200). Was ankommt, muss genau so aussehen.
        const int attempts = 5;
        var delivered = false;
        for (var attempt = 1; attempt <= attempts && !delivered; attempt++)
        {
            var result = await RunForwarderAsync("cmd", config, "{\"session_id\":\"s-e2e\"}"u8.ToArray());
            delivered = await arrived.WaitAsync(TimeSpan.FromSeconds(3));
            if (!delivered)
                _output.WriteLine($"Lauf {attempt}: keine Statuszeile, Weiterleiter nach {result.Elapsed.TotalMilliseconds:F0} ms beendet");
        }

        Assert.True(delivered, $"keine Statuszeile am HookServer in {attempts} Läufen");
        Assert.True(reports.TryDequeue(out var received));
        Assert.Equal("s-e2e", received.SessionId);
        Assert.Equal(HookOriginKind.Foreign, received.Origin.Kind);
        Assert.True(received.Origin.Conflict);
        Assert.Null(received.Origin.JobId);
    }

    // ---- Hilfen ----

    /// <summary>Misst Runde um Runde, mindestens <paramref name="minRounds"/>, danach nur so lange weiter, bis
    /// <paramref name="met"/> gilt, höchstens <see cref="MaxRounds"/>. Verglichen werden Minima: Last macht Läufe nur
    /// langsamer, mehr Runden nähern beide Seiten ihrem ruhigen Wert. Ein echter Rückfall steckt in jedem Lauf, auch im
    /// schnellsten, und bliebe nach allen Runden rot; die Prüfung selbst steht im Test.</summary>
    private static async Task MeasureAsync(int minRounds, Func<Task> round, Func<bool> met)
    {
        for (var i = 1; i <= MaxRounds; i++)
        {
            await round();
            if (i >= minRounds && met()) return;
        }
    }

    private static string ForwarderPath()
    {
        var path = Path.Combine(Probe.SolutionRoot(), "src", "ClaudeCockpit.StatusLine", "bin", Probe.Configuration, "net10.0",
            StatusLineForwarding.ExeName);
        Assert.True(File.Exists(path), $"{StatusLineForwarding.ExeName} fehlt: {path} (Projekt ClaudeCockpit.StatusLine gebaut?)");
        return path;
    }

    private string WriteConfig(int port, string? command, string name = StatusLineForwarding.ConfigFileName) =>
        WriteConfig($"http://127.0.0.1:{port}", command, name);

    /// <param name="name">Dateiname oder Pfad relativ zum Temp-Ordner (der Ordner wird angelegt).</param>
    private string WriteConfig(string baseUrl, string? command, string name = StatusLineForwarding.ConfigFileName)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, StatusLineForwarding.ToJson(new ForwarderConfig(baseUrl, Token, command)));
        return path;
    }

    private static int ClosedPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string GitBash() => StatusLineForwarding.FindGitBash() ?? throw new InvalidOperationException("Git Bash fehlt");

    /// <summary>Der Befehl direkt in der Shell, so wie Claude (bash) bzw. Node.js (cmd) ihn aufriefe.</summary>
    private Task<RunResult> RunDirectAsync(string shell, string command, byte[] stdin,
                                           Action<IDictionary<string, string?>>? env = null) =>
        shell == "bash"
            ? RunAsync(GitBash(), "-c " + WindowsCommandLine.Quote(command), stdin, env)
            : RunAsync(Cmd, "/d /s /c \"" + command + "\"", stdin, env);

    /// <summary>Der Weiterleiter aus der Shell: bash mit der Zeile aus CommandFor (wie Claude; der Pfad des
    /// Repository enthält ein Leerzeichen, also die Form in einfachen Anführungszeichen), cmd mit Rückstrichen.</summary>
    private Task<RunResult> RunForwarderAsync(string shell, string configPath, byte[] stdin,
                                              Action<IDictionary<string, string?>>? env = null) =>
        shell == "bash"
            ? RunAsync(GitBash(), "-c " + WindowsCommandLine.Quote(StatusLineForwarding.CommandFor(ForwarderPath(), configPath, gitBash: true)!),
                stdin, env)
            : RunAsync(Cmd, "/d /s /c \"\"" + ForwarderPath() + "\" \"" + configPath + "\"\"", stdin, env);

    private ProcessStartInfo StartInfo(string fileName, string arguments, Action<IDictionary<string, string?>>? env = null)
    {
        var info = new ProcessStartInfo(fileName, arguments)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = _dir,
        };
        info.Environment.Remove(StatusLineForwarding.JobDirVariable);
        env?.Invoke(info.Environment);
        return info;
    }

    private async Task<RunResult> RunAsync(string fileName, string arguments, byte[] stdin,
                                           Action<IDictionary<string, string?>>? env = null)
    {
        var watch = Stopwatch.StartNew();
        using var process = Process.Start(StartInfo(fileName, arguments, env))!;
        var stdout = ReadAllAsync(process.StandardOutput.BaseStream);
        var stderr = ReadAllAsync(process.StandardError.BaseStream);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(stdin);
            process.StandardInput.Close();
        }
        catch (IOException) { }   // Befehl las stdin nicht und ist schon fertig

        using var timeout = new CancellationTokenSource(RunTimeout);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{Path.GetFileName(fileName)} {arguments} lief länger als {RunTimeout}");
        }
        var result = new RunResult(process.ExitCode, await stdout, await stderr, watch.Elapsed);
        return result;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static IEnumerable<int> ChildrenOf(IReadOnlyDictionary<int, int> parents, int pid) =>
        parents.Where(entry => entry.Value == pid && entry.Key != pid).Select(entry => entry.Key);

    private static bool NameIs(int pid, string name)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }          // schon beendet
        catch (InvalidOperationException) { return false; }
    }

    private static string Ms(IEnumerable<TimeSpan> times) => string.Join(", ", times.Select(t => $"{t.TotalMilliseconds:F0} ms"));

    private sealed record RunResult(int ExitCode, byte[] Stdout, byte[] Stderr, TimeSpan Elapsed)
    {
        public string Text => Encoding.UTF8.GetString(Stdout);
    }

    private sealed record FakeRequest(string RequestLine, IReadOnlyDictionary<string, string> Headers, byte[] Body);

    /// <summary>Statt des HookServers: nimmt Anfragen an, liest Kopf und Body (Content-Length) und antwortet 200 mit
    /// leerem Body wie der HookServer. <paramref name="holdOpen"/>: die Verbindung danach so lange offen halten (der echte
    /// HookServer verarbeitet nach der 200 noch); <paramref name="answer"/> false: nie antworten.</summary>
    private sealed class FakeHookServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly ConcurrentQueue<FakeRequest> _requests = new();
        private readonly SemaphoreSlim _arrived = new(0);
        private readonly CancellationTokenSource _cts = new();
        private readonly TimeSpan _holdOpen;
        private readonly bool _answer;

        public FakeHookServer(TimeSpan holdOpen = default, bool answer = true)
        {
            _holdOpen = holdOpen;
            _answer = answer;
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptLoopAsync();
        }

        public int Port { get; }

        public async Task<FakeRequest> NextAsync()
        {
            Assert.True(await _arrived.WaitAsync(TimeSpan.FromSeconds(10)), "keine Anfrage am HookServer");
            Assert.True(_requests.TryDequeue(out var request));
            return request;
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
            _arrived.Dispose();
        }

        private async Task AcceptLoopAsync()
        {
            while (true)
            {
                TcpClient client;
                try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
                catch (Exception) { return; }   // beendet
                _ = HandleAsync(client);
            }
        }

        private async Task HandleAsync(TcpClient client)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                var received = new MemoryStream();
                var chunk = new byte[4096];
                int headerEnd;
                while ((headerEnd = IndexOfHeaderEnd(received.GetBuffer(), (int)received.Length)) < 0)
                {
                    var n = await stream.ReadAsync(chunk);
                    if (n == 0) return;
                    received.Write(chunk, 0, n);
                }
                var all = received.ToArray();
                var lines = Encoding.UTF8.GetString(all, 0, headerEnd).Split("\r\n");
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in lines.Skip(1))
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0) headers[line[..colon]] = line[(colon + 1)..].Trim();
                }
                var length = int.Parse(headers["Content-Length"], System.Globalization.CultureInfo.InvariantCulture);
                var body = new MemoryStream();
                body.Write(all, headerEnd + 4, all.Length - headerEnd - 4);
                while (body.Length < length)
                {
                    var n = await stream.ReadAsync(chunk);
                    if (n == 0) break;
                    body.Write(chunk, 0, n);
                }
                _requests.Enqueue(new FakeRequest(lines[0], headers, body.ToArray()));
                _arrived.Release();
                if (_answer)
                    await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                if (_holdOpen > TimeSpan.Zero)
                    await Task.Delay(_holdOpen, _cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private static int IndexOfHeaderEnd(byte[] buffer, int length)
        {
            for (var i = 0; i + 3 < length; i++)
            {
                if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n') return i;
            }
            return -1;
        }
    }
}
