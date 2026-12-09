// CockpitStatusWriterTests.cs – gedrosseltes Schreiben der Statusdatei im Hintergrund und Löschen beim Schließen
//                               (CockpitStatusWriter)
// Zweck: das erste Schreiben sofort, danach höchstens eines je
//        Sekunde mit dem neuesten Stand; gleicher Stand bis auf updated schreibt nicht; ein neuer Stand während eines Schreibens
//        folgt nach der Drossel; Failed und Ausnahmen werden wiederholt, TooLarge nicht; die Meldung höchstens einmal je
//        Minute; Remove löscht nach einem laufenden Schreiben, wartet nicht, und danach wird nichts mehr geschrieben;
//        WaitRemoved wartet begrenzt; mit dem echten Store entsteht und verschwindet die Datei. Uhr und Zeitgeber über
//        ManualClock (der Zeitgeber feuert nur in Advance, auf dem Test-Thread); die Schlange läuft echt auf dem Thread-Pool,
//        die Tests warten über Settle auf ihr Ende. eine Änderung nur von quota.at
//        schreibt höchstens einmal je Minute.
// Stand: 2026-11-21
using System.Collections.Concurrent;
using ClaudeCockpit.Core.Central;

namespace ClaudeCockpit.Core.Tests;

public sealed class CockpitStatusWriterTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly TempDir _tmp = new();
    private readonly ManualClock _clock = new(T0);
    private readonly ConcurrentQueue<string> _calls = new();   // „write ‹state›“ bzw. „delete ‹pid›-‹started›“ in Reihenfolge
    private readonly ConcurrentQueue<string> _warnings = new();

    public void Dispose() => _tmp.Dispose();

    private static CockpitStatus Status(string state, DateTimeOffset? updated = null) => new(
        CockpitStatusKinds.Session, 4711, 1795131913123, 0x1A2B, @"C:\proj", "C--proj", "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d5e",
        "Titel", state, null, null, null, "Opus 5.5", "high", null, new StatusAgents(0, 0), 0, null, null, updated ?? T0, 4712);

    /// <summary>Schreiber mit Attrappen: <paramref name="write"/> bestimmt das Ergebnis (Standard Written).</summary>
    private CockpitStatusWriter Writer(Func<CockpitStatus, StatusWriteResult>? write = null) =>
        new(_clock, _warnings.Enqueue, s =>
        {
            _calls.Enqueue("write " + s.State);
            return write?.Invoke(s) ?? StatusWriteResult.Written;
        }, (pid, started) => _calls.Enqueue($"delete {pid}-{started}"));

    /// <summary>Wartet, bis die Schlange leer ist (auch, wenn ein Schreiben am Ende noch etwas anhängt).</summary>
    private static void Settle(CockpitStatusWriter writer)
    {
        for (var i = 0; i < 20; i++)
        {
            var tail = writer.Idle;
            Assert.True(tail.Wait(Wait), "Schlange wurde nicht fertig");
            if (ReferenceEquals(tail, writer.Idle)) return;
        }
        Assert.Fail("Schlange kam nicht zur Ruhe");
    }

    private string[] Calls() => [.. _calls];

    [Fact]
    public void Erstes_Schreiben_sofort_danach_hoechstens_eines_je_Sekunde_der_letzte_gewinnt()
    {
        var writer = Writer();
        writer.Update(Status("idle"));
        Settle(writer);
        Assert.Equal(["write idle"], Calls());

        writer.Update(Status("working"));
        writer.Update(Status("waiting"));
        Settle(writer);
        Assert.Equal(["write idle"], Calls());           // noch in der Drossel
        Assert.Equal(1, _clock.PendingTimers);

        _clock.Advance(TimeSpan.FromMilliseconds(999));
        Settle(writer);
        Assert.Equal(["write idle"], Calls());
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Settle(writer);
        Assert.Equal(["write idle", "write waiting"], Calls());   // der neueste Stand, working fällt weg
        Assert.Equal(0, _clock.PendingTimers);

        // Ohne neuen Stand nichts mehr.
        _clock.Advance(TimeSpan.FromSeconds(5));
        Settle(writer);
        Assert.Equal(2, Calls().Length);
        Assert.Empty(_warnings);
    }

    [Fact]
    public void Zustandswechsel_nach_einer_Sekunde_Ruhe_sofort_sonst_mit_Ablauf_der_Sekunde()
    {
        // ein Wechsel geht sofort hinaus, wenn das letzte Schreiben mindestens 1 s her ist,
        // sonst genau mit Ablauf der Sekunde (nicht eine volle Sekunde nach dem Wechsel).
        var writer = Writer();
        writer.Update(Status("idle"));
        Settle(writer);
        _clock.Advance(TimeSpan.FromSeconds(1));
        writer.Update(Status("working"));
        Settle(writer);
        Assert.Equal(["write idle", "write working"], Calls());   // ohne Zeitgeber, sofort
        Assert.Equal(0, _clock.PendingTimers);

        _clock.Advance(TimeSpan.FromMilliseconds(950));
        writer.Update(Status("waiting"));
        Settle(writer);
        Assert.Equal(2, Calls().Length);
        _clock.Advance(TimeSpan.FromMilliseconds(50));                 // genau 1 s nach dem letzten Schreiben
        Settle(writer);
        Assert.Equal(["write idle", "write working", "write waiting"], Calls());
    }

    [Fact]
    public void Gleicher_Stand_bis_auf_updated_schreibt_nicht()
    {
        var writer = Writer();
        writer.Update(Status("idle"));
        Settle(writer);
        writer.Update(Status("idle", T0.AddSeconds(3)));
        writer.Update(Status("idle", T0.AddSeconds(4)));
        Assert.Equal(0, _clock.PendingTimers);   // kein Zeitgeber, kein Dateizugriff
        _clock.Advance(TimeSpan.FromSeconds(2));
        Settle(writer);
        Assert.Equal(["write idle"], Calls());

        // Zurück zu einem schon geschriebenen Stand nach einem anderen: wieder ein Schreiben.
        writer.Update(Status("working"));
        Settle(writer);
        writer.Update(Status("idle"));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Settle(writer);
        Assert.Equal(["write idle", "write working", "write idle"], Calls());
    }

    [Fact]
    public void Nur_eine_neue_Zeit_des_Kontingents_schreibt_hoechstens_einmal_je_Minute()
    {
        // Jede Meldung der Statuszeile setzt quota.at neu; das
        // allein ist kein neuer Inhalt.
        var written = new ConcurrentQueue<CockpitStatus>();
        var writer = Writer(s =>
        {
            written.Enqueue(s);
            return StatusWriteResult.Written;
        });
        writer.Update(Quoted(42, T0));
        Settle(writer);

        _clock.Advance(TimeSpan.FromSeconds(2));
        writer.Update(Quoted(42, T0.AddSeconds(2)));
        Settle(writer);
        Assert.Single(written);
        Assert.Equal(1, _clock.PendingTimers);
        _clock.Advance(TimeSpan.FromSeconds(57));
        Settle(writer);
        Assert.Single(written);
        _clock.Advance(TimeSpan.FromSeconds(1));   // eine Minute nach dem letzten Schreiben
        Settle(writer);
        Assert.Equal(2, written.Count);
        Assert.Equal(T0.AddSeconds(2), written.Last().Quota!.At);

        // Ein echter Inhalt wartet nicht auf die Minute, nur auf die Sekunden-Drossel.
        _clock.Advance(TimeSpan.FromSeconds(2));
        writer.Update(Quoted(42, T0.AddSeconds(62)));
        _clock.Advance(TimeSpan.FromSeconds(1));
        writer.Update(Quoted(43, T0.AddSeconds(63)));
        Settle(writer);
        Assert.Equal(3, written.Count);
        Assert.Equal(43, written.Last().Quota!.Windows[0].Percent);
        Assert.Empty(_warnings);
    }

    private static CockpitStatus Quoted(int percent, DateTimeOffset at) =>
        Status("idle") with { Quota = new StatusQuota([new StatusQuotaWindow("five_hour", percent, null)], at) };

    [Fact]
    public void Neuer_Stand_waehrend_des_Schreibens_folgt_nach_der_Drossel()
    {
        using var inWrite = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var first = true;
        var writer = Writer(_ =>
        {
            if (first)
            {
                first = false;
                inWrite.Set();
                release.Wait(Wait);
            }
            return StatusWriteResult.Written;
        });
        writer.Update(Status("idle"));
        Assert.True(inWrite.Wait(Wait));
        writer.Update(Status("working"));   // während das erste Schreiben läuft
        release.Set();
        Settle(writer);
        Assert.Equal(["write idle"], Calls());

        _clock.Advance(TimeSpan.FromSeconds(1));
        Settle(writer);
        Assert.Equal(["write idle", "write working"], Calls());
    }

    [Fact]
    public void Failed_und_Ausnahme_werden_wiederholt_TooLarge_nicht()
    {
        var results = new Queue<Func<StatusWriteResult>>([() => StatusWriteResult.Failed, () => throw new IOException("x"),
                                                          () => StatusWriteResult.Written]);
        var writer = Writer(_ => results.Dequeue()());
        writer.Update(Status("idle"));
        Settle(writer);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Settle(writer);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Settle(writer);
        Assert.Equal(["write idle", "write idle", "write idle"], Calls());   // derselbe Stand bis zum Erfolg
        _clock.Advance(TimeSpan.FromSeconds(5));
        Settle(writer);
        Assert.Equal(3, Calls().Length);   // nach dem Erfolg nichts mehr
        Assert.Equal(["Zentrale: Statusdatei nicht geschrieben (Failed)."], _warnings);   // die Ausnahme fiel in dieselbe Minute

        var tooLarge = new CockpitStatusWriter(_clock, _warnings.Enqueue, s =>
        {
            _calls.Enqueue("large " + s.State);
            return s.State == "idle" ? StatusWriteResult.TooLarge : StatusWriteResult.Written;
        }, (_, _) => { });
        _clock.Advance(TimeSpan.FromMinutes(2));
        tooLarge.Update(Status("idle"));
        Settle(tooLarge);
        _clock.Advance(TimeSpan.FromSeconds(5));
        Settle(tooLarge);
        Assert.Equal(["large idle"], Calls().Where(c => c.StartsWith("large", StringComparison.Ordinal)));   // keine Wiederholung
        Assert.Equal("Zentrale: Statusdatei nicht geschrieben (TooLarge).", _warnings.Last());
        tooLarge.Update(Status("working"));   // erst ein anderer Stand
        Settle(tooLarge);
        Assert.Equal(["large idle", "large working"], Calls().Where(c => c.StartsWith("large", StringComparison.Ordinal)));
    }

    [Fact]
    public void Ausnahme_beim_Schreiben_mit_Typnamen_und_Meldung_hoechstens_einmal_je_Minute()
    {
        var writer = Writer(_ => throw new UnauthorizedAccessException("geheim"));
        writer.Update(Status("idle"));
        Settle(writer);
        for (var i = 0; i < 5; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(1));
            Settle(writer);
        }
        Assert.Equal(6, Calls().Length);   // Wiederholung je Sekunde
        Assert.Equal(["Zentrale: Statusdatei nicht geschrieben (UnauthorizedAccessException)."], _warnings);
        Assert.DoesNotContain(_warnings, w => w.Contains("geheim", StringComparison.Ordinal));   // nie der Text der Ausnahme

        _clock.Advance(TimeSpan.FromSeconds(55));
        Settle(writer);
        Assert.Equal(2, _warnings.Count);
    }

    [Fact]
    public void Remove_loescht_nach_laufendem_Schreiben_wartet_nicht_und_danach_nichts_mehr()
    {
        using var inWrite = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writer = Writer(_ =>
        {
            inWrite.Set();
            release.Wait(Wait);
            return StatusWriteResult.Written;
        });
        writer.Update(Status("working"));
        Assert.True(inWrite.Wait(Wait));
        writer.Update(Status("waiting"));   // in der Drossel, Zeitgeber gestellt
        Assert.Equal(1, _clock.PendingTimers);

        writer.Remove();                    // kehrt zurück, obwohl das Schreiben noch läuft
        Assert.Equal(0, _clock.PendingTimers);
        Assert.Equal(["write working"], Calls());
        Assert.False(writer.WaitRemoved(TimeSpan.FromMilliseconds(50)));   // das Löschen wartet auf das Schreiben
        release.Set();
        Assert.True(writer.WaitRemoved(Wait));
        Assert.Equal(["write working", "delete 4711-1795131913123"], Calls());

        // Danach weder Schreiben noch ein zweites Löschen.
        writer.Update(Status("idle"));
        _clock.Advance(TimeSpan.FromSeconds(5));
        writer.Remove();
        Assert.True(writer.WaitRemoved(Wait));
        Settle(writer);
        Assert.Equal(2, Calls().Length);
    }

    [Fact]
    public void Remove_ohne_Stand_und_vor_dem_ersten_Schreiben()
    {
        var never = Writer();
        Assert.True(never.WaitRemoved(Wait));   // nie angeboten: nichts zu löschen
        Assert.Empty(Calls());

        // Ein angebotenes, aber noch nicht begonnenes Schreiben entfällt; gelöscht wird trotzdem (die Datei könnte aus einem
        // früheren Schreiben stammen).
        using var hold = new ManualResetEventSlim();
        var blocker = new CockpitStatusWriter(_clock, _warnings.Enqueue, s =>
        {
            _calls.Enqueue("write " + s.State);
            hold.Wait(Wait);
            return StatusWriteResult.Written;
        }, (pid, started) => _calls.Enqueue($"delete {pid}-{started}"));
        blocker.Update(Status("idle"));
        blocker.Remove();
        hold.Set();
        Assert.True(blocker.WaitRemoved(Wait));
        var calls = Calls();
        Assert.Equal("delete 4711-1795131913123", calls[^1]);
        Assert.True(calls.Length <= 2);   // höchstens das schon begonnene Schreiben davor
    }

    [Fact]
    public void Mit_dem_echten_Store_entsteht_und_verschwindet_die_Datei()
    {
        var folder = _tmp.Combine("cockpits");
        var writer = new CockpitStatusWriter(folder, _clock, _warnings.Enqueue);
        var status = Status("waiting") with { WaitingFor = "permission" };
        writer.Update(status);
        Settle(writer);
        var path = Path.Combine(folder, CockpitStatusPaths.FileName(4711, 1795131913123));
        Assert.True(File.Exists(path));
        Assert.Equal(status, Assert.Single(CockpitStatusStore.ReadAll(folder, (_, _) => true, deleteDead: false)));

        writer.Remove();
        Assert.True(writer.WaitRemoved(Wait));
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(folder));   // auch keine *.tmp
        Assert.Empty(_warnings);
    }

    [Fact]
    public void Ungueltige_Argumente()
    {
        Assert.Throws<ArgumentException>(() => new CockpitStatusWriter("", _clock, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new CockpitStatusWriter(null!, _clock, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new CockpitStatusWriter(_tmp.Root, null!, _ => { }));
        Assert.Throws<ArgumentNullException>(() => new CockpitStatusWriter(_tmp.Root, _clock, null!));
        Assert.Throws<ArgumentNullException>(() => Writer().Update(null!));
    }

    /// <summary>Uhr mit Zeitgebern, die nur in <see cref="Advance"/> feuern (auf dem aufrufenden Thread).</summary>
    private sealed class ManualClock(DateTimeOffset start) : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate) return _now;
        }

        public int PendingTimers
        {
            get { lock (_gate) return _timers.Count(t => t.Due is not null); }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            lock (_gate) _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            List<ManualTimer> due;
            lock (_gate)
            {
                _now += by;
                due = [.. _timers.Where(t => t.Due is { } at && at <= _now)];
                foreach (var t in due) t.Due = null;
            }
            foreach (var t in due) t.Fire();
        }

        private sealed class ManualTimer(ManualClock clock, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? Due { get; set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._gate) Due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                return true;
            }

            public void Fire() => callback(state);

            public void Dispose()
            {
                lock (clock._gate)
                {
                    Due = null;
                    clock._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
