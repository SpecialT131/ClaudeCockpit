// CentralPollingTests.cs – Takt der Zentrale für claude agents --json und den Rückfall der Statusdateien; Auswertung eines Laufs
// Stand: 2026-11-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralPollingTests
{
    private const string TwoEntries = """
        [{"pid":4711,"cwd":"C:\\proj","kind":"interactive","sessionId":"0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","status":"idle"},
         {"id":"a1b2c3d4","kind":"background","sessionId":"1b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e","state":"done"}]
        """;

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(true, 1, TwoEntries)]       // Exit 1 (auch mit gültiger Ausgabe)
    [InlineData(false, -1, "")]             // Zeitlimit, Überlauf, nicht gestartet
    [InlineData(true, 0, "kein JSON")]
    [InlineData(true, 0, "{\"a\":1}")]      // kein Array
    [InlineData(true, 0, "")]
    public void Gescheiterter_Lauf_ergibt_failed_ohne_Liste(bool exited, int exitCode, string stdout)
    {
        var result = CentralAgentsResult.FromRun(exited, exitCode, stdout);

        Assert.Equal(CentralAgentsStates.Failed, result.State);
        Assert.Null(result.Agents);
    }

    [Fact]
    public void Gelungener_Lauf_ergibt_ok_mit_den_Eintraegen()
    {
        var result = CentralAgentsResult.FromRun(true, 0, TwoEntries);

        Assert.Equal(CentralAgentsStates.Ok, result.State);
        Assert.NotNull(result.Agents);
        Assert.Equal([4711, null], result.Agents!.Select(a => a.Pid));
        Assert.Equal(CentralAgentsStates.Ok, CentralAgentsResult.FromRun(true, 0, "[]").State);
        Assert.Equal(CentralAgentsStates.Off, CentralAgentsResult.Off.State);
        Assert.Null(CentralAgentsResult.Off.Agents);
        Assert.Equal(CentralAgentsStates.Pending, CentralAgentsResult.Pending.State);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(-5, null)]
    [InlineData(15, 15.0)]
    [InlineData(60, 60.0)]
    public void Takt_aus_central_agentsPoll(int seconds, double? expected)
    {
        Assert.Equal(expected is { } e ? S(e) : null, CentralPollSchedule.AgentsInterval(seconds));
        Assert.Equal(S(10), CentralPollSchedule.StatusFallback);
    }

    [Fact]
    public void Erster_Lauf_sofort_dann_hoechstens_alle_n_Sekunden_nach_dem_Ende()
    {
        var poll = new CentralPollSchedule();
        var interval = S(60);

        Assert.True(poll.TryBegin(S(0), allowed: true, interval));
        Assert.True(poll.Running);
        Assert.False(poll.TryBegin(S(1), allowed: true, interval));   // läuft noch: nie zwei zugleich
        poll.End(S(2));
        Assert.False(poll.Running);
        Assert.False(poll.TryBegin(S(61), allowed: true, interval));  // 59 s nach dem Ende
        Assert.True(poll.TryBegin(S(62), allowed: true, interval));
        poll.End(S(62.5));
    }

    [Fact]
    public void Request_holt_den_Lauf_vor_aber_nie_bei_verbotener_Stufe_oder_ohne_Takt()
    {
        var poll = new CentralPollSchedule();
        var interval = S(60);
        Assert.True(poll.TryBegin(S(0), true, interval));
        poll.End(S(1));

        poll.Request();                                              // Wiederherstellen bzw. „Aktualisieren“
        Assert.False(poll.TryBegin(S(2), allowed: false, interval)); // minimiert: nie
        Assert.False(poll.TryBegin(S(2), allowed: true, null));      // central.agentsPoll = 0: nie, auch nicht auf Wunsch
        Assert.True(poll.TryBegin(S(3), allowed: true, interval));   // der Wunsch bleibt bis zur erlaubten Stufe
        poll.End(S(4));
        Assert.False(poll.TryBegin(S(5), allowed: true, interval));  // eingelöst: wieder im Takt

        var off = new CentralPollSchedule();
        Assert.False(off.TryBegin(S(0), allowed: false, interval));  // auch der erste Lauf nur bei erlaubter Stufe
        Assert.True(off.TryBegin(S(100), allowed: true, interval));
    }

    // ---- auf jede Handlung frisch, aber nie öfter als alle 10 s

    [Fact]
    public void Mindestabstand_von_claude_agents_ist_10_s()
    {
        Assert.Equal(S(10), CentralPollSchedule.AgentsMinGap);
        Assert.Equal(TimeSpan.Zero, new CentralPollSchedule().MinGap);              // Statusdateien: ohne Mindestabstand
        Assert.Equal(S(10), new CentralPollSchedule(CentralPollSchedule.AgentsMinGap).MinGap);
        Assert.Equal(TimeSpan.Zero, new CentralPollSchedule(S(-1)).MinGap);
    }

    [Fact]
    public void Request_innerhalb_von_10_s_nach_dem_Ende_startet_nichts_und_gilt_als_erfuellt()
    {
        var poll = new CentralPollSchedule(CentralPollSchedule.AgentsMinGap);
        var interval = S(60);
        Assert.True(poll.TryBegin(S(0), true, interval));
        poll.End(S(1));

        poll.Request();                                              // „Aktualisieren“ 4 s nach dem Ende
        Assert.False(poll.TryBegin(S(5), true, interval));           // die Liste ist jünger als 10 s: sie gilt als frisch
        Assert.False(poll.TryBegin(S(11.5), true, interval));        // der Wunsch ist damit erfüllt, kein Lauf nach 10 s
        Assert.False(poll.TryBegin(S(60.5), true, interval));
        Assert.True(poll.TryBegin(S(61), true, interval));           // danach wieder im Takt
        poll.End(S(61.5));

        poll.Request();                                              // 10 s nach dem Ende: sofort
        Assert.False(poll.TryBegin(S(71.4), true, interval));
        poll.Request();
        Assert.True(poll.TryBegin(S(71.5), true, interval));
    }

    [Fact]
    public void Request_waehrend_eines_Laufs_gilt_mit_dessen_Ergebnis()
    {
        var poll = new CentralPollSchedule(CentralPollSchedule.AgentsMinGap);
        var interval = S(60);
        Assert.True(poll.TryBegin(S(0), true, interval));
        poll.Request();                                              // F5, solange die Abfrage läuft
        Assert.False(poll.TryBegin(S(0.2), true, interval));         // nie zwei zugleich
        poll.End(S(0.5));
        Assert.False(poll.TryBegin(S(1.5), true, interval));         // kein zweiter Lauf gleich danach
        Assert.False(poll.TryBegin(S(12), true, interval));
        Assert.True(poll.TryBegin(S(60.5), true, interval));
    }

    [Fact]
    public void Mindestabstand_gilt_auch_beim_Wiedereinschalten_und_beim_Wiederherstellen()
    {
        var poll = new CentralPollSchedule(CentralPollSchedule.AgentsMinGap);
        var interval = S(60);
        Assert.True(poll.TryBegin(S(0), true, interval));
        poll.End(S(1));
        Assert.False(poll.TryBegin(S(2), true, null));               // central.agentsPoll 60 → 0
        poll.Request();                                              // 0 → 60 nach 3 s: kein Sofortaufruf innerhalb 10 s
        Assert.False(poll.TryBegin(S(4), true, interval));

        poll.Request();                                              // minimiert und nach 5 s wiederhergestellt
        Assert.False(poll.TryBegin(S(5), false, interval));
        Assert.False(poll.TryBegin(S(6), true, interval));
        poll.Request();                                              // nach 30 s wiederhergestellt: frisch
        Assert.True(poll.TryBegin(S(31), true, interval));
    }

    [Fact]
    public void Takt_nie_unter_dem_Mindestabstand()
    {
        var poll = new CentralPollSchedule(CentralPollSchedule.AgentsMinGap);
        Assert.True(poll.TryBegin(S(0), true, S(5)));                // ein Takt unter 10 s (die Einstellung erlaubt ab 15)
        poll.End(S(0));
        Assert.False(poll.TryBegin(S(6), true, S(5)));
        Assert.True(poll.TryBegin(S(10), true, S(5)));
    }
}
