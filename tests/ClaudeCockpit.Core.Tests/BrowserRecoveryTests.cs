// BrowserRecoveryTests.cs – Zählung der Neuaufbauten nach einem Absturz des WebView2-Browserprozesses (BrowserRecovery)
// Stand: 2026-11-03
using ClaudeCockpit.Core.Bridge;

namespace ClaudeCockpit.Core.Tests;

public sealed class BrowserRecoveryTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);

    [Fact]
    public void Drei_Versuche_in_fünf_Minuten()
    {
        var recovery = new BrowserRecovery();

        Assert.True(recovery.TryBegin(S(100)));
        Assert.True(recovery.TryBegin(S(100)));            // auch zur selben Zeit: jeder Absturz zählt einzeln
        Assert.True(recovery.TryBegin(S(100) + M(4.9)));
    }

    [Fact]
    public void Vierter_wird_abgelehnt()
    {
        var recovery = new BrowserRecovery();
        Assert.True(recovery.TryBegin(S(0)));
        Assert.True(recovery.TryBegin(S(60)));
        Assert.True(recovery.TryBegin(S(120)));

        Assert.False(recovery.TryBegin(S(180)));
        Assert.False(recovery.TryBegin(S(299.999)));         // der erste ist noch keine 5 min alt
    }

    [Fact]
    public void Nach_Ablauf_wieder_frei()
    {
        // Gleitend: Frei wird je ein Platz, sobald der jeweils älteste Versuch 5 min alt ist – nicht alle drei zugleich.
        var recovery = new BrowserRecovery();
        Assert.True(recovery.TryBegin(S(0)));
        Assert.True(recovery.TryBegin(S(60)));
        Assert.True(recovery.TryBegin(S(120)));
        Assert.False(recovery.TryBegin(S(200)));           // abgelehnt: zählt nicht und verlängert nichts

        Assert.True(recovery.TryBegin(S(310)));            // der von 0 s ist weg
        Assert.False(recovery.TryBegin(S(330)));           // 60, 120, 310 im Fenster
        Assert.True(recovery.TryBegin(S(365)));            // der von 60 s ist weg
        Assert.False(recovery.TryBegin(S(400)));           // 120, 310, 365
        Assert.True(recovery.TryBegin(S(1000)));           // lange Ruhe: alle weg
        Assert.True(recovery.TryBegin(S(1001)));
        Assert.True(recovery.TryBegin(S(1002)));
        Assert.False(recovery.TryBegin(S(1003)));
    }

    [Fact]
    public void Genau_fünf_Minuten_nach_dem_ältesten_wieder_frei()
    {
        // Grenzwert: Ein Versuch, der genau 5 min alt ist, fällt weg.
        var recovery = new BrowserRecovery();
        Assert.True(recovery.TryBegin(S(10)));
        Assert.True(recovery.TryBegin(S(20)));
        Assert.True(recovery.TryBegin(S(30)));

        Assert.False(recovery.TryBegin(S(10) + M(5) - TimeSpan.FromTicks(1)));
        Assert.True(recovery.TryBegin(S(10) + M(5)));
        Assert.False(recovery.TryBegin(S(20) + M(5) - TimeSpan.FromTicks(1)));
        Assert.True(recovery.TryBegin(S(20) + M(5)));
    }

    [Fact]
    public void Standard_drei_Versuche_in_fünf_Minuten_und_eigene_Werte()
    {
        Assert.Equal(3, BrowserRecovery.DefaultMaxAttempts);
        Assert.Equal(M(5), BrowserRecovery.DefaultWindow);
        Assert.Equal(3, new BrowserRecovery().MaxAttempts);

        var recovery = new BrowserRecovery(maxAttempts: 1, window: S(10));
        Assert.Equal(1, recovery.MaxAttempts);
        Assert.True(recovery.TryBegin(S(0)));
        Assert.False(recovery.TryBegin(S(9)));
        Assert.True(recovery.TryBegin(S(10)));
    }

    [Fact]
    public void Nummer_des_Versuchs_im_Fenster()
    {
        // Für die Protokollzeile „Anzeige neu aufgebaut (Versuch n/3)“.
        var recovery = new BrowserRecovery();
        Assert.Equal(0, recovery.LastAttempt);

        Assert.True(recovery.TryBegin(S(0)));
        Assert.Equal(1, recovery.LastAttempt);
        Assert.True(recovery.TryBegin(S(10)));
        Assert.Equal(2, recovery.LastAttempt);
        Assert.True(recovery.TryBegin(S(20)));
        Assert.Equal(3, recovery.LastAttempt);
        Assert.False(recovery.TryBegin(S(30)));
        Assert.Equal(3, recovery.LastAttempt);             // abgelehnt: bleibt beim letzten begonnenen

        Assert.True(recovery.TryBegin(S(305)));            // der von 0 s ist weg: 10, 20, 305
        Assert.Equal(3, recovery.LastAttempt);
        Assert.True(recovery.TryBegin(S(1000)));           // alle weg
        Assert.Equal(1, recovery.LastAttempt);
    }

    [Fact]
    public void Ungültige_Werte_werfen()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new BrowserRecovery(maxAttempts: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BrowserRecovery(window: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new BrowserRecovery(window: S(-1)));
    }
}
