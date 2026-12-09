// TeammateLaunchLineTests.cs – Tests der Zerlegung der Startzeile eines Teammates
// Zweck: Claude Code 2.1.325 startet einen Teammate im externen tmux-Modus über „respawn-pane -k -t %N -- '<zeile>'“. TeammateLaunchLine zerlegt die Zeile nach
//        POSIX-Quoting in Arbeitsordner, Zuweisungen, Programm und Argumente; jede andere Form ist „nicht erkannt“ mit
//        Grund, nie geraten. Dazu die Umgebung des Teammates (NAME='' entfernt, TMUX/TMUX_PANE nie) und die Formen fürs
//        Protokoll (keine Werte geheimer Variablen, nie der Wert von --lead-verify-key).
// Stand: 2026-11-15
using ClaudeCockpit.Core.Teammates;

namespace ClaudeCockpit.Core.Tests;

public sealed class TeammateLaunchLineTests
{
    private const string WorkDir = @"C:\Users\u\AppData\Local\Temp\Cockpit Prüfung\e1\arbeit";
    private const string ClaudeExe = @"C:\Users\u\AppData\Roaming\npm\node_modules\@anthropic-ai\claude-code\bin\claude.exe";
    private const string SessionFile = @"C:\Users\u\AppData\Local\ClaudeCockpit\sessions\4711\settings.json";

    /// <summary>Zeile in der Form aus Abschnitt 4 der Notiz (Quoting wie Claudes Qr: Windows-Pfade in '…').</summary>
    private static readonly string TypicalLine =
        $"cd '{WorkDir}' && env CLAUDECODE=1 CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS=1 CLAUDE_CODE_TASK_LIST_ID=e1-team " +
        "ANTHROPIC_PROFILE='' CLAUDE_CODE_USER_DELEGATED_SESSION='geheim e1 wert' CLAUDE_CODE_EVEN_MORE_DANGEROUSLY_SKIP_PERMISSIONS= " +
        $"'{ClaudeExe}' --agent-id alpha@e1-team --agent-name alpha --team-name e1-team --agent-color blue " +
        "--parent-session-id 0b6f2c1e-1111-2222-3333-444455556666 --lead-verify-key 1763200000.geheimschluessel " +
        $"--settings '{SessionFile}' --setting-sources=user,project --model haiku";

    private static TeammateLaunchLine Recognized(string line)
    {
        var result = TeammateLaunchLine.Parse(line);
        Assert.True(result.Recognized, result.Reason);
        Assert.Null(result.Reason);
        return result.Line!;
    }

    private static string NotRecognized(string? line)
    {
        var result = TeammateLaunchLine.Parse(line);
        Assert.False(result.Recognized);
        Assert.Null(result.Line);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
        return result.Reason!;
    }

    [Fact]
    public void Typische_Zeile_wird_in_Ordner_Zuweisungen_Programm_und_Argumente_zerlegt()
    {
        var line = Recognized(TypicalLine);
        Assert.Equal(WorkDir, line.WorkingDirectory);
        Assert.Equal(
            [
                new LaunchAssignment("CLAUDECODE", "1"),
                new LaunchAssignment("CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS", "1"),
                new LaunchAssignment("CLAUDE_CODE_TASK_LIST_ID", "e1-team"),
                new LaunchAssignment("ANTHROPIC_PROFILE", ""),
                new LaunchAssignment("CLAUDE_CODE_USER_DELEGATED_SESSION", "geheim e1 wert"),
                new LaunchAssignment("CLAUDE_CODE_EVEN_MORE_DANGEROUSLY_SKIP_PERMISSIONS", ""),
            ],
            line.Assignments);
        Assert.Equal(ClaudeExe, line.Program);
        Assert.Equal(
            [
                "--agent-id", "alpha@e1-team", "--agent-name", "alpha", "--team-name", "e1-team", "--agent-color", "blue",
                "--parent-session-id", "0b6f2c1e-1111-2222-3333-444455556666", "--lead-verify-key", "1763200000.geheimschluessel",
                "--settings", SessionFile, "--setting-sources=user,project", "--model", "haiku",
            ],
            line.Arguments);
    }

