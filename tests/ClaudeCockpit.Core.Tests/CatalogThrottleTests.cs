// CatalogThrottleTests.cs – Drossel des Artefakt-Verzeichnisses auf CPU-Zeit des Threads
// Zweck: Eimer auf CPU-Zeit: Das Guthaben wächst mit maxCores × Wanduhr und verliert den Verbrauch, gedeckelt bei MaxCredit
//        (1 s) erst nach dem Abzug; ist es negativ, pausiert der Thread −Guthaben / maxCores, höchstens MaxPause (2 s),
//        unter MinPause (20 ms) keine. Die Schuld überdauert einen Neustart des Laufs, solange dieselbe Drossel lebt. Beide Uhren sind künstlich (keine echte Wartezeit); eine „Datei“ rückt Wand und CPU vor,
//        eine Pause nur die Wand.
// Stand: 2026-11-23
using ClaudeCockpit.Core.Artifacts;

namespace ClaudeCockpit.Core.Tests;

public sealed class CatalogThrottleTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    /// <summary>Künstliche Uhren: CPU des Threads und Wanduhr.</summary>
    private sealed class Clocks
    {
        public TimeSpan Cpu { get; set; }
        public TimeSpan Wall { get; set; }

        public CatalogThrottle Throttle(double cores = CatalogThrottle.DefaultMaxCores) => new(cores, () => Cpu, () => Wall);

        /// <summary>Eine Datei: so viel Wanduhr, davon so viel CPU des Threads.</summary>
        public void Work(double wallMs, double cpuMs)
        {
            Wall += Ms(wallMs);
            Cpu += Ms(cpuMs);
        }
    }

    [Fact]
    public void Konstanten_nach_Q13()
    {
        Assert.Equal(0.5, CatalogThrottle.DefaultMaxCores);
        Assert.Equal(TimeSpan.FromSeconds(1), CatalogThrottle.MaxCredit);
        Assert.Equal(TimeSpan.FromSeconds(2), CatalogThrottle.MaxPause);
        Assert.Equal(TimeSpan.FromMilliseconds(20), CatalogThrottle.MinPause);
    }

    [Fact]
    public void kalt_wenig_CPU_keine_Pause()
    {
        var c = new Clocks();
        var t = c.Throttle();
        // kalt: die Platte bremst, ≈ 0,1 Kern
        for (var i = 0; i < 200; i++)
        {
            c.Work(500, 50);
            Assert.Equal(TimeSpan.Zero, t.NextPause());
        }
        // genau an der Grenze (0,5 Kern) entsteht auch keine Pause
        for (var i = 0; i < 200; i++)
        {
            c.Work(100, 50);
            Assert.Equal(TimeSpan.Zero, t.NextPause());
        }
    }

    [Fact]
    public void warm_voller_Kern_Pause_etwa_gleich_der_Arbeit()
    {
        var c = new Clocks();
        var t = c.Throttle();
        var work = TimeSpan.Zero;
        var paused = TimeSpan.Zero;
        for (var i = 0; i < 100; i++)
        {
            c.Work(80, 80);   // warm: ein voller Kern
            work += Ms(80);
            var pause = t.NextPause();
            Assert.True(pause > TimeSpan.Zero, $"Datei {i}: keine Pause");
            paused += pause;
            c.Wall += pause;   // die Pause kostet nur Wanduhr
        }
        Assert.InRange(paused.TotalSeconds / work.TotalSeconds, 0.95, 1.05);   // die Dauer verdoppelt sich etwa
        Assert.InRange(c.Cpu.TotalSeconds / c.Wall.TotalSeconds, 0.49, 0.51);  // ≈ ½ Kern im Mittel
    }

    [Fact]
    public void Guthaben_hoechstens_eine_Sekunde()
    {
        var c = new Clocks();
        var t = c.Throttle();
        c.Wall += TimeSpan.FromMinutes(10);   // lange Ruhe: ohne Grenze wären es 300 s Guthaben
        Assert.Equal(TimeSpan.Zero, t.NextPause());

        c.Cpu += TimeSpan.FromSeconds(1);     // genau das Guthaben verbraucht, ohne Wanduhr
        Assert.Equal(TimeSpan.Zero, t.NextPause());

        c.Cpu += Ms(30);                      // 30 ms darüber → 30 ms / 0,5 = 60 ms Pause
        Assert.Equal(Ms(60), t.NextPause());
    }

    [Fact]
    public void Pause_hoechstens_2s_und_unter_20ms_keine()
    {
        var c = new Clocks();
        var t = c.Throttle();

        c.Cpu += Ms(9);                       // Schuld 9 ms → 18 ms Pause: unter 20 ms keine …
        Assert.Equal(TimeSpan.Zero, t.NextPause());
        c.Cpu += Ms(2);                       // … die Schuld bleibt: 11 ms → 22 ms
        Assert.Equal(Ms(22), t.NextPause());

        c.Wall += Ms(22);                     // die Pause wurde genommen
        c.Cpu += TimeSpan.FromSeconds(10);    // eine riesige Datei ohne Wanduhr
        Assert.Equal(CatalogThrottle.MaxPause, t.NextPause());
        c.Wall += CatalogThrottle.MaxPause;   // eine Pause tilgt nur einen Teil der Schuld; die nächste ist wieder 2 s
        Assert.Equal(CatalogThrottle.MaxPause, t.NextPause());
    }

    [Fact]
    public void nach_langer_Ruhe_kein_unbegrenzter_Vorschuss()
    {
        var c = new Clocks();
        var t = c.Throttle();
        c.Wall += TimeSpan.FromHours(8);
        Assert.Equal(TimeSpan.Zero, t.NextPause());

        // voller Kern in Dateien zu 100 ms: ohne Pause höchstens MaxCredit / (1 − 0,5) = 2 s CPU
        var free = TimeSpan.Zero;
        while (true)
        {
            c.Work(100, 100);
            if (t.NextPause() > TimeSpan.Zero) break;
            free += Ms(100);
            Assert.True(free < TimeSpan.FromMinutes(1), "unbegrenzter Vorschuss");
        }
        Assert.InRange(free.TotalSeconds, 1.5, 2.0);
    }


    [Fact]
    public void lange_kalte_Datei_keine_Pause()
    {
        var c = new Clocks();
        var t = c.Throttle();
        // kalt: 40 s Wanduhr, 4 s CPU (0,1 Kern) – weit unter ½ Kern, also keine Pause (Deckel erst nach dem Abzug)
        c.Work(40_000, 4_000);
        Assert.Equal(TimeSpan.Zero, t.NextPause());
        Assert.Equal(CatalogThrottle.MaxCredit, t.Credit);
    }

    [Fact]
    public void lange_warme_Datei_zahlt_genau_ihre_Schuld()
    {
        var c = new Clocks();
        var t = c.Throttle();
        // warm: 4 s Wanduhr, 4 s CPU (ein Kern) → Schuld 2 s → 4 s Pause in Stücken zu höchstens 2 s, dann ½ Kern im Mittel
        c.Work(4_000, 4_000);
        var paused = TimeSpan.Zero;
        for (var pause = t.NextPause(); pause > TimeSpan.Zero; pause = t.NextPause())
        {
            Assert.True(pause <= CatalogThrottle.MaxPause);
            paused += pause;
            c.Wall += pause;
            Assert.True(paused < TimeSpan.FromMinutes(1), "Pause ohne Ende");
        }
        Assert.Equal(TimeSpan.FromSeconds(4), paused);
        Assert.Equal(0.5, c.Cpu.TotalSeconds / c.Wall.TotalSeconds, 3);
    }

    [Fact]
    public void Schuld_ueberdauert_einen_Neustart_des_Laufs()
    {
        // eine Drossel je Thread des Dienstes, über alle Läufe. Ein abgebrochener Lauf hinterlässt Schuld; der
        // nächste Lauf (kurz danach, etwa nach einem Wechsel des Umfangs) zahlt sie an seiner ersten Pause.
        var c = new Clocks();
        var t = c.Throttle();
        c.Work(1_000, 4_000);                 // 4 s CPU in 1 s Wand (mehrere Kerne – etwa Planung und Zip) → Schuld 3,5 s
        Assert.Equal(CatalogThrottle.MaxPause, t.NextPause());   // der Lauf bricht in dieser Pause ab: nichts gewartet
        c.Work(500, 100);                     // Neustart nach 0,5 s, Planung des neuen Laufs
        Assert.Equal(CatalogThrottle.MaxPause, t.NextPause());   // die Schuld ist noch da
        Assert.Equal(TimeSpan.Zero, new CatalogThrottle(0.5, () => c.Cpu, () => c.Wall).NextPause());   // eine neue Drossel vergäße sie
    }

    [Fact]
    public void Uhren_rueckwaerts_zaehlen_nicht()
    {
        var c = new Clocks { Cpu = TimeSpan.FromSeconds(5), Wall = TimeSpan.FromSeconds(5) };
        var t = c.Throttle();
        c.Cpu = TimeSpan.FromSeconds(1);      // etwa ein anderer Thread: nie ein Guthaben aus „negativer“ CPU
        c.Wall = TimeSpan.FromSeconds(1);
        Assert.Equal(TimeSpan.Zero, t.NextPause());
        c.Cpu += Ms(40);                      // ab dem neuen Stand: 40 ms Schuld → 80 ms
        Assert.Equal(Ms(80), t.NextPause());
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.5)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Ungueltige_Kerne_werfen(double cores)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CatalogThrottle(cores, () => TimeSpan.Zero, () => TimeSpan.Zero));
    }

    [Fact]
    public void Ohne_Uhren_wirft()
    {
        Assert.Throws<ArgumentNullException>(() => new CatalogThrottle(0.5, null!, () => TimeSpan.Zero));
        Assert.Throws<ArgumentNullException>(() => new CatalogThrottle(0.5, () => TimeSpan.Zero, null!));
    }
}
