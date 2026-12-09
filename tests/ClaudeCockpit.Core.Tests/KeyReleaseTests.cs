// KeyReleaseTests.cs – Warten auf das Loslassen der Eingabetaste vor dem Start eines fremden Programms (KeyRelease)
// Stand: 2026-12-01
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class KeyReleaseTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void Nicht_gedrückt_startet_sofort_ohne_zu_warten()
    {
        var sleeps = new List<TimeSpan>();

        var result = KeyRelease.Wait(() => false, sleeps.Add, Poll, Limit);

        Assert.False(result.WasHeld);
        Assert.False(result.TimedOut);
        Assert.Equal(TimeSpan.Zero, result.Waited);
        Assert.Empty(sleeps);
    }

    [Fact]
    public void Gedrückt_wartet_bis_zum_Loslassen()
    {
        var held = 3;   // die ersten drei Abfragen: gedrückt
        var sleeps = new List<TimeSpan>();

        var result = KeyRelease.Wait(() => held-- > 0, sleeps.Add, Poll, Limit);

        Assert.True(result.WasHeld);
        Assert.False(result.TimedOut);
        Assert.Equal(TimeSpan.FromMilliseconds(60), result.Waited);
        Assert.Equal([Poll, Poll, Poll], sleeps);
    }

    [Fact]
    public void Das_Warten_meldet_sich_einmal_und_nur_wenn_wirklich_gewartet_wird()   // Mehrfachklick, 2026-12-01
    {
        var calls = new List<string>();
        var held = 3;
        KeyRelease.Wait(() => held-- > 0, _ => calls.Add("sleep"), Poll, Limit, () => calls.Add("held"));
        Assert.Equal(["held", "sleep", "sleep", "sleep"], calls);

        calls.Clear();
        KeyRelease.Wait(() => false, _ => calls.Add("sleep"), Poll, Limit, () => calls.Add("held"));
        Assert.Empty(calls);
    }

    [Fact]
    public void Länger_gedrückt_als_die_Grenze_gibt_an_der_Grenze_auf()
    {
        var queries = 0;
        var sleeps = new List<TimeSpan>();

        var result = KeyRelease.Wait(() => { queries++; return true; }, sleeps.Add, Poll, Limit);

        Assert.True(result.WasHeld);
        Assert.True(result.TimedOut);
        Assert.Equal(Limit, result.Waited);
        Assert.Equal(5, sleeps.Count);
        Assert.Equal(6, queries);   // nach der letzten Pause noch einmal gefragt
    }

    [Fact]
    public void Grenze_und_Takt_für_den_Host()
    {
        // Die Grenze liegt über der längsten Verzögerung der Tastenwiederholung (Windows: etwa 250 ms bis 1 s,
        // SPI_GETKEYBOARDDELAY), der Takt deutlich darunter.
        Assert.Equal(TimeSpan.FromSeconds(5), KeyRelease.Limit);
        Assert.Equal(TimeSpan.FromMilliseconds(20), KeyRelease.Poll);
    }

    [Fact]
    public void Ungültiger_Takt_wirft()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => KeyRelease.Wait(() => false, _ => { }, TimeSpan.Zero, Limit));
        Assert.Throws<ArgumentNullException>(() => KeyRelease.Wait(null!, _ => { }, Poll, Limit));
        Assert.Throws<ArgumentNullException>(() => KeyRelease.Wait(() => false, null!, Poll, Limit));
    }

    [Fact]
    public void Protokollzeile_nur_wenn_gewartet_wurde()
    {
        Assert.Null(KeyRelease.Describe("Explorer", new KeyReleaseResult(false, false, TimeSpan.Zero)));
        Assert.Equal("Explorer: Start nach dem Loslassen der Eingabetaste (60 ms gewartet).",
            KeyRelease.Describe("Explorer", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(60))));
        Assert.Equal("Editor: Eingabetaste nach 5 s noch gedrückt; trotzdem gestartet.",
            KeyRelease.Describe("Editor", new KeyReleaseResult(true, true, TimeSpan.FromSeconds(5))));
    }

    [Fact]
    public void Protokollzeile_für_Eingabe_und_Leertaste_nennt_beide()
    {
        // Ein Toast lässt sich per Tastatur mit beiden Tasten auslösen.
        Assert.Null(KeyRelease.Describe("Toast-Klick", new KeyReleaseResult(false, false, TimeSpan.Zero), KeyRelease.EnterAndSpace));
        Assert.Equal("Toast-Klick: Start nach dem Loslassen von Eingabe- und Leertaste (40 ms gewartet).",
            KeyRelease.Describe("Toast-Klick", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(40)), KeyRelease.EnterAndSpace));
        Assert.Equal("Toast-Klick: Eingabe- oder Leertaste nach 5 s noch gedrückt; trotzdem gestartet.",
            KeyRelease.Describe("Toast-Klick", new KeyReleaseResult(true, true, TimeSpan.FromSeconds(5)), KeyRelease.EnterAndSpace));
        // Die Eingabetaste allein bleibt beim bisherigen Text.
        Assert.Equal("Explorer: Start nach dem Loslassen der Eingabetaste (60 ms gewartet).",
            KeyRelease.Describe("Explorer", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(60)), KeyRelease.Enter));
    }

    [Fact]
    public void Protokollzeile_für_F6_nennt_F6()
    {
        // Der Fokus wechselt aus der Anzeige claude.ai erst, wenn F6 los ist –
        // sonst gingen die Wiederholungen der gehaltenen Taste ans Terminal und an Claude.
        Assert.Null(KeyRelease.Describe("Anzeige claude.ai", new KeyReleaseResult(false, false, TimeSpan.Zero), KeyRelease.F6));
        Assert.Equal("Anzeige claude.ai: Start nach dem Loslassen von F6 (80 ms gewartet).",
            KeyRelease.Describe("Anzeige claude.ai", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(80)), KeyRelease.F6));
        Assert.Equal("Anzeige claude.ai: F6 nach 5 s noch gedrückt; trotzdem gestartet.",
            KeyRelease.Describe("Anzeige claude.ai", new KeyReleaseResult(true, true, TimeSpan.FromSeconds(5)), KeyRelease.F6));
    }

    [Fact]
    public void Protokollzeile_für_Strg_nennt_Strg()
    {
        // Strg+Klick in der Zentrale holt das Cockpit erst nach vorn, wenn Strg los ist
        // (sonst gingen Strg-Kombinationen an das neue Fenster, etwa Strg+Klick an Claude).
        Assert.Null(KeyRelease.Describe("Zentrale", new KeyReleaseResult(false, false, TimeSpan.Zero), KeyRelease.Ctrl));
        Assert.Equal("Zentrale: Start nach dem Loslassen von Strg (80 ms gewartet).",
            KeyRelease.Describe("Zentrale", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(80)), KeyRelease.Ctrl));
        Assert.Equal("Zentrale: Strg nach 5 s noch gedrückt; trotzdem gestartet.",
            KeyRelease.Describe("Zentrale", new KeyReleaseResult(true, true, TimeSpan.FromSeconds(5)), KeyRelease.Ctrl));
    }

    [Fact]
    public void Protokollzeile_für_die_Leertaste_nennt_die_Leertaste()
    {
        // Strg+Leertaste in der Zentrale – ein Cockpit kommt erst nach vorn
        // bzw. startet erst, wenn auch die Leertaste los ist (sonst erreichten ihre Wiederholungen Claude, etwa /voice).
        Assert.Null(KeyRelease.Describe("Zentrale", new KeyReleaseResult(false, false, TimeSpan.Zero), KeyRelease.Space));
        Assert.Equal("Zentrale: Start nach dem Loslassen der Leertaste (60 ms gewartet).",
            KeyRelease.Describe("Zentrale", new KeyReleaseResult(true, false, TimeSpan.FromMilliseconds(60)), KeyRelease.Space));
        Assert.Equal("Zentrale: Leertaste nach 5 s noch gedrückt; trotzdem gestartet.",
            KeyRelease.Describe("Zentrale", new KeyReleaseResult(true, true, TimeSpan.FromSeconds(5)), KeyRelease.Space));
    }
}