    [Fact]
    public void Optionen_mit_Wert_getrennt_oder_mit_Gleichheitszeichen()
    {
        var line = Recognized(TypicalLine);
        Assert.Equal("alpha", line.OptionValue("--agent-name"));
        Assert.Equal("alpha@e1-team", line.OptionValue("--agent-id"));
        Assert.Equal(SessionFile, line.OptionValue("--settings"));
        Assert.Equal("user,project", line.OptionValue("--setting-sources"));
        Assert.Null(line.OptionValue("--effort"));
        Assert.True(line.HasOption("--setting-sources"));
        Assert.True(line.HasOption("--model"));
        Assert.False(line.HasOption("--plan-mode-required"));
        Assert.False(line.HasOption("--agent"));   // nur ganze Namen, kein Präfix von --agent-id
    }

    [Fact]
    public void Wert_mit_Minus_als_name_gleich_wert_in_Anfuehrungszeichen()
    {
        // Qr/rJ: beginnt der Wert mit „-“ oder sieht er wie eine URL aus, schreibt Claude --name='wert'.
        var line = Recognized($"cd '{WorkDir}' && env '{ClaudeExe}' --disallowed-tools='-Bash' --plugin-url='https://example.org/p'");
        Assert.Equal(["--disallowed-tools=-Bash", "--plugin-url=https://example.org/p"], line.Arguments);
        Assert.Equal("-Bash", line.OptionValue("--disallowed-tools"));
    }

    [Fact]
    public void Einfaches_Anfuehrungszeichen_im_Argument_als_Folge_mit_doppelten()
    {
        var line = Recognized($"cd '{WorkDir}' && env '{ClaudeExe}' --agent-name 'o'\"'\"'brien' 'a'\"'\"''\"'\"'b'");
        Assert.Equal(["--agent-name", "o'brien", "a''b"], line.Arguments);
    }

    [Fact]
    public void Doppelte_Anfuehrungszeichen_mit_Backslash()
    {
        // In "…" nimmt \ nur vor $ ` " \ das Zeichen; sonst bleibt \ stehen (Windows-Pfad in "…" bleibt heil).
        var line = Recognized("cd \"C:\\Temp\\Cockpit Prüfung\" && env \"C:\\Programme\\claude.exe\" \"a\\\"b\\\\c\\d\" \"\\$x\" \"\\`y\"");
        Assert.Equal(@"C:\Temp\Cockpit Prüfung", line.WorkingDirectory);
        Assert.Equal(@"C:\Programme\claude.exe", line.Program);
        Assert.Equal(["a\"b\\c\\d", "$x", "`y"], line.Arguments);
    }

    [Fact]
    public void Leere_Argumente_Tabulator_und_Leerraum_am_Rand()
    {
        var line = Recognized($"  cd\t'{WorkDir}'\t&&\tenv\tA=1\t'{ClaudeExe}' '' --x ''  ");
        Assert.Equal([new LaunchAssignment("A", "1")], line.Assignments);
        Assert.Equal(["", "--x", ""], line.Arguments);
    }

    [Fact]
    public void Env_ohne_Zuweisungen_und_Operator_ohne_Leerzeichen()
    {
        var line = Recognized($"cd '{WorkDir}'&&env '{ClaudeExe}'");
        Assert.Empty(line.Assignments);
        Assert.Empty(line.Arguments);
        Assert.Equal(ClaudeExe, line.Program);
    }

