// AutoTaskLaunchTests.cs – Befehlszeile und Umgebung eines Laufs einer automatischen Aufgabe (AutoTaskLaunch)
// Stand: 2026-12-18
using System.Globalization;
using ClaudeCockpit.Core.AutoTasks;
using ClaudeCockpit.Core.Launch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskLaunchTests
{
    private const string Claude = @"C:\Users\Max\.local\bin\claude.exe";
    private const string Probe = @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\s6\claude-task-probe.exe";

    private static readonly ClaudeLaunch Native = new(Claude, null, "nativer Installer");
    private static readonly ClaudeLaunch ViaCmd = new(@"C:\Windows\system32\cmd.exe", @"C:\Users\Max\AppData\Roaming\npm\claude.cmd", "PATH (npm)");

    private static readonly string[] FixedStart = ["--output-format", "stream-json", "--verbose", "--permission-prompts", "none"];

    /// <summary>Alle Schalter, die eine Befehlszeile eines Laufs je enthalten darf (Regelwortlaut).</summary>
    private static readonly HashSet<string> AllowedSwitches = new(StringComparer.Ordinal)
    {
        "-p", "--output-format", "--verbose", "--permission-prompts", "--model", "--effort", "--permission-mode",
        "--allowedTools", "--max-budget-usd",
    };

    private static readonly string[] Forbidden = ["--settings", "--bare", "bypassPermissions", "--dangerously-skip-permissions"];

    private static AutoTask Task(string? prompt = null) =>
        prompt is null ? AutoTaskStoreTests.Sample() : AutoTaskStoreTests.Sample() with { Prompt = prompt };

    private static IReadOnlyDictionary<string, string?> Parent(params (string Name, string? Value)[] vars)
    {
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in vars) env[name] = value;
        return env;
    }

    private static readonly IReadOnlyDictionary<string, string?> PlainParent =
        Parent(("PATH", @"C:\Windows\system32"), ("USERPROFILE", @"C:\Users\Max"));

    private static Guid NoGuid() => throw new InvalidOperationException("Ein Lauf braucht keine neue GUID (kein WT_SESSION).");

    private static AutoTaskLaunchPlan? Create(AutoTask task, ClaudeLaunch? claude, out string? error,
        string? testClaude = null, Func<string, bool>? directoryExists = null,
        IReadOnlyDictionary<string, string?>? parent = null) =>
        AutoTaskLaunch.Create(task, claude, testClaude, parent ?? PlainParent, NoGuid, directoryExists ?? (_ => true), out error);

    // -----------------------------------------------------------------------------------------------------------------
    // Argumente

    [Fact]
    public void Argumente_ohne_Optionen()
    {
        var task = Task();
        Assert.Equal(["-p", task.Prompt, .. FixedStart], AutoTaskLaunch.Arguments(task));
    }

    [Fact]
    public void Argumente_mit_allen_Feldern()
    {
        var task = Task() with
        {
            Model = "sonnet",
            Effort = "low",
            Approval = ApprovalMode.Default,
            AllowedTools = ["WebSearch", "WebFetch(domain:example.com)"],
            MaxBudgetUsd = 0.5m,
        };

        Assert.Equal(
            [
                "-p", task.Prompt, .. FixedStart,
                "--model", "sonnet", "--effort", "low", "--permission-mode", "default",
                "--allowedTools", "WebSearch,WebFetch(domain:example.com)", "--max-budget-usd", "0.5",
            ],
            AutoTaskLaunch.Arguments(task));
    }

    [Fact]
    public void Budget_unabhaengig_von_der_Kultur()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var args = AutoTaskLaunch.Arguments(Task() with { MaxBudgetUsd = 1234.5m });
            Assert.Equal(["--max-budget-usd", "1234.5"], args.TakeLast(2));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Inherit_setzt_keinen_Permission_Mode()
    {
        var args = AutoTaskLaunch.Arguments(Task() with
        {
            Approval = ApprovalMode.Inherit, Model = "haiku", AllowedTools = ["WebSearch"], MaxBudgetUsd = 2m,
        });

        Assert.DoesNotContain("--permission-mode", args);
        Assert.DoesNotContain(args, a => a.Contains("permission-mode", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["-p", Task().Prompt, .. FixedStart, "--model", "haiku", "--allowedTools", "WebSearch", "--max-budget-usd", "2"], args);
    }

    [Theory]
    [InlineData(ApprovalMode.Default, "default")]
    [InlineData(ApprovalMode.AcceptEdits, "acceptEdits")]
    [InlineData(ApprovalMode.Auto, "auto")]
    public void AcceptEdits_und_Auto(ApprovalMode approval, string expected)
    {
        var args = AutoTaskLaunch.Arguments(Task() with { Approval = approval });
        Assert.Equal(["-p", Task().Prompt, .. FixedStart, "--permission-mode", expected], args);
    }

    [Fact]
    public void Nie_verbotene_Schalter()
    {
        ApprovalMode[] approvals = Enum.GetValues<ApprovalMode>();
        string?[] models = [null, "sonnet", "claude-opus-4-5[1m]"];
        string?[] efforts = [null, "low", "xhigh"];
        string[][] rules = [[], ["WebSearch"], ["WebFetch(domain:example.com)", "Bash(git log:*)", "mcp__claude_ai_Gmail__search"]];
        decimal?[] budgets = [null, 0.5m, 12.25m];
        // Der zweite Auftrag nennt die verbotenen Wörter als Text: Er bleibt ein einziges Argument hinter -p.
        string[] prompts = ["Fasse zusammen.", "Erkläre --settings, --bare und bypassPermissions\n--dangerously-skip-permissions"];

        var count = 0;
        foreach (var approval in approvals)
        foreach (var model in models)
        foreach (var effort in efforts)
        foreach (var rule in rules)
        foreach (var budget in budgets)
        foreach (var prompt in prompts)
        {
            var task = Task(prompt) with
            {
                Approval = approval, Model = model, Effort = effort, AllowedTools = rule, MaxBudgetUsd = budget,
            };
            var args = AutoTaskLaunch.Arguments(task);
            var context = $"{approval}/{model}/{effort}/{rule.Length}/{budget}/{prompt[..4]}";

            // Fester Anfang: -p und der Auftrag als ein Argument.
            Assert.True(args.Count >= 7, context);
            Assert.Equal("-p", args[0]);
            Assert.Equal(prompt, args[1]);
            Assert.False(args[1].StartsWith('-'), context);

            // Ab hier wechseln Schalter und Werte; --verbose hat keinen Wert.
            var seen = new HashSet<string>(StringComparer.Ordinal) { "-p" };
            for (var i = 2; i < args.Count; i++)
            {
                var name = args[i];
                Assert.True(AllowedSwitches.Contains(name), $"{context}: unerwartetes Argument {name}");
                Assert.True(seen.Add(name), $"{context}: {name} doppelt");
                if (name == "--verbose") continue;

                i++;
                Assert.True(i < args.Count, $"{context}: {name} ohne Wert");
                Assert.False(args[i].StartsWith('-'), $"{context}: Wert von {name} beginnt mit „-“");
            }

            // Für diese (gültigen) Werte kein verbotenes Wort in einem Argument außer dem Auftrag; dass Create es auch für
            // beliebige Werte durchsetzt, prüft Verbotenes_Wort_in_einem_Wert_startet_nicht.
            foreach (var arg in args.Where((_, index) => index != 1))
            {
                foreach (var word in Forbidden)
                    Assert.False(arg.Contains(word, StringComparison.OrdinalIgnoreCase), $"{context}: {word} in {arg}");
            }

            // --permission-mode nur mit einem der drei erlaubten Werte und nie bei „Wie deine Sitzungen“.
            var modeAt = args.ToList().IndexOf("--permission-mode");
            if (approval == ApprovalMode.Inherit)
                Assert.Equal(-1, modeAt);
            else
                Assert.Contains(args[modeAt + 1], new[] { "default", "acceptEdits", "auto" });

            // Die Befehlszeile ergibt genau dieselben Argumente (keine Anführungszeichen-Tricks).
            var plan = Create(task, Native, out var error);
            Assert.NotNull(plan);
            Assert.Null(error);
            Assert.Equal(args, plan.Arguments);
            Assert.Equal([Claude, .. args], WindowsCommandLine.Split(plan.CommandLine));
            count++;
        }

        Assert.Equal(4 * 3 * 3 * 3 * 3 * 2, count);
    }

    [Fact]   // Läufe bekommen den Server nie
    public void Laeufe_nie_mit_mcp_config()
    {
        string?[] models = [null, "sonnet"];
        string[][] rules = [[], ["mcp__cockpit-aufgaben__list_tasks"], ["WebSearch", "mcp__claude_ai_Gmail__search"]];
        decimal?[] budgets = [null, 0.5m];
        // Der zweite Auftrag nennt die Schalter als Text: Er bleibt ein einziges Argument hinter -p.
        string[] prompts = ["Fasse zusammen.", "Erkläre --mcp-config und --strict-mcp-config"];

        var count = 0;
        foreach (var approval in Enum.GetValues<ApprovalMode>())
        foreach (var model in models)
        foreach (var rule in rules)
        foreach (var budget in budgets)
        foreach (var prompt in prompts)
        {
            var task = Task(prompt) with { Approval = approval, Model = model, AllowedTools = rule, MaxBudgetUsd = budget };
            var plan = Create(task, Native, out var error);
            Assert.NotNull(plan);
            Assert.Null(error);

            var split = WindowsCommandLine.Split(plan.CommandLine);
            Assert.Equal([Claude, .. plan.Arguments], split);
            Assert.Equal(prompt, plan.Arguments[1]);
            foreach (var arg in plan.Arguments.Where((_, index) => index != 1))
                Assert.DoesNotContain("mcp-config", arg, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(split, a => a.StartsWith("--mcp-config", StringComparison.OrdinalIgnoreCase)
                                              || a.StartsWith("--strict-mcp-config", StringComparison.OrdinalIgnoreCase));
            count++;
        }

        Assert.Equal(4 * 2 * 3 * 2 * 2, count);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Umgebung und Befehlszeile

    [Fact]
    public void Umgebung_mit_DisableCron_und_Cockpit()
    {
        var parent = Parent(
            ("PATH", @"C:\Windows\system32"),
            ("WT_SESSION", "0b8a0f1e-0000-0000-0000-000000000000"),
            ("WT_PROFILE_ID", "{x}"),
            ("CLAUDECODE", "1"),
            ("CLAUDE_CODE_SESSION_ID", "abc"),
            ("CLAUDE_CODE_ENTRYPOINT", "cli"),
            ("CLAUDE_PID", "4711"),
            ("claude_code_disable_cron", "0"),
            ("ANTHROPIC_MODEL", "sonnet"));

        var plan = Create(Task(), Native, out var error, parent: parent);

        Assert.NotNull(plan);
        Assert.Null(error);
        var env = plan.Environment;
        Assert.Equal("1", env["CLAUDE_CODE_DISABLE_CRON"]);
        Assert.Single(env.Keys, k => k.Equals("CLAUDE_CODE_DISABLE_CRON", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("CLAUDE_CODE_DISABLE_CRON", env.Keys);   // Schreibweise des Cockpits, nicht die geerbte
        Assert.Equal("1", env["CLAUDE_COCKPIT"]);
        Assert.False(env.ContainsKey("WT_SESSION"));
        Assert.False(env.ContainsKey("WT_PROFILE_ID"));
        foreach (var name in ChildEnvironment.SessionVariables)
            Assert.False(env.ContainsKey(name), name);
        Assert.Equal(@"C:\Windows\system32", env["PATH"]);
        Assert.Equal("sonnet", env["ANTHROPIC_MODEL"]);   // Konfiguration des Nutzers bleibt

        // Genau die Umgebung von ChildEnvironment.Build ohne Windows-Terminal-Emulation plus DISABLE_CRON.
        var expected = new Dictionary<string, string>(ChildEnvironment.Build(parent, emulateWindowsTerminal: false, NoGuid),
            StringComparer.OrdinalIgnoreCase);
        expected.Remove("CLAUDE_CODE_DISABLE_CRON");
        expected["CLAUDE_CODE_DISABLE_CRON"] = "1";
        Assert.Equal(expected.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase),
            env.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Sag \"hallo\" & 100% ^ü\nzweite Zeile")]
    [InlineData("Sag \"hallo\" & 100% ^ü\r\nzweite Zeile")]
    [InlineData("Lies C:\\Ordner mit Leerzeichen\\ und \"C:\\x\\\\\" \t%PATH% !x! <a|b>")]
    [InlineData("endet mit Backslash\\")]
    public void Auftrag_mit_Sonderzeichen_kommt_unveraendert_an(string prompt)
    {
        var plan = Create(Task(prompt), Native, out var error);

        Assert.NotNull(plan);
        Assert.Null(error);
        var parts = WindowsCommandLine.Split(plan.CommandLine);
        Assert.Equal(Claude, parts[0]);
        Assert.Equal("-p", parts[1]);
        Assert.Equal(prompt, parts[2]);
        Assert.Equal([Claude, .. plan.Arguments], parts);
        Assert.Equal(WindowsCommandLine.Build(Claude, plan.Arguments), plan.CommandLine);
    }

    [Fact]
    public void Vorhandene_Aufgabe_mit_Steuerzeichen_der_Schreibrichtung_startet()
    {
        var prompt = "Lies " + char.ConvertFromUtf32(0x202A) + @"C:\Daten\Bericht.txt und fasse ihn zusammen";
        var plan = Create(Task(prompt), Native, out var error);

        Assert.NotNull(plan);
        Assert.Null(error);
        Assert.Equal(prompt, WindowsCommandLine.Split(plan.CommandLine)[2]);
    }

    [Fact]
    public void Plan_mit_Programm_Ordner_und_Argumenten()
    {
        var task = Task() with { Folder = @"C:/Projekte/Beispiel/" };
        string? asked = null;

        var plan = Create(task, Native, out var error, directoryExists: p => { asked = p; return true; });

        Assert.NotNull(plan);
        Assert.Null(error);
        Assert.Equal(Claude, plan.Executable);
        Assert.Equal(@"C:\Projekte\Beispiel\", plan.WorkingDirectory);   // normalisiert nach UrlPolicy.CheckLocalPath
        Assert.Equal(plan.WorkingDirectory, asked);
        Assert.Equal(AutoTaskLaunch.Arguments(task), plan.Arguments);
    }

    // -----------------------------------------------------------------------------------------------------------------
    // Fehlerwege

    [Fact]
    public void Fehlender_Ordner_ergibt_Fehler_ohne_Start()
    {
        var task = Task();

        var plan = Create(task, Native, out var error, directoryExists: _ => false);

        Assert.Null(plan);
        Assert.Equal(@"Ordner fehlt: C:\Projekte\Beispiel", error);
    }

    [Fact]
    public void Zu_lange_Befehlszeile_startet_nicht()
    {
        // Innerhalb der Grenzen von Validate: 100 Regeln zu je 399
        // Zeichen ≈ 40 000 Zeichen.
        var rules = Enumerable.Range(0, AutoTask.MaxRules).Select(i => "Bash(" + new string('a', 390) + i.ToString("D3", CultureInfo.InvariantCulture) + ")").ToList();
        var task = Task() with { AllowedTools = rules };

        var plan = Create(task, Native, out var error);

        Assert.Null(plan);
        var length = WindowsCommandLine.Build(Claude, AutoTaskLaunch.Arguments(task)).Length;
        Assert.True(length > 32000);
        Assert.Equal($"Befehlszeile zu lang ({length} Zeichen, höchstens 32 000)", error);
        Assert.DoesNotContain(task.Prompt, error);
    }

    [Theory]
    [InlineData("prompt", "-x")]
    [InlineData("prompt", "--dangerously-skip-permissions")]
    [InlineData("prompt", "--settings C:\\x.json")]
    [InlineData("model", null)]
    [InlineData("effort", null)]
    [InlineData("allowedTools", null)]
    [InlineData("folder", null)]
    public void Ungueltige_Aufgabe_startet_nicht(string field, string? prompt)
    {
        // Felder, wie sie in einer von Hand bearbeiteten tasks.json stehen könnten.
        var task = field switch
        {
            "prompt" => Task(prompt),
            "model" => Task() with { Model = "--settings" },
            "effort" => Task() with { Effort = "bypassPermissions --bare" },
            "allowedTools" => Task() with { AllowedTools = ["WebSearch", "--dangerously-skip-permissions"] },
            "folder" => Task() with { Folder = @"\\server\freigabe" },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        var asked = false;

        var plan = Create(task, Native, out var error, directoryExists: _ => { asked = true; return true; });

        Assert.Null(plan);
        Assert.NotNull(error);
        Assert.StartsWith($"Aufgabe ungültig: {field}: ", error);
        Assert.Equal($"Aufgabe ungültig: {field}: {task.Validate()[field]}", error);
        Assert.False(asked, "Ein ungültiger Ordner wird nicht einmal geprüft.");
    }

    [Fact]
    public void Verbotenes_Wort_in_einem_Wert_startet_nicht()
    {
        var asked = false;
        foreach (var (task, field) in new[]
        {
            (Task() with { Model = "bypassPermissions" }, "model"),
            (Task() with { Model = "xBYPASSPERMISSIONSx" }, "model"),
            (Task() with { Effort = "a--settings" }, "effort"),
            (Task() with { AllowedTools = ["Bash(--bare *)"] }, "allowedTools"),
            (Task() with { AllowedTools = ["dangerously-skip-permissions"] }, "allowedTools"),
        })
        {
            var plan = Create(task, Native, out var error, directoryExists: _ => { asked = true; return true; });
            Assert.Null(plan);
            Assert.Equal($"Aufgabe ungültig: {field}: {task.Validate()[field]}", error);
        }
        Assert.False(asked);

        // Im Auftrag selbst bleiben die Wörter erlaubt (er ist ein einziges Argument).
        Assert.NotNull(Create(Task("Erkläre --bare und bypassPermissions"), Native, out var ok));
        Assert.Null(ok);
    }

    [Fact]
    public void Programm_ohne_exe_wird_abgelehnt()
    {
        var cmd = new ClaudeLaunch(@"C:\Users\Max\bin\claude.cmd", null, "PATH");
        Assert.Null(Create(Task(), cmd, out var error));
        Assert.Equal("claude.exe nicht gefunden", error);

        Assert.Null(Create(Task(), Native, out error, testClaude: @"C:\Users\Max\AppData\Local\Temp\Cockpit Prüfung\probe.CMD"));
        Assert.Equal("Prüf-Programm muss eine .exe sein", error);
        Assert.Null(Create(Task(), Native, out error, testClaude: @"C:\Temp\probe.bat"));
        Assert.Equal("Prüf-Programm muss eine .exe sein", error);

        // Groß/Klein ist gleich.
        Assert.NotNull(Create(Task(), new ClaudeLaunch(@"C:\Users\Max\bin\CLAUDE.EXE", null, "PATH"), out error));
        Assert.NotNull(Create(Task(), Native, out error, testClaude: @"C:\Temp\Probe.Exe"));
    }

    [Fact]
    public void Ungueltige_Aufgabe_nennt_das_erste_Feld_in_fester_Reihenfolge()
    {
        var task = Task("-x") with { Name = "", MaxMinutes = 1, Model = "-m" };
        var plan = Create(task, Native, out var error);
        Assert.Null(plan);
        Assert.Equal("Aufgabe ungültig: name: Der Name fehlt.", error);

        task = Task("-x") with { MaxMinutes = 1 };
        plan = Create(task, Native, out error);
        Assert.Null(plan);
        Assert.Equal("Aufgabe ungültig: prompt: Der Auftrag darf nicht mit „-“ beginnen – Claude hielte ihn sonst für eine Option.", error);

        task = Task() with { MaxBudgetUsd = 0m, MaxMinutes = 1, Effort = "-e" };
        plan = Create(task, Native, out error);
        Assert.Null(plan);
        Assert.StartsWith("Aufgabe ungültig: effort: ", error);
    }

    [Fact]
    public void ViaCmd_wird_abgelehnt()
    {
        var plan = Create(Task(), ViaCmd, out var error);

        Assert.Null(plan);
        Assert.Equal("claude.exe ist nur über cmd.exe erreichbar – automatische Aufgaben brauchen claude.exe", error);
    }

    [Fact]
    public void Ohne_claude_Fehler()
    {
        var plan = Create(Task(), null, out var error);

        Assert.Null(plan);
        Assert.Equal("claude.exe nicht gefunden", error);
    }

    [Fact]
    public void Pruef_claude_ersetzt_das_Programm()
    {
        foreach (var claude in new[] { Native, ViaCmd, null })
        {
            var plan = Create(Task(), claude, out var error, testClaude: Probe);

            Assert.NotNull(plan);
            Assert.Null(error);
            Assert.Equal(Probe, plan.Executable);
            Assert.Equal(WindowsCommandLine.Build(Probe, plan.Arguments), plan.CommandLine);
            Assert.Equal([Probe, .. AutoTaskLaunch.Arguments(Task())], WindowsCommandLine.Split(plan.CommandLine));
            Assert.DoesNotContain(Claude, plan.CommandLine);
            Assert.DoesNotContain("cmd.exe", plan.CommandLine);
        }

        // Ein leerer Prüf-Pfad fällt nie auf das echte claude.exe zurück.
        Assert.Null(Create(Task(), Native, out var blankError, testClaude: " "));
        Assert.Equal("claude.exe nicht gefunden", blankError);
    }

    // ── CreateWithReason liefert den Grund als Code ──

    [Fact]
    public void CreateWithReason_Gruende_als_Code_und_Error_wortgleich()
    {
        AutoTaskRunNote? Reject(AutoTask task, ClaudeLaunch? claude, string? testClaude = null, Func<string, bool>? exists = null)
        {
            Assert.Null(AutoTaskLaunch.CreateWithReason(task, claude, testClaude, PlainParent, NoGuid, exists ?? (_ => true), out var rejection));
            return rejection;
        }

        var invalid = Reject(Task() with { Folder = @"\\server\freigabe" }, Native)!;
        Assert.Equal(AutoTaskLaunchReasons.TaskInvalid, invalid.Values!["reason"]);
        Assert.Equal("folder", invalid.Values["field"]);
        Assert.Equal($"Aufgabe ungültig: folder: {invalid.Values["check"]}", invalid.Values["error"]);

        Assert.Equal(AutoTaskLaunchReasons.ClaudeNotFound, Reject(Task(), null)!.Values!["reason"]);
        Assert.Equal(AutoTaskLaunchReasons.ClaudeNotFound, Reject(Task(), Native, testClaude: " ")!.Values!["reason"]);
        Assert.Equal(AutoTaskLaunchReasons.TestNotExe, Reject(Task(), Native, testClaude: @"C:\x\p.cmd")!.Values!["reason"]);
        Assert.Equal(AutoTaskLaunchReasons.CmdOnly, Reject(Task(), ViaCmd)!.Values!["reason"]);

        var missing = Reject(Task(), Native, exists: _ => false)!;
        Assert.Equal(AutoTaskLaunchReasons.FolderMissing, missing.Values!["reason"]);
        Assert.Equal(@"C:\Projekte\Beispiel", missing.Values["folder"]);
        Assert.Equal(@"Ordner fehlt: C:\Projekte\Beispiel", missing.Values["error"]);

        var rules = Enumerable.Range(0, AutoTask.MaxRules).Select(i => "Bash(" + new string('a', 390) + i.ToString("D3", CultureInfo.InvariantCulture) + ")").ToList();
        var task = Task() with { AllowedTools = rules };
        var length = WindowsCommandLine.Build(Claude, AutoTaskLaunch.Arguments(task)).Length;
        var tooLong = Reject(task, Native)!;
        Assert.Equal(AutoTaskLaunchReasons.CommandTooLong, tooLong.Values!["reason"]);
        Assert.Equal(length.ToString(CultureInfo.InvariantCulture), tooLong.Values["length"]);
        Assert.Equal($"Befehlszeile zu lang ({length} Zeichen, höchstens 32 000)", tooLong.Values["error"]);
    }

    [Fact]
    public void CreateWithReason_Erfolg_ohne_Grund()
    {
        var plan = AutoTaskLaunch.CreateWithReason(Task(), Native, null, PlainParent, NoGuid, _ => true, out var rejection);
        Assert.NotNull(plan);
        Assert.Null(rejection);
    }
}
