// PassThroughExperimentTests.cs – Experimente zur Durchreichung durch die gebündelte ConPTY
// Stand: 2026-10-20
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Pty.Native;
using Xunit.Abstractions;

namespace ClaudeCockpit.Pty.Tests;

public sealed class PassThroughExperimentTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClassicLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PassLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan AnswerWindow = TimeSpan.FromMilliseconds(500);

    /// <summary>win32-input-mode Strg+Enter, wie der Encoder es sendet: gedrückt und losgelassen.</summary>
    private const string Win32CtrlEnterDown = "\u001b[13;28;10;1;8;1_";
    private const string Win32CtrlEnterUp = "\u001b[13;28;10;0;8;1_";

    /// <summary>Kitty Strg+Enter (CSI 13 ; 5 u) als Hex-Einheiten.</summary>
    private const string KittyCtrlEnterHex = "1b 5b 31 33 3b 35 75";

    // ---- 9.1 -------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Osc_und_Modi_werden_durchgereicht()
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "osc-sequenzen.bin");
        Assert.True(File.Exists(fixture), $"Fixture fehlt: {fixture}");
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "emit", fixture);

        // EMIT-ENDE steht am Ende der Datei: Danach hat die ConPTY alles davor verarbeitet.
        await recorder.WaitForAsync(text => text.Contains("EMIT-ENDE"), Limit, "Das Ende der Datei (EMIT-ENDE)");
        // Byte-genau und in Reihenfolge: Die Fixture wird in ihre Sequenzen und Textstücke zerlegt; jedes Stück muss
        // mit denselben Bytes (Abschlusszeichen BEL oder ST wie in der Datei) in der Ausgabe der ConPTY stehen, und
        // zwar nach dem vorherigen Stück. Andere Bytes dazwischen (z. B. Cursorbewegungen) sind erlaubt.
        var tokens = Tokenize(File.ReadAllText(fixture, System.Text.Encoding.ASCII));
        Assert.True(tokens.Count == 13, $"Die Fixture sieht unvollständig aus ({tokens.Count} Stücke).");

        // Die ConPTY darf Sequenzen etwas später schreiben als den Text dahinter; höchstens PassLimit warten.
        var deadline = DateTime.UtcNow + PassLimit;
        string? failure;
        while ((failure = FindOrderViolation(recorder.Text, tokens)) is not null && DateTime.UtcNow < deadline)
            await Task.Delay(25);

        Log(recorder);
        Assert.True(failure is null, $"{failure}. Ausgabe: {Vt.Visible(recorder.Text)}");
        Assert.DoesNotMatch(new Regex(@"\u001b\]8;[^;\u0007\u001b]*id="), recorder.Text);
        Assert.Contains("Probe-Link", recorder.PlainText);

        // emit wartet auf die Taste q und endet dann mit 0.
        session.Write("q");
        Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
    }


    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Kitty_Anforderung_wird_ans_Terminal_durchgereicht()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--request-kitty", "1");
        await WaitForReadyAsync(recorder);

        try
        {
            await recorder.WaitForAsync(_ => recorder.Text.Contains("\u001b[>1u"), PassLimit,
                "Die Kitty-Anforderung ESC[>1u in der Ausgabe der ConPTY");
        }
        finally
        {
            Log(recorder);
        }
    }

    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Kitty_Abfrage_beantwortet_die_ConPTY_nicht()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--query-kitty");
        await WaitForReadyAsync(recorder);

        try
        {
            await recorder.WaitForAsync(_ => recorder.Text.Contains("\u001b[?u"), PassLimit,
                "Die Kitty-Abfrage ESC[?u in der Ausgabe der ConPTY");

            // Der Testhost antwortet nicht; eine Antwort könnte also nur von der ConPTY selbst kommen. Geprüft wird nur,
            // dass keine Antwort (ESC[?…) an der Probe ankommt, nicht, dass gar keine Eingabe kommt. Die positive
            // Gegenprobe des Eingabewegs (gleiche Probe, gleiche Argumente) ist Kitty_Antwort_kommt_unverändert_an;
            // ohne sie bestünde dieser Test auch, wenn die Probe gar nichts läse.
            await Task.Delay(AnswerWindow);
            Assert.False(Probe.ContainsSequence(recorder.PlainText, "1b 5b 3f"),
                $"Die ConPTY hat die Abfrage selbst beantwortet: {Probe.DescribeInput(recorder.PlainText)}");
        }
        finally
        {
            Log(recorder);
        }
    }

    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Win32_Strg_Enter_wird_nicht_zu_Kitty()
    {
        // Die Probe fordert Kitty an (wie Claude es täte): Übersetzte die ConPTY win32-input-mode selbst in
        // Kitty, käme dann CSI 13;5u an.
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--request-kitty", "1");
        await WaitForReadyAsync(recorder);

        try
        {
            session.Write(Win32CtrlEnterDown);
            session.Write(Win32CtrlEnterUp);

            // Positive Gegenprobe: Ohne sie bestünde der Test auch, wenn gar keine Eingabe ankäme.
            await recorder.WaitForAsync(
                text => Probe.InputLines(text).Any(line => line.Contains("0a") || line.Contains("0d")),
                ClassicLimit, "Strg+Enter in klassischer Kodierung (IN-Zeile mit 0a oder 0d)");
            var classic = Probe.InputLines(recorder.PlainText)
                .First(line => line.Contains("0a") || line.Contains("0d"));
            output.WriteLine($"Klassische Kodierung von Strg+Enter: IN {string.Join(" ", classic)}");

            await Task.Delay(AnswerWindow);
            Assert.False(Probe.ContainsSequence(recorder.PlainText, KittyCtrlEnterHex),
                $"Die ConPTY hat win32-input-mode in Kitty übersetzt: {Probe.DescribeInput(recorder.PlainText)}");
        }
        finally
        {
            Log(recorder);
        }
    }

    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Kitty_Taste_kommt_unverändert_an()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--request-kitty", "1");
        await WaitForReadyAsync(recorder);

        try
        {
            session.Write("\u001b[13;5u");
            await recorder.WaitForAsync(text => Probe.ContainsSequence(text, KittyCtrlEnterHex), Limit,
                $"IN {KittyCtrlEnterHex} an der Probe (bisher: {Probe.DescribeInput(recorder.PlainText)})");
        }
        finally
        {
            Log(recorder);
        }
    }

    [Fact]
    [Trait("Kategorie", "Experiment")]
    public async Task Kitty_Antwort_kommt_unverändert_an()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--query-kitty");
        await WaitForReadyAsync(recorder);

        try
        {
            session.Write("\u001b[?1u");
            await recorder.WaitForAsync(text => Probe.ContainsSequence(text, "1b 5b 3f 31 75"), Limit,
                $"IN 1b 5b 3f 31 75 an der Probe (bisher: {Probe.DescribeInput(recorder.PlainText)})");
        }
        finally
        {
            Log(recorder);
        }
    }

    // ---- Probeprogramm selbst --------------------------------------------------------------------------------

    [Fact]
    public async Task Probe_records_schreibt_Tastenereignisse_mit()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "records", "--count", "2");
        await WaitForReadyAsync(recorder);

        session.Write(Win32CtrlEnterDown + Win32CtrlEnterUp);
        var code = await recorder.WaitForExitAsync(Limit);
        Log(recorder);

        Assert.Equal(0, code);
        Assert.Equal(
            ["K vk=13 sc=28 uc=10 down=1 cs=0x8 rc=1", "K vk=13 sc=28 uc=10 down=0 cs=0x8 rc=1"],
            Vt.Lines(recorder.Text).Where(line => line.StartsWith("K ", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public async Task Probe_vt_endet_nach_der_angegebenen_Zeit()
    {
        var recorder = new PtyRecorder();
        await using var session = StartProbe(recorder, "vt", "--seconds", "1");

        Assert.Equal(0, await recorder.WaitForExitAsync(Limit));
        Assert.Contains("READY", recorder.PlainTextAtExit);
    }

    // ---- Hilfen ----------------------------------------------------------------------------------------------

    /// <summary>Probe in der gebündelten ConPTY starten: Start, abonnieren, Run() (200 Spalten, damit lange
    /// IN-Zeilen nicht umbrechen).</summary>
    private PtySession StartProbe(PtyRecorder recorder, params string[] args)
    {
        var api = ConPtyApi.Load(AppContext.BaseDirectory, preferBundled: true);
        Assert.True(api.Variant.Bundled, $"Die Experimente brauchen die gebündelte ConPTY, aktiv: {api.Variant.Description}");
        output.WriteLine($"ConPTY: {api.Variant.Description}; Probe: {string.Join(" ", args)}");

        var environment = ChildEnvironment.Build(ChildEnvironment.FromCurrentProcess(), emulateWindowsTerminal: true, Guid.NewGuid);
        var session = PtySession.Start(
            new PtyStartInfo(Probe.CommandLine(args), Path.GetTempPath(), environment, 200, 30), api);
        recorder.Attach(session);
        session.Run();
        return session;
    }

    /// <summary>records und vt melden READY, sobald die Konsole eingestellt ist; erst danach schreiben.</summary>
    private static Task WaitForReadyAsync(PtyRecorder recorder) =>
        recorder.WaitForAsync(text => text.Contains("READY"), Limit, "READY der Probe");

    /// <summary>Zerlegt die Fixture in OSC-Sequenzen (mit Abschlusszeichen), CSI-Sequenzen und Textstücke. Ein Stück,
    /// das nur aus Zeilenumbrüchen besteht, hängt am Stück davor: Allein passte „\r\n“ an vielen Stellen der Ausgabe
    /// und wäre ein schwacher Anker; so muss es direkt hinter dem Ende von OSC 8 stehen.</summary>
    internal static List<string> Tokenize(string data)
    {
        var tokens = new List<string>();
        foreach (Match match in Regex.Matches(data, @"\u001b\][^\u0007\u001b]*(?:\u0007|\u001b\\)|\u001b\[[0-9;?]*[A-Za-z]|[^\u001b]+"))
        {
            if (tokens.Count > 0 && match.Value.Trim('\r', '\n').Length == 0)
                tokens[^1] += match.Value;
            else
                tokens.Add(match.Value);
        }
        return tokens;
    }

    /// <summary>Null, wenn alle Stücke in dieser Reihenfolge byte-genau in der Ausgabe stehen; sonst die Meldung.</summary>
    internal static string? FindOrderViolation(string output, IReadOnlyList<string> tokens)
    {
        var start = output.IndexOf("[?9001h", StringComparison.Ordinal);
        var position = start < 0 ? 0 : start;
        for (var i = 0; i < tokens.Count; i++)
        {
            var found = output.IndexOf(tokens[i], position, StringComparison.Ordinal);
            if (found < 0)
                return $"Stück {i + 1}/{tokens.Count} fehlt oder steht nicht in der Reihenfolge der Fixture: {Vt.Visible(tokens[i])}";
            position = found + tokens[i].Length;
        }
        return null;
    }

    private void Log(PtyRecorder recorder)
    {
        output.WriteLine("Ausgabe der ConPTY: " + Vt.Visible(recorder.Text));
        output.WriteLine("Eingaben an der Probe: " + Probe.DescribeInput(recorder.PlainText));
    }
}
