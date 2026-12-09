// CentralPrefsTests.cs – Ansicht der Zentrale speichern (central-prefs → central.listMode, central.period, central.onlyActive)
// Zweck: Wert der
//        Schlange (eine Wahl, die neueste gewinnt) hin und zurück, nur bekannte Werte, Schreiben über ConfigStore.SaveJsonValues
//        erhält die übrigen Schlüssel und lädt wieder dieselbe Wahl, Übernahme in die Konfiguration ohne andere Felder.
// Stand: 2026-11-23
using System.Text;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Config;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralPrefsTests
{
    [Fact]
    public void Wert_der_Schlange_hin_und_zurueck_fuer_jede_Wahl()
    {
        foreach (var listMode in CockpitConfig.CentralListModeValues)
            foreach (var period in CockpitConfig.CentralPeriodValues)
                foreach (var onlyActive in new[] { true, false })
                {
                    var prefs = new CentralPrefs(listMode, period, onlyActive);
                    Assert.Equal(prefs, CentralPrefs.Decode(prefs.Encode()));
                }
        Assert.Equal("time|7d|true", new CentralPrefs("time", "7d", true).Encode());
    }

    [Theory]
    [InlineData("Project", "30d")]
    [InlineData("project", "30D")]
    [InlineData("", "30d")]
    [InlineData("project", "1y")]
    [InlineData("project|x", "30d")]
    public void Nur_bekannte_Werte(string listMode, string period)
    {
        Assert.Throws<ArgumentException>(() => new CentralPrefs(listMode, period, false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("project|30d")]
    [InlineData("project|30d|ja")]
    [InlineData("project|30d|true|x")]
    [InlineData("liste|30d|true")]
    public void Kaputter_Wert_der_Schlange_wirft(string value)
    {
        Assert.ThrowsAny<ArgumentException>(() => CentralPrefs.Decode(value));
    }

    [Fact]
    public void Schreiben_erhaelt_die_uebrigen_Schluessel_und_laedt_dieselbe_Wahl()
    {
        using var dir = new TempDir();
        var path = dir.Combine("config.json");
        File.WriteAllText(path, """{ "theme": "dark", "central": { "agentsPoll": 120, "eigen": 1 } }""", new UTF8Encoding(false));

        Assert.Null(ConfigStore.SaveJsonValues(path, new CentralPrefs("time", "today", true).ConfigValues()));

        var loaded = ConfigStore.Load(path);
        Assert.Empty(loaded.Warnings);
        Assert.Equal("time", loaded.Config.CentralListMode);
        Assert.Equal("today", loaded.Config.CentralPeriod);
        Assert.True(loaded.Config.CentralOnlyActive);
        Assert.Equal(120, loaded.Config.CentralAgentsPoll);
        Assert.Equal("dark", loaded.Config.Theme);
        Assert.Contains("\"eigen\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void Uebernahme_aendert_nur_die_drei_Felder()
    {
        var config = CockpitConfig.Default with { Theme = "light", CentralAgentsPoll = 0 };

        var applied = new CentralPrefs("time", "all", true).ApplyTo(config);

        Assert.Equal(config with { CentralListMode = "time", CentralPeriod = "all", CentralOnlyActive = true }, applied);
        Assert.Equal(new CentralPrefs("time", "all", true, "recent"), CentralPrefs.Of(applied));   // Of trägt die Sortierung der Konfiguration
    }

    // ---- optionale Sortierung des Bereichs „Artefakte“; null = bleibt unverändert

    [Fact]
    public void Sortierung_ist_optional_im_Wert_der_Schlange_alte_Werte_bleiben_lesbar()
    {
        Assert.Equal("time|7d|true", new CentralPrefs("time", "7d", true).Encode());   // ohne Sortierung wie bisher
        Assert.Equal("time|7d|true|name", new CentralPrefs("time", "7d", true, "name").Encode());
        foreach (var sort in CockpitConfig.CentralArtifactsSortValues)
        {
            var prefs = new CentralPrefs("project", "30d", false, sort);
            Assert.Equal(prefs, CentralPrefs.Decode(prefs.Encode()));
        }
        Assert.Null(CentralPrefs.Decode("time|7d|true").ArtifactsSort);
        Assert.Equal(new CentralPrefs("time", "7d", true), CentralPrefs.Decode("time|7d|true"));
    }

    [Theory]
    [InlineData("Name")]
    [InlineData("")]
    [InlineData("zuletzt")]
    [InlineData("name|x")]
    public void Unbekannte_Sortierung_wirft(string sort)
    {
        Assert.Throws<ArgumentException>(() => new CentralPrefs("time", "7d", true, sort));
    }

    [Theory]
    [InlineData("time|7d|true|")]
    [InlineData("time|7d|true|Name")]
    [InlineData("time|7d|true|name|x")]
    public void Kaputter_Wert_der_Schlange_mit_Sortierung_wirft(string value)
    {
        Assert.ThrowsAny<ArgumentException>(() => CentralPrefs.Decode(value));
    }

    [Fact]
    public void Ohne_Sortierung_bleibt_der_Wert_der_Konfiguration_und_der_Datei()
    {
        var config = CockpitConfig.Default with { CentralArtifactsSort = "created" };
        Assert.Equal("created", new CentralPrefs("time", "all", true).ApplyTo(config).CentralArtifactsSort);
        Assert.Equal("name", new CentralPrefs("time", "all", true, "name").ApplyTo(config).CentralArtifactsSort);
        Assert.DoesNotContain(new CentralPrefs("time", "all", true).ConfigValues(), v => v.Key == "central.artifactsSort");
        var withSort = new CentralPrefs("time", "all", true, "name").ConfigValues();
        Assert.Equal("name", withSort.Single(v => v.Key == "central.artifactsSort").Value!.GetValue<string>());
    }
}
