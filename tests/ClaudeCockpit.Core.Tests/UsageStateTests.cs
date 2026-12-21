// UsageStateTests.cs – Werte der Balken „Woche“ und „Kontext“
// Stand: 2026-12-21
using ClaudeCockpit.Core.Hooks;
using ClaudeCockpit.Core.Usage;
using TokenUsage = ClaudeCockpit.Core.Transcripts.Usage;

namespace ClaudeCockpit.Core.Tests;

public sealed class UsageStateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 10, 11, 0, 0, TimeSpan.Zero);
    private DateTimeOffset _now = T0;
    private readonly UsageState _state;

    public UsageStateTests() => _state = new UsageState(() => _now);

    private static HookOrigin Foreign => new(HookOriginKind.Foreign, "job1", null, false);

    private static StatusLineReport Report(DateTimeOffset received, IReadOnlyList<RateWindow>? limits = null, string? session = "s1",
        long? window = null, long? tokens = null, HookOrigin? origin = null) =>
        new(session, limits, window, tokens, null, null, null, received, origin ?? HookOrigin.Own);

    private static RateWindow Week(double percent, DateTimeOffset? resets = null) =>
        new("seven_day", percent, resets ?? T0.AddDays(3));

    [Fact]
    public void Fenster_aus_jeder_Eingabe_mit_dem_Feld_der_neueste_gilt()
    {
        _state.ApplyStatusLine(Report(T0, [Week(50)]));
        _state.ApplyStatusLine(Report(T0.AddMinutes(1), [Week(55)], origin: Foreign));
        var w = Assert.Single(_state.Snapshot().Windows);
        Assert.Equal("seven_day", w.Name);
        Assert.Equal(55, w.Percent);
        Assert.Equal(T0.AddMinutes(1), w.At);
        _state.ApplyStatusLine(Report(T0.AddMinutes(2), [Week(57)]));
        Assert.Equal(57, Assert.Single(_state.Snapshot().Windows).Percent);
    }

    [Fact]
    public void Aeltere_Statuszeile_nach_der_neueren_aendert_weder_Fenster_noch_Kontext()
    {
        // Seit 2026-11-30 meldet der HookServer auch Statuszeilen, deren 200 nicht mehr ankam; eine davon kann nach einer
        // neueren kommen. Received ist die Ankunft beim HookServer.
        _state.ApplyStatusLine(Report(T0.AddSeconds(1), [Week(55)], window: 200_000, tokens: 60_000));
        var version = _state.Version;
        _state.ApplyStatusLine(Report(T0, [Week(50)], window: 200_000, tokens: 40_000));
        var snapshot = _state.Snapshot();
        Assert.Equal(55, Assert.Single(snapshot.Windows).Percent);
        Assert.Equal(60_000, snapshot.Context.Tokens);
        Assert.Equal(T0.AddSeconds(1), snapshot.Context.At);
        Assert.Equal(version, _state.Version);
    }

    [Fact]
    public void Eingabe_ohne_rate_limits_aendert_nichts()
    {
        _state.ApplyStatusLine(Report(T0, [Week(50)]));
        var version = _state.Version;
        _state.ApplyStatusLine(Report(T0.AddMinutes(1), null));
        _state.ApplyStatusLine(Report(T0.AddMinutes(2), []));
        Assert.Equal(50, Assert.Single(_state.Snapshot().Windows).Percent);
        Assert.Equal(version, _state.Version);
    }

    [Fact]
    public void Abgelaufenes_Fenster_faellt_weg()
    {
        _state.ApplyStatusLine(Report(T0, [Week(50, T0.AddHours(1))]));
        Assert.Single(_state.Snapshot().Windows);
        _now = T0.AddHours(2);
        Assert.Empty(_state.Snapshot().Windows);
    }

    [Fact]
    public void Erster_Wert_bleibt_fuer_den_Zuwachs()
    {
        _state.ApplyStatusLine(Report(T0, [Week(58)]));
        _state.ApplyStatusLine(Report(T0.AddMinutes(5), [Week(62)]));
        var w = Assert.Single(_state.Snapshot().Windows);
        Assert.Equal(62, w.Percent);
        Assert.Equal(58, w.FirstPercent);
        Assert.Equal(T0, w.FirstAt);
    }

    [Fact]
    public void Neuer_Zeitraum_beginnt_den_Zuwachs_neu()
    {
        _state.ApplyStatusLine(Report(T0, [Week(90, T0.AddHours(1))]));
        _now = T0.AddHours(2);
        _state.ApplyStatusLine(Report(_now, [Week(3, T0.AddDays(7))]));
        var w = Assert.Single(_state.Snapshot().Windows);
        Assert.Equal(3, w.FirstPercent);
        Assert.Equal(_now, w.FirstAt);
    }

    [Fact]
    public void Unbekanntes_Fenster_bleibt_mit_Rohnamen()
    {
        _state.ApplyStatusLine(Report(T0, [new RateWindow("seven_day_opus", 12, null)]));
        Assert.Equal("seven_day_opus", Assert.Single(_state.Snapshot().Windows).Name);
    }

    [Fact]
    public void Kontext_nur_aus_der_Hauptsitzung()
    {
        _state.SetMainSession("s1");
        _state.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 50_000, origin: Foreign));
        _state.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 50_000, session: "andere"));
        Assert.Null(_state.Snapshot().Context.Tokens);
        _state.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 50_000));
        Assert.Equal(50_000, _state.Snapshot().Context.Tokens);
    }

    [Fact]
    public void Kontext_aus_dem_Protokoll_ohne_Weiterleitung()
    {
        _state.ApplyMainUsage(new TokenUsage(3, 40_000, 500, 77));
        var c = _state.Snapshot().Context;
        Assert.Equal(40_503, c.Tokens);
        Assert.Equal(T0, c.At);
        Assert.Null(c.Percent);
    }

    [Fact]
    public void Kontext_null_nach_compact()
    {
        _state.ApplyMainUsage(new TokenUsage(3, 40_000, 500, 77));
        _state.ApplyMainUsage(new TokenUsage(0, 0, 0, 0));
        Assert.Null(_state.Snapshot().Context.Tokens);
    }

    [Fact]
    public void Fenstergroesse_aus_Statuszeile_vor_context()
    {
        _state.ApplyStatusLine(Report(T0, window: 200_000, tokens: 50_000));
        var c = _state.Snapshot().Context;
        Assert.Equal(200_000, c.WindowSize);
        Assert.Equal(25, c.Percent);
        _state.ApplyContextReport(new ContextReport(null, 60_000, 1_000_000, [], [], [], [], []), T0.AddMinutes(1));
        c = _state.Snapshot().Context;
        Assert.Equal(60_000, c.Tokens);
        Assert.Equal(1_000_000, c.WindowSize);
        Assert.Equal(6, c.Percent);
        Assert.Equal(T0.AddMinutes(1), c.At);
    }

    [Fact]
    public void Ohne_Fenstergroesse_keine_Prozent()
    {
        _state.ApplyStatusLine(Report(T0, tokens: 57_000));
        var c = _state.Snapshot().Context;
        Assert.Equal(57_000, c.Tokens);
        Assert.Null(c.WindowSize);
        Assert.Null(c.Percent);
    }

    [Fact]
    public void Neue_Hauptsitzung_setzt_Kontext_zurueck_nicht_die_Woche()
    {
        _state.SetMainSession("s1");
        _state.ApplyStatusLine(Report(T0, [Week(50)], window: 200_000, tokens: 50_000));
        _state.SetMainSession("s2");
        var s = _state.Snapshot();
        Assert.Null(s.Context.Tokens);
        Assert.Null(s.Context.WindowSize);
        Assert.Null(s.Context.At);
        Assert.Equal(50, Assert.Single(s.Windows).Percent);
    }

    [Fact]
    public void Erste_eigene_Statuszeile_vor_der_Hauptsitzung_bleibt()
    {
        // Claude ruft die Statuszeile beim Start gleich auf, womöglich vor dem ersten Hook: Die eigene
        // Eingabe nennt die Hauptsitzung; ihr SetMainSession verwirft den Kontext dann nicht.
        _state.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 50_000, session: "s1"));
        _state.SetMainSession("s1");
        Assert.Equal(50_000, _state.Snapshot().Context.Tokens);
        Assert.Equal(1_000_000, _state.Snapshot().Context.WindowSize);
        // Eine fremde Eingabe nennt keine Hauptsitzung.
        var other = new UsageState(() => _now);
        other.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 50_000, session: "bg", origin: Foreign));
        other.ApplyStatusLine(Report(T0, window: 1_000_000, tokens: 40_000, session: "s1"));
        other.SetMainSession("s1");
        Assert.Equal(40_000, other.Snapshot().Context.Tokens);
        // Ein Wechsel setzt den Kontext weiter zurück.
        _state.SetMainSession("s2");
        Assert.Null(_state.Snapshot().Context.Tokens);
    }

    [Fact]   // Getter ohne Listen
    public void Forwarding_Getter_folgt_SetForwarding()
    {
        Assert.False(_state.Forwarding);
        _state.SetForwarding(true, "Quelle");
        Assert.True(_state.Forwarding);
        _state.SetForwarding(false, null);
        Assert.False(_state.Forwarding);
    }

    [Fact]
    public void Version_steigt_nur_bei_Aenderung()
    {
        var v0 = _state.Version;
        _state.SetMainSession(null);
        _state.SetForwarding(false, null);
        Assert.Equal(v0, _state.Version);
        _state.ApplyStatusLine(Report(T0, [Week(50)]));
        var v1 = _state.Version;
        Assert.True(v1 > v0);
        _state.ApplyStatusLine(Report(T0.AddMinutes(1), [Week(50)]));
        Assert.Equal(v1, _state.Version);
        _state.SetForwarding(true, "Quelle");
        Assert.True(_state.Version > v1);
        var snap = _state.Snapshot();
        Assert.True(snap.Forwarding);
        Assert.Equal("Quelle", snap.ForwardingNote);
    }

    [Fact]
    public void MainUsedPercent_gehört_zur_Hauptsitzung()
    {
        _state.SetMainSession("s1");
        Assert.Null(_state.MainUsedPercent);
        _state.ApplyStatusLine(Report(T0, session: "s1") with { ContextPercent = 41 });
        Assert.Equal(41, _state.MainUsedPercent);
        _state.ApplyStatusLine(Report(T0.AddSeconds(1), session: "s2") with { ContextPercent = 77 });
        Assert.Equal(41, _state.MainUsedPercent);
        _state.ApplyStatusLine(Report(T0.AddSeconds(2), session: "s1", origin: Foreign) with { ContextPercent = 66 });
        Assert.Equal(41, _state.MainUsedPercent);
        _state.SetMainSession("s2");
        Assert.Null(_state.MainUsedPercent);
    }

    [Fact]
    public void MainCliVersion_aus_eigenen_Berichten()
    {
        Assert.Null(_state.MainCliVersion);
        var v0 = _state.Version;
        _state.ApplyStatusLine(Report(T0) with { CliVersion = "2.1.353" });
        Assert.Equal("2.1.353", _state.MainCliVersion);
        Assert.Equal(v0, _state.Version);   // kein angezeigter Wert: die Version des Zustands steigt nicht
        _state.ApplyStatusLine(Report(T0.AddSeconds(1), origin: Foreign) with { CliVersion = "2.1.300" });
        Assert.Equal("2.1.353", _state.MainCliVersion);   // fremde Herkunft: unverändert
        _state.ApplyStatusLine(Report(T0.AddSeconds(2)));
        Assert.Equal("2.1.353", _state.MainCliVersion);   // Bericht ohne version: unverändert
        _state.SetMainSession("s2");
        Assert.Equal("2.1.353", _state.MainCliVersion);   // SetMainSession setzt nicht zurück
        var v1 = _state.Version;
        _state.ApplyStatusLine(Report(T0.AddSeconds(3), session: "s2") with { CliVersion = "2.1.354" });
        Assert.Equal("2.1.354", _state.MainCliVersion);
        Assert.Equal(v1, _state.Version);
    }
}
