// AutoTaskCommandParserTests.cs – Zerlegung abgelehnter Bash- und PowerShell-Befehle (AutoTaskCommandParser)
// Stand: 2026-12-02
using ClaudeCockpit.Core.AutoTasks;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskCommandParserTests
{
    /// <summary>Befehl, Regeln ohne Werkzeugnamen, Ordnerwechsel, Ziele.</summary>
    public static TheoryData<string, string[], bool, string[]> BashCases => new()
    {
        { "cd sub && mkdir neu", ["mkdir *"], true, ["sub"] },
        { "cd \"/c/Users/x/sub\" && pwd && ls -la && git rev-parse --show-toplevel",
            ["pwd *", "ls *", "git *"], true, ["/c/Users/x/sub"] },
        { "mkdir sub/n2 && mkdir sub/n3", ["mkdir *"], false, [] },
        { "npm run build && npx tsc", ["npm *", "npx *"], false, [] },
        { "git status | head -5", ["git *", "head *"], false, [] },
        { "npm test 2>&1 | tee log.txt", ["npm *", "tee *"], false, [] },
        { "npm test &> log.txt; echo fertig >&2", ["npm *", "echo *"], false, [] },
        { "sleep 1 & echo x", ["sleep *", "echo *"], false, [] },
        { "git commit -m \"fix: a && b; c\"", ["git *"], false, [] },
        { "echo a \\&\\& cd b", ["echo *"], false, [] },
        { "ls # && cd x", ["ls *"], false, [] },
        { "echo 'cd x; y'", ["echo *"], false, [] },
        { "cd sub\nmkdir neu", ["mkdir *"], true, ["sub"] },
        { "(cd sub && make)", [], true, ["sub"] },
        { "echo $(cd sub; pwd)", [], true, ["sub"] },
        { "{ cd sub; make; }", [], true, ["sub"] },
        { "for d in a b; do cd $d; make; done", [], true, [] },
        { "if [ -d sub ]; then cd sub; fi", [], true, ["sub"] },
        { "cat <<EOF\ncd x\nEOF", [], false, [] },
        { "cd", [], true, [] },
        { "cd -- \"my dir\" && ls", ["ls *"], true, ["my dir"] },
        { "pushd sub; make; popd", ["make *"], true, ["sub"] },
        { "timeout 60 npm test", ["npm *"], false, [] },
        { "timeout -s KILL --preserve-status 30s npm test", ["npm *"], false, [] },
        { "nohup nice -n 10 ./run.sh --fast", ["./run.sh *"], false, [] },
        { "stdbuf -oL python x.py | xargs rm", ["python *", "rm *"], false, [] },
        { "xargs -n1 rm", ["xargs *"], false, [] },
        { "time -p make", ["make *"], false, [] },
        { "command -v git", [], false, [] },
        { "FOO=1 npm test && npm run lint", ["npm *"], false, [] },
        { "\"$HOME/bin/x\" --y", [], false, [] },
        { "cd ~ && ls", ["ls *"], true, [] },
        { "cd $DIR && ls", ["ls *"], true, [] },
        { "CD sub && x", ["CD *", "x *"], false, [] },
    };

    /// <summary>Befehl, Regeln ohne Werkzeugnamen, Ordnerwechsel, Ziele.</summary>
    public static TheoryData<string, string[], bool, string[]> PowerShellCases => new()
    {
        { "Set-Location sub; New-Item -ItemType Directory neu", ["New-Item *"], true, ["sub"] },
        { "set-location -Path \"C:\\x y\"; Get-ChildItem", ["Get-ChildItem *"], true, ["C:\\x y"] },
        { "sl sub; dir", ["dir *"], true, ["sub"] },
        { "Push-Location sub; npm test; Pop-Location", ["npm *"], true, ["sub"] },
        { "Write-Output \"a; cd b\"", ["Write-Output *"], false, [] },
        { "Write-Output 'it''s; cd b'", ["Write-Output *"], false, [] },
        { "Write-Output a`;cd b", ["Write-Output *"], false, [] },
        { "Get-Process # ; cd x", ["Get-Process *"], false, [] },
        { "CD sub; x", ["x *"], true, ["sub"] },
        { "Get-ChildItem | Select-Object Name", ["Get-ChildItem *", "Select-Object *"], false, [] },
        { "git status && git log", ["git *"], false, [] },
        { "& \"C:\\tools\\x.exe\" -a", [], false, [] },
        { "$sub = 'C:\\x'; if (-not (Test-Path -LiteralPath $sub)) { exit 1 }; New-Item -Path (Join-Path $sub 'b')",
            [], false, [] },
        { "Get-ChildItem | ForEach-Object { Set-Location $_ }", ["Get-ChildItem *"], true, [] },
        { "<# cd x #> Get-Date", ["Get-Date *"], false, [] },
        { "Set-Location -LiteralPath 'C:\\a b'; git -C . status", ["git *"], true, ["C:\\a b"] },
    };

    public static TheoryData<string, string[], bool, string[]> BashExtraCases => new()
    {
        // Here-Doc in $( ) wie in Claudes Commits: keine Regeln, der Körper ist kein Befehl.
        { "git commit -m \"$(cat <<'EOF'\nfix; cd x\nEOF\n)\" && git push", [], false, [] },
        // Here-String <<< zählt wie ein Here-Doc (keine Regeln), hat aber keinen Körper.
        { "cat <<< \"cd x\" && ls", [], false, [] },
        // ; und & am Ende schließen ab, sie sind kein offener Operator.
        { "ls;", ["ls *"], false, [] },
        { "sleep 1 &", ["sleep *"], false, [] },
        // if, elif, while, until vorn überspringt die Suche nach Ordnerwechseln wie then, else, do, !.
        { "if cd sub; then make; fi", [], true, ["sub"] },
        { "while ! cd sub; do sleep 1; done", [], true, ["sub"] },
        // case: „)“ nach einem Muster schließt keine Klammer.
        { "case $1 in a) cd x;; b) ls;; esac", [], true, ["x"] },
        // Umleitungen sind kein Ziel; ein Teil, der mit einer Umleitung beginnt, bekommt keine Regel.
        { "cd sub 2>/dev/null && ls", ["ls *"], true, ["sub"] },
        { "cd &>/dev/null sub && ls", ["ls *"], true, ["sub"] },   // &> mitten im Befehl teilt nicht
        { ">log.txt echo hi", [], false, [] },
        // {} und {a,b} sind keine Gruppe, \; kein Trennzeichen.
        { "find . -name x -exec rm {} \\; && ls", ["find *", "ls *"], false, [] },
        { "echo {a,b} && ls", ["echo *", "ls *"], false, [] },
        { "function f { cd x; }", [], true, ["x"] },
        // Ein Stern im Befehlswort würde die Regel zum Muster machen: keine Regel.
        { "./build*.sh --x", [], false, [] },
        // $(( )) ist Rechnen: << darin ist kein Here-Doc.
        { "echo $((1 << 2))\nls", ["ls *"], false, [] },
        { "cd \"$(git rev-parse --show-toplevel)\" && ls", ["ls *"], true, [] },
        // Wrapper und Zuweisungen vor einem Ordnerwechsel.
        { "command cd sub && ls", ["ls *"], true, ["sub"] },
        { "FOO=1 cd sub", [], true, ["sub"] },
        // Ziele ohne Doppel, ohne Anführungszeichen.
        { "cd 'a b' && cd \"a b\" && cd a\\ b", [], true, ["a b"] },
        { "cd \\$HOME", [], true, [] },
        { "cd \r\nls\r\n", ["ls *"], true, [] },
    };

    public static TheoryData<string, string[], bool, string[]> PowerShellExtraCases => new()
    {
        // Here-String: Inhalt ist Text, kein Befehl.
        { "git commit -m @'\nfix; cd x\n'@; git push", ["git *"], false, [] },
        // if( ohne Leerzeichen ist ein Steuerwort.
        { "if(Test-Path x){ Set-Location x }", [], true, ["x"] },
        // Gleiche Regeln ohne Groß-/Kleinschreibung nur einmal (die erste Schreibweise).
        { "Git status; git log", ["Git *"], false, [] },
        { "Set-Location -Path:C:\\x; ls", ["ls *"], true, ["C:\\x"] },
        { "Set-Location sub 2>$null; ls", ["ls *"], true, ["sub"] },
        { "cd $env:TEMP; ls", ["ls *"], true, [] },
        { "Write-Output \"$(Set-Location x)\"", [], true, ["x"] },
        { ". .\\x.ps1; ls", ["ls *"], false, [] },
        { "Get-Date; ", ["Get-Date *"], false, [] },
        { "Get-ChildItem |\n  Select-Object Name", ["Get-ChildItem *", "Select-Object *"], false, [] },
    };

    [Theory]
    [MemberData(nameof(BashCases))]
    public void Bash_Regeln_und_Ordnerwechsel(string command, string[] rules, bool folder, string[] targets) =>
        AssertAnalysis(AutoTaskShell.Bash, "Bash", command, rules, folder, targets);

    [Theory]
    [MemberData(nameof(PowerShellCases))]
    public void PowerShell_Regeln_und_Ordnerwechsel(string command, string[] rules, bool folder, string[] targets) =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", command, rules, folder, targets);

    [Theory]
    [MemberData(nameof(BashExtraCases))]
    public void Bash_weitere_Faelle(string command, string[] rules, bool folder, string[] targets) =>
        AssertAnalysis(AutoTaskShell.Bash, "Bash", command, rules, folder, targets);

    [Theory]
    [MemberData(nameof(PowerShellExtraCases))]
    public void PowerShell_weitere_Faelle(string command, string[] rules, bool folder, string[] targets) =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", command, rules, folder, targets);

    [Fact]
    public void Nicht_zerlegbar_offenes_Anfuehrungszeichen()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "echo \"x");
        Assert.Equal(["Bash(echo *)"], result.Rules);
        Assert.False(result.FolderChange);
        Assert.Empty(result.FolderTargets);
        Assert.False(result.Parsed);
    }

    [Fact]
    public void Nicht_zerlegbar_Operator_am_Ende()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "npm test &&");
        Assert.Equal(["Bash(npm *)"], result.Rules);
        Assert.False(result.FolderChange);
        Assert.False(result.Parsed);
    }

    [Fact]
    public void Nicht_zerlegbar_cd_vorn()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "cd sub &&");
        Assert.Empty(result.Rules);
        Assert.True(result.FolderChange);
        Assert.Empty(result.FolderTargets);
        Assert.False(result.Parsed);
    }

    [Fact]
    public void Nicht_zerlegbar_weitere_Faelle()
    {
        // Backslash am Ende, offener Backtick, | am Ende, offener Blockkommentar: das erste Wort wie bisher.
        AssertUnparsed(AutoTaskShell.Bash, "ls \\", ["Bash(ls *)"], folder: false);
        AssertUnparsed(AutoTaskShell.Bash, "echo `cd x", ["Bash(echo *)"], folder: false);
        AssertUnparsed(AutoTaskShell.PowerShell, "Get-Date |", ["PowerShell(Get-Date *)"], folder: false);
        AssertUnparsed(AutoTaskShell.PowerShell, "Get-Date <# offen", ["PowerShell(Get-Date *)"], folder: false);
        // Ein maskiertes oder in Anführungszeichen gesetztes cd vorn bleibt ein Ordnerwechsel ohne Regel.
        AssertUnparsed(AutoTaskShell.Bash, "\\cd sub &&", [], folder: true);
        AssertUnparsed(AutoTaskShell.PowerShell, "'Set-Location' sub |", [], folder: true);
    }

    [Fact]
    public void Zu_lang()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "ls " + new string('a', 10_000));
        Assert.False(result.Parsed);
        Assert.Equal(["Bash(ls *)"], result.Rules);

        // Genau MaxCommandChars Zeichen werden noch zerlegt.
        var exact = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "ls " + new string('a', AutoTaskCommandParser.MaxCommandChars - 3));
        Assert.True(exact.Parsed);
        Assert.Equal(["Bash(ls *)"], exact.Rules);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Leer_oder_Leerraum(string command)
    {
        foreach (var shell in new[] { AutoTaskShell.Bash, AutoTaskShell.PowerShell })
        {
            var result = AutoTaskCommandParser.Analyze(shell, command);
            Assert.Empty(result.Rules);
            Assert.False(result.FolderChange);
            Assert.Empty(result.FolderTargets);
            Assert.True(result.Parsed);
        }
    }

    [Fact]
    public void IsFolderChange_PowerShell_ohne_Gross_klein()
    {
        Assert.True(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.PowerShell, "SET-LOCATION"));
        Assert.True(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.PowerShell, "Pushd"));
        Assert.True(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.PowerShell, "chdir"));
        Assert.False(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.Bash, "CD"));
        Assert.True(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.Bash, "popd"));
        Assert.False(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.Bash, "chdir"));
    }

    [Theory]
    [InlineData("\"\"\"((((")]
    [InlineData("\0\u001b[31m")]
    [InlineData("$(((((((((((((((((((((")]
    public void Wirft_nie(string command)
    {
        foreach (var shell in new[] { AutoTaskShell.Bash, AutoTaskShell.PowerShell })
        {
            Assert.NotNull(AutoTaskCommandParser.Analyze(shell, command));
            Assert.NotNull(AutoTaskCommandParser.Analyze(shell, "$(" + new string('(', 5000)));
        }
    }

    [Fact]
    public void Steuerzeichen_im_Befehlswort_ergeben_keine_Regel()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "\0\u001b[31m && ls");
        Assert.True(result.Parsed);
        Assert.Equal(["Bash(ls *)"], result.Rules);
    }

    [Theory]
    [InlineData(64, true)]
    [InlineData(65, false)]
    public void Tiefe_bis_64_durchsucht_darueber_nicht(int depth, bool folder)
    {
        var command = new string('(', depth) + "cd x" + new string(')', depth) + " && ls";
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, command);
        Assert.True(result.Parsed);
        Assert.Equal(["Bash(ls *)"], result.Rules);
        Assert.Equal(folder, result.FolderChange);
    }

    [Fact]
    public void Null_wirft_ArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, null!));
    }


    [Theory]
    [InlineData("Write-Output \u201Cx; Set-Location y\u201D")]
    [InlineData("Write-Output \u2018a; cd b\u2019")]
    [InlineData("Write-Output \u201Ex; cd y\u201C")]
    [InlineData("Write-Output \u201Ax; cd y\u201B")]
    public void K1_typografische_Anfuehrungszeichen_in_PowerShell(string command) =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", command, ["Write-Output *"], false, []);

    [Fact]
    public void K1_verdoppeltes_typografisches_Zeichen_ist_maskiert()
    {
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", "Write-Output \u2018a\u2019\u2019; cd b\u2019 && ls",
            ["Write-Output *", "ls *"], false, []);
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", "Write-Output \u201Ca\u201D\u201D; cd b\u201D; ls",
            ["Write-Output *", "ls *"], false, []);
    }

    [Theory]
    [InlineData("cd.. ; ls", new[] { "ls *" }, new string[0])]
    [InlineData("cd\\ ; ls", new[] { "ls *" }, new string[0])]
    [InlineData("Microsoft.PowerShell.Management\\Set-Location x", new string[0], new[] { "x" })]
    [InlineData("microsoft.powershell.management\\SL x; ls", new[] { "ls *" }, new[] { "x" })]
    public void K2_cd_Punkte_und_Modulpraefix_sind_Ordnerwechsel(string command, string[] rules, string[] targets) =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", command, rules, true, targets);

    [Fact]
    public void K2_Modulpraefix_nur_bei_Modulnamen()
    {
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", "C:\\tools\\sl x", ["C:\\tools\\sl *"], false, []);
        Assert.False(AutoTaskCommandParser.IsFolderChange(AutoTaskShell.Bash, "cd.."));
    }

    [Theory]
    [InlineData("Get-Date; Write-Output \"x")]
    [InlineData("& \"C:\\x.exe")]
    public void K3_Rueckfall_prueft_das_Befehlswort(string command) =>
        AssertUnparsed(AutoTaskShell.PowerShell, command, [], folder: false);

    [Fact]
    public void K3_Rueckfall_Klammer_vorn()
    {
        AssertUnparsed(AutoTaskShell.Bash, "(cd sub && make", [], folder: true);
        AssertUnparsed(AutoTaskShell.Bash, "(cd sub; make", [], folder: true);
        AssertUnparsed(AutoTaskShell.Bash, "npm test &&", ["Bash(npm *)"], folder: false);
    }

    [Fact]
    public void K4_Pipe_am_Zeilenanfang_setzt_die_Pipeline_fort() =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", "Get-ChildItem\n  | Select-Object Name\nSet-Location x",
            ["Get-ChildItem *", "Select-Object *"], true, ["x"]);

    [Fact]
    public void K5_Klammer_nur_an_Befehlsstelle() =>
        AssertAnalysis(AutoTaskShell.Bash, "Bash", "echo { a } && cd x", ["echo *"], true, ["x"]);

    [Fact]
    public void K5_Gruppe_an_Befehlsstelle_bleibt_Gruppe() =>
        AssertAnalysis(AutoTaskShell.Bash, "Bash", "{ cd x; } && ls", ["ls *"], true, ["x"]);

    [Fact]
    public void K6_Arithmetik_ist_kein_Here_Doc() =>
        AssertAnalysis(AutoTaskShell.Bash, "Bash", "(( n = 1<<2 ))\ncd x && ls", ["ls *"], true, ["x"]);

    [Theory]
    [InlineData("& cd sub")]
    [InlineData(". Set-Location sub")]
    public void K7_Aufrufoperator_vor_Ordnerwechsel(string command) =>
        AssertAnalysis(AutoTaskShell.PowerShell, "PowerShell", command, [], true, ["sub"]);

    [Fact]
    public void R1_4_Rueckfall_ueberspringt_die_offene_Klammer() =>
        AssertUnparsed(AutoTaskShell.Bash, "{ cd sub && make", [], true);

    [Theory]
    [InlineData("{ Set-Location x; Get-Date")]
    [InlineData("( Set-Location x; Get-Date")]
    public void R1_4_PowerShell_Rueckfall_ohne_Regel_mit_Ordnerwechsel(string command) =>
        AssertUnparsed(AutoTaskShell.PowerShell, command, [], true);

    [Theory]
    [InlineData("{ ls")]
    [InlineData("ls} x")]
    [InlineData("{ls")]
    public void R1_4_Geschweifte_Klammern_im_Befehlswort_ohne_Regel(string command) =>
        Assert.Empty(AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, command).Rules);

    private static void AssertAnalysis(AutoTaskShell shell, string tool, string command, string[] rules, bool folder, string[] targets)
    {
        var result = AutoTaskCommandParser.Analyze(shell, command);
        Assert.Equal(rules.Select(rule => $"{tool}({rule})").ToArray(), result.Rules);
        Assert.Equal(folder, result.FolderChange);
        Assert.Equal(targets, result.FolderTargets);
        Assert.True(result.Parsed);
    }

    private static void AssertUnparsed(AutoTaskShell shell, string command, string[] rules, bool folder)
    {
        var result = AutoTaskCommandParser.Analyze(shell, command);
        Assert.Equal(rules, result.Rules);
        Assert.Equal(folder, result.FolderChange);
        Assert.Empty(result.FolderTargets);
        Assert.False(result.Parsed);
    }

    [Theory]
    [InlineData("case $x in (a) cd y;; esac", "y")]
    [InlineData("case $x in a) ls;; (b) cd y;; esac", "y")]
    [InlineData("case $x in (a|b) cd y;; (c) ls;; esac", "y")]
    [InlineData("case $x in a) (cd y);; esac", "y")]
    [InlineData("coproc cd y", "y")]
    public void Fix1_K4_case_Muster_mit_Klammer_und_coproc(string command, string target)
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, command);
        Assert.True(result.FolderChange);
        Assert.Equal([target], result.FolderTargets);
        Assert.Empty(result.Rules);
    }

    [Fact]
    public void Fix1_K4_coproc_ohne_Ordnerwechsel_ohne_Regel()
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.Bash, "coproc ls -la");
        Assert.False(result.FolderChange);
        Assert.Empty(result.Rules);
    }

    [Theory]
    [InlineData("Push-Location -StackName st", new string[0])]
    [InlineData("pushd -StackName st sub", new[] { "sub" })]
    [InlineData("Set-Location -PassThru sub", new[] { "sub" })]
    [InlineData("Push-Location -Stack st sub", new[] { "sub" })]
    public void Fix1_K5_PowerShell_Werte_benannter_Parameter_sind_kein_Ziel(string command, string[] targets)
    {
        var result = AutoTaskCommandParser.Analyze(AutoTaskShell.PowerShell, command);
        Assert.True(result.FolderChange);
        Assert.Equal(targets, result.FolderTargets);
    }
}
