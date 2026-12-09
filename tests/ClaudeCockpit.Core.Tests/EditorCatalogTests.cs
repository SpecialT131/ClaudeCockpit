// EditorCatalogTests.cs – Editor-Katalog (Voreinstellungen, Ersetzung der Platzhalter, Entscheidung, Starter-Regeln) und
//                         die Sperre je Pfad für editor.openOnEdit (AutoOpenGate)
// Stand: 2026-10-25
using ClaudeCockpit.Core.Agents;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Editors;

namespace ClaudeCockpit.Core.Tests;

public sealed class EditorCatalogTests
{
    private const string F = @"C:\p\a b%c&d^e![f] ä.md";
    private const string Np = @"C:\Windows\System32\notepad.exe";
    private static readonly DetectedEditor Code = new("vscode", "Visual Studio Code", @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe");
    private static readonly DetectedEditor Npp = new("notepadpp", "Notepad++", @"C:\Program Files\Notepad++\notepad++.exe");

    private static EditorSettings S(string preset = "auto", string? path = null, string[]? args = null, bool allow = false) => new(preset, path, args, allow);
    private static EditorLaunch Launched(EditorDecision d) => Assert.IsType<LaunchEditor>(d).Launch;
    private static string Refused(EditorDecision d) => Assert.IsType<EditorRefused>(d).Reason;
    private static EditorDecision D(EditorSettings s, params DetectedEditor[] detected) => EditorCatalog.Decide(s, detected, F, 12, 3, Np);

    private static EditorLaunch Notepad(EditorDecision d)
    {
        var launch = Assert.IsType<FallbackNotepad>(d).Launch;
        Assert.NotNull(launch);
        return launch;
    }

    [Fact]
    public void Ersetzung_je_Argument_ohne_Verketten()
    {
        Assert.Equal(["-r", "-g", F + ":12:3"], EditorCatalog.Substitute(["-r", "-g", "{file}:{line}:{column}"], F, 12, 3));
        Assert.Equal(["-n12", "-c3", F], EditorCatalog.Substitute(["-n{line}", "-c{column}", "{file}"], F, 12, 3));
        Assert.Equal(["--line", "1", "--column", "1", F], EditorCatalog.Substitute(["--line", "{line}", "--column", "{column}", "{file}"], F, 0, -5));
    }

    [Fact]
    public void Platzhalter_im_Dateinamen_bleiben_stehen()   // ein Durchgang je Element, nie nacheinander Replace
        => Assert.Equal([@"C:\p\{line}{column}.md:7:1"], EditorCatalog.Substitute(["{file}:{line}:{column}"], @"C:\p\{line}{column}.md", 7, 1));

    [Fact]
    public void Unbekannte_Klammern_bleiben_wörtlich_und_file_mehrfach()
        => Assert.Equal(["{x}", F + "|" + F, "{FILE}", "{line", "{12}", "", "}"],
            EditorCatalog.Substitute(["{x}", "{file}|{file}", "{FILE}", "{line", "{{line}}", "", "}"], F, 12, 3));

    [Fact]
    public void Auto_ein_Editor_mehrere_keiner()
    {
        var one = Launched(D(S(), Code));
        Assert.Equal(Code.ExePath, one.Exe);
        Assert.Equal(["-r", "-g", F + ":12:3"], one.Args);

        Assert.Equal(["vscode", "notepadpp"],
            Assert.IsType<AskEditor>(EditorCatalog.Decide(S(), [Code, Npp], F, 1, 1, Np)).Choices.Select(c => c.PresetId));

        var np = Notepad(EditorCatalog.Decide(S(), [], F, 5, 1, Np));
        Assert.Equal(Np, np.Exe);
        Assert.Equal([F], np.Args);
    }

    [Fact]
    public void Notepad_Rückfall_über_dieselben_Regeln()
    {
        // Gestartet wird der Rückgabewert der Pfadregel, nicht der übergebene Wert.
        var np = Notepad(EditorCatalog.Decide(S(), [], F, 5, 1, "C:/Windows/notepad.exe"));
        Assert.Equal(@"C:\Windows\notepad.exe", np.Exe);
        Assert.Equal([F], np.Args);

        // Lehnt Schritt (5) Notepad ab, gilt es als fehlend: kein Start (die App zeigt die Datei im Explorer).
        foreach (var denied in new[] { @"\\server\s\notepad.exe", "notepad.exe", @"C:\Windows\notepad.cmd", @"C:\Windows\notepad.ps1", @"C:\Windows\notepad" })
            Assert.Null(Assert.IsType<FallbackNotepad>(EditorCatalog.Decide(S(), [], F, 5, 1, denied)).Launch);
    }

    public static readonly TheoryData<string, string, string[], string[], string[], string[]> PresetRows = new()
    {
        { "vscode", "Visual Studio Code", ["Code.exe"], ["-r", "-g", "{file}:{line}:{column}"], ["vscode"],
          [@"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe", @"%ProgramFiles%\Microsoft VS Code\Code.exe"] },
        { "vscode-insiders", "Visual Studio Code – Insiders", ["Code - Insiders.exe"], ["-r", "-g", "{file}:{line}:{column}"], ["vscode-insiders"],
          [@"%LOCALAPPDATA%\Programs\Microsoft VS Code Insiders\Code - Insiders.exe", @"%ProgramFiles%\Microsoft VS Code Insiders\Code - Insiders.exe"] },
        { "cursor", "Cursor", ["Cursor.exe"], ["-r", "-g", "{file}:{line}:{column}"], ["cursor"],
          [@"%LOCALAPPDATA%\Programs\cursor\Cursor.exe"] },
        { "windsurf", "Windsurf", ["Windsurf.exe"], ["-r", "-g", "{file}:{line}:{column}"], [],
          [@"%LOCALAPPDATA%\Programs\Windsurf\Windsurf.exe"] },
        { "jetbrains", "JetBrains-IDE", ["idea64.exe", "pycharm64.exe", "rider64.exe", "webstorm64.exe"],
          ["--line", "{line}", "--column", "{column}", "{file}"], [],
          [@"%ProgramFiles%\JetBrains\*\bin\idea64.exe", @"%ProgramFiles%\JetBrains\*\bin\pycharm64.exe",
           @"%ProgramFiles%\JetBrains\*\bin\rider64.exe", @"%ProgramFiles%\JetBrains\*\bin\webstorm64.exe"] },
        { "visualstudio", "Visual Studio", ["devenv.exe"], ["/Edit", "{file}"], [], [] },
        { "notepadpp", "Notepad++", ["notepad++.exe"], ["-n{line}", "-c{column}", "{file}"], [],
          [@"%ProgramFiles%\Notepad++\notepad++.exe", @"%ProgramFiles(x86)%\Notepad++\notepad++.exe"] },
        { "sublime", "Sublime Text", ["subl.exe", "sublime_text.exe"], ["{file}:{line}:{column}"], [],
          [@"%ProgramFiles%\Sublime Text\subl.exe"] },
        { "zed", "Zed", ["zed.exe"], ["{file}:{line}:{column}"], [], [@"%LOCALAPPDATA%\Programs\Zed\zed.exe"] },
        { "notepad", "Editor (Windows)", ["notepad.exe"], ["{file}"], [], [@"%SystemRoot%\System32\notepad.exe"] },
    };

    [Theory]
    [MemberData(nameof(PresetRows))]
    public void Voreinstellungen_wie_Referenz_A1(string id, string name, string[] exeNames, string[] args, string[] schemes, string[] knownPaths)
    {
        var p = Assert.Single(EditorCatalog.Presets, x => x.Id == id);
        Assert.Equal(name, p.DisplayName);
        Assert.Equal(exeNames, p.ExeNames);
        Assert.Equal(args, p.Args);
        Assert.Equal(schemes, p.ProtocolSchemes);
        Assert.Equal(knownPaths, p.KnownPaths);
    }

    [Fact]
    public void Voreinstellungen_folgen_der_einen_Liste_von_editor_preset()
    {
        // EditorPresetValues = ["auto", …Kennungen der Voreinstellungen…, "custom"].
        Assert.Equal(["auto", .. EditorCatalog.Presets.Select(p => p.Id), "custom"], CockpitConfig.EditorPresetValues);
        Assert.Equal(PresetRows.Select(r => (string)r[0]), EditorCatalog.Presets.Select(p => p.Id));

        // Die Tabelle lässt sich von außen nicht ändern (eine Tabelle für Erkennung und Start).
        Assert.Throws<NotSupportedException>(() => ((IList<EditorPreset>)EditorCatalog.Presets)[0] = EditorCatalog.Presets[1]);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)EditorCatalog.Presets[0].Args)[0] = "--x");
    }

    [Fact]
    public void Gewählte_Voreinstellung()
    {
        var code = Launched(D(S("vscode"), Code, Npp));
        Assert.Equal(Code.ExePath, code.Exe);
        Assert.Equal(["-r", "-g", F + ":12:3"], code.Args);

        // Nicht erkannt → weiter wie auto.
        Assert.IsType<FallbackNotepad>(EditorCatalog.Decide(S("vscode"), [], F, 5, 1, Np));
        var npp = Launched(EditorCatalog.Decide(S("vscode"), [Npp], F, 5, 1, Np));
        Assert.Equal(Npp.ExePath, npp.Exe);
        Assert.Equal(["-n5", "-c1", F], npp.Args);
        Assert.IsType<AskEditor>(D(S("cursor"), Code, Npp));

        var notepad = Launched(D(S("notepad")));
        Assert.Equal(Np, notepad.Exe);
        Assert.Equal([F], notepad.Args);

        // editor.path geht der Erkennung vor; die Argumente bleiben die der Voreinstellung.
        var own = Launched(D(S("vscode", @"D:\Tools\Code.exe"), Code));
        Assert.Equal(@"D:\Tools\Code.exe", own.Exe);
        Assert.Equal(["-r", "-g", F + ":12:3"], own.Args);

        // editor.args gilt nur bei custom.
        Assert.Equal(["-r", "-g", F + ":12:3"], Launched(D(S("vscode", args: ["--x", "{file}"]), Code)).Args);
    }

    [Fact]
    public void Auto_mit_Pfad()
    {
        var code = Launched(D(S(path: @"D:\x\CODE.EXE"), Npp));
        Assert.Equal(@"D:\x\CODE.EXE", code.Exe);
        Assert.Equal(["-r", "-g", F + ":12:3"], code.Args);

        var other = Launched(D(S(path: @"D:\x\myedit.exe"), Code));
        Assert.Equal(@"D:\x\myedit.exe", other.Exe);
        Assert.Equal([F], other.Args);
    }

    [Fact]
    public void Eigener_Editor()
    {
        var e = Launched(D(S("custom", @"D:\e\e.exe", ["--goto", "{file}@{line}"]), Code));
        Assert.Equal(@"D:\e\e.exe", e.Exe);
        Assert.Equal(["--goto", F + "@12"], e.Args);

        Assert.Equal([F], Launched(D(S("custom", @"D:\e\e.exe"))).Args);
        Assert.Equal(HostTexts.EditorCustomWithoutPath, Refused(D(S("custom"), Code)));
        Assert.Equal(HostTexts.EditorCustomWithoutPath, Refused(D(S("custom", "  ", ["{file}"]), Code)));

        // eine eigene Liste ohne {file} startete den Editor ohne Datei.
        Assert.Equal(HostTexts.EditorArgsWithoutFile, Refused(D(S("custom", @"D:\e\e.exe", ["--goto", "{line}"]))));
        Assert.Equal(HostTexts.EditorArgsWithoutFile, Refused(D(S("custom", @"D:\e\e.exe", ["{FILE}"]))));
    }

    [Fact]
    public void Custom_mit_fehlendem_Programm_nur_ein_Hinweis()
    {
        // Fehlt die Datei aus editor.path, sucht das Cockpit selbst – nur nicht bei custom: Dort gilt allein
        // EditorCustomWithoutPath, der Hinweis „… sucht selbst einen“ entfällt.
        var missing = new ResolvedProgram(null, true);
        Assert.False(EditorCatalog.ShouldReportMissingPath("custom", missing));
        Assert.Equal(HostTexts.EditorCustomWithoutPath, Refused(D(S("custom", missing.Path, ["{file}"]), Code)));

        foreach (var preset in new[] { "auto", "vscode", "notepad" })
            Assert.True(EditorCatalog.ShouldReportMissingPath(preset, missing));
        foreach (var preset in new[] { "auto", "vscode", "custom" })
        {
            Assert.False(EditorCatalog.ShouldReportMissingPath(preset, new ResolvedProgram(null, false)));
            Assert.False(EditorCatalog.ShouldReportMissingPath(preset, new ResolvedProgram(@"D:\e\e.exe", false)));
        }
    }

    [Fact]
    public void Skript_Starter()
    {
        Assert.Equal(HostTexts.EditorScriptRefused, Refused(D(S(path: @"C:\t\ed.cmd"))));
        Assert.Equal(HostTexts.EditorScriptRefused, Refused(D(S("custom", @"C:\t\ed.bat", ["{file}"]))));
        Assert.Equal(HostTexts.EditorBatchChars, Refused(D(S(path: @"C:\t\ed.cmd", allow: true))));

        var plain = Launched(EditorCatalog.Decide(S(path: @"C:\t\ed.cmd", allow: true), [], @"C:\p\plain.md", 1, 1, Np));
        Assert.Equal(@"C:\t\ed.cmd", plain.Exe);
        Assert.Equal([@"C:\p\plain.md"], plain.Args);
        Assert.Equal(@"C:\t\ED.BAT", Launched(EditorCatalog.Decide(S(path: @"C:\t\ED.BAT", allow: true), [], @"C:\p\plain.md", 1, 1, Np)).Exe);
        Assert.Equal(HostTexts.EditorScriptRefused, Refused(D(S(path: @"C:\t\ED.BAT"))));

        Assert.Equal(HostTexts.EditorPs1Refused, Refused(D(S(path: @"C:\t\ed.ps1", allow: true))));
        Assert.Equal(HostTexts.EditorPs1Refused, Refused(D(S("custom", @"C:\t\ED.PS1", ["{file}"], allow: true))));

        foreach (var notExe in new[] { @"C:\t\ed.vbs", @"C:\t\ed.com", @"C:\t\ed", @"C:\t\ed.exe.lnk" })
            Assert.Equal(HostTexts.EditorNotExe, Refused(D(S(path: notExe, allow: true))));
    }

    [Fact]
    public void Datei_und_Programm_nur_als_Laufwerkspfad()
    {
        // {file} beginnt nie mit „-“ oder „/“: Decide nimmt nur Pfade, die die Pfadregel bestehen.
        foreach (var file in new[] { "-x", "/x", "x.md", @"\\server\s\x.md", @"\\?\C:\x.md", "" })
            Assert.Equal(HostTexts.PathDenied, Refused(EditorCatalog.Decide(S(), [Code], file, 1, 1, Np)));

        // Das Programm (editor.path, Erkennung, Wahl aus „Anderes Programm …“) hat einen eigenen Text, PathDenied bleibt
        // für die Datei.
        Assert.NotEqual(HostTexts.PathDenied, HostTexts.EditorPathDenied);
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S(path: @"\\server\s\ed.exe"))));
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S(path: "code"))));
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S("vscode", @"C:Tools\Code.exe"))));
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S("custom", "ed.exe", ["{file}"]))));
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S(), new DetectedEditor("vscode", "Visual Studio Code", @"\\server\s\Code.exe"))));
        Assert.Equal(@"D:\Tools\Code.exe", Launched(D(S("vscode", "D:/Tools/Code.exe"))).Exe);   // normalisiert
    }

    public static readonly TheoryData<string, string?> ProtocolCommands = new()
    {
        { "\"C:\\Users\\u\\AppData\\Local\\Programs\\Microsoft VS Code\\Code.exe\" --open-url -- \"%1\"",
          @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe" },
        { "C:\\Tools\\ed.exe \"%1\"", @"C:\Tools\ed.exe" },
        { @"C:\Program Files\X\x.exe --a", @"C:\Program Files\X\x.exe" },
        { @"  C:\Tools\ED.EXE  ", @"C:\Tools\ED.EXE" },
        { @"C:\a.exe.bak\b.exe %1", @"C:\a.exe.bak\b.exe" },
        { "rundll32.exe url.dll,FileProtocolHandler %1", null },
        { "\"C:\\x\\l.cmd\" \"%1\"", null },
        { "\"\\\\server\\s\\x.exe\" \"%1\"", null },
        { "\"C:\\x\\ohne Ende.exe", null },
        { "%ProgramFiles%\\x.exe \"%1\"", null },
        { "", null },
    };

    [Theory]
    [MemberData(nameof(ProtocolCommands))]
    public void Protokollbefehl_liefert_nur_eine_exe(string command, string? expected)
        => Assert.Equal(expected, EditorCatalog.ExeFromProtocolCommand(command));

    [Theory]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\bin\code.cmd", @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe")]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Microsoft VS Code Insiders\bin\CODE-INSIDERS.CMD", @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code Insiders\Code - Insiders.exe")]
    [InlineData(@"C:\Users\u\AppData\Local\Programs\Windsurf\bin\windsurf.cmd", @"C:\Users\u\AppData\Local\Programs\Windsurf\Windsurf.exe")]   // Annahme
    [InlineData(@"C:\Users\u\AppData\Local\Programs\cursor\resources\app\bin\cursor.cmd", @"C:\Users\u\AppData\Local\Programs\cursor\Cursor.exe")]   // Annahme
    [InlineData(@"C:\t\code.cmd", null)]
    [InlineData(@"C:\t\bin\other.cmd", null)]
    [InlineData(@"C:\t\bin\code.bat", null)]
    [InlineData(@"\\server\s\bin\code.cmd", null)]
    [InlineData("code.cmd", null)]
    public void Starter_cmd_auf_exe(string cmdPath, string? expected)
        => Assert.Equal(expected, EditorCatalog.ExeFromCmdLauncher(cmdPath));

    [Theory]
    [InlineData(@"C:\t\ed.cmd", true)]
    [InlineData(@"C:\t\ed.CMD", true)]
    [InlineData(@"C:\t\ed.bat", true)]
    [InlineData(@"C:\t\ed.ps1", true)]
    [InlineData(@"C:\t\ed.exe", false)]
    [InlineData(@"C:\t\x.cmd.exe", false)]
    public void Skript_Starter_erkannt(string path, bool expected) => Assert.Equal(expected, EditorCatalog.IsScriptLauncher(path));

    [Theory]
    [InlineData("%", true)]
    [InlineData("^", true)]
    [InlineData("&", true)]
    [InlineData("!", true)]
    [InlineData("\"", true)]
    [InlineData("<", true)]
    [InlineData(">", true)]
    [InlineData("|", true)]
    [InlineData("\r", true)]
    [InlineData("\n", true)]
    [InlineData("( ) [ ] ä ~", false)]
    public void Skript_Starter_und_Sonderzeichen(string part, bool expected)
        => Assert.Equal(expected, EditorCatalog.HasBatchMetaChars(@"C:\p\a" + part + "b.md"));

    // ------------------------------------------------------------------ Teil B: Name der .exe, editor.path vor dem Start

    [Theory]
    [InlineData(@"D:\x\CODE.EXE", "vscode")]
    [InlineData(@"C:\x\Code - Insiders.exe", "vscode-insiders")]
    [InlineData(@"C:\x\pycharm64.exe", "jetbrains")]
    [InlineData(@"C:\x\sublime_text.exe", "sublime")]
    [InlineData(@"C:\Windows\System32\notepad.exe", "notepad")]
    [InlineData(@"C:\x\myedit.exe", null)]
    [InlineData(@"C:\x\Code.exe.bak", null)]
    [InlineData(@"C:\x\Code.cmd", null)]
    public void Voreinstellung_nach_Programmname(string exePath, string? expected)
        => Assert.Equal(expected, EditorCatalog.PresetForExe(exePath));

    /// <summary>Dateisystem als Menge vorhandener Pfade; merkt jede Abfrage.</summary>
    private sealed class FakeFiles(params string[] existing)
    {
        public List<string> Asked { get; } = [];
        public bool Exists(string path)
        {
            Asked.Add(path);
            return existing.Contains(path, StringComparer.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Programmpfad_leer_ohne_Dateizugriff(string? configured)
    {
        var files = new FakeFiles();
        Assert.Equal(new ResolvedProgram(null, false), EditorCatalog.ResolveProgramPath(configured, files.Exists));
        Assert.Empty(files.Asked);
    }

    [Fact]
    public void Programmpfad_vorhanden_wird_normalisiert()
    {
        var files = new FakeFiles(@"D:\Tools\Code.exe");
        Assert.Equal(new ResolvedProgram(@"D:\Tools\Code.exe", false), EditorCatalog.ResolveProgramPath("D:/Tools/Code.exe", files.Exists));
    }

    [Fact]
    public void Programmpfad_fehlt()
        => Assert.Equal(new ResolvedProgram(null, true), EditorCatalog.ResolveProgramPath(@"D:\weg\ed.exe", new FakeFiles().Exists));

    [Theory]
    [InlineData(@"\\server\s\ed.exe")]
    [InlineData(@"\\?\C:\ed.exe")]
    [InlineData(@"ed.exe")]
    [InlineData(@"C:ed.exe")]
    public void Gesperrter_Programmpfad_ohne_Dateizugriff(string configured)
    {
        // Bleibt stehen, damit Decide ihn mit EditorPathDenied ablehnt; nie ein Dateizugriff auf einen ungeprüften Pfad.
        var files = new FakeFiles(configured);
        Assert.Equal(new ResolvedProgram(configured, false), EditorCatalog.ResolveProgramPath(configured, files.Exists));
        Assert.Empty(files.Asked);
        Assert.Equal(HostTexts.EditorPathDenied, Refused(D(S(path: configured))));
    }

    [Fact]
    public void Bekannter_Starter_wird_zur_exe()
    {
        const string Cmd = @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\bin\code.cmd";
        const string Exe = @"C:\Users\u\AppData\Local\Programs\Microsoft VS Code\Code.exe";
        Assert.Equal(new ResolvedProgram(Exe, false), EditorCatalog.ResolveProgramPath(Cmd, new FakeFiles(Cmd, Exe).Exists));
        Assert.Equal(new ResolvedProgram(Exe, false), EditorCatalog.ResolveProgramPath(Cmd, new FakeFiles(Exe).Exists));
    }

    [Fact]
    public void Starter_ohne_exe_bleibt_Starter()
    {
        const string Cmd = @"C:\VS\bin\code.cmd";
        Assert.Equal(new ResolvedProgram(Cmd, false), EditorCatalog.ResolveProgramPath(Cmd, new FakeFiles(Cmd).Exists));
        Assert.Equal(new ResolvedProgram(null, true), EditorCatalog.ResolveProgramPath(Cmd, new FakeFiles().Exists));
        Assert.Equal(new ResolvedProgram(@"C:\t\ed.cmd", false), EditorCatalog.ResolveProgramPath(@"C:\t\ed.cmd", new FakeFiles(@"C:\t\ed.cmd").Exists));
    }
}

public sealed class AutoOpenGateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 25, 10, 0, 0, TimeSpan.Zero);
    private readonly AutoOpenGate _gate = new();

    private static AutoOpenRequest Own(string path, int line = 1) => new(path, line, MainSession: true);
    private static AutoOpenRequest Sub(string path, int line = 1) => new(path, line, MainSession: false);
    private IReadOnlyList<AutoOpenRequest> F(string mode, double seconds, params AutoOpenRequest[] r) => _gate.Filter(r, mode, T0.AddSeconds(seconds));

    [Fact]
    public void Abstand_ist_fünf_Sekunden() => Assert.Equal(TimeSpan.FromSeconds(5), AutoOpenGate.Interval);

    [Theory]
    [InlineData("off")]
    [InlineData("OFF")]
    [InlineData("Main")]
    [InlineData("")]
    [InlineData("immer")]
    public void Aus_und_unbekannte_Werte_öffnen_nichts(string mode)
        => Assert.Empty(F(mode, 0, Own(@"C:\p\a.md"), Sub(@"C:\p\b.md")));

    [Fact]
    public void main_nur_Hauptsitzung_all_beide()
    {
        Assert.Equal([@"C:\p\a.md"], F("main", 0, Own(@"C:\p\a.md"), Sub(@"C:\p\b.md")).Select(r => r.Path));
        Assert.Equal([@"C:\p\c.md", @"C:\p\d.md"], F("all", 0, Own(@"C:\p\c.md"), Sub(@"C:\p\d.md")).Select(r => r.Path));
    }

    [Fact]
    public void Derselbe_Pfad_binnen_fünf_Sekunden_einmal()
    {
        Assert.Single(F("main", 0, Own(@"C:\p\a.md")));
        Assert.Empty(F("main", 4.999, Own(@"c:\P\A.MD")));          // andere Schreibweise (A–Z) = derselbe Pfad
        Assert.Single(F("main", 5, Own(@"C:\p\a.md", 7)));            // nach 5 s wieder; die Sperre zählt ab dem Öffnen
        Assert.Empty(F("all", 9.9, Sub(@"C:\p\a.md")));
        Assert.Single(F("all", 9.9, Sub(@"C:\p\b.md")));             // anderer Pfad
    }

    [Fact]
    public void Zweimal_derselbe_Pfad_in_einem_Aufruf_einer_mit_der_Zeile_des_letzten()
    {
        var result = F("main", 0, Own(@"C:\p\a.md", 3), Own(@"C:\p\b.md", 1), Own(@"C:\P\A.md", 9));
        Assert.Equal([9, 1], result.Select(r => r.Line));
        Assert.Equal(@"C:\p\b.md", result[1].Path);
    }

    [Fact]
    public void Nur_A_bis_Z_ohne_Groß_und_Kleinschreibung()   // SessionPaths.PathComparer
        => Assert.Equal(2, F("main", 0, Own(@"C:\p\Ä.md"), Own(@"C:\p\ä.md")).Count);

    [Fact]
    public void Ausgefilterte_Anfragen_sperren_den_Pfad_nicht()
    {
        Assert.Empty(F("off", 0, Own(@"C:\p\a.md")));
        Assert.Empty(F("main", 1, Sub(@"C:\p\a.md")));
        Assert.Single(F("main", 2, Own(@"C:\p\a.md")));
    }

    [Fact]
    public void Zurückgestellte_Uhr_sperrt_nicht_dauerhaft()
    {
        Assert.Single(F("main", 0, Own(@"C:\p\a.md")));
        Assert.Single(F("main", -3600, Own(@"C:\p\a.md")));   // Systemuhr eine Stunde zurück: keine Stunde Sperre
    }

    [Fact]
    public void Leere_Liste_ergibt_leer() => Assert.Empty(F("all", 0));
}
