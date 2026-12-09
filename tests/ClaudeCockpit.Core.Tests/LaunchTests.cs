// LaunchTests.cs
// Stand: 2026-12-09
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class LaunchTests
{
    private static readonly Guid FixedGuid = new("0c0c0c0c-1111-2222-3333-444444444444");

    // --- LaunchOptions ---

    [Fact]
    public void cockpit_archive_source_wird_gelesen_und_nicht_an_claude_gereicht()
    {
        var o = LaunchOptions.Parse(["--continue", "--cockpit-archive-source", @"D:\src", "-p", "x"], @"C:\x");
        Assert.Equal(@"D:\src", o.ArchiveSource);
        Assert.Equal(["--continue", "-p", "x"], o.ClaudeArgs);
        Assert.Equal(@"E:\y", LaunchOptions.Parse([@"--cockpit-archive-source=E:\y"], @"C:\x").ArchiveSource);
        Assert.Equal(@"C:\x\rel\claude", LaunchOptions.Parse(["--cockpit-archive-source", @"rel\claude"], @"C:\x").ArchiveSource);   // relativ: gegen das Arbeitsverzeichnis
        Assert.Null(LaunchOptions.Parse(["--continue"], @"C:\x").ArchiveSource);
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-archive-source"], @"C:\x"));
    }

    [Fact]
    public void Cockpit_Optionen_werden_entfernt_der_Rest_bleibt_unverändert()
    {
        var o = LaunchOptions.Parse(["--cockpit-cwd", @"F:\Meine Projekte\Mein Projekt", "--continue", "-p", "Hallo & 100%"], @"C:\x");
        Assert.Equal(@"F:\Meine Projekte\Mein Projekt", o.WorkingDirectory);
        Assert.Equal(["--continue", "-p", "Hallo & 100%"], o.ClaudeArgs);
    }

    [Fact]
    public void Cockpit_cwd_mit_Gleichheitszeichen()
    {
        var o = LaunchOptions.Parse(["--continue", @"--cockpit-cwd=C:\a b"], @"C:\x");
        Assert.Equal(@"C:\a b", o.WorkingDirectory);
        Assert.Equal(["--continue"], o.ClaudeArgs);
    }

    [Fact]
    public void Ohne_cwd_gilt_das_aktuelle_Verzeichnis()
    {
        var o = LaunchOptions.Parse(["--resume", "abc"], @"C:\x");
        Assert.Equal(@"C:\x", o.WorkingDirectory);
        Assert.Equal(["--resume", "abc"], o.ClaudeArgs);
    }

    [Fact]
    public void Relativer_cwd_wird_aufgelöst_und_der_letzte_gilt()
    {
        var o = LaunchOptions.Parse(["--cockpit-cwd", @"C:\erst", "--cockpit-cwd", @"..\b"], @"C:\x\y");
        Assert.Equal(@"C:\x\b", o.WorkingDirectory);
        Assert.Empty(o.ClaudeArgs);
    }

    [Fact]
    public void Unbekannte_Cockpit_Option_ist_ein_Fehler()
    {
        var ex = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--continue", "--cockpit-foo"], @"C:\x"));
        Assert.Contains("--cockpit-foo", ex.Message);

        var mitWert = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-foo=bar"], @"C:\x"));
        Assert.Contains("--cockpit-foo", mitWert.Message);
    }

    [Fact]
    public void Cockpit_cwd_ohne_Wert_ist_ein_Fehler()
    {
        string[][] cases = [["--cockpit-cwd"], ["--cockpit-cwd="], ["--cockpit-cwd", "--continue"], ["--cockpit-cwd", "  "]];
        foreach (var args in cases)
        {
            var ex = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(args, @"C:\x"));
            Assert.Contains("--cockpit-cwd", ex.Message);
        }
    }

    [Fact]
    public void Ungültiger_cwd_Pfad_ist_ein_Fehler()
    {
        // Path.GetFullPath wirft bei einem Null-Zeichen ArgumentException; die App fängt nur LaunchOptionsException.
        string[][] cases = [["--cockpit-cwd=a\0b"], ["--cockpit-cwd", "C:\\x\0y"]];
        foreach (var args in cases)
        {
            var ex = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(args, @"C:\x"));
            Assert.Contains("--cockpit-cwd", ex.Message);
        }
    }

    [Fact]
    public void UnregisterNotifications_wird_erkannt_und_nicht_durchgereicht()
    {
        // Schalter ohne Wert, geht nie an Claude.
        var ohne = LaunchOptions.Parse(["--continue"], @"C:\x");
        Assert.False(ohne.UnregisterNotifications);

        var o = LaunchOptions.Parse(["--continue", "--cockpit-unregister-notifications", "-p", "Hallo"], @"C:\x");
        Assert.True(o.UnregisterNotifications);
        Assert.Equal(@"C:\x", o.WorkingDirectory);
        Assert.Equal(["--continue", "-p", "Hallo"], o.ClaudeArgs);

        // Der Schalter verbraucht nie das nächste Argument; zusammen mit --cockpit-cwd gelten beide.
        var naechstes = LaunchOptions.Parse(["--cockpit-unregister-notifications", "abc", "--cockpit-cwd", @"C:\a"], @"C:\x");
        Assert.True(naechstes.UnregisterNotifications);
        Assert.Equal(@"C:\a", naechstes.WorkingDirectory);
        Assert.Equal(["abc"], naechstes.ClaudeArgs);

        // Hinter --cockpit-cwd <Pfad> gilt der Schalter ebenso.
        var dahinter = LaunchOptions.Parse(["--cockpit-cwd", @"C:\a", "--cockpit-unregister-notifications"], @"C:\x");
        Assert.True(dahinter.UnregisterNotifications);
        Assert.Equal(@"C:\a", dahinter.WorkingDirectory);
        Assert.Empty(dahinter.ClaudeArgs);

        // --cockpit-cwd nimmt den Schalter nie als Pfad: ohne Pfad ist es ein Fehler (dann startet das Cockpit normal).
        var ohnePfad = Assert.Throws<LaunchOptionsException>(
            () => LaunchOptions.Parse(["--cockpit-cwd", "--cockpit-unregister-notifications"], @"C:\x"));
        Assert.Contains("--cockpit-cwd", ohnePfad.Message);

        // Ein Wert ist ein Fehler, auch ein leerer.
        foreach (var arg in new[] { "--cockpit-unregister-notifications=1", "--cockpit-unregister-notifications=" })
        {
            var ex = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse([arg], @"C:\x"));
            Assert.Contains("--cockpit-unregister-notifications", ex.Message);
        }

        // Die Meldung bei einer unbekannten Option nennt beide bekannten.
        var unbekannt = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-foo"], @"C:\x"));
        Assert.Contains("--cockpit-cwd", unbekannt.Message);
        Assert.Contains("--cockpit-unregister-notifications", unbekannt.Message);
    }

    // --- ChildEnvironment ---

    [Fact]
    public void Umgebung_entfernt_fremde_Kennungen_und_setzt_Cockpit_Werte()
    {
        var parent = new Dictionary<string, string?>
        {
            ["Path"] = @"C:\w",
            ["term_program"] = "vscode",
            ["CLAUDE_CODE_SSE_PORT"] = "1234",
            ["TMUX"] = "x",
            ["WT_SESSION"] = "alt",
        };

        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: true, () => FixedGuid);

        Assert.False(env.ContainsKey("TERM_PROGRAM"));
        Assert.False(env.ContainsKey("term_program"));
        Assert.False(env.ContainsKey("CLAUDE_CODE_SSE_PORT"));
        Assert.False(env.ContainsKey("TMUX"));
        Assert.Equal(@"C:\w", env["PATH"]);
        Assert.Contains("Path", env.Keys);
        Assert.Equal("1", env["CLAUDE_COCKPIT"]);
        Assert.Equal("truecolor", env["COLORTERM"]);
        Assert.Equal(FixedGuid.ToString(), env["WT_SESSION"]);
    }

    [Fact]
    public void Ohne_Emulation_kein_WT_SESSION_auch_kein_geerbtes()
    {
        var parent = new Dictionary<string, string?> { ["wt_session"] = "alt", ["Path"] = @"C:\w" };

        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false,
            () => throw new InvalidOperationException("ohne Emulation wird keine GUID gebraucht"));

        Assert.False(env.ContainsKey("WT_SESSION"));
        Assert.Equal(@"C:\w", env["Path"]);
        Assert.Equal("1", env["CLAUDE_COCKPIT"]);
        Assert.Equal("truecolor", env["COLORTERM"]);
    }

    // Namen (und bei Gruppe 3 Werte) in Backticks aus der ersten Zeile „- Gruppe N,“ ab start; ohne „=“ ist der Wert null.
    private static List<(string Name, string? Value)> SpecificationGroup(string specification, int start, int group, string path)
    {
        var prefix = $"- Gruppe {group},";
        var line = specification[start..].Split('\n').Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        if (line is null)
            Assert.Fail($"Zeile „{prefix}“ nach „Entfernt geerbte Kennungen“ in Spezifikation 4.1 Schritt 7 nicht gefunden ({path}).");
        return Regex.Matches(line, "`([A-Za-z0-9_]+)(?:=([^`]*))?`")
            .Select(m => (m.Groups[1].Value, m.Groups[2].Success ? m.Groups[2].Value : (string?)null))
            .ToList();
    }

    [Fact]
    public void Start_aus_dem_PowerShell_Werkzeug_einer_Claude_Sitzung()
    {
        var parent = new Dictionary<string, string?>
        {
            ["Path"] = @"C:\w", ["CLAUDECODE"] = "1", ["CLAUDE_CODE_CHILD_SESSION"] = "1", ["CLAUDE_CODE_SESSION_ID"] = "4f1c0000-0000-0000-0000-000000000001",
            ["CLAUDE_CODE_SESSION_ATTENDED"] = "1", ["CLAUDE_PID"] = "4711", ["CLAUDE_CODE_ENTRYPOINT"] = "cli",
            ["CLAUDE_CODE_MESSAGING_SOCKET"] = @"\\.\pipe\x", ["CLAUDE_CODE_MESSAGING_TOKEN"] = "geheim",
            ["AI_AGENT"] = "claude-code_2-1-304_agent", ["GIT_EDITOR"] = "true", ["NO_COLOR"] = "1",
            ["PYTHONIOENCODING"] = "utf-8:surrogateescape", ["CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS"] = "1",
            ["WT_SESSION"] = "alt", ["WT_PROFILE_ID"] = "{p}",
        };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: true, () => FixedGuid);
        Assert.Equal(["AI_AGENT", "CLAUDE_COCKPIT", "CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS", "COLORTERM", "Path", "WT_SESSION"],
                     env.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(FixedGuid.ToString(), env["WT_SESSION"]);
    }

    [Fact]
    public void Start_aus_dem_Bash_Werkzeug_einer_Claude_Sitzung()
    {
        var parent = new Dictionary<string, string?>
        {
            ["CLAUDE_PID"] = "4711", ["CLAUDE_EFFORT"] = "xhigh", ["CLAUDE_CODE_EXECPATH"] = @"C:\x\claude.exe",
            ["GIT_EDITOR"] = "true", ["SHELL"] = "/bin/bash.exe", ["TERM"] = "xterm-256color", ["COREPACK_ENABLE_AUTO_PIN"] = "0",
        };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false, () => FixedGuid);
        Assert.Equal(["CLAUDE_COCKPIT", "COLORTERM", "COREPACK_ENABLE_AUTO_PIN"], env.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("0", env["COREPACK_ENABLE_AUTO_PIN"]);
    }

    [Fact]
    public void Ohne_Claude_Sitzung_bleiben_Werte_des_Nutzers()
    {
        var parent = new Dictionary<string, string?>
        {
            ["NO_COLOR"] = "1", ["GIT_EDITOR"] = "true", ["PYTHONIOENCODING"] = "utf-8:surrogateescape",
            ["SHELL"] = "x", ["TRACEPARENT"] = "00-ab",
        };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false, () => FixedGuid);
        foreach (var (name, value) in parent)
            Assert.Equal(value, env[name]);
        Assert.Equal(7, env.Count); // die fünf und CLAUDE_COCKPIT, COLORTERM
    }

    [Theory]
    [InlineData("NO_COLOR", "true", false)]
    [InlineData("NO_COLOR", "1", true)]
    [InlineData("GIT_EDITOR", "code --wait", false)]
    [InlineData("GIT_EDITOR", "TRUE", false)] // Wert genau (ordinal)
    [InlineData("GIT_EDITOR", "true", true)]
    [InlineData("PYTHONIOENCODING", "utf-8", false)]
    [InlineData("PYTHONIOENCODING", "utf-8:surrogateescape", true)]
    [InlineData("SHELL", "x", true)]
    [InlineData("TRACEPARENT", "y", true)]
    public void Mit_Claude_Sitzung_nur_Claudes_genauer_Wert(string name, string value, bool removed)
    {
        var parent = new Dictionary<string, string?> { ["CLAUDE_CODE_CHILD_SESSION"] = "1", [name] = value };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false, () => FixedGuid);
        Assert.False(env.ContainsKey("CLAUDE_CODE_CHILD_SESSION"));
        if (removed)
            Assert.False(env.ContainsKey(name), $"{name}={value} müsste entfernt sein.");
        else
            Assert.Equal(value, env[name]);
    }

    [Fact]
    public void Namen_ohne_Beachtung_der_Schreibweise()
    {
        var parent = new Dictionary<string, string?> { ["claude_pid"] = "1", ["no_color"] = "1", ["term"] = "dumb" };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false, () => FixedGuid);
        Assert.Equal(["CLAUDE_COCKPIT", "COLORTERM"], env.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Konfiguration_des_Nutzers_bleibt()
    {
        // Umgebungsnotiz, „Nicht entfernen“: Konfiguration des Nutzers bleibt auch beim Start aus einer Claude-Sitzung.
        var kept = new Dictionary<string, string?>
        {
            ["CLAUDE_CODE_PLUGIN_DIRS"] = @"C:\plugins", ["CLAUDE_CODE_USE_BEDROCK"] = "1",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317", ["AI_AGENT"] = "anderer",
            ["TEMP"] = @"C:\t", ["TMP"] = @"C:\t",
        };
        var parent = new Dictionary<string, string?>(kept) { ["CLAUDE_PID"] = "4711" };
        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: false, () => FixedGuid);
        foreach (var (name, value) in kept)
            Assert.Equal(value, env[name]);
        Assert.False(env.ContainsKey("CLAUDE_PID"));
    }

    [Fact]
    public void Sanitize_entfernt_nur_und_nennt_die_Namen()
    {
        var parent = new Dictionary<string, string?> { ["no_color"] = "1", ["CLAUDE_PID"] = "7", ["wt_session"] = "alt", ["Path"] = "x" };
        var result = ChildEnvironment.Sanitize(parent);
        Assert.Equal(["Path"], result.Variables.Keys);
        Assert.Equal("x", result.Variables["Path"]);
        Assert.Equal(["CLAUDE_PID", "NO_COLOR", "WT_SESSION"], result.Removed);
        Assert.False(result.Variables.ContainsKey("CLAUDE_COCKPIT"));
        Assert.False(result.Variables.ContainsKey("COLORTERM"));
    }

    [Fact]
    public void Geerbte_Cockpit_Werte_werden_ersetzt_und_leere_entfallen()
    {
        var parent = new Dictionary<string, string?>
        {
            ["colorterm"] = "24bit",
            ["claude_cockpit"] = "0",
            ["OHNE_WERT"] = null,
        };

        var env = ChildEnvironment.Build(parent, emulateWindowsTerminal: true, () => FixedGuid);

        Assert.Equal(["CLAUDE_COCKPIT", "COLORTERM", "WT_SESSION"], env.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("truecolor", env["COLORTERM"]);
        Assert.Equal("1", env["CLAUDE_COCKPIT"]);
    }

    [Fact]
    public void Umgebungsblock_ist_sortiert_und_doppelt_nullterminiert()
    {
        Assert.Equal("A=1\0b=2\0\0", ChildEnvironment.ToBlock(new Dictionary<string, string> { ["b"] = "2", ["A"] = "1" }));

        // Ohne Beachtung der Groß-/Kleinschreibung: a < B < _x (Ordinal wäre B < _x < a).
        Assert.Equal("a=1\0B=2\0_x=3\0\0",
            ChildEnvironment.ToBlock(new Dictionary<string, string> { ["_x"] = "3", ["B"] = "2", ["a"] = "1" }));

        // Ein leerer Block besteht aus zwei Null-Zeichen (aus Build kommt er nie leer).
        Assert.Equal("\0\0", ChildEnvironment.ToBlock(new Dictionary<string, string>()));
    }

    [Fact]
    public void Umgebung_des_Prozesses_wird_übernommen()
    {
        var name = "COCKPIT_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, "Wert mit ä & 100%");
        try
        {
            var env = ChildEnvironment.FromCurrentProcess();
            Assert.Equal("Wert mit ä & 100%", env[name]);
            Assert.Equal("Wert mit ä & 100%", env[name.ToLowerInvariant()]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    // --- ChildEnvironment.ForTool: Editor und git ---

    [Fact]
    public void Umgebung_für_git_ohne_geerbte_Repository_Variablen()
    {
        var parent = new Dictionary<string, string?>
        {
            ["git_dir"] = @"C:\fremd\.git", ["GIT_WORK_TREE"] = "x", ["GIT_INDEX_FILE"] = "x", ["GIT_COMMON_DIR"] = "x",
            ["GIT_OBJECT_DIRECTORY"] = "x", ["GIT_ALTERNATE_OBJECT_DIRECTORIES"] = "x", ["GIT_NAMESPACE"] = "x",
            ["GIT_TERMINAL_PROMPT"] = "1", ["GIT_LITERAL_PATHSPECS"] = "0", ["GIT_CONFIG_GLOBAL"] = @"C:\u\.gitconfig",
            ["CLAUDECODE"] = "1", ["PATH"] = @"C:\Windows",
        };
        var env = ChildEnvironment.ForTool(parent, ToolKind.Git);
        Assert.Equal([("GIT_CONFIG_GLOBAL", @"C:\u\.gitconfig"), ("GIT_LITERAL_PATHSPECS", "1"), ("GIT_TERMINAL_PROMPT", "0"), ("PATH", @"C:\Windows")],
            env.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase).Select(e => (e.Key, e.Value)));
    }

    [Fact]
    public void Umgebung_für_den_Editor_ohne_ELECTRON_RUN_AS_NODE()
    {
        var parent = new Dictionary<string, string?>
        {
            ["electron_run_as_node"] = "1", ["CLAUDE_CODE_SSE_PORT"] = "1234", ["GIT_DIR"] = "x", ["PATH"] = @"C:\Windows",
            ["WT_SESSION"] = "geerbt",
        };
        var env = ChildEnvironment.ForTool(parent, ToolKind.Editor);
        Assert.Equal(["GIT_DIR", "PATH"], env.Keys.Order(StringComparer.Ordinal));
        foreach (var never in new[] { "CLAUDE_COCKPIT", "COLORTERM", "WT_SESSION", "ELECTRON_RUN_AS_NODE" })
            Assert.False(env.ContainsKey(never), never);
    }

    [Fact]
    public void Werkzeuge_bekommen_die_Bereinigung_für_Claude()   // Sanitize, auch Gruppe 3 aus einer Claude-Sitzung
    {
        var parent = new Dictionary<string, string?>
        {
            ["CLAUDE_PID"] = "42", ["NO_COLOR"] = "1", ["GIT_EDITOR"] = "true", ["TERM_PROGRAM"] = "vscode", ["HOME"] = @"C:\u",
        };
        Assert.Equal(["HOME"], ChildEnvironment.ForTool(parent, ToolKind.Editor).Keys);
        Assert.Equal(["GIT_LITERAL_PATHSPECS", "GIT_TERMINAL_PROMPT", "HOME"],
            ChildEnvironment.ForTool(parent, ToolKind.Git).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Git_Schalter_in_eigener_Schreibweise_und_ohne_Wert_geerbt()
    {
        var parent = new Dictionary<string, string?> { ["git_terminal_prompt"] = "1", ["Git_Literal_Pathspecs"] = null };
        var env = ChildEnvironment.ForTool(parent, ToolKind.Git);
        Assert.Equal(["GIT_LITERAL_PATHSPECS", "GIT_TERMINAL_PROMPT"], env.Keys.Order(StringComparer.Ordinal));   // Schreibweise neu
        Assert.Equal("0", env["GIT_TERMINAL_PROMPT"]);
        Assert.Equal("1", env["git_literal_pathspecs"]);   // Nachschlagen ohne Beachtung der Schreibweise
    }

    [Fact]
    public void ForTool_ClaudeCli_ohne_Sitzungskennungen()   // claude agents --json, claude stop
    {
        var parent = new Dictionary<string, string?>
        {
            ["CLAUDE_JOB_DIR"] = @"C:\Users\x\.claude\jobs\e111df78", ["claude_code_session_id"] = "s-1",
            ["CLAUDE_CODE_ENTRYPOINT"] = "cli", ["WT_SESSION"] = "geerbt", ["CLAUDE_CODE_USE_BEDROCK"] = "1",
            ["CLAUDE_CONFIG_DIR"] = @"C:\u\.claude-anders", ["GIT_DIR"] = "x", ["ELECTRON_RUN_AS_NODE"] = "1",
            ["PATH"] = @"C:\Windows",
        };
        var env = ChildEnvironment.ForTool(parent, ToolKind.ClaudeCli);
        // Nur Sanitize: Sitzungs- und Terminal-Kennungen weg, Konfiguration des Nutzers und alles Übrige bleibt.
        Assert.Equal(["CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CONFIG_DIR", "ELECTRON_RUN_AS_NODE", "GIT_DIR", "PATH"],
            env.Keys.Order(StringComparer.Ordinal));
        foreach (var never in new[] { "CLAUDE_JOB_DIR", "CLAUDE_CODE_SESSION_ID", "CLAUDE_COCKPIT", "COLORTERM", "WT_SESSION",
                                      "GIT_TERMINAL_PROMPT", "GIT_LITERAL_PATHSPECS" })
            Assert.False(env.ContainsKey(never), never);
        Assert.Equal(ChildEnvironment.Sanitize(parent).Variables.OrderBy(e => e.Key, StringComparer.Ordinal),
            env.OrderBy(e => e.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void Unbekannte_Art_eines_Werkzeugs_wirft()
        => Assert.Throws<ArgumentOutOfRangeException>(() => ChildEnvironment.ForTool(new Dictionary<string, string?>(), (ToolKind)7));

    // --- ClaudeLocator: npm-Starter ---
    // Der Rückfall über cmd.exe ohne Paket-exe für den Starter aus PATH steckt in
    // MiscTests.ClaudeLocatorTests.Reihenfolge_Einstellung_PATH_Installer_npm; für den Starter aus der Einstellung
    // prüft ihn Npm_Starter_aus_der_Einstellung_ohne_Paket_exe_läuft_über_cmd.

    [Fact]
    public void Npm_Starter_wird_auf_das_claude_exe_des_Pakets_aufgelöst()
    {
        const string starter = @"C:\npm\claude.cmd";
        const string packaged = @"C:\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
        var files = new HashSet<string> { starter, packaged };

        var hit = ClaudeLocator.Find(null, @"C:\npm", null, @"C:\Windows\System32\cmd.exe", files.Contains)!;
        Assert.Equal(packaged, hit.Executable);
        Assert.Null(hit.CmdScript);
        Assert.False(hit.ViaCmd);
        Assert.Equal("PATH (npm, claude.exe)", hit.Source);

        var configured = ClaudeLocator.Find(starter, null, null, @"C:\Windows\System32\cmd.exe", files.Contains)!;
        Assert.Equal(packaged, configured.Executable);
        Assert.False(configured.ViaCmd);
        Assert.Equal("Einstellung claudePath (npm, claude.exe)", configured.Source);

        // Nur der npm-Starter claude.cmd wird aufgelöst; andere .cmd- und .bat-Dateien bleiben beim Rückfall.
        foreach (var other in new[] { @"C:\npm\claude.bat", @"C:\npm\eigener-start.cmd" })
        {
            files.Add(other);
            var viaCmd = ClaudeLocator.Find(other, null, null, @"C:\Windows\System32\cmd.exe", files.Contains)!;
            Assert.True(viaCmd.ViaCmd);
            Assert.Equal(@"C:\Windows\System32\cmd.exe", viaCmd.Executable);
            Assert.Equal(other, viaCmd.CmdScript);
            Assert.Equal("Einstellung claudePath", viaCmd.Source);
        }
    }

    [Fact]
    public void Npm_Starter_aus_der_Einstellung_ohne_Paket_exe_läuft_über_cmd()
    {
        const string starter = @"C:\npm\claude.cmd";
        var files = new HashSet<string> { starter };

        var hit = ClaudeLocator.Find(starter, null, null, @"C:\Windows\System32\cmd.exe", files.Contains)!;

        Assert.True(hit.ViaCmd);
        Assert.Equal(@"C:\Windows\System32\cmd.exe", hit.Executable);
        Assert.Equal(starter, hit.CmdScript);
        Assert.Equal("Einstellung claudePath", hit.Source);
    }

    [Fact]
    public void Npm_Starter_wird_auch_in_anderer_Schreibweise_erkannt()
    {
        // Windows unterscheidet die Schreibweise nicht; „CLAUDE.CMD“ in der Einstellung ist derselbe Starter.
        const string starter = @"C:\npm\CLAUDE.CMD";
        const string packaged = @"C:\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
        var files = new HashSet<string> { starter, packaged };

        var hit = ClaudeLocator.Find(starter, null, null, @"C:\Windows\System32\cmd.exe", files.Contains)!;

        Assert.Equal(packaged, hit.Executable);
        Assert.False(hit.ViaCmd);
        Assert.Equal("Einstellung claudePath (npm, claude.exe)", hit.Source);
    }

    [Fact]
    public void cockpit_start_setzt_Central_und_geht_nicht_an_claude()
    {
        var o = LaunchOptions.Parse(["--cockpit-start"], @"C:\x");

        Assert.True(o.Central);
        Assert.False(o.PickFolder);
        Assert.Empty(o.ClaudeArgs);
    }

    [Fact]
    public void cockpit_pick_folder_setzt_PickFolder_und_Central()
    {
        var o = LaunchOptions.Parse(["--cockpit-pick-folder"], @"C:\x");

        Assert.True(o.PickFolder);
        Assert.True(o.Central);
        Assert.Empty(o.ClaudeArgs);
    }

    [Fact]
    public void cockpit_start_mit_Claude_Argumenten_ist_ein_Fehler()
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-start", "--continue"], @"C:\x"));

    [Fact]
    public void cockpit_pick_folder_mit_Claude_Argumenten_ist_ein_Fehler()
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-pick-folder", "--continue"], @"C:\x"));

    [Fact]
    public void cockpit_start_mit_cockpit_cwd_ist_ein_Fehler()
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-start", "--cockpit-cwd", @"D:\p"], @"C:\x"));

    [Fact]
    public void cockpit_pick_folder_mit_cockpit_cwd_ist_ein_Fehler()
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse([@"--cockpit-cwd=D:\p", "--cockpit-pick-folder"], @"C:\x"));

    [Theory]
    [InlineData("--cockpit-start=1")]
    [InlineData("--cockpit-pick-folder=")]
    public void Startseiten_Schalter_haben_keinen_Wert(string arg)
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse([arg], @"C:\x"));

    [Fact]
    public void cockpit_recent_folders_wird_absolut_gelesen()
    {
        Assert.Equal(@"C:\x\r.json", LaunchOptions.Parse(["--cockpit-recent-folders", "r.json"], @"C:\x").RecentFoldersFile);
        Assert.Equal(@"D:\a\r.json", LaunchOptions.Parse([@"--cockpit-recent-folders=D:\a\r.json"], @"C:\x").RecentFoldersFile);
        Assert.Null(LaunchOptions.Parse([], @"C:\x").RecentFoldersFile);
    }

    [Fact]
    public void cockpit_from_start_ist_ein_Merker_und_geht_nie_an_Claude()
    {
        var parsed = LaunchOptions.Parse(["--cockpit-from-start", "--continue"], @"C:\x");
        Assert.True(parsed.FromStart);
        Assert.Equal(["--continue"], parsed.ClaudeArgs);
        Assert.False(LaunchOptions.Parse(["--continue"], @"C:\x").FromStart);
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-from-start=1"], @"C:\x"));
    }

    [Fact]
    public void cockpit_recent_folders_ohne_Wert_ist_ein_Fehler()
        => Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-recent-folders"], @"C:\x"));

    [Fact]
    public void cockpit_cwd_setzt_CwdGiven()
    {
        Assert.False(LaunchOptions.Parse([], @"C:\x").CwdGiven);
        Assert.True(LaunchOptions.Parse(["--cockpit-cwd", @"D:\p"], @"C:\x").CwdGiven);
    }

    [Fact]
    public void cockpit_cwd_mit_Punkt_am_Ende_wird_normalisiert()
    {
        Assert.Equal(@"C:\", LaunchOptions.Parse(["--cockpit-cwd", @"C:\."], @"C:\x").WorkingDirectory);
        Assert.Equal(@"D:\Mein Projekt", LaunchOptions.Parse(["--cockpit-cwd", @"D:\Mein Projekt\."], @"C:\x").WorkingDirectory);
    }


    private static readonly string TempRoot = Path.GetTempPath();

    private static string InTemp(params string[] parts) => Path.Combine([TempRoot, .. parts]);

    [Fact]
    public void cockpit_artifact_view_data_wird_gelesen_und_nicht_an_claude_gereicht()
    {
        var dir = InTemp("Cockpit Prüfung", "anzeige-claude");
        var o = LaunchOptions.Parse(["--continue", "--cockpit-artifact-view-data", dir, "-p", "y"], @"C:\w");
        Assert.Equal(dir, o.ArtifactViewData);
        Assert.Equal(["--continue", "-p", "y"], o.ClaudeArgs);
        Assert.Equal(dir, LaunchOptions.Parse([$"--cockpit-artifact-view-data={dir}"], @"C:\w").ArtifactViewData);
        Assert.Equal(InTemp("a"), LaunchOptions.Parse(["--cockpit-artifact-view-data", InTemp("a", "b", "..", ".")], @"C:\w").ArtifactViewData);   // normalisiert
        Assert.Null(LaunchOptions.Parse([], @"C:\w").ArtifactViewData);
        // Bei Wiederholung gilt die letzte Angabe.
        Assert.Equal(InTemp("b"),
            LaunchOptions.Parse([$"--cockpit-artifact-view-data={InTemp("a")}", "--cockpit-artifact-view-data", InTemp("b")], @"C:\w").ArtifactViewData);
    }

    [Fact]
    public void cockpit_artifact_view_data_nur_echt_unter_Temp()
    {
        // Sonst machte „abmelden und Daten löschen“ jeden Ordner zum Löschziel.
        string[] refused =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClaudeCockpit", "WebView2-claude"),
            @"F:\Archiv",
            @"C:\x",
            @"\\server\freigabe\daten",
            TempRoot,                                      // der Temp-Ordner selbst
            TempRoot.TrimEnd(Path.DirectorySeparatorChar),
            InTemp("."),
            InTemp("..", "x"),                             // …\Temp\..\x
            TempRoot.TrimEnd(Path.DirectorySeparatorChar) + "orary",   // nur gleicher Anfang des Namens
        ];
        foreach (var value in refused)
        {
            var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-artifact-view-data", value], @"C:\w"));
            Assert.Contains("--cockpit-artifact-view-data", e.Message, StringComparison.Ordinal);
            Assert.Contains("Temp-Ordner", e.Message, StringComparison.Ordinal);
        }
        // Ein Unterordner des Temp-Ordners gilt (nur der).
        Assert.Equal(InTemp("Cockpit Prüfung", "anzeige-claude"),
            LaunchOptions.Parse(["--cockpit-artifact-view-data", InTemp("Cockpit Prüfung", "anzeige-claude")], @"C:\w").ArtifactViewData);
    }

    [Theory]
    [InlineData("daten")]               // relativ: nie gegen den Arbeitsordner auflösen
    [InlineData(@".\daten")]
    [InlineData(@"\daten")]             // ohne Laufwerk
    [InlineData("C:daten")]             // Laufwerk ohne Wurzel
    [InlineData("C:")]
    public void cockpit_artifact_view_data_nur_vollstaendige_Pfade(string value)
    {
        var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-artifact-view-data", value], @"C:\w"));
        Assert.Contains("--cockpit-artifact-view-data", e.Message, StringComparison.Ordinal);
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse([$"--cockpit-artifact-view-data={value}"], @"C:\w"));
    }

    [Theory]
    [InlineData("--cockpit-artifact-view-data")]
    [InlineData("--cockpit-artifact-view-data=")]
    [InlineData("--cockpit-artifact-view-data= ")]
    public void cockpit_artifact_view_data_ohne_Wert_ist_ein_Fehler(string arg)
    {
        var e = Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse([arg], @"C:\w"));
        Assert.Contains("--cockpit-artifact-view-data", e.Message, StringComparison.Ordinal);
        // Das nächste Argument mit „--“ ist kein Wert (wie bei den übrigen Optionen).
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-artifact-view-data", "--continue"], @"C:\w"));
        Assert.Throws<LaunchOptionsException>(() => LaunchOptions.Parse(["--cockpit-artifact-view-data", "C:\\a\0b"], @"C:\w"));
    }
}
