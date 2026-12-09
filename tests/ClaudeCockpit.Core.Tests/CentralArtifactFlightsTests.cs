// CentralArtifactFlightsTests.cs – höchstens ein laufender Sprung in die Zentrale je Artefakt (Mehrfachklick, 2026-12-01)
// Stand: 2026-12-01
using System.Text.Json;
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public class CentralArtifactFlightsTests
{
    private const string Link = "https://claude.ai/artifact/aaaaaaaa";
    private const string Other = "https://claude.ai/artifact/bbbbbbbb";

    [Fact]
    public void Viele_Klicks_auf_denselben_Link_ergeben_einen_Lauf()
    {
        var flights = new CentralArtifactFlights();
        var started = Enumerable.Range(0, 100).Select(_ => flights.Begin(Link, null)).Where(f => f is not null).ToList();
        Assert.Single(started);
    }

    [Fact]
    public void Nach_dem_Ende_beginnt_der_nächste_Klick_einen_neuen_Lauf()
    {
        var flights = new CentralArtifactFlights();
        var first = flights.Begin(Link, null);
        Assert.NotNull(first);
        Assert.Null(flights.Begin(Link, null));
        flights.End(first);
        Assert.NotNull(flights.Begin(Link, null));
    }

    [Fact]
    public void Andere_Artefakte_laufen_daneben()
    {
        var flights = new CentralArtifactFlights();
        Assert.NotNull(flights.Begin(Link, null));
        Assert.NotNull(flights.Begin(Other, null));
        Assert.Null(flights.Begin(Link, null));
        Assert.Null(flights.Begin(Other, null));
    }

    [Fact]
    public void Der_Laufende_übernimmt_den_Nachlauf_eines_verworfenen_Klicks_aber_nur_wenn_er_keinen_hat()
    {
        var flights = new CentralArtifactFlights();
        var calls = new List<string>();
        var flight = flights.Begin(Link, null);
        Assert.NotNull(flight);
        Assert.Null(flights.Begin(Link, () => calls.Add("a")));   // etwa „Hauptfenster nach vorn“ aus dem Agentenfenster
        Assert.Null(flights.Begin(Link, () => calls.Add("b")));
        Assert.Null(flights.Begin(Link, null));
        flight.AfterLocal?.Invoke();
        Assert.Equal(["a"], calls);
    }

    [Fact]
    public void Ein_zweites_Ende_des_alten_Laufs_beendet_den_neuen_nicht()
    {
        var flights = new CentralArtifactFlights();
        var old = flights.Begin(Link, null);
        Assert.NotNull(old);
        flights.End(old);
        Assert.NotNull(flights.Begin(Link, null));
        flights.End(old);
        Assert.Null(flights.Begin(Link, null));
    }

    // ── Wartefall: „Das Artefakt öffnet sich in der Zentrale, sobald du Strg loslässt.“ ─────────────────────────────────

    [Fact]
    public void Hinweis_einmal_je_Sprung_wenn_ein_weiterer_Klick_auf_einen_wartenden_Sprung_trifft()
    {
        var flights = new CentralArtifactFlights();
        var flight = flights.Begin(Link, null);
        Assert.NotNull(flight);
        Assert.False(flights.Waiting(flight));   // erster Klick wartet: noch kein weiterer Klick, kein Hinweis
        Assert.Null(flights.Begin(Link, null));
        Assert.True(flights.TakeWaitHint(Link));
        Assert.Null(flights.Begin(Link, null));
        Assert.False(flights.TakeWaitHint(Link));   // einmal je Sprung
        Assert.False(flights.Waiting(flight));
        Assert.True(flights.End(flight));            // der gezeigte Hinweis geht mit dem Ende
        Assert.False(flights.End(flight));
    }

    [Fact]
    public void Ohne_echtes_Warten_kein_Hinweis()   // kein Ziel in der Zentrale oder Strg nicht gehalten
    {
        var flights = new CentralArtifactFlights();
        var flight = flights.Begin(Link, null);
        Assert.NotNull(flight);
        Assert.Null(flights.Begin(Link, null));
        Assert.False(flights.TakeWaitHint(Link));
        Assert.False(flights.End(flight));
    }

    [Fact]
    public void Beginnt_das_Warten_erst_nach_dem_weiteren_Klick_kommt_der_Hinweis_mit_dem_Warten()
    {
        var flights = new CentralArtifactFlights();
        var flight = flights.Begin(Link, null);
        Assert.NotNull(flight);
        Assert.Null(flights.Begin(Link, null));
        Assert.False(flights.TakeWaitHint(Link));
        Assert.True(flights.Waiting(flight));
        Assert.False(flights.TakeWaitHint(Link));
        Assert.True(flights.End(flight));
    }

    [Fact]
    public void Ein_Warten_nach_dem_Ende_zaehlt_nicht_und_trifft_den_neuen_Sprung_nicht()
    {
        var flights = new CentralArtifactFlights();
        var old = flights.Begin(Link, null);
        Assert.NotNull(old);
        Assert.Null(flights.Begin(Link, null));
        flights.End(old);
        Assert.False(flights.Waiting(old));
        Assert.False(flights.TakeWaitHint(Link));
        Assert.NotNull(flights.Begin(Link, null));
        Assert.False(flights.Waiting(old));
        Assert.Null(flights.Begin(Link, null));
        Assert.False(flights.TakeWaitHint(Link));   // der neue wartet (noch) nicht
    }

    [Fact]
    public void Der_naechste_Sprung_zeigt_den_Hinweis_wieder()
    {
        var flights = new CentralArtifactFlights();
        for (var i = 0; i < 2; i++)
        {
            var flight = flights.Begin(Link, null);
            Assert.NotNull(flight);
            flights.Waiting(flight);
            Assert.Null(flights.Begin(Link, null));
            Assert.True(flights.TakeWaitHint(Link));
            Assert.True(flights.End(flight));
        }
    }

    [Fact]
    public void Zwei_wartende_Artefakte_teilen_die_Leiste_und_erst_das_letzte_Ende_entfernt_sie()   // gleicher Text, gleicher scope
    {
        var flights = new CentralArtifactFlights();
        var a = flights.Begin(Link, null);
        var b = flights.Begin(Other, null);
        Assert.NotNull(a);
        Assert.NotNull(b);
        foreach (var (flight, link) in new[] { (a, Link), (b, Other) })
        {
            flights.Waiting(flight);
            Assert.Null(flights.Begin(link, null));
            Assert.True(flights.TakeWaitHint(link));
        }
        Assert.False(flights.End(a));
        Assert.True(flights.End(b));
    }

    [Fact]
    public void Hinweistext_des_Wartefalls()
    {
        Assert.Equal("Das Artefakt öffnet sich in der Zentrale, sobald du Strg loslässt.", HostTexts.ArtifactCentralWait);
        using var doc = JsonDocument.Parse(HostMessages.Banner("info", HostTexts.ArtifactCentralWait, HostMessages.ArtifactCentralWaitScope));
        Assert.Equal(["type", "level", "text", "scope"], doc.RootElement.EnumerateObject().Select(p => p.Name));   // kein neues Feld
    }

    [Fact]
    public void Ohne_Link_ist_es_ein_Programmierfehler() =>
        Assert.Throws<ArgumentException>(() => new CentralArtifactFlights().Begin("", null));
}
