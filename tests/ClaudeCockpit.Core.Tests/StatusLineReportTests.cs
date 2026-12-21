// StatusLineReportTests.cs – Tests des fehlertoleranten Lesers der Statuszeilen-Eingabe
// Stand: 2026-12-21
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatusLineReportTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);

    private static StatusLineReport? Parse(string fixture) =>
        StatusLineReport.TryParse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "statusline", fixture)),
            Now, HookOrigin.Own);

    [Fact]
    public void Liest_seven_day_und_Kontext()
    {
        var r = Parse("nach-antwort.json")!;
        Assert.Equal("sess-1", r.SessionId);
        var w = Assert.Single(r.RateLimits!);
        Assert.Equal("seven_day", w.Name);
        Assert.Equal(58, w.UsedPercent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794582000), w.ResetsAt);
        Assert.Equal(1_000_000, r.ContextWindowSize);
        Assert.Equal(56_689, r.ContextTokens);
        Assert.Equal(6, r.ContextPercent);
        Assert.Equal("claude-haiku-5-5", r.ModelId);
        Assert.Equal("Haiku 5.5", r.ModelDisplay);
        Assert.Equal(Now, r.Received);
        Assert.Same(HookOrigin.Own, r.Origin);
    }

    [Fact]
    public void Vor_der_ersten_Antwort_fehlt_rate_limits()
    {
        var r = Parse("vor-antwort.json")!;
        Assert.Null(r.RateLimits);
        Assert.Null(r.ContextPercent);
        Assert.Equal(1_000_000, r.ContextWindowSize);
    }

    [Fact]
    public void Nach_compact_Kontext_null()
    {
        var r = Parse("nach-compact.json")!;
        Assert.Equal(0, r.ContextTokens);
        Assert.Equal(1_000_000, r.ContextWindowSize);
    }

    [Fact]
    public void Unbekanntes_Fenster_bleibt_mit_Namen()
    {
        var r = Parse("unbekanntes-fenster.json")!;
        var w = Assert.Single(r.RateLimits!, x => x.Name == "weekly_fable");
        Assert.Equal(12, w.UsedPercent);
        Assert.Null(w.ResetsAt);
    }

    [Fact]
    public void Kaputte_Werte_werfen_nicht()
    {
        var r = Parse("unbekanntes-fenster.json")!;
        Assert.DoesNotContain(r.RateLimits!, x => x.Name == "seven_day");   // used_percentage "x" fällt weg
        Assert.Null(StatusLineReport.TryParse("nicht json"u8, Now, HookOrigin.Own));
        Assert.Null(StatusLineReport.TryParse("[1]"u8, Now, HookOrigin.Own));
        var leer = StatusLineReport.TryParse("{\"rate_limits\":[],\"model\":5,\"context_window\":{\"context_window_size\":\"x\"}}"u8,
            Now, HookOrigin.Own)!;
        Assert.Null(leer.RateLimits);
        Assert.Null(leer.ModelId);
        Assert.Null(leer.ContextWindowSize);
    }

    [Fact]
    public void Einsames_Ersatzzeichen_als_Escape_verliert_nur_das_Feld()
    {
        var r = StatusLineReport.TryParse(
            "{\"session_id\":\"\\ud800\",\"model\":{\"id\":\"\\ud800\",\"display_name\":\"H\\ud800x\"},\"rate_limits\":{\"seven_day\":{\"used_percentage\":58},\"\\ud800\":{\"used_percentage\":3}}}"u8,
            Now, HookOrigin.Own)!;
        Assert.Null(r.SessionId);
        Assert.Null(r.ModelId);
        Assert.Equal("H\uFFFDx", r.ModelDisplay);
        Assert.Contains(r.RateLimits!, w => w.Name == "seven_day" && w.UsedPercent == 58);
        Assert.Contains(r.RateLimits!, w => w.Name == "\uFFFD" && w.UsedPercent == 3);
    }

    [Fact]
    public void Ungueltiges_UTF8_verliert_nur_das_Feld()
    {
        var prefix = "{\"session_id\":\""u8.ToArray();
        var suffix = "\",\"rate_limits\":{\"seven_day\":{\"used_percentage\":58}}}"u8.ToArray();
        byte[] body = [.. prefix, 0xED, 0xA0, 0x80, .. suffix];
        var r = StatusLineReport.TryParse(body, Now, HookOrigin.Own)!;
        Assert.Equal("\uFFFD\uFFFD\uFFFD", r.SessionId);   // ersetzt wie in HookEvent.TryParse, nicht geworfen
        Assert.Equal(58, Assert.Single(r.RateLimits!).UsedPercent);
    }

    [Fact]
    public void Leeres_rate_limits_ergibt_leere_Liste()
    {
        var r = StatusLineReport.TryParse("{\"rate_limits\":{}}"u8, Now, HookOrigin.Own)!;
        Assert.Empty(r.RateLimits!);
    }

    [Fact]   // Feld version der obersten Ebene, nur als Zeichenkette
    public void CliVersion_streng()
    {
        Assert.Equal("2.1.353", StatusLineReport.TryParse("{\"session_id\":\"s1\",\"version\":\"2.1.353\"}"u8, Now, HookOrigin.Own)!.CliVersion);
        Assert.Null(StatusLineReport.TryParse("{\"version\":2.1}"u8, Now, HookOrigin.Own)!.CliVersion);
        Assert.Null(StatusLineReport.TryParse("{\"version\":null}"u8, Now, HookOrigin.Own)!.CliVersion);
        Assert.Null(StatusLineReport.TryParse("{\"session_id\":\"s1\"}"u8, Now, HookOrigin.Own)!.CliVersion);
        Assert.Null(StatusLineReport.TryParse("{\"model\":{\"version\":\"2.1.353\"}}"u8, Now, HookOrigin.Own)!.CliVersion);
        Assert.Null(Parse("nach-antwort.json")!.CliVersion);   // Fixture ohne version
    }
}
