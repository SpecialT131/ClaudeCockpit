// SessionSwitchSettingsTests.cs – Einstellungen der Wechsel-Automatik
// Zweck: Lesen von sessionSwitch.* und notifications.sessionSwitch in ConfigStore (Standard, Grenzen ohne Klemmen,
//        Projektliste mit ungültigem Element), SessionSwitchPrompt.IsValid, SessionSwitchSettings.From (Projekt je
//        Arbeitsordner) und SessionSwitchConfigEdit (Schreiben eines Projekts, Reihenfolge und Felder bleiben).
// Stand: 2026-12-22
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

    // ---- Stufen der Übergabe-Routine, Lader ab Start, Schalter routine

    private static string Section(string inner) => "{\"sessionSwitch\":{" + inner + "}}";

    private static void AssertLevels(ConfigLoadResult r, int remind, int[] switches, int warnings)
    {
        Assert.Equal(remind, r.Config.SessionSwitchRemindPercent);
        Assert.Equal(switches, r.Config.SessionSwitchSwitchPercents.ToArray());
        Assert.Equal(warnings, r.Warnings.Count);
    }

    [Fact]
    public void Standardwerte_ohne_neue_Schlüssel()
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"projects\":[]"));
        AssertLevels(r, 35, [40, 45], 0);
        Assert.Equal(14, r.Config.SessionSwitchOpenReportDays);
    }

    [Theory]
    [InlineData("29")]
    [InlineData("96")]
    [InlineData("50.5")]
    [InlineData("\"40\"")]
    public void RemindPercent_außerhalb_Standard_mit_Warnung(string raw)
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"reportPercent\":30,\"remindPercent\":" + raw));
        AssertLevels(r, 35, [40, 45], 1);
        Assert.Contains("sessionSwitch.remindPercent", r.Warnings[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[40, 40]")]
    [InlineData("[45, 40]")]
    [InlineData("[40, 45, 50, 55, 60, 65]")]
    [InlineData("[29]")]
    [InlineData("[96]")]
    [InlineData("[40.5]")]
    [InlineData("\"40\"")]
    public void SwitchPercents_ungültig_Standard_mit_Warnung(string raw)
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"reportPercent\":30,\"switchPercents\":" + raw));
        AssertLevels(r, 35, [40, 45], 1);
        Assert.Contains("sessionSwitch.switchPercents", r.Warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void SwitchPercents_gültige_Werte()
    {
        using var dir = new TempDir();
        AssertLevels(Load(dir, Section("\"reportPercent\":30,\"switchPercents\":[50]")), 35, [50], 0);
        AssertLevels(Load(dir, Section("\"reportPercent\":30,\"switchPercents\":[30,95]")), 30, [30, 95], 0);
    }

    [Theory]
    [InlineData("40", "[40, 45]")]
    [InlineData("42", "[41]")]
    public void Remind_nicht_unter_erster_Wechselstufe_beide_Standard(string remind, string switches)
    {
        using var dir = new TempDir();
        var r = Load(dir, Section($"\"reportPercent\":30,\"remindPercent\":{remind},\"switchPercents\":{switches}"));
        AssertLevels(r, 35, [40, 45], 1);
    }

    [Fact]
    public void Rückfall_je_Schlüssel_remind_ungültig_Stufen_bleiben()
    {
        // Nur der ungültige Schlüssel fällt zurück; beide erst beim Widerspruch.
        using var dir = new TempDir();
        var r = Load(dir, Section("\"reportPercent\":30,\"remindPercent\":20,\"switchPercents\":[50,60]"));
        AssertLevels(r, 35, [50, 60], 1);
        Assert.Contains("sessionSwitch.remindPercent", r.Warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Rückfall_je_Schlüssel_Stufen_ungültig_remind_bleibt()
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"reportPercent\":30,\"remindPercent\":38,\"switchPercents\":\"x\""));
        AssertLevels(r, 38, [40, 45], 1);
        Assert.Contains("sessionSwitch.switchPercents", r.Warnings[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Rückfall_der_Erinnerung_liegt_nie_über_der_ersten_Stufe()
    {
        using var dir = new TempDir();
        AssertLevels(Load(dir, Section("\"reportPercent\":30,\"remindPercent\":20,\"switchPercents\":[32]")), 32, [32], 1);
    }

    [Fact]
    public void Fehlende_Schlüssel_unter_reportPercent_abgeleitet_ohne_Warnung()
    {
        using var dir = new TempDir();
        AssertLevels(Load(dir, Section("\"reportPercent\":50")), 50, [55, 60], 0);
        AssertLevels(Load(dir, Section("\"reportPercent\":92")), 92, [95], 0);
        AssertLevels(Load(dir, Section("\"reportPercent\":95")), 95, [95], 0);
        AssertLevels(Load(dir, Section("\"reportPercent\":35")), 35, [40, 45], 0);
        // Erinnerung nie hinter der ersten Wechselstufe
        AssertLevels(Load(dir, Section("\"reportPercent\":30,\"switchPercents\":[32]")), 32, [32], 0);
    }

    [Fact]
    public void Ungültiger_gesetzter_Wert_abgeleiteter_Standard_mit_Warnung()
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"reportPercent\":50,\"switchPercents\":[45]"));
        AssertLevels(r, 50, [55, 60], 1);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("91", false)]
    [InlineData("1", true)]
    [InlineData("90", true)]
    public void OpenReportDays_Grenzen(string raw, bool valid)
    {
        using var dir = new TempDir();
        var r = Load(dir, Section("\"openReportDays\":" + raw));
        Assert.Equal(valid ? int.Parse(raw, System.Globalization.CultureInfo.InvariantCulture) : 14, r.Config.SessionSwitchOpenReportDays);
        Assert.Equal(valid ? 0 : 1, r.Warnings.Count);
    }

    [Fact]
    public void Zweimal_laden_ergibt_gleiche_Konfiguration()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, Section("\"switchPercents\":[41,46]"), new System.Text.UTF8Encoding(false));
        Assert.Equal(ConfigStore.Load(path).Config, ConfigStore.Load(path).Config);
        Assert.Equal(CockpitConfig.Default, ConfigStore.Load(dir.Combine("fehlt.json")).Config);
    }

    [Fact]
    public void HasLoader_nur_mit_RoutineActive()
    {
        static SessionSwitchSettings Make(bool routine, bool active, bool own) =>
            SessionSwitchSettings.From(CockpitConfig.Default with
            {
                SessionSwitchProjects = [new SessionSwitchProject(@"C:\p", true, routine, own, null)],
            }, @"C:\p", "weiter", active);
        Assert.False(Make(true, false, false).HasLoader);
        Assert.True(Make(true, true, false).HasLoader);
        Assert.False(Make(false, true, false).HasLoader);
        Assert.True(Make(false, false, true).HasLoader);
        Assert.True(Make(true, true, false).RoutineActive);
        Assert.False(SessionSwitchSettings.From(CockpitConfig.Default, @"C:\p", "weiter").RoutineActive);
    }

    private static CockpitConfig WithProject(SessionSwitchProject p) =>
        CockpitConfig.Default with { SessionSwitchProjects = [p] };

    private static JsonObject Single(IReadOnlyList<KeyValuePair<string, JsonNode?>>? values) =>
        (JsonObject)Assert.Single(Assert.Single(values!).Value!.AsArray())!;

    [Fact]
    public void SetProject_routine_null_behält_Routine()
    {
        var c = WithProject(new SessionSwitchProject(@"C:\p", false, true, false, "x"));
        var o = Single(SessionSwitchConfigEdit.SetProject(c, @"C:\p", true, false));
        Assert.True((bool)o["routine"]!);
        Assert.Equal("x", (string?)o["folder"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetProject_Routine_an_schreibt_Cockpit_Ordner(bool auto)
    {
        var o = Single(SessionSwitchConfigEdit.SetProject(CockpitConfig.Default, @"C:\p", auto, false, routine: true));
        Assert.True((bool)o["routine"]!);
        Assert.Equal(ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder, (string?)o["folder"]);
    }

    [Fact]
    public void SetProject_Routine_an_behält_vorhandenen_Ordner()
    {
        var c = WithProject(new SessionSwitchProject(@"C:\p", false, false, false, "docs/uebergabe"));
        var o = Single(SessionSwitchConfigEdit.SetProject(c, @"C:\p", false, false, routine: true));
        Assert.Equal("docs/uebergabe", (string?)o["folder"]);
    }

    [Fact]
    public void SetProject_Routine_an_mit_eigener_Routine_ohne_Ordner()
    {
        var o = Single(SessionSwitchConfigEdit.SetProject(CockpitConfig.Default, @"C:\p", false, true, routine: true));
        Assert.False(o.ContainsKey("folder"));
    }

    [Fact]
    public void SetProject_Routine_aus_lässt_Ordner_stehen()
    {
        var c = WithProject(new SessionSwitchProject(@"C:\p", false, true, false, ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder));
        var o = Single(SessionSwitchConfigEdit.SetProject(c, @"C:\p", false, false, routine: false));
        Assert.False((bool)o["routine"]!);
        Assert.Equal(ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder, (string?)o["folder"]);
    }

    [Fact]
    public void Wechsel_zur_eigenen_Routine_entfernt_Cockpit_Ordner()
    {
        // Routine an → aus → eigene Routine an: Schicht A soll wieder im Standardordner suchen, wo die eigene Routine schreibt.
        var cockpit = ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder;
        var on = SessionSwitchConfigEdit.Apply(CockpitConfig.Default, @"C:\p", true, false, routine: true);
        var off = SessionSwitchConfigEdit.Apply(on, @"C:\p", true, false, routine: false);
        Assert.Equal(cockpit, Assert.Single(off.SessionSwitchProjects).Folder);
        var own = SessionSwitchConfigEdit.Apply(off, @"C:\p", true, true);
        Assert.Null(Assert.Single(own.SessionSwitchProjects).Folder);
        Assert.False(Single(SessionSwitchConfigEdit.SetProject(off, @"C:\p", true, true)).ContainsKey("folder"));

        // Beide an, danach Routine aus: ebenso.
        var both = SessionSwitchConfigEdit.Apply(on, @"C:\p", true, true, routine: true);
        Assert.Equal(cockpit, Assert.Single(both.SessionSwitchProjects).Folder);
        Assert.Null(Assert.Single(SessionSwitchConfigEdit.Apply(both, @"C:\p", true, true, routine: false).SessionSwitchProjects).Folder);
    }

    [Fact]
    public void Eigene_Routine_behält_anderen_Ordner()
    {
        var c = WithProject(new SessionSwitchProject(@"C:\p", false, false, false, "docs/uebergabe"));
        var p = Assert.Single(SessionSwitchConfigEdit.Apply(c, @"C:\p", true, true).SessionSwitchProjects);
        Assert.Equal("docs/uebergabe", p.Folder);
    }

    [Fact]
    public void Apply_routine_an_ändert_Konfiguration_im_Speicher()
    {
        var c = SessionSwitchConfigEdit.Apply(CockpitConfig.Default, @"C:\p", false, false, routine: true);
        var p = Assert.Single(c.SessionSwitchProjects);
        Assert.True(p.Routine);
        Assert.Equal(ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder, p.Folder);
    }

    [Fact]
    public void Apply_Automatik_bei_Routine_an_ohne_Ordner_setzt_Cockpit_Ordner()
    {
        var c = WithProject(new SessionSwitchProject(@"C:\p", false, true, false, null));
        var p = Assert.Single(SessionSwitchConfigEdit.Apply(c, @"C:\p", true, false).SessionSwitchProjects);
        Assert.Equal(ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder, p.Folder);
        // idempotent
        var again = SessionSwitchConfigEdit.Apply(SessionSwitchConfigEdit.Apply(c, @"C:\p", true, false), @"C:\p", true, false);
        Assert.Equal(p, Assert.Single(again.SessionSwitchProjects));
    }

    [Fact]
    public void SetProject_nach_Apply_speichert_routine()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        var applied = SessionSwitchConfigEdit.Apply(CockpitConfig.Default, @"C:\p", true, false, routine: true);
        Assert.Null(ConfigStore.SaveJsonValues(path, SessionSwitchConfigEdit.SetProject(applied, @"C:\p", true, false, routine: true)!));
        var p = Assert.Single(ConfigStore.Load(path).Config.SessionSwitchProjects);
        Assert.True(p.Routine);
        Assert.Equal(ClaudeCockpit.Core.Handover.HandoverDefaults.CockpitFolder, p.Folder);
    }
}
