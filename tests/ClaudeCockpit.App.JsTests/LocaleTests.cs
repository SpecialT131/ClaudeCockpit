// LocaleTests.cs – Tests für locale.js (parseLocaleQuery, uiLang, formatProfile)
// Stand: 2026-12-05
using System.Text.Json;

namespace ClaudeCockpit.App.JsTests;

public sealed class LocaleTests
{
    // Dieselbe Query wie LocaleQueryTests.Build_de_DE_genau.
    private const string QueryDe = "?lang=de&dec=%2C&grp=.&dord=dmy&dsep=.&dpad=1&mpad=1&y4=1&clock=24&hpad=1&am=&pm=";
    private const string QueryEnUs = "?lang=en&dec=.&grp=%2C&dord=mdy&dsep=%2F&dpad=0&mpad=0&y4=1&clock=12&hpad=0&am=AM&pm=PM";

    private const string German = "{ decimal: ',', group: '.', order: 'dmy', dateSep: '.', dayPad: true, monthPad: true, year4: true, clock12: false, hourPad: true, am: '', pm: '' }";

    [Fact]
    public void parseLocaleQuery_de_DE() => JsModule.Load("locale.js").Check($$"""
        const r = parseLocaleQuery({{JsonSerializer.Serialize(QueryDe)}});
        eq(r.lang, 'de', 'Sprache');
        eq(r.profile, {{German}}, 'Profil de-DE');
        """);

    [Fact]
    public void parseLocaleQuery_en_US() => JsModule.Load("locale.js").Check($$"""
        const r = parseLocaleQuery({{JsonSerializer.Serialize(QueryEnUs)}});
        eq(r.lang, 'en', 'Sprache');
        eq(r.profile, { decimal: '.', group: ',', order: 'mdy', dateSep: '/', dayPad: false, monthPad: false, year4: true, clock12: true, hourPad: false, am: 'AM', pm: 'PM' }, 'Profil en-US');
        """);

    [Theory]
    [InlineData("")]
    [InlineData("?lang=fr")]
    [InlineData("?dec=%")]
    [InlineData("?am=xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    [InlineData("?dord=xyz&clock=7")]
    [InlineData("?dec=%2C&grp=%2C")]
    [InlineData("?dsep=%00&am=%07&pm=%0A")]
    [InlineData("?%&=&&lang")]
    public void parseLocaleQuery_Unsinn_gibt_Deutsch_und_de_DE(string query) => JsModule.Load("locale.js").Check($$"""
        const r = parseLocaleQuery({{JsonSerializer.Serialize(query)}});
        eq(r.lang, 'de', 'Sprache');
        eq(r.profile, {{German}}, 'Profil de-DE');
        """);

    [Fact]
    public void parseLocaleQuery_ohne_Argument_wirft_nie() => JsModule.Load("locale.js").Check($$"""
        eq(parseLocaleQuery(undefined), { lang: 'de', profile: {{German}} }, 'undefined');
        eq(parseLocaleQuery(null).lang, 'de', 'null');
        eq(parseLocaleQuery(42).lang, 'de', 'Zahl');
        """);

    [Fact]
    public void parseLocaleQuery_Werte_pro_Feld_unabhaengig() => JsModule.Load("locale.js").Check("""
        const r = parseLocaleQuery('?lang=en&dsep=%2F&dord=%27&y4=0');
        eq(r.lang, 'en', 'Sprache bleibt');
        eq(r.profile.dateSep, '/', 'gültiges Feld bleibt');
        eq(r.profile.order, 'dmy', 'ungültiges Feld fällt zurück');
        eq(r.profile.year4, false, 'Wahrheitswert');
        eq(r.profile.decimal, ',', 'fehlendes Feld de-DE');
        """);

    [Fact]
    public void parseLocaleQuery_Prozentzeichen_in_Werten() => JsModule.Load("locale.js").Check("""
        const r = parseLocaleQuery('?lang=en&dsep=%23&am=%26');
        eq(r.profile.dateSep, '#', '%23');
        eq(r.profile.am, '&', '%26');
        """);

    [Fact]
    public void uiLang_ohne_location_de() => JsModule.Load("locale.js").Check("""
        eq(uiLang(), 'de', 'ohne location');
        eq(formatProfile().decimal, ',', 'Profil de-DE');
        """);

    [Fact]
    public void uiLang_mit_Query_en() => JsModule.LoadWithQuery(QueryEnUs, "locale.js").Check("""
        eq(uiLang(), 'en', 'Sprache aus der Query');
        eq(formatProfile().clock12, true, '12-h-Uhr');
        """);

    [Fact]
    public void formatProfile_gibt_eine_Kopie() => JsModule.Load("locale.js").Check("""
        const p = formatProfile();
        p.decimal = 'x';
        eq(formatProfile().decimal, ',', 'Änderung wirkt nicht zurück');
        """);
}
