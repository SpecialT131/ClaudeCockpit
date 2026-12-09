// UiLanguageRulesTests.cs – Wahl der Sprache und der Formatkultur
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class UiLanguageRulesTests
{
    private static CultureInfo C(string name) => CultureInfo.GetCultureInfo(name);

    [Fact]
    public void Freischalter_ist_in_E1_aus() => Assert.False(UiLanguageRules.AutoFollowsWindows);

    [Fact]
    public void Resolve_Option_vor_config()
    {
        Assert.Equal(UiLanguage.En, UiLanguageRules.Resolve(UiLanguage.En, "de", C("de-DE")));
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(UiLanguage.De, "en", C("en-US")));
        Assert.Equal(UiLanguage.En, UiLanguageRules.Resolve(null, "en", C("de-DE")));
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(null, "de", C("en-US"), true));
    }

    [Fact]
    public void Resolve_auto_ohne_Freischalter_immer_De()
    {
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(null, "auto", C("en-US")));
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(null, null, C("en-US"), false));
    }

    [Fact]
    public void Resolve_auto_mit_Freischalter_folgt_Windows()
    {
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(null, "auto", C("de-AT"), true));
        Assert.Equal(UiLanguage.En, UiLanguageRules.Resolve(null, "auto", C("en-GB"), true));
        Assert.Equal(UiLanguage.En, UiLanguageRules.Resolve(null, "auto", C("fr-FR"), true));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("EN")]
    [InlineData("")]
    [InlineData(null)]
    public void Resolve_unbekannt_wie_auto(string? value)
    {
        Assert.Equal(UiLanguage.De, UiLanguageRules.Resolve(null, value, C("en-US")));
        Assert.Equal(UiLanguage.En, UiLanguageRules.Resolve(null, value, C("en-US"), true));
    }

    [Fact]
    public void Code_und_TryParse()
    {
        Assert.Equal("de", UiLanguageRules.Code(UiLanguage.De));
        Assert.Equal("en", UiLanguageRules.Code(UiLanguage.En));
        Assert.True(UiLanguageRules.TryParse("en", out var l));
        Assert.Equal(UiLanguage.En, l);
        Assert.False(UiLanguageRules.TryParse("auto", out _));
        Assert.False(UiLanguageRules.TryParse("De", out _));
    }

    [Fact]
    public void FormatCulture_ohne_Freischalter_De_gibt_de_DE() =>
        Assert.Equal("de-DE", UiLanguageRules.FormatCulture(UiLanguage.De, C("en-US")).Name);

    [Fact]
    public void FormatCulture_ohne_Freischalter_En_folgt_Region() =>
        Assert.Equal("en-US", UiLanguageRules.FormatCulture(UiLanguage.En, C("en-US")).Name);

    [Fact]
    public void FormatCulture_mit_Freischalter_folgt_Region()
    {
        Assert.Equal("en-US", UiLanguageRules.FormatCulture(UiLanguage.De, C("en-US"), true).Name);
        Assert.Equal("de-AT", UiLanguageRules.FormatCulture(UiLanguage.De, C("de-AT"), true).Name);
    }
}
