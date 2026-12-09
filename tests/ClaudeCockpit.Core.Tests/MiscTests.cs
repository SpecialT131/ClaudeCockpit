// MiscTests.cs
// Stand: 2026-11-08
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.Logging;
using ClaudeCockpit.Core.Text;

namespace ClaudeCockpit.Core.Tests;

public sealed class WindowsCommandLineTests
{
    [Theory]
    [InlineData("--continue")]
    [InlineData("C:\\Pfad mit Leerzeichen\\datei.txt")]
    [InlineData("Sag \"Hallo\" zur Welt")]
    [InlineData("endet mit Backslash\\")]
    [InlineData("C:\\a\\\\\"b")]
    [InlineData("")]
    [InlineData("Größe ä ö ü ß")]
    public void Argumente_kommen_unverändert_an(string arg)
    {
        var line = WindowsCommandLine.Build("C:\\Program Files\\claude.exe", ["--settings", "C:\\t\\h.json", arg]);
        var parts = WindowsCommandLine.Split(line);
        Assert.Equal(new[] { "C:\\Program Files\\claude.exe", "--settings", "C:\\t\\h.json", arg }, parts);
    }

    [Fact]
    public void Einfache_Argumente_bleiben_ohne_Anführungszeichen()
    {
        Assert.Equal("claude.exe --continue", WindowsCommandLine.Build("claude.exe", ["--continue"]));
    }

