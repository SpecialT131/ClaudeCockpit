// McpStopSignalTests.cs – Signaldatei cockpit-mcp.stop neben cockpit-mcp.exe (McpStopSignal)
// Stand: 2026-11-18
using ClaudeCockpit.Core.Mcp;

namespace ClaudeCockpit.Core.Tests;

public sealed class McpStopSignalTests
{
    private static readonly DateTime Started = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Name_und_Gueltigkeit()
    {
        Assert.Equal("cockpit-mcp.stop", McpStopSignal.FileName);
        Assert.Equal(TimeSpan.FromMinutes(2), McpStopSignal.MaxAge);
    }

    [Fact]
    public void Frische_Signaldatei_stoppt()
    {
        var written = Started.AddMinutes(10);
        Assert.True(McpStopSignal.IsRequested(written, written, Started));
        Assert.True(McpStopSignal.IsRequested(written, written.AddSeconds(2), Started));
        Assert.True(McpStopSignal.IsRequested(written, written.AddMinutes(2), Started));   // genau 2 min: gilt noch
        Assert.True(McpStopSignal.IsRequested(Started, Started.AddSeconds(1), Started));
    }

    [Fact]
    public void Alte_Signaldatei_haelt_den_Server_nicht_an()
    {
        var written = Started.AddMinutes(1);
        Assert.False(McpStopSignal.IsRequested(written, written.AddMinutes(3), Started));
        Assert.False(McpStopSignal.IsRequested(written, written.AddMinutes(2).AddMilliseconds(1), Started));
    }

    [Fact]
    public void Signal_von_vor_dem_Start_stoppt_nicht()
    {
        // eine Datei, die vor dem Start lag (abgestürztes Setup, ein Server startet während der 5 s), hält
        // diesen Server nicht an – auch wenn sie jünger als 2 min ist.
        Assert.False(McpStopSignal.IsRequested(Started.AddSeconds(-5), Started.AddSeconds(2), Started));
        Assert.False(McpStopSignal.IsRequested(Started.AddMilliseconds(-1001), Started, Started));
        // Bis 1 s davor zählt sie (grobe Zeitstempel des Dateisystems).
        Assert.True(McpStopSignal.IsRequested(Started.AddMilliseconds(-1000), Started.AddSeconds(1), Started));
    }

    [Fact]
    public void Fehlende_Datei_stoppt_nicht()
    {
        Assert.False(McpStopSignal.IsRequested(null, Started.AddMinutes(1), Started));
    }

    [Fact]
    public void Datei_aus_der_Zukunft_stoppt_nicht()
    {
        var now = Started.AddMinutes(5);
        Assert.False(McpStopSignal.IsRequested(now.AddMinutes(1), now, Started));
        Assert.False(McpStopSignal.IsRequested(now.AddDays(365), now, Started));
        Assert.False(McpStopSignal.IsRequested(now.AddMilliseconds(1001), now, Started));
        // Bis 1 s voraus zählt sie (dieselbe Spanne wie vor dem Start).
        Assert.True(McpStopSignal.IsRequested(now.AddMilliseconds(1000), now, Started));
    }
}
