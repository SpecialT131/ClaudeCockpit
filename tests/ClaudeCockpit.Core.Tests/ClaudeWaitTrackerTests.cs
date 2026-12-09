// ClaudeWaitTrackerTests.cs – Tests der Wartephase der Läufe bei fehlendem oder ersetztem claude.exe (ClaudeWaitTracker)
// Zweck: Grenze 10 min monoton, neue Zählung nach Lücke, Zeilen je Phase.
// Stand: 2026-12-04
using ClaudeCockpit.Core.Launch;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class ClaudeWaitTrackerTests
{
    private const string Enter = "Aufgaben: claude.exe fehlt gerade (vermutlich aktualisiert sich Claude); fällige Läufe warten.";

    private readonly TickClock _clock = new();
    private readonly ClaudeWaitTracker _t;

    public ClaudeWaitTrackerTests() => _t = new ClaudeWaitTracker(_clock);

    [Fact]
    public void Missing_wartet_bis_zur_Grenze_und_meldet_sie_einmal()
    {
        Assert.Equal(new(true, Enter), _t.Observe(ClaudeProgramState.Missing));
        var last = Watch(ClaudeProgramState.Missing, TimeSpan.FromSeconds(599));   // 9:59, alle 30 s beobachtet
        Assert.Equal(new(true, null), last);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new(false, ClaudeWaitTracker.LimitLine), _t.Observe(ClaudeProgramState.Missing));   // 10:00
        _clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(new(false, null), _t.Observe(ClaudeProgramState.Missing));
        Assert.False(_t.Waiting);
    }

    [Fact]
    public void Nach_der_Grenze_beginnt_nach_einem_Programm_eine_neue_Zählung()
    {
        _t.Observe(ClaudeProgramState.Missing);
        Watch(ClaudeProgramState.Missing, ClaudeProgramFile.MissingWaitLimit - TimeSpan.FromSeconds(1));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_t.Observe(ClaudeProgramState.Missing).Wait);
        Assert.Equal(new(false, null), _t.Observe(ClaudeProgramState.Program));   // keine Schlusszeile: Phase war schon zu Ende
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(new(true, Enter), _t.Observe(ClaudeProgramState.Missing));
    }

    [Fact]
    public void Eine_Lücke_ohne_Beobachtung_beginnt_die_Zählung_neu()
    {
        _t.Observe(ClaudeProgramState.Missing);
        _clock.Advance(TimeSpan.FromHours(2));
        var d = _t.Observe(ClaudeProgramState.Missing);
        Assert.True(d.Wait);
        Assert.Null(d.LogLine);   // Phase lief noch (Eintrittszeile schon gegeben); Zählung neu
        Assert.True(Watch(ClaudeProgramState.Missing, TimeSpan.FromMinutes(9)).Wait);
    }

    [Fact]
    public void Nach_Grenze_und_Lücke_wartet_wieder_mit_Eintrittszeile()
    {
        _t.Observe(ClaudeProgramState.Missing);
        Watch(ClaudeProgramState.Missing, TimeSpan.FromMinutes(11));
        Assert.False(_t.Observe(ClaudeProgramState.Missing).Wait);
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(new(true, Enter), _t.Observe(ClaudeProgramState.Missing));
    }

    [Fact]
    public void Platzhalter_dann_fehlt_dann_Programm_hat_eine_Eintritts_und_eine_Schlusszeile()
    {
        Assert.Equal(new(true, "Aufgaben: " + ClaudeProgramFile.LogText + "; fällige Läufe warten."),
                     _t.Observe(ClaudeProgramState.NotAProgram));
        Assert.Equal(new(true, null), _t.Observe(ClaudeProgramState.Missing));
        Assert.Equal(new(true, null), _t.Observe(ClaudeProgramState.Unknown));
        Assert.Equal(new(false, ClaudeWaitTracker.EndLine), _t.Observe(ClaudeProgramState.Program));
        Assert.Equal(new(false, null), _t.Observe(ClaudeProgramState.Program));
    }

    [Fact]
    public void Unknown_wartet_nur_in_einer_Phase()
    {
        Assert.Equal(new(false, null), _t.Observe(ClaudeProgramState.Unknown));
        _t.Observe(ClaudeProgramState.NotAProgram);
        Assert.True(_t.Observe(ClaudeProgramState.Unknown).Wait);
        _clock.Advance(TimeSpan.FromHours(1));
        Assert.True(_t.Observe(ClaudeProgramState.Unknown).Wait);   // Platzhalter-Phase: ohne Grenze
    }

    [Fact]
    public void Unknown_zählt_in_einer_Phase_die_mit_fehlt_begann_zur_Grenze()
    {
        _t.Observe(ClaudeProgramState.Missing);
        _clock.Advance(TimeSpan.FromSeconds(50));
        Assert.True(_t.Observe(ClaudeProgramState.Unknown).Wait);
        _clock.Advance(TimeSpan.FromSeconds(50));
        Assert.True(_t.Observe(ClaudeProgramState.Unknown).Wait);   // jeweils unter MissingGap: eine Zählung
        for (var i = 0; i < 10; i++) { _clock.Advance(TimeSpan.FromSeconds(55)); _t.Observe(ClaudeProgramState.Unknown); }
        Assert.Equal(new(false, null), _t.Observe(ClaudeProgramState.Program));   // Grenze schon erreicht: Phase beendet
    }

    [Fact]
    public void Unknown_nach_fehlt_endet_bei_der_Grenze_mit_der_Grenzzeile()
    {
        _t.Observe(ClaudeProgramState.Missing);
        for (var i = 0; i < 10; i++) { _clock.Advance(TimeSpan.FromSeconds(55)); Assert.True(_t.Observe(ClaudeProgramState.Unknown).Wait); }
        _clock.Advance(TimeSpan.FromSeconds(55));   // 10:05 min nach dem ersten „fehlt“
        Assert.Equal(new(false, ClaudeWaitTracker.LimitLine), _t.Observe(ClaudeProgramState.Unknown));
    }

    [Fact]
    public void Nicht_geprüft_wartet_nie_und_beendet_die_Phase()
    {
        _t.Observe(ClaudeProgramState.NotAProgram);
        Assert.Equal(new(false, ClaudeWaitTracker.EndLine), _t.Observe(null));
        Assert.Equal(new(false, null), _t.Observe(null));
    }

    [Theory]
    [InlineData(ClaudeProgramState.Missing, true)]
    [InlineData(ClaudeProgramState.Unknown, true)]
    [InlineData(ClaudeProgramState.NotAProgram, true)]
    [InlineData(ClaudeProgramState.Program, false)]
    public void ShouldRequeue_nach_Startfehler(ClaudeProgramState state, bool expected) =>
        Assert.Equal(expected, _t.ShouldRequeue(state).Wait);

    [Fact]
    public void ShouldRequeue_nicht_geprüft_ist_falsch()
    {
        Assert.False(_t.ShouldRequeue(null).Wait);
    }

    [Fact]
    public void ShouldRequeue_beginnt_die_Phase_mit_der_Eintrittszeile_für_fehlt_auch_bei_Unknown()
    {
        Assert.Equal(new(true, Enter), _t.ShouldRequeue(ClaudeProgramState.Unknown));
        Assert.True(_t.Waiting);
    }

    [Fact]
    public void ShouldRequeue_ist_nach_der_Grenze_falsch()
    {
        _t.Observe(ClaudeProgramState.Missing);
        Watch(ClaudeProgramState.Missing, ClaudeProgramFile.MissingWaitLimit - TimeSpan.FromSeconds(1));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(new(false, ClaudeWaitTracker.LimitLine), _t.ShouldRequeue(ClaudeProgramState.Missing));
        Assert.False(_t.ShouldRequeue(ClaudeProgramState.Unknown).Wait);
    }

    [Fact]
    public void Reset_setzt_alles_zurück()
    {
        _t.Observe(ClaudeProgramState.Missing);
        _clock.Advance(TimeSpan.FromSeconds(30));
        _t.Reset();
        Assert.False(_t.Waiting);
        Assert.Equal(new(true, Enter), _t.Observe(ClaudeProgramState.Missing));   // wieder Eintrittszeile
        Assert.True(Watch(ClaudeProgramState.Missing, TimeSpan.FromSeconds(570)).Wait);   // 30 s + 570 s wären die Grenze ohne Reset
    }

    /// <summary>Beobachtet alle 30 s (Takt des Ausführers: 2 s, jedenfalls unter MissingGap) bis <paramref name="span"/> und liefert die letzte Entscheidung.</summary>
    private ClaudeWaitTracker.Decision Watch(ClaudeProgramState state, TimeSpan span)
    {
        ClaudeWaitTracker.Decision last = default;
        for (var left = span; left > TimeSpan.Zero;)
        {
            var step = left < TimeSpan.FromSeconds(30) ? left : TimeSpan.FromSeconds(30);
            _clock.Advance(step);
            left -= step;
            last = _t.Observe(state);
        }
        return last;
    }

    /// <summary>Monotone Uhr in Millisekunden-Schritten, nur über <see cref="Advance"/> bewegt (Wanduhr fest).</summary>
    private sealed class TickClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan by) => _ticks += (long)by.TotalMilliseconds;
    }
}
