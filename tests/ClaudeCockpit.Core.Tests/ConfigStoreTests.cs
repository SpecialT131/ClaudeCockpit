// ConfigStoreTests.cs – Einstellungen der Gruppe „Ganzes Projekt“ im Reiter „Artefakte“
// Stand: 2026-12-08
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Config;
using ClaudeCockpit.Tests.Shared;

namespace ClaudeCockpit.Core.Tests;

public sealed partial class ConfigStoreTests
{
    private static string WriteConfig(TempDir dir, string json)
    {
        var path = dir.Combine("config.json");
        File.WriteAllText(path, json, new UTF8Encoding(false));
        return path;
    }

    private static ConfigLoadResult LoadJson(TempDir dir, string json) => ConfigStore.Load(WriteConfig(dir, json));

    [Fact]
    public void Artifacts_project_Standard_und_unbekannt()
    {
        Assert.Equal("recent", CockpitConfig.Default.ArtifactsProjectSort);
        Assert.False(CockpitConfig.Default.ArtifactsProjectOpen);

        using var dir = new TempDir();
        // Fehlend (ohne Abschnitt, leerer Abschnitt, nur der andere Schlüssel): Standard ohne Warnung.
        foreach (var json in new[] { """{"fontSize":16}""", """{"artifacts":{}}""", """{"artifacts":{"inApp":true}}""" })
        {
            var missing = LoadJson(dir, json);
            Assert.Empty(missing.Warnings);
            Assert.Equal("recent", missing.Config.ArtifactsProjectSort);
            Assert.False(missing.Config.ArtifactsProjectOpen);
        }

        foreach (var sort in CockpitConfig.ArtifactsProjectSortValues)
        {
            var r = LoadJson(dir, $$$"""{"artifacts":{"projectSort":"{{{sort}}}","projectOpen":true}}""");
            Assert.Empty(r.Warnings);
            Assert.Equal(sort, r.Config.ArtifactsProjectSort);
            Assert.True(r.Config.ArtifactsProjectOpen);
        }
        Assert.NotEqual(CockpitConfig.Default, LoadJson(dir, """{"artifacts":{"projectSort":"name"}}""").Config);   // Vergleich nach Wert

        // Unbekannt: Standard, je Schlüssel eine Warnung.
        foreach (var bad in new[] { "\"x\"", "\"Name\"", "\"\"", "1", "null", "true", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"artifacts":{"projectSort":{{{bad}}}}}""");
            Assert.Equal("recent", r.Config.ArtifactsProjectSort);
            Assert.Single(r.Warnings, w => w.Contains("„artifacts.projectSort“", StringComparison.Ordinal));
        }
        foreach (var bad in new[] { "\"true\"", "1", "null", "{}" })
        {
            var r = LoadJson(dir, $$$"""{"artifacts":{"projectOpen":{{{bad}}}}}""");
            Assert.False(r.Config.ArtifactsProjectOpen);
            Assert.Single(r.Warnings, w => w.Contains("„artifacts.projectOpen“", StringComparison.Ordinal));
        }

        // An die Seite in config.sidebar, am Ende hinter tasksMcp.
        var view = JsonSerializer.Serialize((CockpitConfig.Default with { ArtifactsProjectSort = "created", ArtifactsProjectOpen = true }).ToSidebarView());
        Assert.Equal("""{"autoOpen":true,"autoCloseSeconds":60,"width":380,"artifactsInApp":true,"tasksMcp":false,"statsMcp":false,"artifactsProjectSort":"created","artifactsProjectOpen":true}""", view);
        using var standard = JsonDocument.Parse(HostMessages.Config(CockpitConfig.Default));
        var sidebar = standard.RootElement.GetProperty("sidebar");
        Assert.Equal("recent", sidebar.GetProperty("artifactsProjectSort").GetString());
        Assert.False(sidebar.GetProperty("artifactsProjectOpen").GetBoolean());
    }

    [Fact]
    public void Artifacts_project_Schreiben_erhaelt_die_uebrigen_Schluessel()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{ "fontSize": 16, "artifacts": { "inApp": true, "other": 1 } }""");
        Assert.Null(ConfigStore.SaveJsonValues(path,
            [new("artifacts.projectSort", JsonValue.Create("name")), new("artifacts.projectOpen", JsonValue.Create(true))]));
        var r = ConfigStore.Load(path);
        Assert.Empty(r.Warnings);
        Assert.Equal("name", r.Config.ArtifactsProjectSort);
        Assert.True(r.Config.ArtifactsProjectOpen);
        Assert.True(r.Config.ArtifactsInApp);
        Assert.Equal(16, r.Config.FontSize);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // ---- Einstellungen der Zentrale

    [Fact]
    public void Central_Standardwerte_und_Werte()
    {
        var d = CockpitConfig.Default;
        Assert.Equal("project", d.CentralListMode);
        Assert.Equal("30d", d.CentralPeriod);
        Assert.False(d.CentralOnlyActive);
        Assert.Equal(60, d.CentralAgentsPoll);
        Assert.Equal(["project", "time"], CockpitConfig.CentralListModeValues);
        Assert.Equal(["today", "7d", "30d", "all"], CockpitConfig.CentralPeriodValues);
        Assert.Equal(15, CockpitConfig.MinCentralAgentsPoll);
        Assert.Equal(3600, CockpitConfig.MaxCentralAgentsPoll);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)CockpitConfig.CentralPeriodValues)[0] = "x");

        using var dir = new TempDir();
        foreach (var json in new[] { """{"fontSize":16}""", """{"central":{}}""" })
        {
            var missing = LoadJson(dir, json);
            Assert.Empty(missing.Warnings);
            Assert.Equal(("project", "30d", false, 60),
                (missing.Config.CentralListMode, missing.Config.CentralPeriod, missing.Config.CentralOnlyActive, missing.Config.CentralAgentsPoll));
        }
        foreach (var mode in CockpitConfig.CentralListModeValues)
        foreach (var period in CockpitConfig.CentralPeriodValues)
        {
            var r = LoadJson(dir, $$$"""{"central":{"listMode":"{{{mode}}}","period":"{{{period}}}","onlyActive":true,"agentsPoll":15}}""");
            Assert.True(r.Warnings.Count == 0, string.Join(" | ", r.Warnings));
            Assert.Equal((mode, period, true, 15), (r.Config.CentralListMode, r.Config.CentralPeriod, r.Config.CentralOnlyActive, r.Config.CentralAgentsPoll));
        }
        Assert.NotEqual(CockpitConfig.Default, LoadJson(dir, """{"central":{"listMode":"time"}}""").Config);   // Vergleich nach Wert
    }

    [Fact]
    public void Central_ungueltig_gilt_der_Standard_mit_Warnung()
    {
        using var dir = new TempDir();
        foreach (var (key, bad, check) in new (string, string, Func<CockpitConfig, bool>)[]
                 {
                     ("listMode", "\"Project\"", c => c.CentralListMode == "project"),
                     ("listMode", "\"zeit\"", c => c.CentralListMode == "project"),
                     ("listMode", "1", c => c.CentralListMode == "project"),
                     ("period", "\"30\"", c => c.CentralPeriod == "30d"),
                     ("period", "\"7D\"", c => c.CentralPeriod == "30d"),
                     ("period", "null", c => c.CentralPeriod == "30d"),
                     ("onlyActive", "\"true\"", c => !c.CentralOnlyActive),
                     ("onlyActive", "1", c => !c.CentralOnlyActive),
                 })
        {
            var r = LoadJson(dir, $$$"""{"central":{"{{{key}}}":{{{bad}}}}}""");
            Assert.True(check(r.Config), $"{key} = {bad}");
            Assert.Single(r.Warnings, w => w.Contains($"„central.{key}“", StringComparison.Ordinal));
        }
    }

    [Theory]   // 0 = aus, sonst 15–3600 Sekunden; alles andere Warnung und Standard 60 (kein Klemmen)
    [InlineData("0", 0, true)]
    [InlineData("15", 15, true)]
    [InlineData("60", 60, true)]
    [InlineData("3600", 3600, true)]
    [InlineData("5", 60, false)]
    [InlineData("1", 60, false)]
    [InlineData("14", 60, false)]
    [InlineData("3601", 60, false)]
    [InlineData("-1", 60, false)]
    [InlineData("60.5", 60, false)]
    [InlineData("\"60\"", 60, false)]
    [InlineData("null", 60, false)]
    [InlineData("true", 60, false)]
    public void Central_agentsPoll_null_oder_15_bis_3600(string value, int expected, bool valid)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$$"""{"central":{"agentsPoll":{{{value}}}}}""");
        Assert.Equal(expected, r.Config.CentralAgentsPoll);
        if (valid)
        {
            Assert.Empty(r.Warnings);
            return;
        }
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("„central.agentsPoll“", warning, StringComparison.Ordinal);
        Assert.EndsWith("(erlaubt: 0 oder ganze Zahl von 15 bis 3600); es gilt der Standardwert 60.", warning, StringComparison.Ordinal);
    }


    [Fact]
    public void Central_artifactTabsUnloadMinutes_Standard_30_und_Grenzen()
    {
        Assert.Equal(30, CockpitConfig.Default.CentralArtifactTabsUnloadMinutes);
        Assert.Equal(1, CockpitConfig.MinCentralArtifactTabsUnloadMinutes);
        Assert.Equal(1440, CockpitConfig.MaxCentralArtifactTabsUnloadMinutes);
    }

    [Theory]
    [InlineData("0", 0, true)]
    [InlineData("1", 1, true)]
    [InlineData("45", 45, true)]
    [InlineData("1440", 1440, true)]
    [InlineData("1441", 30, false)]
    [InlineData("-1", 30, false)]
    [InlineData("2.5", 30, false)]
    [InlineData("\"30\"", 30, false)]
    [InlineData("null", 30, false)]
    public void Central_artifactTabsUnloadMinutes_null_oder_1_bis_1440(string value, int expected, bool valid)
    {
        using var dir = new TempDir();
        var r = LoadJson(dir, $$$"""{"central":{"artifactTabsUnloadMinutes":{{{value}}}}}""");
        Assert.Equal(expected, r.Config.CentralArtifactTabsUnloadMinutes);
        if (valid)
        {
            Assert.Empty(r.Warnings);
            return;
        }
        var warning = Assert.Single(r.Warnings);
        Assert.Contains("„central.artifactTabsUnloadMinutes“", warning, StringComparison.Ordinal);
        Assert.EndsWith("(erlaubt: 0 oder ganze Zahl von 1 bis 1440); es gilt der Standardwert 30.", warning, StringComparison.Ordinal);
    }

    [Fact]
    public void Central_artifactTabsUnloadMinutes_nicht_in_der_Sicht_der_Seite()
    {
        var set = CockpitConfig.Default with { CentralArtifactTabsUnloadMinutes = 0 };
        Assert.Equal(JsonSerializer.Serialize(CockpitConfig.Default.ToCentralView()), JsonSerializer.Serialize(set.ToCentralView()));
        Assert.DoesNotContain("nload", JsonSerializer.Serialize(set.ToCentralView()), StringComparison.Ordinal);
    }
    [Fact]
    public void Central_Sicht_fuer_die_Seite()
    {
        Assert.Equal("""{"listMode":"project","period":"30d","onlyActive":false,"agentsPoll":60,"artifactsSort":"recent"}""",
            JsonSerializer.Serialize(CockpitConfig.Default.ToCentralView()));
        var set = CockpitConfig.Default with { CentralListMode = "time", CentralPeriod = "all", CentralOnlyActive = true, CentralAgentsPoll = 0 };
        Assert.Equal("""{"listMode":"time","period":"all","onlyActive":true,"agentsPoll":0,"artifactsSort":"recent"}""", JsonSerializer.Serialize(set.ToCentralView()));
    }

    [Fact]   // Sortierung des Bereichs „Artefakte“
    public void central_artifactsSort_Standard_recent_und_zurueckgeschrieben()
    {
        Assert.Equal(["recent", "name", "created"], CockpitConfig.CentralArtifactsSortValues);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)CockpitConfig.CentralArtifactsSortValues)[0] = "x");
        Assert.Equal("recent", CockpitConfig.Default.CentralArtifactsSort);

        using var dir = new TempDir();
        foreach (var json in new[] { """{"fontSize":16}""", """{"central":{}}""" })
        {
            var missing = LoadJson(dir, json);
            Assert.Empty(missing.Warnings);
            Assert.Equal("recent", missing.Config.CentralArtifactsSort);
        }
        foreach (var sort in CockpitConfig.CentralArtifactsSortValues)
        {
            var r = LoadJson(dir, $$$"""{"central":{"artifactsSort":"{{{sort}}}"}}""");
            Assert.Empty(r.Warnings);
            Assert.Equal(sort, r.Config.CentralArtifactsSort);
            Assert.Contains($"\"artifactsSort\":\"{sort}\"", JsonSerializer.Serialize(r.Config.ToCentralView()), StringComparison.Ordinal);
        }
        foreach (var bad in new[] { "\"Name\"", "\"zuletzt\"", "1", "null", "true" })
        {
            var r = LoadJson(dir, $$$"""{"central":{"artifactsSort":{{{bad}}}}}""");
            Assert.Equal("recent", r.Config.CentralArtifactsSort);
            Assert.Single(r.Warnings, w => w.Contains("„central.artifactsSort“", StringComparison.Ordinal));
        }

        // Schreiben über die Wahl der Zentrale erhält die übrigen Schlüssel; ohne Sortierung in der Nachricht bleibt der Wert.
        var path = WriteConfig(dir, """{ "fontSize": 16, "central": { "artifactsSort": "created", "agentsPoll": 0, "other": 1 } }""");
        Assert.Null(ConfigStore.SaveJsonValues(path, new ClaudeCockpit.Core.Central.CentralPrefs("time", "7d", true).ConfigValues()));
        var kept = ConfigStore.Load(path);
        Assert.Equal("created", kept.Config.CentralArtifactsSort);
        Assert.Null(ConfigStore.SaveJsonValues(path, new ClaudeCockpit.Core.Central.CentralPrefs("time", "7d", true, "name").ConfigValues()));
        var written = ConfigStore.Load(path);
        Assert.Empty(written.Warnings);
        Assert.Equal(("time", "7d", true, 0, "name"),
            (written.Config.CentralListMode, written.Config.CentralPeriod, written.Config.CentralOnlyActive, written.Config.CentralAgentsPoll, written.Config.CentralArtifactsSort));
        Assert.Equal(16, written.Config.FontSize);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void Central_Schreiben_erhaelt_die_uebrigen_Schluessel()
    {
        using var dir = new TempDir();
        var path = WriteConfig(dir, """{ "fontSize": 16, "central": { "agentsPoll": 0, "other": 1 } }""");
        Assert.Null(ConfigStore.SaveJsonValues(path,
            [new("central.listMode", JsonValue.Create("time")), new("central.period", JsonValue.Create("7d")), new("central.onlyActive", JsonValue.Create(true))]));
        var r = ConfigStore.Load(path);
        Assert.Empty(r.Warnings);
        Assert.Equal(("time", "7d", true, 0), (r.Config.CentralListMode, r.Config.CentralPeriod, r.Config.CentralOnlyActive, r.Config.CentralAgentsPoll));
        Assert.Equal(16, r.Config.FontSize);
        Assert.Contains("\"other\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

}