    [Fact]
    public void Zuweisung_mit_Anfuehrungszeichen_im_Wert_und_Gleichheitszeichen()
    {
        var line = Recognized($"cd '{WorkDir}' && env NO_PROXY='localhost,127.0.0.1' X=a=b 'Y'=\"z z\" '{ClaudeExe}'");
        Assert.Equal(
            [new LaunchAssignment("NO_PROXY", "localhost,127.0.0.1"), new LaunchAssignment("X", "a=b"), new LaunchAssignment("Y", "z z")],
            line.Assignments);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("'C:\\claude.exe' --agent-id a")]                                         // ohne cd
    [InlineData("cd 'C:\\x' && 'C:\\claude.exe' --agent-id a")]                            // ohne env
    [InlineData("A=1 'C:\\claude.exe'")]                                                  // Zuweisung ohne env
    [InlineData("cd 'C:\\x' && env A=1")]                                                 // kein Programm
    [InlineData("cd 'C:\\x' && env A=1 ''")]                                              // leeres Programm
    [InlineData("cd && env 'C:\\claude.exe'")]                                            // cd ohne Ordner
    [InlineData("cd '' && env 'C:\\claude.exe'")]                                         // leerer Ordner
    [InlineData("cd 'C:\\x' 'C:\\y' && env 'C:\\claude.exe'")]                            // zwei Ordner
    [InlineData("cd -P 'C:\\x' && env 'C:\\claude.exe'")]                                 // cd-Option
    [InlineData("cd 'C:\\x' && env -i 'C:\\claude.exe'")]                                 // env-Option
    [InlineData("cd 'C:\\x' && env -u A 'C:\\claude.exe'")]                               // env-Option
    [InlineData("cd 'C:\\x' && env 1A=x 'C:\\claude.exe'")]                               // ungültiger Name
    [InlineData("cd 'C:\\x' && env =x 'C:\\claude.exe'")]                                 // leerer Name
    [InlineData("cd 'C:\\x' && env TMUX=/tmp/x 'C:\\claude.exe'")]                        // TMUX nie
    [InlineData("cd 'C:\\x' && env tmux_pane=%1 'C:\\claude.exe'")]                       // TMUX_PANE nie (Schreibweise egal)
    [InlineData("cd 'C:\\x'; env 'C:\\claude.exe'")]                                      // ;
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' | more")]                             // |
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' && echo")]                            // zweites &&
    [InlineData("cd 'C:\\x' & env 'C:\\claude.exe'")]                                     // einzelnes &
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' > out")]                              // Umleitung
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' $(whoami)")]                          // Ersetzung
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' `whoami`")]                           // Ersetzung
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' \"$HOME\"")]                          // Ersetzung in "…"
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' \"`id`\"")]                           // Ersetzung in "…"
    [InlineData("sh -c 'cd C:/x && env C:/claude.exe'")]                                  // Zeile in sh -c
    [InlineData("cd 'C:\\x && env 'C:\\claude.exe'")]                                     // ' ohne Ende (Rest ist Text)
    [InlineData("cd 'C:\\x' && env \"C:\\claude.exe")]                                    // " ohne Ende
    [InlineData("cd C:\\x && env 'C:\\claude.exe'")]                                      // \ außerhalb von Anführungszeichen
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' --name Prüfung")]                     // Nicht-ASCII ohne Anführungszeichen
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' ~/x")]                                // ~
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' *.txt")]                              // Muster
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' # Kommentar")]                        // #
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe'\n--x")]                               // Zeilenende
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' 'a\u0007b'")]                         // Steuerzeichen in '…'
    [InlineData("&& cd 'C:\\x' && env 'C:\\claude.exe'")]                                 // Operator am Anfang
    public void Andere_Formen_sind_nicht_erkannt(string? line)
        => NotRecognized(line);

    [Fact]
    public void Das_Programm_bewertet_der_Aufrufer()
    {
        // „env sh -c …“ hat die Form (env startet das Programm sh); ob nur claude.exe starten darf, entscheidet der
        // Aufrufer (Ersatz: nur …\claude.exe). Die Zerlegung gibt das Programm wörtlich zurück.
        var line = Recognized("cd 'C:\\x' && env sh -c 'C:\\claude.exe'");
        Assert.Equal("sh", line.Program);
        Assert.Equal(["-c", @"C:\claude.exe"], line.Arguments);
    }

    [Theory]
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' 'a", "einfaches Anführungszeichen")]
    [InlineData("cd 'C:\\x'; env 'C:\\claude.exe'", "„;“")]
    [InlineData("cd 'C:\\x' && env 'C:\\claude.exe' \"$x\"", "Ersetzung")]
    [InlineData("cd 'C:\\x' && env TMUX=1 'C:\\claude.exe'", "TMUX")]
    [InlineData("cd 'C:\\x' && env -i 'C:\\claude.exe'", "env-Option")]
    [InlineData("'C:\\claude.exe'", "cd")]
    public void Grund_nennt_die_Stelle(string line, string part)
        => Assert.Contains(part, NotRecognized(line), StringComparison.Ordinal);

