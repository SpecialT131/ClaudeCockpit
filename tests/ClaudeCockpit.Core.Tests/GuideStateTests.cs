// GuideStateTests.cs – Format von guide.json
// Zweck: GuideState.FromJson/ToJson (wirft nie, verwirft Ungültiges einzeln, höchstens 64 Einträge, neuere Datei bleibt
//        lesbar) und GuidePaths.
// Stand: 2026-12-04
using System.Text;
using ClaudeCockpit.Core.Guide;

namespace ClaudeCockpit.Core.Tests;

public sealed class GuideStateTests
{
    private static string Json(string seen, string install = "\"new\"", int version = 1) =>
        "{\"version\":" + version + ",\"install\":" + install + ",\"baselined\":true,\"seen\":{" + seen + "},\"offer\":{\"starts\":0,\"accepted\":false}}";

    [Fact]
    public void FromJson_liest_das_Format_und_ToJson_hin_und_zurueck()
    {
        var state = GuideState.FromJson(
            """{"version":1,"install":"existing","baselined":true,"seen":{"central.projects":{"v":1,"at":"2026-12-04"}},"offer":{"starts":2,"accepted":true}}""");
        Assert.NotNull(state);
        Assert.Equal(GuideInstall.Existing, state.Install);
        Assert.True(state.Baselined);
        Assert.Equal(new GuideSeen(1, "2026-12-04"), Assert.Single(state.Seen).Value);
        Assert.Equal("central.projects", Assert.Single(state.Seen).Key);
        Assert.Equal(2, state.OfferStarts);
        Assert.True(state.OfferAccepted);

        var json = state.ToJson();
        using (var doc = System.Text.Json.JsonDocument.Parse(json))
        {
            var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(["version", "install", "baselined", "seen", "offer"], keys);
        }
        var back = GuideState.FromJson(json);
        Assert.NotNull(back);
        Assert.Equal(state.Install, back.Install);
        Assert.Equal(state.Baselined, back.Baselined);
        Assert.Equal(state.Seen, back.Seen);
        Assert.Equal(state.OfferStarts, back.OfferStarts);
        Assert.Equal(state.OfferAccepted, back.OfferAccepted);
    }

    [Theory]   // ganze Datei unlesbar
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"seen":{}}""")]
    [InlineData("""{"install":"alt","seen":{}}""")]
    [InlineData("""{"install":5}""")]
    public void FromJson_unlesbar_ist_null(string? text) => Assert.Null(GuideState.FromJson(text));

    [Theory]   // nur der ungültige Eintrag fällt weg
    [InlineData("\"Central.Projects\":{\"v\":1,\"at\":\"2026-12-04\"}")]
    [InlineData("\"x\":{\"v\":1,\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b.c.d.e\":{\"v\":1,\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b\":{\"v\":0,\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b\":{\"v\":1000,\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b\":{\"v\":\"1\",\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b\":{\"v\":1.5,\"at\":\"2026-12-04\"}")]
    [InlineData("\"a.b\":{\"v\":1,\"at\":\"gestern\"}")]
    [InlineData("\"a.b\":{\"v\":1}")]
    [InlineData("\"a.b\":5")]
    [InlineData("\"a.b\":null")]
    public void FromJson_verwirft_ungueltigen_Eintrag(string bad)
    {
        var state = GuideState.FromJson(Json(bad + ",\"central.projects\":{\"v\":1,\"at\":\"2026-12-04\"}"));
        Assert.NotNull(state);
        Assert.Equal(["central.projects"], state.Seen.Keys);
    }

    [Fact]
    public void FromJson_verwirft_Ungueltiges_und_kappt()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 10_000; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append("\"k.").Append((char)('a' + i % 26)).Append((char)('a' + i / 26 % 26)).Append((char)('a' + i / 676 % 26)).Append("\":{\"v\":1,\"at\":\"2026-12-04\"}");
        }
        var many = GuideState.FromJson(Json(sb.ToString()));
        Assert.NotNull(many);
        Assert.Equal(GuideRules.MaxEntries, many.Seen.Count);

        var newer = GuideState.FromJson(Json("\"central.projects\":{\"v\":1,\"at\":\"2026-12-04\"}", version: 7));   // neuere Datei bleibt lesbar
        Assert.NotNull(newer);
        Assert.Single(newer.Seen);

        // falsche Typen der übrigen Felder: Standardwerte, nie ein Absturz
        var odd = GuideState.FromJson("""{"install":"new","baselined":"ja","seen":[1,2],"offer":{"starts":"x","accepted":1}}""");
        Assert.NotNull(odd);
        Assert.False(odd.Baselined);
        Assert.Empty(odd.Seen);
        Assert.Equal(0, odd.OfferStarts);
        Assert.False(odd.OfferAccepted);

        var deep = GuideState.FromJson(new string('[', 5000));   // zu tief verschachtelt
        Assert.Null(deep);
    }

    [Fact]
    public void GuidePaths_Standard_und_Pruefoption()
    {
        Assert.Equal(@"C:\L\ClaudeCockpit\guide.json", GuidePaths.File(@"C:\L", null));
        Assert.Equal(@"C:\T\Cockpit Prüfung\g\guide.json", GuidePaths.File(@"C:\L", @"C:\T\Cockpit Prüfung\g"));
        Assert.Equal("guide.json", GuidePaths.FileName);
    }
}
