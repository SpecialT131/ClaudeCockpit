// ClaudeTaskProbeTests.cs – Prüfprogramm claude-task-probe.exe gegen den Leser der Läufe (AutoTaskOutputReader)
// Stand: 2026-12-13
using System.Diagnostics;
using System.Text.Json;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ClaudeTaskProbeTests : IDisposable
{
    private const string Configuration =
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private readonly TempDir _dir = new();
    private readonly string _probe;
    private readonly string _work;

    public ClaudeTaskProbeTests()
    {
        _probe = CopyProbe(_dir.Combine("probe"));
        _work = _dir.Combine("Arbeit ä ö");
        Directory.CreateDirectory(_work);
    }

    public void Dispose() => _dir.Dispose();

    private string ProbeFolder => Path.GetDirectoryName(_probe)!;

    private string CallsPath => Path.Combine(ProbeFolder, "calls.jsonl");

    // ---- Modi ------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, AutoTaskRunState.Done, 0)]
    [InlineData("ok", AutoTaskRunState.Done, 0)]
    [InlineData("denied", AutoTaskRunState.ToolDenied, 0)]
    [InlineData("budget", AutoTaskRunState.BudgetLimit, 1)]
    [InlineData("quota", AutoTaskRunState.QuotaExhausted, 1)]
    [InlineData("error", AutoTaskRunState.Error, 1)]
    [InlineData("slow:0", AutoTaskRunState.Done, 0)]
    [InlineData("crash", AutoTaskRunState.Error, 3)]
    [InlineData("\uFEFF\r\n  Quota \r\nok\r\n", AutoTaskRunState.QuotaExhausted, 1)]
    [InlineData("DENIED", AutoTaskRunState.ToolDenied, 0)]
    [InlineData("links", AutoTaskRunState.Done, 0)]
    [InlineData("LINKS", AutoTaskRunState.Done, 0)]
    public async Task Modus_aus_mode_txt_ergibt_den_Zustand_des_Lesers(string? mode, AutoTaskRunState expected, int exitCode)
    {
        var ran = await RunAsync(NewTask(), mode);

        Assert.Equal(exitCode, ran.ExitCode);
        Assert.Equal(expected, ran.Outcome.State);
        Assert.Equal(exitCode != 3, ran.Outcome.HasResult);
        Assert.Single(Calls());
    }

    [Fact]
    public async Task Fertig_mit_Markdown_MCP_Servern_Sitzung_und_Claudes_Standardmodus()
    {
        var ran = await RunAsync(NewTask(), "ok");
        var outcome = ran.Outcome;

        Assert.Equal(AutoTaskRunState.Done, outcome.State);
        Assert.Equal("", ran.StdErr);
        Assert.Equal("00000000-0000-0000-0000-000000000001", outcome.SessionId);
        Assert.Equal("Prüflauf 1 ist fertig.", outcome.Summary);
        Assert.NotNull(outcome.ResultText);
        Assert.Contains("\n## ", outcome.ResultText);
        Assert.Contains("\n- ", outcome.ResultText);
        // Ohne Freigabemodus (Inherit) kein --permission-mode: das Prüfprogramm meldet Claudes Standard.
        Assert.Equal("default", outcome.PermissionMode);
        Assert.Equal("claude-pruef-standard", outcome.Model);
        Assert.Equal(
            [("plugin:pruef:beispiel", "connected"), ("claude.ai Prüf-Connector", "needs-auth")],
            outcome.McpServers.Select(s => (s.Name, s.Status)));
        Assert.Equal("Glob", outcome.LastTool);
        Assert.Empty(outcome.Denials);
        Assert.True(outcome.CostUsd > 0);
        Assert.NotNull(outcome.DurationMs);
        // CLAUDE_CODE_DISABLE_CRON=1 aus dem Plan: CronCreate fehlt in init.tools.
        Assert.DoesNotContain("\"CronCreate\"", InitLine(ran.OutputPath));
    }

    // Modus links – wie ok, aber das Ergebnis trägt einen
    // relativen Datei-Link, einen file:-Link und einen https-Link; ok bleibt ohne Links (unverändert).
    [Fact]
    public async Task Links_traegt_Datei_und_Web_Links_im_Ergebnis_ok_bleibt_ohne_Links()
    {
        var ran = await RunAsync(NewTask(), "links", "links");
        var outcome = ran.Outcome;

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal("", ran.StdErr);
        Assert.Equal(AutoTaskRunState.Done, outcome.State);
        Assert.Equal("Prüflauf 1 ist fertig.", outcome.Summary);
        Assert.NotNull(outcome.ResultText);
        Assert.Contains("\n## Ergebnis\n", outcome.ResultText);
        Assert.Contains("[notizen.md](notizen.md)", outcome.ResultText);
        Assert.Contains("[Bericht](file:///C:/Pruefung/bericht.md)", outcome.ResultText);
        Assert.Contains("[Beispiel](https://example.com/pruefung)", outcome.ResultText);
        Assert.Equal("Glob", outcome.LastTool);
        Assert.Empty(outcome.Denials);
        Assert.Equal("links", Assert.Single(Calls()).GetProperty("mode").GetString());

        var ok = await RunAsync(NewTask(), "ok", "ok-ohne-links");
        Assert.Equal(AutoTaskRunState.Done, ok.Outcome.State);
        Assert.DoesNotContain("](", ok.Outcome.ResultText);
        Assert.Contains("Modus: **ok**", ok.Outcome.ResultText);
    }

    [Fact]
    public async Task calls_jsonl_haelt_Argumente_Ordner_Prioritaet_und_Umgebung_unveraendert_fest()
    {
        const string prompt = "Prüfe „Zitate“, \"doppelte\" Anführungszeichen und C:\\Pfad mit Leerzeichen\\ samt %PATH% & ^ | < > {json} $env:X\r\n" +
                              "Zweite Zeile\tmit Tab \\\" und Backslash am Ende\\";
        var task = NewTask() with
        {
            Prompt = prompt,
            Model = "haiku",
            Effort = "low",
            Approval = ApprovalMode.AcceptEdits,
            AllowedTools = ["Read", "WebFetch(domain:example.com)"],
            MaxBudgetUsd = 0.5m,
        };

        var ran = await RunAsync(task, "ok");

        var call = Assert.Single(Calls());
        var args = Strings(call, "args");
        Assert.Equal(ran.Plan.Arguments, args);
        Assert.Equal(prompt, args[1]);
        Assert.Equal(ran.Plan.WorkingDirectory.TrimEnd('\\'), call.GetProperty("cwd").GetString()!.TrimEnd('\\'), ignoreCase: true);
        Assert.Equal(ExpectedPriority(), call.GetProperty("priority").GetString());
        Assert.Equal("1", call.GetProperty("CLAUDE_CODE_DISABLE_CRON").GetString());
        Assert.Equal("1", call.GetProperty("CLAUDE_COCKPIT").GetString());
        Assert.False(call.GetProperty("WT_SESSION").GetBoolean());
        Assert.Equal(1, call.GetProperty("n").GetInt32());
        Assert.Equal("ok", call.GetProperty("mode").GetString());
        Assert.Equal(ran.Outcome.SessionId, call.GetProperty("sessionId").GetString());
        Assert.Equal(AutoTaskRunState.Done, ran.Outcome.State);
        Assert.Equal("haiku", ran.Outcome.Model);
        Assert.Equal("acceptEdits", ran.Outcome.PermissionMode);
    }

    [Fact]
    public async Task calls_jsonl_meldet_WT_SESSION_und_fehlende_Variablen()
    {
        var ran = await RunAsync(NewTask(), null, "ohne-cockpit", new Dictionary<string, string?>
        {
            ["WT_SESSION"] = Guid.NewGuid().ToString(),
            ["CLAUDE_COCKPIT"] = null,
            ["CLAUDE_CODE_DISABLE_CRON"] = null,
        });

        var call = Assert.Single(Calls());
        Assert.True(call.GetProperty("WT_SESSION").GetBoolean());
        Assert.Equal(JsonValueKind.Null, call.GetProperty("CLAUDE_COCKPIT").ValueKind);
        Assert.Equal(JsonValueKind.Null, call.GetProperty("CLAUDE_CODE_DISABLE_CRON").ValueKind);
        Assert.Equal("(keine Datei)", call.GetProperty("mode").GetString());
        Assert.Contains("\"CronCreate\"", InitLine(ran.OutputPath));
        Assert.Equal(AutoTaskRunState.Done, ran.Outcome.State);
    }

    [Fact]
    public async Task Abgelehnt_meldet_WebFetch_und_mit_der_vorgeschlagenen_Regel_wird_der_naechste_Lauf_fertig()
    {
        var first = await RunAsync(NewTask() with { Approval = ApprovalMode.Default }, "denied", "erster");

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(AutoTaskRunState.ToolDenied, first.Outcome.State);
        var denial = Assert.Single(first.Outcome.Denials);
        Assert.Equal(new AutoTaskDenial("WebFetch", "example.com", Reason: "no approval surface in this session; permission request denied automatically", ReasonType: "asyncAgent"), denial);
        Assert.Equal("WebFetch", first.Outcome.LastTool);
        Assert.Equal("default", first.Outcome.PermissionMode);
        Assert.Contains("\n## ", first.Outcome.ResultText);

        var other = await RunAsync(NewTask() with { AllowedTools = ["Read"] }, "denied", "andere-regel");
        Assert.Equal(AutoTaskRunState.ToolDenied, other.Outcome.State);

        var rule = AutoTaskRules.For(denial).Rules.Single();
        Assert.Equal("WebFetch(domain:example.com)", rule);
        var second = await RunAsync(NewTask() with { AllowedTools = ["Read", rule] }, "denied", "zweiter");
        Assert.Equal(0, second.ExitCode);
        Assert.Equal(AutoTaskRunState.Done, second.Outcome.State);
        Assert.Empty(second.Outcome.Denials);
        Assert.Equal("WebFetch", second.Outcome.LastTool);

        var whole = await RunAsync(NewTask() with { AllowedTools = ["WebFetch"] }, "denied", "ganzes-werkzeug");
        Assert.Equal(AutoTaskRunState.Done, whole.Outcome.State);
    }

    [Fact]
    public async Task Abgelehnt_cd_meldet_den_ganzen_Bash_Befehl_und_bleibt_auch_mit_Regel_abgelehnt()
    {
        var ran = await RunAsync(NewTask() with { Approval = ApprovalMode.Default }, "denied-cd", "cd");

        Assert.Equal(0, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.ToolDenied, ran.Outcome.State);
        var denial = Assert.Single(ran.Outcome.Denials);
        Assert.Equal("Bash", denial.Tool);
        Assert.Equal("cd \"sub dir\" && mkdir neu", denial.Command);
        Assert.Equal("Bash", ran.Outcome.LastTool);
        Assert.Equal("asyncAgent", denial.ReasonType);
        Assert.Equal("no approval surface in this session; permission request denied automatically", denial.Reason);

        var again = await RunAsync(NewTask() with { AllowedTools = ["Bash(mkdir *)"] }, "DENIED-CD", "cd-regel");
        Assert.Equal(AutoTaskRunState.ToolDenied, again.Outcome.State);
    }

    [Fact]
    public async Task Kostengrenze_nennt_die_Grenze_des_Laufs_und_endet_mit_Exit_1()
    {
        var ran = await RunAsync(NewTask() with { MaxBudgetUsd = 0.25m }, "budget");

        Assert.Equal(1, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.BudgetLimit, ran.Outcome.State);
        Assert.Equal("error_max_budget_usd", ran.Outcome.Subtype);
        Assert.Equal("Reached maximum budget ($0.25)", ran.Outcome.ErrorText);
        Assert.Null(ran.Outcome.ResultText);
    }

    [Fact]
    public async Task Kontingent_erschoepft_mit_Exit_1()
    {
        var ran = await RunAsync(NewTask(), "quota");

        Assert.Equal(1, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.QuotaExhausted, ran.Outcome.State);
        Assert.True(ran.Outcome.HasResult);
        Assert.False(string.IsNullOrWhiteSpace(ran.Outcome.ErrorText));
        Assert.Null(ran.Outcome.LastTool);
    }

    [Fact]
    public async Task Fehler_mit_Ergebnisnachricht_und_Exit_1()
    {
        var ran = await RunAsync(NewTask(), "error");

        Assert.Equal(1, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.Error, ran.Outcome.State);
        Assert.True(ran.Outcome.HasResult);
        Assert.Equal("error_during_execution", ran.Outcome.Subtype);
        Assert.StartsWith("error_during_execution: ", ran.Outcome.ErrorText);
    }

    [Fact]
    public async Task Absturz_ohne_Ergebnis_mit_Exit_3()
    {
        var ran = await RunAsync(NewTask(), "crash");

        Assert.Equal(3, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.Error, ran.Outcome.State);
        Assert.False(ran.Outcome.HasResult);
        Assert.Equal("Claude endete ohne Ergebnis (Exit-Code 3).", ran.Outcome.ErrorText);
        Assert.Equal("Glob", ran.Outcome.LastTool);
        Assert.Contains("crash", ran.StdErr);
        Assert.Single(Calls());
    }

    [Theory]
    [InlineData("kaputt")]
    [InlineData("slow:")]
    [InlineData("slow:x")]
    [InlineData("slow:-1")]
    [InlineData("slow:3601")]
    [InlineData("ok und mehr")]
    [InlineData("focus:")]
    [InlineData("focus:0")]
    [InlineData("focus:3601")]
    [InlineData("fokus")]
    public async Task Unbekannter_Modus_endet_mit_Exit_2_ohne_Ausgabe(string mode)
    {
        var ran = await RunAsync(NewTask(), mode);

        Assert.Equal(2, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.Error, ran.Outcome.State);
        Assert.False(ran.Outcome.HasResult);
        Assert.Equal(0, new FileInfo(ran.OutputPath).Length);
        Assert.Contains("mode.txt", ran.StdErr);
        var call = Assert.Single(Calls());
        Assert.Equal(mode, call.GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Langsam_zeigt_das_Werkzeug_waehrend_der_Pause_und_endet_fertig()
    {
        SetMode("slow:4");
        using var probe = Start(Plan(NewTask()), "langsam", null);

        string? tool = null;
        var clock = Stopwatch.StartNew();
        while (tool is null && clock.Elapsed < Wait)
        {
            tool = AutoTaskOutputReader.LastTool(probe.OutputPath);
            if (tool is null) await Task.Delay(25);
        }
        Assert.Equal("Glob", tool);
        Assert.False(AutoTaskOutputReader.Read(probe.OutputPath, null).HasResult);

        var ran = await probe.FinishAsync();
        Assert.Equal(0, ran.ExitCode);
        Assert.Equal(AutoTaskRunState.Done, ran.Outcome.State);
        Assert.True(ran.Elapsed >= TimeSpan.FromSeconds(3.5), $"Lauf dauerte nur {ran.Elapsed.TotalSeconds:0.0} s.");
    }

    [Fact]
    public async Task Parallele_Laeufe_verlieren_keine_Zeile_in_calls_jsonl()
    {
        SetMode("ok");
        var plan = Plan(NewTask());
        var probes = Enumerable.Range(1, 8).Select(i => Start(plan, "parallel-" + i, null)).ToList();
        try
        {
            var runs = new List<Ran>();
            foreach (var probe in probes)
                runs.Add(await probe.FinishAsync());

            var calls = Calls();
            Assert.Equal(8, calls.Count);
            Assert.Equal(Enumerable.Range(1, 8), calls.Select(c => c.GetProperty("n").GetInt32()).Order());
            var sessions = calls.Select(c => c.GetProperty("sessionId").GetString()).ToHashSet();
            Assert.Equal(8, sessions.Count);
            Assert.All(runs, run =>
            {
                Assert.Equal(AutoTaskRunState.Done, run.Outcome.State);
                Assert.Contains(run.Outcome.SessionId, sessions);
            });
            Assert.Equal(8, runs.Select(r => r.Outcome.SessionId).Distinct().Count());
        }
        finally
        {
            foreach (var probe in probes) probe.Dispose();
        }
    }

    // ---- claude agents --json ----------------------------------------------------

    [Fact]
    public async Task Agents_liefert_agents_json_und_schreibt_den_Aufruf_in_calls_jsonl()
    {
        const string list = """
            [{"pid":4711,"cwd":"C:\\Prüfung ä","kind":"interactive","sessionId":"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","status":"busy"}]
            """;
        await File.WriteAllTextAsync(Path.Combine(ProbeFolder, "agents.json"), "\uFEFF" + list);

        var (exitCode, stdout, stderr, elapsed) = await RunAgentsAsync(null);

        Assert.Equal(0, exitCode);
        Assert.Equal("", stderr);
        Assert.Equal(list, stdout.TrimEnd('\n'));   // Inhalt unverändert, ohne BOM
        var entry = Assert.Single(ClaudeAgentsList.Parse(stdout)!);
        Assert.Equal(4711, entry.Pid);
        var call = Assert.Single(Calls());
        Assert.Equal(["agents", "--json"], Strings(call, "args"));
        Assert.Equal(1, call.GetProperty("n").GetInt32());
        Assert.Equal("(keine Datei)", call.GetProperty("mode").GetString());
        Assert.True(elapsed < Wait);
    }

    [Fact]
    public async Task Agents_ohne_Datei_leere_Liste_und_Fehlerwege_ueber_mode_txt()
    {
        var empty = await RunAgentsAsync(null);
        Assert.Equal(0, empty.ExitCode);
        Assert.Equal("[]", empty.StdOut.TrimEnd('\n'));
        Assert.Equal("ok", AgentsState(empty));

        var error = await RunAgentsAsync("error");
        Assert.Equal(1, error.ExitCode);
        Assert.Equal("", error.StdOut);
        Assert.Contains("claude-task-probe", error.StdErr);
        Assert.Equal("failed", AgentsState(error));

        var crash = await RunAgentsAsync("crash");
        Assert.Equal(3, crash.ExitCode);

        var slow = await RunAgentsAsync("slow:1");
        Assert.Equal(0, slow.ExitCode);
        Assert.True(slow.Elapsed >= TimeSpan.FromSeconds(0.9), $"nur {slow.Elapsed.TotalMilliseconds} ms");

        await File.WriteAllTextAsync(Path.Combine(ProbeFolder, "agents.json"), "kein JSON");
        var broken = await RunAgentsAsync("ok");
        Assert.Equal(0, broken.ExitCode);
        Assert.Equal("kein JSON", broken.StdOut.TrimEnd('\n'));
        Assert.Equal("failed", AgentsState(broken));   // die Zentrale zeigt den Hinweis (Schwerpunkt 5)

        Assert.Equal(5, Calls().Count);
        Assert.All(Calls(), c => Assert.Equal(["agents", "--json"], Strings(c, "args")));
    }

    [Fact]
    public async Task Version_antwortet_sofort_auch_im_Modus_slow()
    {
        // Die Zentrale misst „claude --version“ (PrerequisiteProbe); als „Claude“ über claudePath antwortet
        // das Prüfprogramm sofort mit einer Versionszeile, auch wenn mode.txt slow:900 sagt (sonst liefe das Zeitlimit von 5 s ab).
        var run = await RunAgentsAsync("slow:900", ["--version"]);
        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StdErr);
        // weit unter den 900 s von slow:900, großzügig gegen einen langsamen Prozessstart unter Last.
        Assert.True(run.Elapsed < TimeSpan.FromSeconds(15), $"{run.Elapsed.TotalMilliseconds} ms");
        Assert.Equal("9.9.9 (Claude Code Prüfprogramm)", ClaudeCliArgs.VersionLine(run.StdOut));
        var call = Assert.Single(Calls());
        Assert.Equal(["--version"], Strings(call, "args"));
        Assert.Equal("slow:900", call.GetProperty("mode").GetString());
    }

    // ---- Modus focus ----------------------------------------------------------

    [Fact]
    public async Task Focus_fordert_Fokusmeldungen_an_und_schreibt_jede_Eingabe_nach_focus_jsonl()
    {
        // Ohne Konsole (stdin umgeleitet) liest das Prüfprogramm die Bytes selbst: Fokusmeldungen ESC [ I / ESC [ O,
        // win32-input-mode ESC [ Vk;Sc;Uc;Kd;Cs;Rc _ (Strg gedrückt und losgelassen, wie der Encoder des Cockpits) und
        // ein gewöhnliches Zeichen; am Ende von stdin endet es mit 0.
        const string input = "\u001b[I\u001b[17;29;0;1;8;1_\u001b[17;29;0;0;0;1_x\u001b[O";
        var run = await RunFocusAsync("focus", input, closeInput: true);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal("", run.StdErr);
        Assert.StartsWith("\u001b[?1004h", run.StdOut, StringComparison.Ordinal);
        Assert.Contains("claude-task-probe (focus)", run.StdOut, StringComparison.Ordinal);
        var entries = FocusEntries();
        Assert.Equal(["focus", "key", "key", "text", "focus"], entries.Select(e => e.GetProperty("kind").GetString()!).ToArray());
        Assert.Equal([1, 2, 3, 4, 5], entries.Select(e => e.GetProperty("n").GetInt32()).ToArray());
        Assert.All(entries, e => Assert.Equal(run.Pid, e.GetProperty("pid").GetInt32()));
        Assert.True(entries[0].GetProperty("in").GetBoolean());
        Assert.False(entries[4].GetProperty("in").GetBoolean());
        Assert.Equal(17, entries[1].GetProperty("vk").GetInt32());
        Assert.Equal(29, entries[1].GetProperty("sc").GetInt32());
        Assert.True(entries[1].GetProperty("down").GetBoolean());
        Assert.Equal(8, entries[1].GetProperty("ctrl").GetInt32());
        Assert.Equal(1, entries[1].GetProperty("repeat").GetInt32());
        Assert.Equal(17, entries[2].GetProperty("vk").GetInt32());
        Assert.False(entries[2].GetProperty("down").GetBoolean());
        Assert.Equal(0, entries[2].GetProperty("ctrl").GetInt32());
        Assert.Equal('x', entries[3].GetProperty("ch").GetInt32());
        var call = Assert.Single(Calls());
        Assert.Equal("focus", call.GetProperty("mode").GetString());
        Assert.Equal(["--settings", "pruef.json"], Strings(call, "args"));
    }

    [Fact]
    public async Task Focus_unvollstaendige_Folgen_ohne_Werte_und_Grenzen_der_Dauer()
    {
        // Felder dürfen fehlen (Vorgaben 0 und Wiederholung 1); eine andere CSI-Folge und ein abgebrochenes ESC sind Text;
        // focus:‹s› endet nach ‹s› Sekunden mit 0, auch wenn stdin offen bleibt.
        var run = await RunFocusAsync("focus:1", "\u001b[65;;97;1_\u001b[2J\u001b", closeInput: false);

        Assert.Equal(0, run.ExitCode);
        Assert.True(run.Elapsed >= TimeSpan.FromSeconds(0.9), $"nur {run.Elapsed.TotalMilliseconds} ms");
        Assert.True(run.Elapsed < TimeSpan.FromSeconds(10), $"{run.Elapsed.TotalMilliseconds} ms");
        var entries = FocusEntries();
        var key = entries[0];
        Assert.Equal("key", key.GetProperty("kind").GetString());
        Assert.Equal(65, key.GetProperty("vk").GetInt32());
        Assert.Equal(0, key.GetProperty("sc").GetInt32());
        Assert.Equal('a', key.GetProperty("ch").GetInt32());
        Assert.True(key.GetProperty("down").GetBoolean());
        Assert.Equal(0, key.GetProperty("ctrl").GetInt32());
        Assert.Equal(1, key.GetProperty("repeat").GetInt32());
        // ESC [ 2 J als vier Zeichen Text; das letzte ESC bleibt offen (stdin nicht zu) und erscheint nicht.
        Assert.Equal([27, '[', '2', 'J'], entries.Skip(1).Select(e => e.GetProperty("ch").GetInt32()).ToArray());
        Assert.All(entries.Skip(1), e => Assert.Equal("text", e.GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task Focus_version_und_agents_antworten_wie_ok()
    {
        var version = await RunAgentsAsync("focus", ["--version"]);
        Assert.Equal(0, version.ExitCode);
        Assert.Equal("9.9.9 (Claude Code Prüfprogramm)", ClaudeCliArgs.VersionLine(version.StdOut));

        // agents wartet nie die Dauer von focus (hier 60 s, Zeitlimit des Laufs 30 s); die Grenze
        // bleibt großzügig gegen einen langsamen Prozessstart unter Last.
        var agents = await RunAgentsAsync("focus:60");
        Assert.Equal(0, agents.ExitCode);
        Assert.Equal("[]", agents.StdOut.TrimEnd('\n'));
        Assert.True(agents.Elapsed < TimeSpan.FromSeconds(15), $"{agents.Elapsed.TotalMilliseconds} ms");
        Assert.Empty(FocusEntries());
    }

    private string FocusPath => Path.Combine(ProbeFolder, "focus.jsonl");

    private List<JsonElement> FocusEntries() =>
        File.Exists(FocusPath)
            ? File.ReadAllLines(FocusPath).Where(line => line.Length > 0).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToList()
            : [];

    /// <summary>Startet die Kopie im Modus <paramref name="mode"/> wie ein Cockpit Claude (Argumente einer Sitzung), aber mit
    /// umgeleitetem stdin: schreibt <paramref name="input"/> als UTF-8 und schließt stdin nur mit <paramref name="closeInput"/>.</summary>
    private async Task<(int ExitCode, string StdOut, string StdErr, TimeSpan Elapsed, int Pid)> RunFocusAsync(string mode, string input, bool closeInput)
    {
        SetMode(mode);
        var info = new ProcessStartInfo(_probe)
        {
            WorkingDirectory = _work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in new[] { "--settings", "pruef.json" }) info.ArgumentList.Add(arg);
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Prüfprogramm startete nicht.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        // Synchron schreiben, gleich nach dem Start: Die Bytes liegen dann im Puffer der Pipe, solange das Prüfprogramm läuft
        // (bei focus:1 mindestens 1 s ab seinem Start). WriteAsync schrieb über die synchrone Pipe „async over sync“
        // (AsyncOverSyncWithIoCancellation) und kam unter Last im Gate erst nach dem Ende des Prüfprogramms an: IOException
        // „Die Pipe wird gerade geschlossen“ (Wettlauf, 2026-12-07; nachgestellt mit 1,5 s Verzögerung vor dem Schreiben).
        process.StandardInput.Write(input);
        process.StandardInput.Flush();
        if (closeInput) process.StandardInput.Close();
        using (var timeout = new CancellationTokenSource(Wait))
        {
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"Prüfprogramm nach {Wait.TotalSeconds} s nicht beendet.");
            }
        }
        return (process.ExitCode, await stdout.WaitAsync(Wait), await stderr.WaitAsync(Wait), clock.Elapsed, process.Id);
    }

    private static string AgentsState((int ExitCode, string StdOut, string StdErr, TimeSpan Elapsed) run) =>
        CentralAgentsResult.FromRun(true, run.ExitCode, run.StdOut).State;

    /// <summary>Startet die Kopie wie der Läufer der Zentrale (ClaudeCliRunner): Argumentliste agents --json, kein Fenster,
    /// stdin sofort zu.</summary>
    private async Task<(int ExitCode, string StdOut, string StdErr, TimeSpan Elapsed)> RunAgentsAsync(string? mode, string[]? args = null)
    {
        SetMode(mode);
        var info = new ProcessStartInfo(_probe)
        {
            WorkingDirectory = _work,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,   // wie ClaudeCliRunner
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var arg in args ?? ["agents", "--json"]) info.ArgumentList.Add(arg);
        var clock = Stopwatch.StartNew();
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Prüfprogramm startete nicht.");
        process.StandardInput.Close();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using (var timeout = new CancellationTokenSource(Wait))
        {
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail($"Prüfprogramm nach {Wait.TotalSeconds} s nicht beendet.");
            }
        }
        return (process.ExitCode, await stdout.WaitAsync(Wait), await stderr.WaitAsync(Wait), clock.Elapsed);
    }

    // ---- Helfer ----------------------------------------------------------------------------------------------------

    private sealed record Ran(AutoTaskLaunchPlan Plan, int ExitCode, string StdErr, string OutputPath, AutoTaskOutcome Outcome, TimeSpan Elapsed);

    /// <summary>Kopiert die Ausgabe des Projekts tests/ClaudeTaskProbe (bin\‹Konfiguration›\net10.0\win-x64) in
    /// <paramref name="target"/>; liefert den Pfad der kopierten exe.</summary>
    private static string CopyProbe(string target)
    {
        var source = Path.Combine(Repository.Root(), "tests", "ClaudeTaskProbe", "bin", Configuration, "net10.0", "win-x64");
        var exe = Path.Combine(source, "claude-task-probe.exe");
        Assert.True(File.Exists(exe), $"claude-task-probe.exe fehlt: {exe} (Projekt tests/ClaudeTaskProbe gebaut?)");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source, "claude-task-probe.*"))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        return Path.Combine(target, "claude-task-probe.exe");
    }

    private AutoTask NewTask() => AutoTaskStoreTests.Sample() with { Folder = _work };

    /// <summary>mode.txt neben der Kopie schreiben (null = Datei entfernen).</summary>
    private void SetMode(string? mode)
    {
        var path = Path.Combine(ProbeFolder, "mode.txt");
        if (mode is null) File.Delete(path);
        else File.WriteAllText(path, mode);
    }

    private AutoTaskLaunchPlan Plan(AutoTask task)
    {
        var plan = AutoTaskLaunch.Create(task, claude: null, testClaude: _probe, ChildEnvironment.FromCurrentProcess(),
            () => throw new InvalidOperationException("Ohne WT_SESSION wird keine GUID gebraucht."), Directory.Exists,
            out var error);
        Assert.True(plan is not null, error);
        return plan!;
    }

    private async Task<Ran> RunAsync(AutoTask task, string? mode, string name = "lauf",
                                     IReadOnlyDictionary<string, string?>? environment = null)
    {
        SetMode(mode);
        using var probe = Start(Plan(task), name, environment);
        return await probe.FinishAsync();
    }

    private ProbeProcess Start(AutoTaskLaunchPlan plan, string name, IReadOnlyDictionary<string, string?>? environment)
        => new(plan, _dir.Combine(name + "-output.jsonl"), environment);

    private List<JsonElement> Calls() =>
        File.Exists(CallsPath)
            ? File.ReadAllLines(CallsPath).Where(line => line.Length > 0).Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToList()
            : [];

    private static string[] Strings(JsonElement call, string name) =>
        call.GetProperty(name).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static string InitLine(string outputPath) =>
        File.ReadLines(outputPath).Single(line => line.Contains("\"subtype\":\"init\"", StringComparison.Ordinal));

    /// <summary>Priorität eines Kindprozesses ohne eigene Angabe: die des Elternprozesses bei „Leerlauf“ und „unter
    /// normal“, sonst „normal“ (CreateProcess, dwCreationFlags).</summary>
    private static string ExpectedPriority()
    {
        using var own = Process.GetCurrentProcess();
        var priority = own.PriorityClass;
        return (priority is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal ? priority : ProcessPriorityClass.Normal).ToString();
    }

    /// <summary>Ein laufendes Prüfprogramm: Befehlszeile ohne argv[0] aus dem Plan, Umgebung genau aus dem Plan
    /// (<paramref name="environment"/> ergänzt, null entfernt), stdin geschlossen, stdout ungepuffert in eine Datei
    /// (damit LastTool während des Laufs mitlesen kann).</summary>
    private sealed class ProbeProcess : IDisposable
    {
        private readonly Process _process;
        private readonly FileStream _file;
        private readonly Task _copy;
        private readonly Task<string> _stderr;
        private readonly Stopwatch _clock;

        public ProbeProcess(AutoTaskLaunchPlan plan, string outputPath, IReadOnlyDictionary<string, string?>? environment)
        {
            Plan = plan;
            OutputPath = outputPath;
            var head = WindowsCommandLine.Quote(plan.Executable) + " ";
            Assert.StartsWith(head, plan.CommandLine);
            var info = new ProcessStartInfo(plan.Executable, plan.CommandLine[head.Length..])
            {
                WorkingDirectory = plan.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            info.Environment.Clear();
            foreach (var (key, value) in plan.Environment)
                info.Environment[key] = value;
            foreach (var (key, value) in environment ?? new Dictionary<string, string?>())
            {
                if (value is null) info.Environment.Remove(key);
                else info.Environment[key] = value;
            }

            _file = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            _clock = Stopwatch.StartNew();
            _process = Process.Start(info) ?? throw new InvalidOperationException("Prüfprogramm startete nicht.");
            _process.StandardInput.Close();
            _copy = _process.StandardOutput.BaseStream.CopyToAsync(_file);
            _stderr = _process.StandardError.ReadToEndAsync();
        }

        public AutoTaskLaunchPlan Plan { get; }

        public string OutputPath { get; }

        public async Task<Ran> FinishAsync()
        {
            using (var timeout = new CancellationTokenSource(Wait))
            {
                try
                {
                    await _process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    Assert.Fail($"Prüfprogramm nach {Wait.TotalSeconds} s nicht beendet.");
                }
            }
            var elapsed = _clock.Elapsed;
            await _copy.WaitAsync(Wait);
            var stderr = await _stderr.WaitAsync(Wait);
            await _file.DisposeAsync();
            var exitCode = _process.ExitCode;
            return new Ran(Plan, exitCode, stderr, OutputPath, AutoTaskOutputReader.Read(OutputPath, exitCode), elapsed);
        }

        public void Dispose()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    _process.WaitForExit(Wait);
                }
            }
            catch (InvalidOperationException)
            {
            }
            _process.Dispose();
            _file.Dispose();
        }
    }
}