    [Fact]
    public void Umgebung_geerbt_plus_Zuweisungen_leere_entfernen_TMUX_nie()
    {
        var line = Recognized(
            $"cd '{WorkDir}' && env CLAUDECODE=1 path='C:\\neu' HTTPS_PROXY='' B=2 B=3 '{ClaudeExe}'");
        var inherited = new Dictionary<string, string>
        {
            ["PATH"] = @"C:\alt",
            ["HTTPS_PROXY"] = "http://proxy:8080",
            ["TMUX"] = "/tmp/tmux-1000/default,1,0",
            ["tmux_pane"] = "%3",
            ["USERPROFILE"] = @"C:\Users\u",
        };
        var env = line.BuildEnvironment(inherited);
        Assert.Equal(@"C:\neu", env["PATH"]);               // Schreibweise egal (Windows)
        Assert.False(env.ContainsKey("HTTPS_PROXY"));       // NAME='' entfernt
        Assert.False(env.ContainsKey("TMUX"));
        Assert.False(env.ContainsKey("TMUX_PANE"));
        Assert.Equal("1", env["CLAUDECODE"]);
        Assert.Equal("3", env["B"]);                        // spätere Zuweisung gewinnt
        Assert.Equal(@"C:\Users\u", env["userprofile"]);
        Assert.Equal(4, env.Count);
    }

    [Fact]
    public void Protokollform_der_Zuweisungen_zeigt_nur_Werte_der_festen_Liste()
    {
        var line = Recognized(TypicalLine);
        Assert.Equal(
            [
                "CLAUDECODE=1",
                "CLAUDE_CODE_EXPERIMENTAL_AGENT_TEAMS=1",
                "CLAUDE_CODE_TASK_LIST_ID=e1-team",
                "ANTHROPIC_PROFILE=''",
                "CLAUDE_CODE_USER_DELEGATED_SESSION=<14 Zeichen>",
                "CLAUDE_CODE_EVEN_MORE_DANGEROUSLY_SKIP_PERMISSIONS=''",
            ],
            line.AssignmentsForLog());
    }

    [Fact]
    public void Protokollform_der_Argumente_verbirgt_den_Schluessel_des_Leads()
    {
        var line = Recognized($"cd '{WorkDir}' && env '{ClaudeExe}' --agent-name alpha --lead-verify-key 17.abc --lead-verify-key=17.xyz --mcp-config '{{\"k\":1}}'");
        var logged = line.ArgumentsForLog();
        Assert.Equal(["--agent-name", "alpha", "--lead-verify-key", "<6 Zeichen>", "--lead-verify-key=<6 Zeichen>", "--mcp-config", "<7 Zeichen>"], logged);
    }

    [Fact]
    public void Text_fuers_Protokoll_ohne_geheime_Werte()
    {
        var text = TeammateLaunchLine.RedactForLog(TypicalLine);
        Assert.DoesNotContain("geheim", text, StringComparison.Ordinal);
        Assert.DoesNotContain("geheimschluessel", text, StringComparison.Ordinal);
        Assert.Contains("CLAUDECODE=1", text, StringComparison.Ordinal);
        Assert.Contains("CLAUDE_CODE_TASK_LIST_ID=e1-team", text, StringComparison.Ordinal);
        Assert.Contains("ANTHROPIC_PROFILE=''", text, StringComparison.Ordinal);
        Assert.Contains("CLAUDE_CODE_USER_DELEGATED_SESSION=<", text, StringComparison.Ordinal);
        Assert.Contains("--lead-verify-key <", text, StringComparison.Ordinal);
        Assert.Contains($"--settings '{SessionFile}'", text, StringComparison.Ordinal);
        Assert.Contains("--setting-sources=user,project", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bg=default,fg=red", "bg=default,fg=red")]                                   // Optionswerte von set-option bleiben
    [InlineData("#[fg=red,bold] #{pane_title} #[default]", "#[fg=red,bold] #{pane_title} #[default]")]
    [InlineData("ANTHROPIC_API_KEY=sk-ant-123 x", "ANTHROPIC_API_KEY=<10 Zeichen> x")]
    [InlineData("https_proxy='http://u:p@h' x", "https_proxy=<14 Zeichen> x")]              // klein, aber Proxy (Länge wie im Text)
    [InlineData("ANTHROPIC_PROFILE=\"\" B=''", "ANTHROPIC_PROFILE=\"\" B=''")]               // leer bleibt sichtbar
    [InlineData("A_B='x'\"'\"'y' z", "A_B=<9 Zeichen> z")]
    [InlineData("EMPTY= next", "EMPTY= next")]
    [InlineData("--lead-verify-key=1.2", "--lead-verify-key=<3 Zeichen>")]
    [InlineData("kaputt 'ohne Ende SECRET_TOKEN=abc", "kaputt 'ohne Ende SECRET_TOKEN=<3 Zeichen>")]
    public void Text_fuers_Protokoll_Einzelfaelle(string text, string expected)
        => Assert.Equal(expected, TeammateLaunchLine.RedactForLog(text));
}
