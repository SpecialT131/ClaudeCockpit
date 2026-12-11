// SessionSwitchSettingsTests.cs – Einstellungen der Wechsel-Automatik
// Zweck: Lesen von sessionSwitch.* und notifications.sessionSwitch in ConfigStore (Standard, Grenzen ohne Klemmen,
//        Projektliste mit ungültigem Element), SessionSwitchPrompt.IsValid, SessionSwitchSettings.From (Projekt je
//        Arbeitsordner) und SessionSwitchConfigEdit (Schreiben eines Projekts, Reihenfolge und Felder bleiben).
// Stand: 2026-12-10
using System.Text.Json.Nodes;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Core.SessionSwitch;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchSettingsTests
{
    private static ConfigLoadResult Load(TempDir dir, string json)
    {
        var path = dir.Combine("config.json");
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
        return ConfigStore.Load(path);
    }

    private static int Get(CockpitConfig c, string key) => key switch
    {
        "maxInRow" => c.SessionSwitchMaxInRow,
        "minMinutes" => c.SessionSwitchMinMinutes,
        "countdownSeconds" => c.SessionSwitchCountdownSeconds,
        "quietSeconds" => c.SessionSwitchQuietSeconds,
        "reportPercent" => c.SessionSwitchReportPercent,
        _ => throw new ArgumentException(key),
    };

    [Fact]
    public void Standardwerte_ohne_Abschnitt()
    {
        using var dir = new TempDir();
        var r = Load(dir, "{}");
        Assert.Empty(r.Warnings);
        var c = r.Config;
        Assert.Empty(c.SessionSwitchProjects);
        Assert.True(c.SessionSwitchProjectsValid);
        Assert.Null(c.SessionSwitchPrompt);
        Assert.Equal(3, c.SessionSwitchMaxInRow);
        Assert.Equal(30, c.SessionSwitchMinMinutes);
        Assert.Equal(10, c.SessionSwitchCountdownSeconds);
        Assert.Equal(5, c.SessionSwitchQuietSeconds);
        Assert.Equal(30, c.SessionSwitchReportPercent);
        Assert.True(c.NotificationsSessionSwitch);
        Assert.Equal(CockpitConfig.Default, c);
    }

    [Theory]
    [InlineData("maxInRow", "0", false, 3)]
    [InlineData("maxInRow", "21", false, 3)]
    [InlineData("maxInRow", "1", true, 1)]
    [InlineData("maxInRow", "20", true, 20)]
    [InlineData("minMinutes", "0", false, 30)]
    [InlineData("minMinutes", "1441", false, 30)]
    [InlineData("minMinutes", "1", true, 1)]
    [InlineData("minMinutes", "1440", true, 1440)]
    [InlineData("countdownSeconds", "-1", false, 10)]
    [InlineData("countdownSeconds", "61", false, 10)]
    [InlineData("countdownSeconds", "0", true, 0)]
    [InlineData("countdownSeconds", "60", true, 60)]
    [InlineData("quietSeconds", "1", false, 5)]
    [InlineData("quietSeconds", "61", false, 5)]
    [InlineData("quietSeconds", "2", true, 2)]
    [InlineData("quietSeconds", "60", true, 60)]
    [InlineData("reportPercent", "0", false, 30)]
    [InlineData("reportPercent", "96", false, 30)]
    [InlineData("reportPercent", "1", true, 1)]
    [InlineData("reportPercent", "95", true, 95)]
    public void Grenzen(string key, string raw, bool valid, int expected)
    {
        using var dir = new TempDir();
        var r = Load(dir, $$$"""{"sessionSwitch":{"{{{key}}}":{{{raw}}}}}""");
        Assert.Equal(expected, Get(r.Config, key));
        if (valid) Assert.Empty(r.Warnings);
        else Assert.Single(r.Warnings, w => w.Contains($"„sessionSwitch.{key}“", StringComparison.Ordinal));
    }

    [Fact]
    public void Benachrichtigung_ungültig_ist_Standard_mit_Warnung()
    {
        using var dir = new TempDir();
        var r = Load(dir, """{"notifications":{"sessionSwitch":"ja"}}""");
        Assert.True(r.Config.NotificationsSessionSwitch);
        Assert.Single(r.Warnings, w => w.Contains("„notifications.sessionSwitch“", StringComparison.Ordinal));
        var off = Load(dir, """{"notifications":{"sessionSwitch":false}}""");
        Assert.False(off.Config.NotificationsSessionSwitch);
        Assert.Empty(off.Warnings);
    }

    [Fact]
    public void Projektliste_gültig()
    {
        using var dir = new TempDir();
        var r = Load(dir, """{"sessionSwitch":{"projects":[{"path":"C:\\p","auto":true,"ownRoutine":true}]}}""");
        Assert.Empty(r.Warnings);
        Assert.True(r.Config.SessionSwitchProjectsValid);
        Assert.Equal(new SessionSwitchProject(@"C:\p", true, false, true, null), Assert.Single(r.Config.SessionSwitchProjects));
    }

    [Fact]
    public void Doppelte_Pfade_das_erste_gilt()
    {
        using var dir = new TempDir();
        var r = Load(dir, """{"sessionSwitch":{"projects":[{"path":"C:\\p","auto":true},{"path":"C:\\p","routine":true,"folder":"x"}]}}""");
        Assert.Empty(r.Warnings);
        Assert.Equal(new SessionSwitchProject(@"C:\p", true, false, false, null), Assert.Single(r.Config.SessionSwitchProjects));
    }

    [Theory]
    [InlineData("""{"auto":true}""")]
    [InlineData("""{"path":""}""")]
    [InlineData("""{"path":"C:\\p","auto":"ja"}""")]
    [InlineData("""{"path":"C:\\p","folder":""}""")]
    [InlineData("5")]
    public void Ungültiges_Element_macht_die_Liste_ungültig(string element)
    {
        using var dir = new TempDir();
        var r = Load(dir, $$$"""{"sessionSwitch":{"projects":[{"path":"C:\\ok"},{{{element}}}]}}""");
        Assert.Empty(r.Config.SessionSwitchProjects);
        Assert.False(r.Config.SessionSwitchProjectsValid);
        Assert.Single(r.Warnings, w => w.Contains("„sessionSwitch.projects“", StringComparison.Ordinal));
    }

    [Fact]
    public void Prompt_fehlt_oder_null_ohne_Warnung_ungültig_mit_Warnung()
    {
        using var dir = new TempDir();
        Assert.Empty(Load(dir, """{"sessionSwitch":{"prompt":null}}""").Warnings);
        var ok = Load(dir, """{"sessionSwitch":{"prompt":"Weiter bitte."}}""");
        Assert.Empty(ok.Warnings);
        Assert.Equal("Weiter bitte.", ok.Config.SessionSwitchPrompt);
        var bad = Load(dir, """{"sessionSwitch":{"prompt":"/clear"}}""");
        Assert.Null(bad.Config.SessionSwitchPrompt);
        Assert.Single(bad.Warnings, w => w.Contains("„sessionSwitch.prompt“", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("weiter", true)]
    [InlineData("Weiter bitte.", true)]
    [InlineData("2. Schritt", true)]
    [InlineData("Ä", true)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" weiter", false)]
    [InlineData("/clear", false)]
    [InlineData("!ls", false)]
    [InlineData("#x", false)]
    [InlineData("@datei", false)]
    [InlineData("a\nb", false)]
    [InlineData("a\u2028b", false)]
    [InlineData("a\tb", false)]
    public void Prompt_Regeln(string? text, bool valid) => Assert.Equal(valid, SessionSwitchPrompt.IsValid(text));

    [Fact]
    public void Prompt_Länge()
    {
        Assert.True(SessionSwitchPrompt.IsValid(new string('a', 200)));
        Assert.False(SessionSwitchPrompt.IsValid(new string('a', 201)));
    }

    [Fact]
    public void Settings_From_findet_das_Projekt()
    {
        var c = CockpitConfig.Default with
        {
            SessionSwitchProjects = [new SessionSwitchProject(@"C:\Work\Proj", true, true, true, "berichte")],
            SessionSwitchMaxInRow = 7,
        };
        var s = SessionSwitchSettings.From(c, @"c:\work\PROJ\", "weiter");
        Assert.True(s.Listed);
        Assert.True(s.Auto);
        Assert.True(s.Routine);
        Assert.True(s.OwnRoutine);
        Assert.True(s.HasLoader);
        Assert.Equal("berichte", s.Folder);
        Assert.Equal("weiter", s.Prompt);
        Assert.Equal(7, s.MaxInRow);
        Assert.True(s.ProjectsValid);

        Assert.False(SessionSwitchSettings.From(c, @"C:\Work\Proj\sub", "weiter").Listed);

        var plain = CockpitConfig.Default with { SessionSwitchProjects = [new SessionSwitchProject(@"C:\p", true, false, false, null)], SessionSwitchPrompt = "go on" };
        var t = SessionSwitchSettings.From(plain, @"C:\p", "weiter");
        Assert.Equal(SessionSwitchSettings.DefaultFolder, t.Folder);
        Assert.Equal("go on", t.Prompt);
        Assert.False(t.HasLoader);

        var none = SessionSwitchSettings.From(CockpitConfig.Default, @"C:\p", "weiter");
        Assert.False(none.Listed);
        Assert.False(none.Auto);
        Assert.Equal("weiter", none.Prompt);
    }

    [Fact]
    public void SetProject_neu_und_bestehend()
    {
        var c = CockpitConfig.Default with
        {
            SessionSwitchProjects =
            [
                new SessionSwitchProject(@"C:\a", false, false, false, null),
                new SessionSwitchProject(@"C:\Work\Proj", false, true, false, "berichte"),
                new SessionSwitchProject(@"C:\z", true, false, true, null),
            ],
        };

        var existing = SessionSwitchConfigEdit.SetProject(c, @"c:\work\proj\", auto: true, ownRoutine: true)!;
        var pair = Assert.Single(existing);
        Assert.Equal("sessionSwitch.projects", pair.Key);
        var arr = pair.Value!.AsArray();
        Assert.Equal(3, arr.Count);
        Assert.Equal(@"C:\a", (string?)arr[0]!["path"]);
        Assert.Equal(@"C:\Work\Proj", (string?)arr[1]!["path"]);
        Assert.True((bool)arr[1]!["auto"]!);
        Assert.True((bool)arr[1]!["ownRoutine"]!);
        Assert.True((bool)arr[1]!["routine"]!);
        Assert.Equal("berichte", (string?)arr[1]!["folder"]);
        Assert.Equal(@"C:\z", (string?)arr[2]!["path"]);
        Assert.False((bool)arr[2]!["routine"]!);
        Assert.False(((JsonObject)arr[0]!).ContainsKey("folder"));

        var added = SessionSwitchConfigEdit.SetProject(c, @"C:\neu", auto: true, ownRoutine: false)!;
        var list = Assert.Single(added).Value!.AsArray();
        Assert.Equal(4, list.Count);
        var last = (JsonObject)list[3]!;
        Assert.Equal(@"C:\neu", (string?)last["path"]);
        Assert.True((bool)last["auto"]!);
        Assert.False((bool)last["routine"]!);
        Assert.False((bool)last["ownRoutine"]!);
        Assert.False(last.ContainsKey("folder"));

        var applied = SessionSwitchConfigEdit.Apply(c, @"C:\neu", true, false);
        Assert.Equal(4, applied.SessionSwitchProjects.Count);
        Assert.Equal(new SessionSwitchProject(@"C:\neu", true, false, false, null), applied.SessionSwitchProjects[3]);
        var again = SessionSwitchConfigEdit.Apply(c, @"c:\WORK\proj", false, false);
        Assert.Equal(new SessionSwitchProject(@"C:\Work\Proj", false, true, false, "berichte"), again.SessionSwitchProjects[1]);
    }

    [Fact]
    public void SetProject_bei_ungültiger_Liste_null()
    {
        var c = CockpitConfig.Default with { SessionSwitchProjectsValid = false };
        Assert.Null(SessionSwitchConfigEdit.SetProject(c, @"C:\p", true, false));
        Assert.Same(c, SessionSwitchConfigEdit.Apply(c, @"C:\p", true, false));
    }

    [Fact]
    public void SetProject_Ergebnis_lässt_sich_schreiben_und_wieder_lesen()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        var values = SessionSwitchConfigEdit.SetProject(CockpitConfig.Default, @"C:\p", true, true)!;
        Assert.Null(ConfigStore.SaveJsonValues(path, values));
        var r = ConfigStore.Load(path);
        Assert.Empty(r.Warnings);
        Assert.Equal(new SessionSwitchProject(@"C:\p", true, false, true, null), Assert.Single(r.Config.SessionSwitchProjects));
    }
}
