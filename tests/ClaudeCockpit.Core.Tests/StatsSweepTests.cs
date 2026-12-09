// StatsSweepTests.cs – Durchgang der Statistik über alle Projekte
// Zweck: Order (die Auswahl links zuerst, dann die übrigen in der Folge von ArtifactCatalogSweep.Order, ohne Doppel und
//        ungültige Namen), Run (die Folge wird vor jedem Projekt neu gefragt und gilt ab dem nächsten Projekt, Fortschritt Done
//        von Total mit monotonem Anteil, 100 erst nach einer leeren Folge), Drossel über wait und Abbruch in der Pause. Projekte
//        mit je einer Sitzung; die Folge des Lesens zeigt die Übersicht (Sitzungen in der Folge ihres Eintrags). Uhren der
//        Drossel künstlich, keine echte Wartezeit.
// Stand: 2026-11-24
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsSweepTests : IDisposable
{
    private const string Alpha = "C--Alpha";
    private const string Beta = "C--Beta";
    private const string Gamma = "C--Gamma";
    private const string Delta = "C--Delta";
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly DateTime T0 = new(2026, 11, 24, 10, 0, 0, DateTimeKind.Utc);

    private readonly TempDir _tmp = new();
    private readonly StatsStore _store;

    public StatsSweepTests() => _store = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats")), out _, out _);

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");
    private string Ablage => _tmp.Combine("ablage");
    private string Claude(params string[] parts) => Path.Combine([Projects, .. parts]);
    private string Copy(params string[] parts) => Path.Combine([Ablage, "sessions", .. parts]);

    private static string Answer(string id) =>
        StatsLines.Assistant(id, "claude-opus-5-5", StatsLines.Usage(10, 1, 0), uuid: "u-" + id, ts: "2026-11-24T09:00:00.000Z");

    private static void Write(string path, params string[] lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", Utf8);
    }

    /// <summary>Alpha und Beta bei Claude, Gamma nur als Rohkopie im Archiv (Delta auf Wunsch); je eine Sitzung s‹Buchstabe›.</summary>
    private void Projects3(bool delta = false)
    {
        Write(Claude(Alpha, "sA.jsonl"), Answer("mA1"), Answer("mA2"));
        Write(Claude(Beta, "sB.jsonl"), Answer("mB"));
        Write(Copy(Gamma, "sC.jsonl"), Answer("mC"));
        if (delta) Write(Claude(Delta, "sD.jsonl"), Answer("mD"));
    }

    private string[] ReadOrder(StatsStore? store = null) =>
        (store ?? _store).Overview(new DateOnly(2026, 1, 1)).Sessions.Select(s => s.Id).ToArray();

    private CatalogSweepSummary Run(Func<IReadOnlyList<string>> order, Action<CatalogSweepProgress>? progress = null,
        StatsStore? store = null, CatalogThrottle? throttle = null, Func<TimeSpan, CancellationToken, bool>? wait = null,
        CancellationToken ct = default) =>
        StatsSweep.Run(store ?? _store, Projects, order, [Ablage], progress ?? (_ => { }), throttle, wait ?? ((_, _) => true), ct);

    private StatsStore SecondStore(string name) => StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine(name)), out _, out _);

    /// <summary>Drossel, die bei jedem Aufruf 100 ms CPU sieht und deren Wanduhr nur die Pausen vorrücken: jede Pause 200 ms.</summary>
    private static (CatalogThrottle Throttle, Action<TimeSpan> Waited) Hungry()
    {
        var cpu = TimeSpan.Zero;
        var wall = TimeSpan.Zero;
        var throttle = new CatalogThrottle(CatalogThrottle.DefaultMaxCores, () => cpu += TimeSpan.FromMilliseconds(100), () => wall);
        return (throttle, pause => wall += pause);
    }

    [Fact]
    public void Sweep_Auswahl_zuerst_dann_juengste()
    {
        Projects3();
        Directory.SetLastWriteTimeUtc(Claude(Alpha), T0.AddHours(-2));
        Directory.SetLastWriteTimeUtc(Claude(Beta), T0.AddHours(-3));
        Directory.SetLastWriteTimeUtc(Copy(Gamma), T0.AddHours(-1));
        var all = ArtifactCatalogSweep.Order(ArtifactCatalogSweep.Candidates(Projects, [Ablage], []));
        Assert.Equal([Gamma, Alpha, Beta], all);   // die jüngsten zuerst

        // die Auswahl links zuerst (in ihrer Folge), dann die übrigen; Doppel (Groß/Klein egal) und ungültige Namen fallen weg
        Assert.Equal([Beta, Delta, Gamma, Alpha], StatsSweep.Order([Beta, "c--beta", "..", "", Delta], all));
        Assert.Equal(all, StatsSweep.Order([], all));
        Assert.Equal([Beta], StatsSweep.Order([Beta], []));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Order(null!, all));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Order([], null!));

        var reports = new List<CatalogSweepProgress>();
        var r = Run(() => StatsSweep.Order([Beta], all), reports.Add);

        Assert.Equal(new CatalogSweepSummary(3, 3, 4, r.Bytes, TimeSpan.Zero, false), r);
        Assert.Equal(["sB", "sC", "sA"], ReadOrder());
        Assert.Equal(new CatalogSweepProgress(0, 3, 0, 0, 0), reports[0]);
        Assert.Equal(new CatalogSweepProgress(3, 3, 100, 4, r.Bytes), reports[^1]);
        Assert.All(reports, p => Assert.Equal(3, p.Total));

        // ohne Projekt: keine Meldung; ein zweiter Lauf liest nichts mehr
        reports.Clear();
        Assert.Equal(new CatalogSweepSummary(0, 0, 0, 0, TimeSpan.Zero, false), Run(() => ["..", ""], reports.Add));
        Assert.Empty(reports);
        Assert.Equal(new CatalogSweepSummary(3, 0, 0, 0, TimeSpan.Zero, false), Run(() => all));
    }

    [Fact]
    public void Sweep_neue_Folge_ab_dem_naechsten_Projekt()
    {
        Projects3(delta: true);
        IReadOnlyList<string> current = [Alpha, Beta, Gamma];
        var asked = 0;
        var reports = new List<CatalogSweepProgress>();

        var r = Run(() =>
        {
            asked++;
            return current;
        }, p =>
        {
            reports.Add(p);
            if (p is { Done: 0, BytesDone: > 0 }) current = [Gamma, Delta, Alpha, Beta];
        });

        Assert.Equal(4, r.Projects);
        Assert.False(r.Cancelled);
        Assert.Equal(["sA", "sC", "sD", "sB"], ReadOrder());   // Alpha zu Ende, dann die neue Folge
        Assert.True(asked >= 4, $"nur {asked}-mal gefragt");
        Assert.Equal(3, reports[0].Total);
        Assert.Equal(new CatalogSweepProgress(4, 4, 100, 5, r.Bytes), reports[^1]);
        var percents = reports.Select(p => p.Percent).ToList();
        for (var i = 1; i < percents.Count; i++)
            Assert.True(percents[i] >= percents[i - 1], $"Anteil fällt: {string.Join(", ", percents)}");
        Assert.All(reports.Where(p => p.Done < p.Total), p => Assert.True(p.Percent < 100));
    }

    [Fact]
    public void Sweep_100_erst_wenn_die_Folge_leer_ist()
    {
        Projects3();

        // (a) nach dem letzten Projekt kommt noch eines dazu (etwa links neu gewählt): 100 erst nach ihm
        var asked = 0;
        var reports = new List<CatalogSweepProgress>();
        var r = Run(() => ++asked <= 2 ? [Alpha, Beta] : [Alpha, Beta, Gamma], reports.Add);

        Assert.Equal(3, r.Projects);
        Assert.False(r.Cancelled);
        Assert.Equal(["sA", "sB", "sC"], ReadOrder());
        Assert.Equal(new CatalogSweepProgress(3, 3, 100, 4, r.Bytes), reports[^1]);
        Assert.Single(reports, p => p.Percent == 100);
        Assert.All(reports.Where(p => p.Done < p.Total), p => Assert.True(p.Percent < 100, $"{p.Percent} % bei {p.Done} von {p.Total}"));
        Assert.Contains(reports, p => p is { Done: 2, Total: 3 });   // nach Beta: noch eines offen
        var percents = reports.Select(p => p.Percent).ToList();
        for (var i = 1; i < percents.Count; i++)
            Assert.True(percents[i] >= percents[i - 1], $"Anteil fällt: {string.Join(", ", percents)}");

        // (b) die Folge schrumpft nach dem ersten Projekt: der Durchgang endet trotzdem mit 100, Total = die fertigen
        using var store = SecondStore("stats-schrumpft");
        asked = 0;
        reports.Clear();
        var s = Run(() => ++asked <= 1 ? [Alpha, Beta] : [Alpha], reports.Add, store: store);

        Assert.Equal(1, s.Projects);
        Assert.Equal(new CatalogSweepProgress(1, 1, 100, 2, s.Bytes), reports[^1]);
        Assert.Single(reports, p => p.Percent == 100);
    }

    [Fact]
    public void Sweep_Drossel_ruft_wait()
    {
        Projects3();
        var (throttle, waited) = Hungry();
        var waits = new List<TimeSpan>();
        var tokens = new List<CancellationToken>();

        var r = Run(() => [Alpha, Beta, Gamma], throttle: throttle, wait: (pause, token) =>
        {
            waits.Add(pause);
            tokens.Add(token);
            waited(pause);
            return true;
        });

        Assert.False(r.Cancelled);
        Assert.Equal(3, r.Projects);
        Assert.Equal(["sA", "sB", "sC"], ReadOrder());
        // je Meldung des Scanners und nach jedem Projekt außer dem letzten eine Pause, jede so lang, wie die Drossel sagt
        Assert.True(waits.Count >= 6, $"nur {waits.Count} Pausen");
        Assert.All(waits, p => Assert.Equal(TimeSpan.FromMilliseconds(200), p));
        Assert.Equal(TimeSpan.FromTicks(waits.Sum(p => p.Ticks)), r.Paused);
        Assert.All(tokens, t => Assert.True(t.CanBeCanceled));

        // ohne Drossel: nie gewartet
        using var store = SecondStore("stats-ohne");
        var none = Run(() => [Alpha, Beta, Gamma], store: store, wait: (_, _) => throw new InvalidOperationException("ohne Drossel gewartet"));
        Assert.Equal(TimeSpan.Zero, none.Paused);
        Assert.Equal(3, none.Projects);
    }

    [Fact]
    public void Sweep_Abbruch_in_der_Pause()
    {
        Projects3();

        // (a) wait meldet den Abbruch (das Token des Aufrufers fiel in der Pause): danach liest nichts mehr
        using (var cts = new CancellationTokenSource())
        {
            var (throttle, waited) = Hungry();
            var waits = 0;
            var r = Run(() => [Alpha, Beta, Gamma], throttle: throttle, wait: (pause, token) =>
            {
                waits++;
                waited(pause);
                cts.Cancel();
                return !token.IsCancellationRequested;
            }, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Equal(1, waits);   // die erste Pause kam vor der ersten Datei
            Assert.Equal(TimeSpan.FromMilliseconds(200), r.Paused);
            Assert.Equal((0, 0, 0), (r.Projects, r.Files, r.NewRefs));
            Assert.Empty(ReadOrder());
        }

        // (b) wait meldet false, ohne dass das Token des Aufrufers fiel: auch dann endet der Durchgang
        using (var store = SecondStore("stats-b"))
        {
            var (throttle, _) = Hungry();
            var calls = 0;
            var r = Run(() => [Alpha, Beta, Gamma], store: store, throttle: throttle,
                wait: (_, _) => ++calls > 1 ? throw new InvalidOperationException("nach dem Abbruch gewartet") : false);
            Assert.True(r.Cancelled);
            Assert.Equal(1, calls);
            Assert.Empty(ReadOrder(store));
        }

        // (c) nach dem ersten Projekt abgebrochen: das nächste beginnt nicht mehr, die Folge wird nicht mehr gefragt
        using (var store = SecondStore("stats-c"))
        using (var cts = new CancellationTokenSource())
        {
            var asked = 0;
            var r = Run(() =>
            {
                asked++;
                return [Alpha, Beta, Gamma];
            }, p =>
            {
                if (p.Done == 1) cts.Cancel();
            }, store: store, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Equal(1, r.Projects);
            Assert.Equal(1, asked);
            Assert.Equal(["sA"], ReadOrder(store));
        }

        // (d) schon abgebrochen: keine Meldung, kein Lesen, keine Frage nach der Folge
        using (var store = SecondStore("stats-d"))
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            var reports = new List<CatalogSweepProgress>();
            var r = Run(() => throw new InvalidOperationException("gefragt"), reports.Add, store: store, ct: cts.Token);
            Assert.True(r.Cancelled);
            Assert.Empty(reports);
            Assert.Empty(ReadOrder(store));
        }

        // Argumente (projectDone darf fehlen)
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Run(null!, Projects, () => [], [], _ => { }, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Run(_store, Projects, null!, [], _ => { }, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Run(_store, Projects, () => [], null!, _ => { }, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Run(_store, Projects, () => [], [], null!, null, (_, _) => true, default));
        Assert.Throws<ArgumentNullException>(() => StatsSweep.Run(_store, Projects, () => [], [], _ => { }, null, null!, default));
    }

    [Fact]
    public void Sweep_meldet_jedes_fertige_Projekt()   // der Dienst merkt sich den Rest eines abgebrochenen Laufs
    {
        Projects3(delta: true);

        // abgebrochen nach dem zweiten Projekt: genau die beiden fertigen, in der Folge des Lesens
        var done = new List<string>();
        using (var cts = new CancellationTokenSource())
        {
            var r = StatsSweep.Run(_store, Projects, () => [Gamma, Alpha, Beta, Delta], [Ablage], p =>
            {
                if (p.Done == 2) cts.Cancel();
            }, null, (_, _) => true, cts.Token, done.Add);
            Assert.True(r.Cancelled);
            Assert.Equal(2, r.Projects);
        }
        Assert.Equal([Gamma, Alpha], done);

        // ohne Abbruch alle, auch eines, das nach dem letzten noch dazukam; ein abgebrochenes Projekt zählt nicht
        using var store = SecondStore("stats-fertig");
        var all = new List<string>();
        var asked = 0;
        StatsSweep.Run(store, Projects, () => ++asked < 3 ? [Alpha, Beta] : [Alpha, Beta, Delta], [Ablage], _ => { }, null,
                       (_, _) => true, default, all.Add);
        Assert.Equal([Alpha, Beta, Delta], all);

        using var third = SecondStore("stats-mitten");
        using var stop = new CancellationTokenSource();
        var partial = new List<string>();
        var r3 = StatsSweep.Run(third, Projects, () => [Alpha, Beta], [Ablage], _ => stop.Cancel(),   // vor der ersten Datei
                                null, (_, _) => true, stop.Token, partial.Add);
        Assert.True(r3.Cancelled);
        Assert.Empty(partial);
    }
}
