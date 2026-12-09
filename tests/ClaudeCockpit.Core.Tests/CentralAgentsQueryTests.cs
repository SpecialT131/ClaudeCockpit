// CentralAgentsQueryTests.cs – eine laufende Abfrage claude agents --json teilen, nie öfter als alle 10 s
// Stand: 2026-11-21
using ClaudeCockpit.Core.Bridge;
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Launch;

namespace ClaudeCockpit.Core.Tests;

public sealed class CentralAgentsQueryTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    private TimeSpan _now = TimeSpan.FromSeconds(100);
    private int _started;
    private int _concurrent;
    private int _maxConcurrent;
    private readonly List<TaskCompletionSource<CentralAgentsResult>> _runs = [];

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    private static CentralAgentsResult Ok(int pid) =>
        new([new ClaudeAgentEntry(null, "0b1c2d3e-4f5a-6b7c-8d9e-0f1a2b3c4d51", "interactive", null, pid)], CentralAgentsStates.Ok);

    private static readonly CentralAgentsResult Failed = new(null, CentralAgentsStates.Failed);

    private CentralAgentsQuery Query() => new(() => _now);

    /// <summary>Attrappe eines Laufs: zählt, wie viele zugleich laufen; endet erst mit <see cref="Finish"/>.</summary>
    private Task<CentralAgentsResult> Run()
    {
        _started++;
        var concurrent = Interlocked.Increment(ref _concurrent);
        _maxConcurrent = Math.Max(_maxConcurrent, concurrent);
        var run = new TaskCompletionSource<CentralAgentsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_runs) _runs.Add(run);
        return run.Task;
    }

    private void Finish(int index, CentralAgentsResult result)
    {
        Interlocked.Decrement(ref _concurrent);
        lock (_runs) _runs[index].SetResult(result);
    }

    private async Task WaitIdle(CentralAgentsQuery query)
    {
        for (var i = 0; i < 200 && query.Running; i++) await Task.Delay(10);
        Assert.False(query.Running);
    }

    [Fact]
    public async Task Takt_startet_nur_ohne_laufende_Abfrage_und_frisch_teilt_die_laufende()
    {
        var query = Query();
        var poll = query.Poll(allowed: true, Interval, Run);
        Assert.NotNull(poll);
        Assert.True(query.Running);
        Assert.Null(query.Poll(allowed: true, Interval, Run));   // läuft schon

        var fresh = query.FreshAsync(allowed: true, Run);
        Assert.False(fresh.IsCompleted);
        Finish(0, Ok(1));
        var result = await fresh.WaitAsync(Wait);

        Assert.Same(await poll!.WaitAsync(Wait), result);
        Assert.Equal(1, _started);
        Assert.False(query.Running);
    }

    [Fact]
    public async Task Frisch_teilt_auch_eine_vor_dem_Klick_begonnene_Abfrage_nie_zwei_zugleich()
    {
        var query = Query();
        var poll = query.Poll(true, Interval, Run);   // beginnt bei 100
        _now = S(104);
        var fresh = query.FreshAsync(true, Run);      // Klick 4 s nach dem Beginn: ihr Ergebnis ist frisch
        Finish(0, Ok(1));
        Assert.Equal(1, (await fresh.WaitAsync(Wait)).Agents![0].Pid);
        await poll!.WaitAsync(Wait);
        Assert.Equal(1, _started);
        Assert.Equal(1, _maxConcurrent);
    }

    [Fact]
    public async Task Frisch_nimmt_eine_Liste_juenger_als_10_s_und_fragt_danach_neu()
    {
        var query = Query();
        _now = S(200);
        var first = query.FreshAsync(true, Run);
        _now = S(200.5);
        Finish(0, Ok(1));
        var ok = await first.WaitAsync(Wait);

        // „Letzte fortsetzen“ mit anschließendem „Fortsetzen“, ein zweiter Klick 9 s später: kein zweiter Lauf.
        _now = S(209.4);
        Assert.Same(ok, await query.FreshAsync(true, Run).WaitAsync(Wait));
        Assert.Same(ok, query.Recent());
        Assert.Equal(1, _started);

        // 10 s nach dem Ende: neu.
        _now = S(210.5);
        Assert.Null(query.Recent());
        var later = query.FreshAsync(true, Run);
        Assert.Equal(2, _started);
        Finish(1, Ok(3));
        Assert.Equal(3, (await later.WaitAsync(Wait)).Agents![0].Pid);
    }

    [Fact]
    public async Task Auch_ein_gescheiterter_Lauf_gilt_10_s_lang_kein_zweiter_Aufruf()
    {
        var query = Query();
        var first = query.FreshAsync(true, Run);
        Finish(0, Failed);
        Assert.Same(Failed, await first.WaitAsync(Wait));

        _now = S(105);
        Assert.Same(Failed, await query.FreshAsync(true, Run).WaitAsync(Wait));   // der Abgleich nimmt dann die letzte gelungene
        Assert.Equal(1, _started);
    }

    [Fact]
    public async Task Frisch_bei_minimierter_Zentrale_ohne_neuen_Aufruf()
    {
        var query = Query();
        Assert.Same(CentralAgentsResult.Skipped, await query.FreshAsync(allowed: false, Run).WaitAsync(Wait));
        Assert.Equal(0, _started);
        Assert.Equal(CentralAgentsStates.Failed, CentralAgentsResult.Skipped.State);   // für den Abgleich wie gescheitert
        Assert.Null(CentralAgentsResult.Skipped.Agents);

        // Eine junge Liste gilt auch minimiert; eine laufende Abfrage wird geteilt.
        var fresh = query.FreshAsync(true, Run);
        Finish(0, Ok(1));
        var ok = await fresh.WaitAsync(Wait);
        _now = S(105);
        Assert.Same(ok, await query.FreshAsync(false, Run).WaitAsync(Wait));
        _now = S(120);
        Assert.Same(CentralAgentsResult.Skipped, await query.FreshAsync(false, Run).WaitAsync(Wait));
        var poll = query.Poll(true, Interval, Run);   // hier läuft der Takt nicht (Frist), nur eine frische Abfrage
        Assert.Null(poll);
        var running = query.FreshAsync(true, Run);
        var shared = query.FreshAsync(false, Run);
        Finish(1, Ok(2));
        Assert.Same(await running.WaitAsync(Wait), await shared.WaitAsync(Wait));
        Assert.Equal(2, _started);
    }

    [Fact]
    public async Task Frische_Abfrage_fuehrt_den_Takt_mit()
    {
        var query = Query();
        var fresh = query.FreshAsync(true, Run);
        _now = S(101);
        Finish(0, Ok(1));
        await fresh.WaitAsync(Wait);

        _now = S(160);
        Assert.Null(query.Poll(true, Interval, Run));     // 59 s nach dem Ende der frischen Abfrage
        _now = S(161);
        Assert.NotNull(query.Poll(true, Interval, Run));
        Finish(1, Ok(2));
        await WaitIdle(query);

        _now = S(172);
        query.Request();                                  // Wiederherstellen: vorgezogen, aber nie ohne Takt
        Assert.Null(query.Poll(true, null, Run));
        Assert.NotNull(query.Poll(true, Interval, Run));  // 11 s nach dem Ende: frisch
        Finish(2, Ok(3));
    }

    [Fact]
    public async Task Request_innerhalb_von_10_s_startet_nichts()
    {
        var query = Query();
        Assert.NotNull(query.Poll(true, Interval, Run));
        _now = S(100.6);
        Finish(0, Ok(1));
        await WaitIdle(query);

        // Zehnmal „Aktualisieren“ in 9 s: kein Aufruf; die Liste von eben gilt.
        for (var i = 0; i < 10; i++)
        {
            _now = S(101 + i * 0.9);
            query.Request();
            Assert.Null(query.Poll(true, Interval, Run));
        }
        Assert.Equal(1, _started);
        Assert.NotNull(query.Recent());

        _now = S(110.6);
        query.Request();
        Assert.NotNull(query.Poll(true, Interval, Run));  // 10 s nach dem Ende
        Assert.Equal(2, _started);
        Finish(1, Ok(2));
    }

    [Fact]
    public async Task Letzte_gelungene_Liste_mit_Alter()
    {
        var query = Query();
        Assert.Null(query.LastGood());
        Assert.Null(query.Recent());

        var ok = query.FreshAsync(true, Run);
        _now = S(102);
        Finish(0, Ok(7));
        await ok.WaitAsync(Wait);

        _now = S(130);
        var failed = query.FreshAsync(true, Run);
        Finish(1, Failed);
        await failed.WaitAsync(Wait);

        _now = S(190);
        var last = query.LastGood();
        Assert.NotNull(last);
        Assert.Equal(7, last!.Agents[0].Pid);
        Assert.Equal(S(88), last.Age);   // seit dem Ende der gelungenen Abfrage
    }

    [Fact]
    public async Task Abbruch_eines_Laufs_geht_an_alle_Wartenden_und_der_Takt_laeuft_weiter()
    {
        var query = Query();
        var poll = query.Poll(true, Interval, Run);
        var fresh = query.FreshAsync(true, Run);
        Interlocked.Decrement(ref _concurrent);
        lock (_runs) _runs[0].SetCanceled();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => poll!.WaitAsync(Wait));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fresh.WaitAsync(Wait));
        Assert.False(query.Running);
        Assert.Null(query.LastGood());
        Assert.Null(query.Recent());
        // Ein abgebrochener Lauf zählt für den Mindestabstand; ohne junge Liste: übersprungen statt eines zweiten Aufrufs.
        Assert.Same(CentralAgentsResult.Skipped, await query.FreshAsync(true, Run).WaitAsync(Wait));
        Assert.Equal(1, _started);
    }
}
