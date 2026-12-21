// SessionSwitchLogTests.cs – Protokollzeilen der Wechsel-Automatik (SessionSwitchLog)
// Zweck: deutsche Zeilen mit Codes, Zahlen mit Komma, nie Inhalte.
// Stand: 2026-12-21
using ClaudeCockpit.Core.SessionSwitch;
using Xunit;
using static ClaudeCockpit.Core.Tests.SessionSwitchTestData;

namespace ClaudeCockpit.Core.Tests;

public sealed class SessionSwitchLogTests
{
    [Fact]
    public void Fertig_Zeile()
    {
        Assert.Equal("Sitzungswechsel: fertig nach 4,1 s (2 von 3 in Folge, Kontext vorher 41 %)",
            SessionSwitchLog.Finished(TimeSpan.FromMilliseconds(4100), 2, 3, 41.4));
        Assert.Equal("Sitzungswechsel: fertig nach 4,1 s (2 von 3 in Folge)",
            SessionSwitchLog.Finished(TimeSpan.FromMilliseconds(4100), 2, 3, null));
    }

    [Fact]
    public void Fertig_Zeile_ohne_Zähler_beim_manuellen_Wechsel()
    {
        Assert.Equal("Sitzungswechsel: fertig nach 4,1 s", SessionSwitchLog.Finished(TimeSpan.FromMilliseconds(4100), 0, 3, null));
    }

    [Fact]
    public void Routine_Zeile()
    {
        Assert.Equal("Sitzungswechsel: Routine an (ab nächstem Start)", SessionSwitchLog.RoutineChanged(true));
        Assert.Equal("Sitzungswechsel: Routine aus", SessionSwitchLog.RoutineChanged(false));
    }

    [Fact]
    public void Marke_nur_mit_acht_Zeichen()
    {
        var line = SessionSwitchLog.MarkValid("0123456789abcdef");
        Assert.Contains("01234567", line);
        Assert.DoesNotContain("89abcdef", line);
        Assert.Contains("kurz", SessionSwitchLog.MarkValid("kurz"));
    }

    [Fact]
    public void Weitere_Zeilen_tragen_nur_Codes_und_Zahlen()
    {
        Assert.Equal("Sitzungswechsel: Automatik an, eigene Routine aus", SessionSwitchLog.Configured(true, false));
        Assert.Equal("Sitzungswechsel: Ankündigung, Wechsel in 10 s", SessionSwitchLog.Countdown(10));
        Assert.Equal("Sitzungswechsel: Schritt 2 nach 0,3 s", SessionSwitchLog.Step(2, TimeSpan.FromMilliseconds(300)));
        Assert.Equal("Sitzungswechsel: Pause (failed-no-submit, Schritt 5)", SessionSwitchLog.Paused("failed-no-submit", 5));
        Assert.Equal("Sitzungswechsel: Pause (max-in-row)", SessionSwitchLog.Paused("max-in-row", null));
        Assert.Equal("Sitzungswechsel: abgebrochen (cancelled)", SessionSwitchLog.Cancelled("cancelled"));
        Assert.Contains("verworfen", SessionSwitchLog.StaleReport(7));
        Assert.Contains("7", SessionSwitchLog.StaleReport(7));
        Assert.Equal("Sitzungswechsel: wartet (background(1), quiet)",
            SessionSwitchLog.Waiting([new SessionSwitchReason("background", 1), new SessionSwitchReason("quiet")]));
    }

    [Fact]
    public void Protokoll_ohne_Inhalte()
    {
        var s = Settings() with { Prompt = "geheim-weiter", Folder = @"C:\Geheim" };
        var start = ReadyAt("s-main", T0.AddSeconds(10));
        start = start with { Scan = ScanOf(start.Now, FileOf("s-main", T0, "s-main", "bericht-geheim.md")) };
        var d = new SwitchDriver(s, start);
        d.Log.AddRange(d.M.Configure(s, d.I).Log);
        SwitchDriver.AutoSwitch(d, "s-neu");
        Assert.Equal(1, d.V.Count);
        Assert.NotEmpty(d.Log);
        Assert.All(d.Log, line =>
        {
            Assert.DoesNotContain("geheim", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("bericht", line, StringComparison.OrdinalIgnoreCase);
        });
    }
}
