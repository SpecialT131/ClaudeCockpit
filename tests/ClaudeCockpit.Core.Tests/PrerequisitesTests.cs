// PrerequisitesTests.cs – Voraussetzungen der Startseite (Prerequisites)
// Zweck: Zeilen für Claude Code, WebView2, git und Editor mit den Texten aus HostTexts;
//        CanStart hängt nur an Claude. EditorConfigured und die erste
//        Zeile von claude --version (ClaudeCliArgs.Version, VersionLine).
// Stand: 2026-11-09
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.Editors;
using ClaudeCockpit.Core.Launch;
using ClaudeCockpit.Core.StartPage;

namespace ClaudeCockpit.Core.Tests;

public sealed class PrerequisitesTests
{
    private static readonly ClaudeLaunch Claude = new(@"C:\Tools\claude.exe", null, "PATH");
    private static readonly DetectedEditor Code = new("vscode", "Visual Studio Code", @"C:\Code\Code.exe");

    private static PrerequisiteInputs Inputs(ClaudeLaunch? claude = null, string? cv = "2.1.319", string? wv = "142.0.1",
        string? git = @"C:\Git\git.exe", Version? gv = null, IReadOnlyList<DetectedEditor>? editors = null, bool configured = false) =>
        new(claude, cv, wv, git, gv ?? new Version(2, 49, 0), editors ?? [Code], configured);

    private static PrerequisiteItem Item(IReadOnlyList<PrerequisiteItem> items, string id) => items.Single(i => i.Id == id);

    [Fact]
    public void Vier_Zeilen_in_fester_Reihenfolge()
    {
        var items = Prerequisites.Build(Inputs(Claude));
        Assert.Equal(["claude", "webview2", "git", "editor"], items.Select(i => i.Id));
        Assert.All(items, i => Assert.Equal("ok", i.State));
        Assert.True(Prerequisites.CanStart(items));
    }

    [Fact]
    public void Claude_gefunden_nennt_Version_und_Pfad()
    {
        var claude = Item(Prerequisites.Build(Inputs(Claude)), "claude");
        Assert.Equal("ok", claude.State);
        Assert.Equal(@"2.1.319 · C:\Tools\claude.exe", claude.Detail);
        Assert.Null(claude.Hint);
        Assert.Null(claude.Link);
        Assert.Equal(@"C:\Tools\claude.exe", Item(Prerequisites.Build(Inputs(Claude, cv: null)), "claude").Detail);
    }

    [Fact]
    public void Claude_fehlt_verhindert_den_Start()
    {
        var items = Prerequisites.Build(Inputs(null, cv: null));
        var claude = Item(items, "claude");
        Assert.Equal("missing", claude.State);
        Assert.Equal("Claude Code installieren, danach „Erneut prüfen“.", claude.Hint);
        Assert.Equal("https://code.claude.com/docs/en/setup", claude.Link);
        Assert.False(Prerequisites.CanStart(items));
    }

    [Fact]
    public void Git_fehlt_ist_eine_Warnung()
    {
        var items = Prerequisites.Build(Inputs(Claude, git: null, gv: null));
        var git = Item(items, "git");
        Assert.Equal("warn", git.State);
        Assert.Equal("git nicht gefunden – die Git-Anzeige bleibt aus.", git.Hint);
        Assert.Equal("https://git-scm.com/downloads/win", git.Link);
        Assert.True(Prerequisites.CanStart(items));
    }

    [Fact]
    public void Altes_git_ist_eine_Warnung()
    {
        var git = Item(Prerequisites.Build(Inputs(Claude, gv: new Version(2, 44, 0))), "git");
        Assert.Equal("warn", git.State);
        Assert.Equal("git 2.44.0 ist zu alt (ab 2.45).", git.Hint);
        Assert.Equal("https://git-scm.com/downloads/win", git.Link);
    }

