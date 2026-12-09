// LocaleQueryTests.cs – Query mit Sprache und Formatprofil und ihr Anhängen an eine Seite (LocaleQuery, CockpitOrigin.WithLocale)
// Stand: 2026-12-05
using System.Globalization;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Texts;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public class LocaleQueryTests
{
    [Fact]
    public void Build_de_DE_genau() =>
        Assert.Equal("?lang=de&dec=%2C&grp=.&dord=dmy&dsep=.&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=&pm=",
                     LocaleQuery.Build(UiLanguage.De, FormatProfile.German));

    [Fact]
    public void Build_en_US_mit_12_Stunden()
    {
        var q = LocaleQuery.Build(UiLanguage.En, FormatProfile.From(CultureInfo.GetCultureInfo("en-US")));
        Assert.StartsWith("?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM", q);
    }

    [Fact]
    public void WithLocale_setzt_die_Query_vor_das_Fragment()
    {
        var q = LocaleQuery.Build(UiLanguage.De, FormatProfile.German);
        var withFragment = CockpitOrigin.WithLocale("https://cockpit.example/archive.html#readonly", q);
        Assert.Equal("https://cockpit.example/archive.html" + q + "#readonly", withFragment);
        Assert.Equal("https://cockpit.example/archive.html" + q, CockpitOrigin.WithLocale(CockpitOrigin.ArchivePage, q));
        Assert.True(CockpitOrigin.IsInternal(withFragment));
        Assert.True(CockpitOrigin.IsInternal(CockpitOrigin.WithLocale(CockpitOrigin.PreviewPage("p3"), q)));
    }

    [Fact]
    public void WithLocale_haengt_an_eine_vorhandene_Query_mit_und_zeichen()
    {
        Assert.Equal("https://cockpit.example/a.html?x=1&lang=en#f", CockpitOrigin.WithLocale("https://cockpit.example/a.html?x=1#f", "?lang=en"));
        Assert.Equal("https://cockpit.example/a.html", CockpitOrigin.WithLocale("https://cockpit.example/a.html", ""));
    }
}
