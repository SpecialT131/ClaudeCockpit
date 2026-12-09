// UiStallMonitorTests.cs – Wächter des UI-Threads: Zustandsmaschine, Standby, Protokollzeilen (Hänger-Diagnose, 2026-12-01)
// Zweck: höchstens ein offener Herzschlag, ab 3 s ohne Antwort einmal eine Zeile, dazu nach 10 s
//        und 60 s, bei der Antwort die Dauer; nach Standby (der Prüftakt selbst kam viel zu spät) kein Hänger. Dazu Quelltext-
//        Wächter der App-Seite (UiStallWatch: kein Invoke, kein Warten; Abschnitte nur aus UiSections).
// Stand: 2026-12-01
using System.Globalization;
using System.Text.RegularExpressions;
using ClaudeCockpit.Core.Diagnostics;

namespace ClaudeCockpit.Core.Tests;

public sealed class UiStallMonitorTests
{
    private readonly UiStallMonitor _monitor = new();
    private long _now = 1_000_000;

    /// <summary>Ein Prüftakt <paramref name="afterMs"/> nach dem vorigen.</summary>
    private UiStallTick Tick(long afterMs = 1000, string section = "X", double gcMs = 0)
    {
        _now += afterMs;
        return _monitor.Tick(_now, section, TimeSpan.FromMilliseconds(gcMs));
    }

    private UiStallEnd? Answer(long afterMs = 0, double gcMs = 0)
    {
        _now += afterMs;
        return _monitor.Answered(_now, TimeSpan.FromMilliseconds(gcMs));
    }

    [Fact]
    public void Beantwortete_Herzschlaege_melden_nichts()
    {
        for (var i = 0; i < 100; i++)
        {
            var tick = Tick();
            Assert.True(tick.SendBeat);
            Assert.Null(tick.Stall);
            Assert.Null(Answer(5));
        }
    }

    [Fact]
    public void Hoechstens_ein_offener_Herzschlag()
    {
        Assert.True(Tick().SendBeat);
        for (var i = 0; i < 200; i++)
            Assert.False(Tick().SendBeat);
        Answer();
        Assert.True(Tick().SendBeat);
    }

    [Fact]
    public void Ab_3_s_einmal_dann_nach_10_und_60_s_danach_nichts_mehr()
    {
        Assert.True(Tick().SendBeat);
        var reports = new List<(int Second, UiStallBegin Stall)>();
        for (var s = 1; s <= 200; s++)
            if (Tick().Stall is { } stall) reports.Add((s, stall));
        Assert.Equal([3, 10, 60], reports.Select(r => r.Second));
        Assert.Equal([3.0, 10.0, 60.0], reports.Select(r => r.Stall.Elapsed.TotalSeconds));
    }

    [Fact]
    public void Ein_etwas_zu_frueher_Prueftakt_zaehlt_als_3_s()   // TickCount64 springt in 16-ms-Schritten, der Zeitgeber streut
    {
        Tick();
        Assert.Null(Tick(985).Stall);
        Assert.Null(Tick(985).Stall);
        Assert.NotNull(Tick(985).Stall);
    }

    [Fact]
    public void Antwort_unter_3_s_ist_kein_Haenger()
    {
        Tick();
        Assert.Null(Tick().Stall);
        Assert.Null(Tick().Stall);
        Assert.Null(Answer(500));
        Assert.True(Tick().SendBeat);
        Assert.Null(Tick().Stall);   // die Zeit beginnt neu
        Assert.Null(Tick().Stall);
        Assert.NotNull(Tick().Stall);
    }

    [Fact]
    public void Ende_mit_Dauer_letztem_Abschnitt_und_GC_Pausen_darin()
    {
        Tick(section: "alt", gcMs: 100);
        Tick(section: "A");
        Tick(section: "A");
        Assert.Equal("B", Tick(section: "B").Stall?.Section);
        for (var i = 0; i < 14; i++) Tick(section: "C");
        var end = Answer(100, gcMs: 350);
        Assert.Equal(new UiStallEnd(TimeSpan.FromMilliseconds(17_100), "C", TimeSpan.FromMilliseconds(250)), end);
        Assert.Null(Answer());   // nur einmal
    }