    [Fact]
    public void Git_in_Ordnung_nennt_Version_und_Pfad()
    {
        var git = Item(Prerequisites.Build(Inputs(Claude, gv: new Version(2, 49, 0))), "git");
        Assert.Equal("ok", git.State);
        Assert.Equal(@"2.49.0 · C:\Git\git.exe", git.Detail);
    }

    [Fact]
    public void Kein_Editor_und_keiner_eingestellt_ist_eine_Warnung_ohne_Link()
    {
        var editor = Item(Prerequisites.Build(Inputs(Claude, editors: [])), "editor");
        Assert.Equal("warn", editor.State);
        Assert.Equal("Kein Editor gefunden – „In Editor öffnen“ fragt dann nach.", editor.Hint);
        Assert.Null(editor.Link);
    }

    [Fact]
    public void Eingestellter_Editor_gilt_auch_ohne_Fund()
    {
        Assert.Equal("ok", Item(Prerequisites.Build(Inputs(Claude, editors: [], configured: true)), "editor").State);
        Assert.Equal("Visual Studio Code", Item(Prerequisites.Build(Inputs(Claude)), "editor").Detail);
    }

    // ---- Messwerte des Hosts

    [Fact]
    public void Editor_eingestellt_heißt_Voreinstellung_nicht_auto_oder_ein_Pfad()
    {
        var standard = new CockpitConfig();
        Assert.Equal("auto", CockpitConfig.EditorPresetAuto);
        Assert.Equal(CockpitConfig.EditorPresetAuto, standard.EditorPreset);
        Assert.Equal(CockpitConfig.EditorPresetAuto, CockpitConfig.EditorPresetValues[0]);
        Assert.False(Prerequisites.EditorConfigured(standard));
        Assert.False(Prerequisites.EditorConfigured(standard with { EditorPath = "   " }));
        Assert.True(Prerequisites.EditorConfigured(standard with { EditorPreset = "vscode" }));
        Assert.True(Prerequisites.EditorConfigured(standard with { EditorPreset = "custom" }));
        Assert.True(Prerequisites.EditorConfigured(standard with { EditorPath = @"C:\Tools\edit.exe" }));
    }

    [Fact]
    public void Claude_Version_ist_die_erste_Zeile_der_Ausgabe()
    {
        Assert.Equal(["--version"], ClaudeCliArgs.Version);
        Assert.Equal(TimeSpan.FromSeconds(5), ClaudeCliArgs.VersionTimeout);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)ClaudeCliArgs.Version).Add("--json"));

        Assert.Equal("2.1.319 (Claude Code)", ClaudeCliArgs.VersionLine("2.1.319 (Claude Code)\r\n"));
        Assert.Equal("2.1.319 (Claude Code)", ClaudeCliArgs.VersionLine("\n  \r\n  2.1.319 (Claude Code)  \nzweite Zeile\n"));
        Assert.Equal("2.1.319", ClaudeCliArgs.VersionLine((char)0xFEFF + "2.1.319"));                         // BOM zählt nicht
        Assert.Equal("2.1.319 x", ClaudeCliArgs.VersionLine("2.1.319\tx\u001b"));                        // Steuerzeichen weg
        Assert.Null(ClaudeCliArgs.VersionLine(null));
        Assert.Null(ClaudeCliArgs.VersionLine(""));
        Assert.Null(ClaudeCliArgs.VersionLine(" \r\n\t\n"));
        var line = ClaudeCliArgs.VersionLine(new string('9', 500));
        Assert.NotNull(line);
        Assert.True(line.Length <= ClaudeCliArgs.MaxVersionLine);
    }

    [Fact]
    public void WebView2_nennt_die_Version()
    {
        var wv = Item(Prerequisites.Build(Inputs(Claude)), "webview2");
        Assert.Equal("ok", wv.State);
        Assert.Equal("142.0.1", wv.Detail);
        Assert.Equal("missing", Item(Prerequisites.Build(Inputs(Claude, wv: null)), "webview2").State);
    }
}
