// GuideRulesTests.cs – reine Regeln der Anleitung
// Stand: 2026-12-04
using ClaudeCockpit.Core.Guide;

namespace ClaudeCockpit.Core.Tests;

public sealed class GuideRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    [Fact]
    public void DecideInstall_Bestand_nur_wenn_config_vor_dem_Prozess_entstand()   // EA12
    {
        var start = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(GuideInstall.Existing, GuideRules.DecideInstall(start.AddSeconds(-1), start));
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(start, start));
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(start.AddSeconds(1), start));
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(null, start));
    }

    [Fact]
    public void DecideInstall_Bestand_auch_durch_window_json_Ruling_R_EA_2()
    {
        var start = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc);
        // config.json nach dem Schreiben über Temp-Datei und Move jünger als der Prozess, window.json aber älter: Bestand
        Assert.Equal(GuideInstall.Existing, GuideRules.DecideInstall(start.AddMinutes(1), start.AddSeconds(-1), start));
        Assert.Equal(GuideInstall.Existing, GuideRules.DecideInstall(null, start.AddDays(-3), start));
        // beide fehlen oder beide nach dem Start (auch gleichzeitig mit ihm): neu
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(null, null, start));
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(start.AddSeconds(1), start, start));
        Assert.Equal(GuideInstall.New, GuideRules.DecideInstall(start.AddSeconds(1), start.AddSeconds(2), start));
        // config allein genügt weiter
        Assert.Equal(GuideInstall.Existing, GuideRules.DecideInstall(start.AddSeconds(-1), null, start));
    }
    [Theory]
    [InlineData("central.projects", true)]
    [InlineData("a.b.c.d", true)]
    [InlineData("a", false)]
    [InlineData("a.b.c.d.e", false)]
    [InlineData("A.b", false)]
    [InlineData("a.b\n", false)]
    [InlineData("a..b", false)]
    [InlineData("a.b1", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidId(string? id, bool valid) => Assert.Equal(valid, GuideRules.IsValidId(id));

    [Fact]
    public void IsValidId_hoechstens_64_Zeichen()
    {
        Assert.True(GuideRules.IsValidId(new string('a', 30) + "." + new string('b', 33)));    // 64
        Assert.False(GuideRules.IsValidId(new string('a', 30) + "." + new string('b', 34)));   // 65
    }

    [Fact]
    public void IsValidVersion_1_bis_999()
    {
        Assert.False(GuideRules.IsValidVersion(0));
        Assert.True(GuideRules.IsValidVersion(1));
        Assert.True(GuideRules.IsValidVersion(999));
        Assert.False(GuideRules.IsValidVersion(1000));
    }

    private static readonly GuideItem[] Known = [new("central.projects", 1), new(GuideRules.WhatsNewId, 1), new("agents.views", 2)];

    [Fact]
    public void Baseline_Bestand_alles_ausser_whatsnew_neu_nur_whatsnew()
    {
        var existing = GuideRules.Baseline(GuideRules.Fresh(GuideInstall.Existing), Known, Today);
        Assert.True(existing.Baselined);
        Assert.Equal(1, existing.Seen["central.projects"].V);
        Assert.Equal(2, existing.Seen["agents.views"].V);
        Assert.Equal("2026-12-04", existing.Seen["agents.views"].At);
        Assert.False(existing.Seen.ContainsKey(GuideRules.WhatsNewId));

        var fresh = GuideRules.Baseline(GuideRules.Fresh(GuideInstall.New), Known, Today);
        Assert.True(fresh.Baselined);
        Assert.Equal([GuideRules.WhatsNewId], fresh.Seen.Keys);

        Assert.Same(existing, GuideRules.Baseline(existing, Known, Today));

        var higher = GuideRules.MarkSeen(GuideRules.Fresh(GuideInstall.Existing), [new("agents.views", 5)], Today);
        Assert.Equal(5, GuideRules.Baseline(higher, Known, Today).Seen["agents.views"].V);   // höhere Version bleibt
    }

    [Fact]
    public void MarkSeen_hebt_Versionen_nie_ab_und_IsSeen_folgt_EA6()
    {
        var s = GuideRules.Fresh(GuideInstall.New);
        s = GuideRules.MarkSeen(s, [new("a.b", 2)], Today);
        s = GuideRules.MarkSeen(s, [new("a.b", 1)], Today);
        Assert.Equal(2, s.Seen["a.b"].V);
        Assert.True(GuideRules.IsSeen(s, "a.b", 2));
        Assert.True(GuideRules.IsSeen(s, "a.b", 1));
        Assert.False(GuideRules.IsSeen(s, "a.b", 3));
        Assert.False(GuideRules.IsSeen(s, "c.d", 1));

        Assert.Same(s, GuideRules.MarkSeen(s, [new("A.b", 1), new("a.b", 0), new("a.b", 1000)], Today));   // ungültig ignoriert

        for (var i = 0; i < 100; i++)
            s = GuideRules.MarkSeen(s, [new("n.k" + new string((char)('a' + i % 26), 1) + new string((char)('a' + i / 26), 1), 1)], Today);
        Assert.Equal(GuideRules.MaxEntries, s.Seen.Count);
        var again = GuideRules.MarkSeen(s, [new("zz.zz", 1)], Today);   // ab 64 keine neuen
        Assert.False(again.Seen.ContainsKey("zz.zz"));
        Assert.Equal(3, GuideRules.MarkSeen(s, [new("a.b", 3)], Today).Seen["a.b"].V);   // vorhandene dürfen steigen
    }

    [Fact]
    public void Reset_leert_gesehen_und_Angebot_behaelt_Entscheidung()
    {
        var s = GuideRules.Baseline(GuideRules.Fresh(GuideInstall.Existing), Known, Today);
        s = GuideRules.OfferShown(s, 1, Today);
        s = GuideRules.OfferAccepted(GuideRules.OfferShown(s, 1, Today)) with { OfferStarts = 2 };

        var all = GuideRules.Reset(s, []);
        Assert.Empty(all.Seen);
        Assert.Equal(0, all.OfferStarts);
        Assert.False(all.OfferAccepted);
        Assert.Equal(GuideInstall.Existing, all.Install);
        Assert.True(all.Baselined);

        var one = GuideRules.Reset(s, ["agents.views"]);
        Assert.False(one.Seen.ContainsKey("agents.views"));
        Assert.True(one.Seen.ContainsKey("central.projects"));
        Assert.Equal(s.OfferStarts, one.OfferStarts);
        Assert.Equal(s.OfferAccepted, one.OfferAccepted);
    }

    [Fact]
    public void Angebot_nach_drei_Starts_gesehen_Antwort_setzt_zurueck()   // EA13, EA14
    {
        var s = GuideRules.Fresh(GuideInstall.New);
        s = GuideRules.OfferShown(GuideRules.OfferShown(s, 1, Today), 1, Today);
        Assert.Equal(2, s.OfferStarts);
        Assert.False(GuideRules.IsSeen(s, GuideRules.OfferId, 1));
        s = GuideRules.OfferShown(s, 1, Today);
        Assert.Equal(3, s.OfferStarts);
        Assert.True(GuideRules.IsSeen(s, GuideRules.OfferId, 1));

        var accepted = GuideRules.OfferAccepted(s);
        Assert.True(accepted.OfferAccepted);
        Assert.Equal(0, accepted.OfferStarts);
    }
}