    [Fact]
    public void Jeder_neue_Haenger_meldet_sich_wieder()
    {
        for (var round = 0; round < 3; round++)
        {
            Assert.True(Tick().SendBeat);
            Tick();
            Tick();
            Assert.NotNull(Tick().Stall);
            Assert.NotNull(Answer(200));
        }
    }

    [Fact]
    public void Antwort_ohne_Herzschlag_ist_folgenlos() => Assert.Null(Answer());

    [Fact]
    public void Nach_Standby_kein_Haenger()   // offener Herzschlag, dann kommt der Prüftakt selbst eine Stunde zu spät
    {
        Tick();
        Assert.Null(Tick(3_600_000).Stall);
        Assert.Null(Answer(50));
        Assert.True(Tick().SendBeat);
        Assert.Null(Answer(50));
    }

    [Fact]
    public void Antwort_nach_Standby_vor_dem_Prueftakt_ist_kein_Haenger()
    {
        Tick();
        Assert.Null(Answer(3_600_000));
        Assert.Null(Tick().Stall);
    }

    [Fact]
    public void Haengt_der_UI_Thread_nach_dem_Standby_weiter_zaehlt_nur_die_Zeit_ohne_den_Sprung()
    {
        Tick();
        Assert.Null(Tick(3_600_000).Stall);   // zählt als ein Prüftakt (1 s)
        Assert.Null(Tick().Stall);            // 2 s
        var stall = Tick().Stall;             // 3 s
        Assert.Equal(3.0, stall?.Elapsed.TotalSeconds);
        Assert.Equal(3.5, Answer(500)?.Elapsed.TotalSeconds);
    }

    [Fact]
    public void Standby_mitten_im_Haenger_zaehlt_nicht_zur_Dauer()
    {
        Tick();
        Tick();
        Tick();
        Assert.NotNull(Tick().Stall);
        Assert.Null(Tick(3_600_000).Stall);
        Assert.Equal(4.2, Answer(200)?.Elapsed.TotalSeconds);

        Tick();                                // derselbe Fall, die Antwort kommt vor dem Prüftakt
        Tick();
        Tick();
        Assert.NotNull(Tick().Stall);
        Assert.Equal(4.0, Answer(3_600_000)?.Elapsed.TotalSeconds);
    }

    [Fact]
    public void Verspaeteter_Prueftakt_nennt_seine_Verspaetung()   // der ganze Prozess stand, oder der Thread-Pool war voll
    {
        Assert.Equal(TimeSpan.Zero, Tick().Late);
        Assert.Null(Answer());
        Assert.Equal(TimeSpan.Zero, Tick(5_900).Late);      // 4,9 s zu spät: noch keine Auskunft
        Assert.Null(Answer());
        Assert.Equal(TimeSpan.FromMilliseconds(5_000), Tick(6_000).Late);
        Assert.Equal(TimeSpan.FromMilliseconds(16_000), Tick(17_000).Late);   // auch mit offenem Herzschlag und nach einem Sprung
    }

    [Theory]
    [InlineData(17_000, 0, true)]
    [InlineData(17_000, 11_900, true)]      // 5,1 s bleiben ohne Standby
    [InlineData(3_600_000, 3_599_000, false)]   // reiner Standby
    [InlineData(4_999, 0, false)]
    public void Verspaetung_zaehlt_nur_ohne_Standby(long lateMs, long asleepMs, bool expected) =>
        Assert.Equal(expected, UiStallMonitor.WorthReporting(TimeSpan.FromMilliseconds(lateMs), TimeSpan.FromMilliseconds(asleepMs)));

    [Fact]
    public void Zeile_der_Verspaetung()
    {
        Assert.Equal("UI-Wächter: Prüftakt kam 17,1 s zu spät (davon Standby 0,0 s; Speicher des PCs 97 % belegt, eigener 412 MiB).",
                     UiStallLines.Late(TimeSpan.FromMilliseconds(17_100), TimeSpan.Zero, 97, 412L * 1024 * 1024));
        Assert.Equal("UI-Wächter: Prüftakt kam 6,0 s zu spät (davon Standby 0,5 s; Speicher des PCs unbekannt, eigener 1 MiB).",
                     UiStallLines.Late(TimeSpan.FromMilliseconds(6_000), TimeSpan.FromMilliseconds(500), null, 1024 * 1024));
    }