    [Fact]
    public void Für_cmd_steht_die_Zeile_hinter_c_in_einem_äußeren_Paar()
    {
        // cmd.exe zerlegt hinter /c nicht nach den argv-Regeln (cmd /?, Regeln 1 und 2): Mit /s entfernt es genau das
        // äußere Paar Anführungszeichen. Der Starter steht immer in Anführungszeichen, die Argumente wie bei Build.
        var line = WindowsCommandLine.BuildViaCmd(@"C:\Windows\system32\cmd.exe",
            @"C:\Users\Max Muster\npm\claude.cmd", ["-p", "Hallo Welt", "--continue"]);
        Assert.Equal(@"C:\Windows\system32\cmd.exe /d /s /c """"C:\Users\Max Muster\npm\claude.cmd"" -p ""Hallo Welt"" --continue""", line);

        Assert.Equal(@"""C:\Program Files\cmd.exe"" /d /s /c """"C:\npm\claude.cmd""""",
            WindowsCommandLine.BuildViaCmd(@"C:\Program Files\cmd.exe", @"C:\npm\claude.cmd", []));
    }
}

public sealed class ClaudeLocatorTests
{
    [Fact]
    public void Reihenfolge_Einstellung_PATH_Installer_npm()
    {
        var profile = Path.Combine("U", "SpecialT");
        var native = Path.Combine(profile, ".local", "bin", "claude.exe");
        var npm = Path.Combine("npm", "claude.cmd");
        var onPath = Path.Combine("bin", "claude.exe");

        var files = new HashSet<string> { native, npm };
        var hit = ClaudeLocator.Find(null, "bin;npm", profile, "C:\\Windows\\cmd.exe", files.Contains);
        Assert.Equal(native, hit!.Executable);

        files.Add(onPath);
        Assert.Equal(onPath, ClaudeLocator.Find(null, "bin;npm", profile, null, files.Contains)!.Executable);

        // npm-Starter ohne node_modules\@anthropic-ai\claude-code\bin\claude.exe daneben → Rückfall über cmd.exe
        // (die Auflösung auf die Paket-exe prüft LaunchTests.Npm_Starter_wird_auf_das_claude_exe_des_Pakets_aufgelöst).
        var viaCmd = ClaudeLocator.Find(null, "npm", null, "C:\\Windows\\cmd.exe", new HashSet<string> { npm }.Contains)!;
        Assert.True(viaCmd.ViaCmd);
        Assert.Equal("C:\\Windows\\cmd.exe", viaCmd.Executable);
        Assert.Equal(npm, viaCmd.CmdScript);
        Assert.Equal("PATH (npm)", viaCmd.Source);

        Assert.Null(ClaudeLocator.Find(null, "", null, null, _ => false));
    }
}

public sealed class TextUtilTests
{
    [Fact]
    public void Kürzen_und_erste_Zeile()
    {
        Assert.Equal("ab cd", TextUtil.Flatten("  ab \n\t cd "));
        Assert.Equal("abcd…", TextUtil.Clip("abcdefgh", 5));
        Assert.Equal("zweite", TextUtil.FirstLine("\n  \n zweite \n dritte"));
    }

    private static bool HasLoneSurrogate(string s)
    {
        for (var i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { i++; continue; }
            if (char.IsSurrogate(s[i])) return true;
        }
        return false;
    }

    [Fact]
    public void Truncate_hängt_den_Hinweis_an_und_schneidet_kein_Ersatzpaar_durch()
    {
        Assert.Equal("\n… (gekürzt)", TextUtil.CutMarker);
        Assert.Equal("abc", TextUtil.Truncate("abc", 3));
        Assert.Equal("ab" + TextUtil.CutMarker, TextUtil.Truncate("abcd", 2));
        Assert.Equal("aaaa" + TextUtil.CutMarker, TextUtil.Truncate("aaaa😀b", 5));   // das Paar fällt ganz weg
        Assert.Equal("aaaa😀" + TextUtil.CutMarker, TextUtil.Truncate("aaaa😀b", 6));
        Assert.Equal("a…", TextUtil.Truncate("abc", 1, "…"));
        Assert.Equal(TextUtil.CutMarker, TextUtil.Truncate("😀😀", 1));              // nichts bleibt, kein Absturz
        Assert.Equal(string.Empty, TextUtil.Truncate(null, 5));
    }

    [Fact]
    public void TruncateWithin_hält_die_Gesamtlänge_samt_Hinweis_ein()
    {
        var text = new string('a', 30) + "😀" + new string('b', 30);
        var total = 30 + TextUtil.CutMarker.Length;
        Assert.Equal(new string('a', 30) + TextUtil.CutMarker, TextUtil.TruncateWithin(text, total));

        var shifted = TextUtil.TruncateWithin(text, total + 1);   // Schnitt mitten im Paar: ein Zeichen weniger
        Assert.False(HasLoneSurrogate(shifted));
        Assert.Equal(total, shifted.Length);
        Assert.Equal(text, TextUtil.TruncateWithin(text, text.Length));   // passt: unverändert
    }

    [Fact]
    public void CleanLine_ohne_Steuerzeichen_geglättet_und_gekürzt()
    {
        Assert.Equal(string.Empty, TextUtil.CleanLine(null, 10));
        Assert.Equal(string.Empty, TextUtil.CleanLine(" \a\u001b ", 10));            // nur Steuerzeichen und Leerraum
        Assert.Equal("ab c d", TextUtil.CleanLine("a\ab\r\nc\td\u007f", 10));      // C0 und DEL weg, Leerraum geglättet
        Assert.Equal("ab c…", TextUtil.CleanLine("ab\u0085cdef", 5));               // NEL ist Leerraum (wie in HostTexts)
        Assert.Equal("ab" + new string('c', 300), TextUtil.CleanLine("a\ab" + new string('c', 300), int.MaxValue));   // nur glätten
    }

    [Fact]
    public void Clip_schneidet_kein_Ersatzpaar_durch()
    {
        Assert.Equal("aaa…", TextUtil.Clip("aaa😀bbb", 5));   // Schnitt läge hinter dem hohen Ersatzzeichen
        Assert.Equal("aaa😀…", TextUtil.Clip("aaa😀bbb", 6));
        Assert.False(HasLoneSurrogate(TextUtil.Clip(new string('x', 10) + "😀😀", 11)));
    }
}

public sealed class FailureLogGateTests
{
    [Fact]
    public void Die_ersten_drei_dann_jeder_hundertste()   // Agenten-Takt, Agentenfenster
    {
        var gate = new FailureLogGate();
        var logged = Enumerable.Range(1, 300).Where(_ => gate.ShouldLog()).ToList();
        Assert.Equal([1, 2, 3, 100, 200, 300], logged);
        Assert.Equal(300, gate.Count);
    }

    [Fact]
    public void Eigene_Grenzen_und_eigener_Zähler_je_Instanz()   // Senke der Bridge: jeder tausendste
    {
        var sink = new FailureLogGate(first: 3, everyNth: 1000);
        var other = new FailureLogGate();
        var logged = Enumerable.Range(1, 2000).Where(_ => sink.ShouldLog()).ToList();
        Assert.Equal([1, 2, 3, 1000, 2000], logged);
        Assert.True(other.ShouldLog());
        Assert.Equal(1, other.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => new FailureLogGate(first: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FailureLogGate(everyNth: 0));
    }

    [Fact]
    public void Ein_Fehler_der_das_Fenster_schliesst_kommt_einmal_sicher_ins_Protokoll()   // Nebenfenster
    {
        var gate = new FailureLogGate();
        for (var i = 0; i < 3; i++)
            Assert.True(gate.ShouldLog(closing: false));
        Assert.False(gate.ShouldLog(closing: false));   // 4.: jenseits der Schranke
        Assert.True(gate.ShouldLog(closing: true));     // 5.: schließt das Fenster – einmal sicher
        Assert.False(gate.ShouldLog(closing: true));    // 6.: nicht noch einmal
        Assert.Equal(6, gate.Count);

        // Auch innerhalb der ersten drei verbraucht ein schließender Fehler den sicheren Eintrag.
        var early = new FailureLogGate();
        Assert.True(early.ShouldLog(closing: true));
        for (var i = 0; i < 3; i++)
            early.ShouldLog();
        Assert.False(early.ShouldLog(closing: true));   // 5.: weder gezählt noch sicher
    }
}
