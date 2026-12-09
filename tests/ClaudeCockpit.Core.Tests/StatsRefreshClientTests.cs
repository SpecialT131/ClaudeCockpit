// StatsRefreshClientTests.cs – Tests des Wartens auf frische Zahlen
// Zweck: Künstliche Uhr und eingeschleustes delay (keine echten 10 s). Die „Zentrale“ des Tests löscht die Bitte und schreibt den
//        Stand. Geprüft: frisch → keine Bitte, keine Zentrale, vorläufig, Bitte erledigt, Durchgang vor der Bitte zählt nicht,
//        Ablauf nach 10 s (nie ein Fehler, auch nicht in StatsTools), Abbruch, kaputter Ordner.
// Stand: 2026-12-02
using System.Text.Json;
using ClaudeCockpit.Core.Mcp;
using ClaudeCockpit.Core.Stats;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsRefreshClientTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 20, 15, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cc-refresh-" + Guid.NewGuid().ToString("N"));
    private string StandPath => Path.Combine(_dir, "stats-stand.json");
    private string Requests => Path.Combine(_dir, "requests");

    public StatsRefreshClientTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed class SteppingClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static StatsStand Stand(DateTimeOffset started, DateTimeOffset? finished, bool complete = true) =>
        new(started, finished, complete, StatsStore.SchemaVersion, []);

    private void Put(StatsStand stand) => Assert.True(StatsStandFile.Write(StandPath, stand, out _));

    private string[] RequestFiles() => Directory.Exists(Requests) ? Directory.GetFiles(Requests, "*.json") : [];

    private Task<StatsFreshness> Ensure(SteppingClock clock, Func<TimeSpan, CancellationToken, Task> delay, bool central = true,
        CancellationToken ct = default) =>
        StatsRefreshClient.EnsureAsync(StandPath, Requests, () => central, clock, delay, ct);

    [Fact]
    public async Task Frischer_Stand_bittet_nicht()
    {
        Put(Stand(T0.AddSeconds(-70), T0.AddSeconds(-59)));
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException("kein Warten"));
        Assert.True(r.Fresh);
        Assert.Null(r.Reason);
        Assert.NotNull(r.Stand);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Ohne_Zentrale_alter_Stand_mit_Grund_ohne_Bitte()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException(), central: false);
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.CentralNotRunning, r.Reason);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Vorlaeufiger_Stand_bittet_nicht()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4), complete: false));
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException());
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.Preliminary, r.Reason);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Ohne_Stand_bittet_nicht()
    {
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException());
        Assert.False(r.Fresh);
        Assert.Null(r.Stand);
        Assert.Equal(StatsRefreshClient.StandMissing, r.Reason);   // eigener Grund statt „vorläufig“
    }

    [Fact]
    public async Task Fremdes_Schema_ist_nicht_frisch_und_bittet_nicht()
    {
        // ein eben fertiger Stand einer anderen Fassung gilt nicht als frisch.
        Assert.True(StatsStandFile.Write(StandPath,
            new StatsStand(T0.AddSeconds(-20), T0.AddSeconds(-10), true, StatsStore.SchemaVersion + 1, []), out _));
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException("kein Warten"));
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.OtherVersion, r.Reason);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Uhr_springt_zurueck_Warten_endet_trotzdem_nach_40_Abfragen()
    {
        // die 10 s zählen über die Abfragen, nicht über die Uhr – ein Sprung zurück verlängert nichts.
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var clock = new SteppingClock(T0);
        var calls = 0;
        var r = await Ensure(clock, (_, _) =>
        {
            if (++calls > 100) throw new InvalidOperationException("Warten endet nicht");
            if (calls == 1) clock.Now = T0.AddHours(-1);   // Uhr springt zurück, danach steht sie
            return Task.CompletedTask;
        });
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.NotInTime, r.Reason);
        Assert.Equal(40, calls);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Bitte_und_Stand_nach_einer_Sekunde_ist_frisch_und_Bitte_weg()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var clock = new SteppingClock(T0);
        var seen = 0;
        var r = await Ensure(clock, (d, _) =>
        {
            clock.Now += d;
            seen++;
            if (clock.Now >= T0.AddSeconds(1))
            {
                Assert.Single(RequestFiles());   // die Bitte liegt, bis die „Zentrale“ sie holt
                foreach (var f in RequestFiles()) File.Delete(f);
                Put(Stand(T0.AddMilliseconds(500), T0.AddSeconds(1)));
            }
            return Task.CompletedTask;
        });
        Assert.True(r.Fresh);
        Assert.Null(r.Reason);
        Assert.Equal(4, seen);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Durchgang_der_vor_der_Bitte_begann_zaehlt_nicht_und_nach_10_s_zurueckgezogen()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var clock = new SteppingClock(T0);
        var calls = 0;
        var r = await Ensure(clock, (d, _) =>
        {
            clock.Now += d;
            calls++;
            // Fertiger Durchgang, begonnen vor der Bitte: erledigt sie nicht.
            if (calls == 4) Put(Stand(T0.AddSeconds(-1), T0.AddSeconds(1)));
            return Task.CompletedTask;
        });
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.NotInTime, r.Reason);
        Assert.NotNull(r.Stand);
        Assert.Equal(40, calls);   // 10 s in Schritten von 250 ms
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Begonnen_aber_nicht_fertig_erledigt_die_Bitte_nicht()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var clock = new SteppingClock(T0);
        var r = await Ensure(clock, (d, _) =>
        {
            clock.Now += d;
            Put(Stand(clock.Now, null));   // läuft noch
            return Task.CompletedTask;
        });
        Assert.False(r.Fresh);
        Assert.Equal(StatsRefreshClient.NotInTime, r.Reason);
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Abbruch_zieht_die_Bitte_zurueck_und_geht_als_Abbruch_weiter()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Ensure(new SteppingClock(T0), (_, ct) =>
        {
            Assert.Single(RequestFiles());
            cts.Cancel();
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, ct: cts.Token));
        Assert.Empty(RequestFiles());
    }

    [Fact]
    public async Task Bitte_nicht_schreibbar_wirft_nicht()
    {
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        File.WriteAllText(Requests, "ist eine Datei");   // der Ordner lässt sich nicht anlegen
        var r = await Ensure(new SteppingClock(T0), (_, _) => throw new InvalidOperationException());
        Assert.False(r.Fresh);
        Assert.False(string.IsNullOrWhiteSpace(r.Reason));
        Assert.NotNull(r.Stand);
    }

    [Fact]
    public async Task Ablauf_wird_in_StatsTools_nie_zum_internen_Fehler()
    {
        using var data = new StatsToolsData();
        Put(Stand(T0.AddMinutes(-5), T0.AddMinutes(-4)));
        var clock = new SteppingClock(T0);
        var log = new List<string>();
        var context = new StatsMcpContext(data.DbPath, @"C:\Arbeit", clock, TimeZoneInfo.Utc,
            ct => StatsRefreshClient.EnsureAsync(StandPath, Requests, () => true, clock,
                (d, _) => { clock.Now += d; return Task.CompletedTask; }, ct),
            () => StatsStandFile.Read(StandPath), () => null, log.Add);
        using var doc = JsonDocument.Parse("""{"period":"all"}""");
        var result = await new StatsTools(context).CallAsync(StatsToolCatalog.Summary, doc.RootElement, CancellationToken.None);
        Assert.False(result.IsError, result.Text);
        Assert.Contains(StatsRefreshClient.NotInTime, result.Text);
        Assert.DoesNotContain(StatsMcpTexts.InternalError, result.Text);
        Assert.Empty(RequestFiles());
    }
}