    [Fact]
    public void Ein_wenig_verspaeteter_Prueftakt_ist_kein_Standby()   // voller Thread-Pool: gemessen bis 5,2 s
    {
        Tick();
        Assert.Equal(6.2, Tick(6200).Stall?.Elapsed.TotalSeconds);
    }

    [Fact]
    public void Ein_spaeter_Prueftakt_ueberspringt_Stufen_nur_einmal()
    {
        Tick();
        Tick(6000);
        Assert.Equal(12.0, Tick(6000).Stall?.Elapsed.TotalSeconds);
        Assert.Null(Tick().Stall);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    public void Zeilen_mit_festen_Woertern_und_deutschem_Komma(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.Equal("UI-Thread antwortet seit 3,0 s nicht (zuletzt: Agenten-Takt: Agenten; Speicher des PCs 87 % belegt, eigener 412 MiB).",
                         UiStallLines.Begin(new UiStallBegin(TimeSpan.FromSeconds(3), "Agenten-Takt: Agenten"), 87, 412L * 1024 * 1024 + 900));
            Assert.Equal("UI-Thread antwortet seit 60,1 s nicht (zuletzt: ohne Abschnitt; Speicher des PCs unbekannt, eigener 0 MiB).",
                         UiStallLines.Begin(new UiStallBegin(TimeSpan.FromMilliseconds(60_062), UiActivity.None), null, 0));
            Assert.Equal("UI-Thread antwortet wieder nach 17,1 s (zuletzt: Befehl 2; GC-Pausen darin 0,0 s).",
                         UiStallLines.End(new UiStallEnd(TimeSpan.FromMilliseconds(17_100), "Befehl 2", TimeSpan.Zero)));
            Assert.Equal("UI-Thread antwortet wieder nach 3,4 s (zuletzt: ohne Abschnitt; GC-Pausen darin 1,2 s).",
                         UiStallLines.End(new UiStallEnd(TimeSpan.FromMilliseconds(3_400), UiActivity.None, TimeSpan.FromMilliseconds(1_240))));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // ── Quelltext der App ────────────────────────────────────────────────────────────────────────────────────────

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine([Repository.Root(), "src", "ClaudeCockpit.App", .. parts]));

    /// <summary>Ohne Zeilenkommentare.</summary>
    private static string Code(string text) => Regex.Replace(text, @"(?m)^\s*//.*$", "");

    [Fact]
    public void Der_Prueftakt_der_App_blockiert_nie_und_haelt_beim_Schliessen_an()
    {
        var watch = Code(App("Hosting", "UiStallWatch.cs"));
        Assert.Contains("BeginInvoke(DispatcherPriority.Input, _beat)", watch);
        Assert.DoesNotContain(".Invoke(", watch);          // nie auf den UI-Thread warten
        Assert.DoesNotContain("InvokeAsync(", watch);
        Assert.DoesNotContain(".Wait", watch);
        Assert.DoesNotContain("lock (", watch);
        var app = Code(App("App.xaml.cs"));
        Assert.Equal(2, Regex.Matches(app, @"UiStallWatch\.Start\(Dispatcher, log\);").Count);   // Cockpit und Zentrale
        Assert.Single(Regex.Matches(app, @"UiStallWatch\.Stop\(\);"));                             // OnExit
        Assert.Contains("UiStallWatch.Stop();", Code(App("MainWindow.xaml.cs")));                  // vor den Wartezeiten in OnClosed
        Assert.Contains("UiStallWatch.Stop();", Code(App("CentralWindow.xaml.cs")));
    }

    [Fact]
    public void Abschnitte_der_App_kommen_nur_aus_UiSections()   // nie Pfad, Link, Titel oder Text von Claude im Protokoll
    {
        var root = Path.Combine(Repository.Root(), "src", "ClaudeCockpit.App");
        var uses = 0;
        foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)) continue;
            var code = Code(File.ReadAllText(file));
            foreach (Match match in Regex.Matches(code, @"UiActivity\.Enter\((?<arg>.{0,40})"))
            {
                uses++;
                Assert.StartsWith("UiSections.", match.Groups["arg"].Value);
            }
            Assert.DoesNotContain("UiActivity.Set(", code);   // nur als Rückruf des Taktmessers
        }
        Assert.True(uses >= 20, $"nur {uses} Abschnitte gefunden");
    }
}
