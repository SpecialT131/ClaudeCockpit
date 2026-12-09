// StatsRefreshPendingTests.cs – Tests der gemerkten Bitte um Nachzählen im Dienst „Statistik“
// Zweck: Die Entscheidungen, die der Dienst (StatsService.Refresh.cs) nur noch aufruft: Take (die älteste Bitte gilt); Next je Stufe (Off und Watch ja, Live nie), Verfall nach 2 min, Sperre nach Fehlern,
//        Stand nicht erlaubt, erstes Zählen, Abstand 30 s ab dem Beginn des letzten Bitte-Durchgangs, Reihenfolge der Prüfungen
//        (Stand und Datei nur, wenn nötig); PassFinished (ein fortgesetzter Durchgang zählt ab dem Beginn seines ersten Laufs, ein
//        Bitte-Durchgang erledigt immer); Drop.
// Stand: 2026-12-02
using ClaudeCockpit.Core.Central;
using ClaudeCockpit.Core.Stats;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsRefreshPendingTests
{
    private static readonly DateTimeOffset T = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly StatsStand Complete = new(T.AddMinutes(-5), T.AddMinutes(-4), true, StatsStore.SchemaVersion, []);

    private int _standReads;
    private int _firstChecks;

    /// <summary>Next mit zählenden Rückrufen; ohne Angabe ein vollständiger Stand und kein erstes Zählen.</summary>
    private StatsRefreshDecision Next(StatsRefreshPending pending, DateTimeOffset now, ArtifactsStage stage = ArtifactsStage.Off,
                                      TimeSpan? storeWait = null, StatsStand? stand = null, bool noStand = false, bool countingFirst = false) =>
        pending.Next(stage, now, storeWait,
                     () =>
                     {
                         _standReads++;
                         return noStand ? null : stand ?? Complete;
                     },
                     () =>
                     {
                         _firstChecks++;
                         return countingFirst;
                     });

    private static StatsRefreshPending Pending(DateTimeOffset at)
    {
        var pending = new StatsRefreshPending();
        pending.Take([at]);
        return pending;
    }

    private static StatsRefreshDecision Wait(TimeSpan wait) => new(wait, null, null);

    [Fact]
    public void Take_merkt_die_aelteste_Bitte()
    {
        var pending = new StatsRefreshPending();
        Assert.Null(pending.Since);
        pending.Take([]);
        Assert.Null(pending.Since);
        pending.Take([T.AddSeconds(5), T.AddSeconds(2)]);
        Assert.Equal(T.AddSeconds(2), pending.Since);
        pending.Take([T.AddSeconds(9)]);   // jünger: die älteste bleibt
        Assert.Equal(T.AddSeconds(2), pending.Since);
        pending.Take([T]);
        Assert.Equal(T, pending.Since);
    }

    [Fact]
    public void Next_ohne_Bitte_nichts_ohne_Stand_und_Datei()
    {
        foreach (var stage in new[] { ArtifactsStage.Off, ArtifactsStage.Watch, ArtifactsStage.Live })
            Assert.Equal(default, Next(new StatsRefreshPending(), T, stage));
        Assert.Equal(0, _standReads);
        Assert.Equal(0, _firstChecks);
    }

    [Fact]
    public void Next_bedient_Off_und_Watch_nie_Live()   // auch Watch (eine nicht aktive Zentrale) zählt auf Bitte nach
    {
        foreach (var stage in new[] { ArtifactsStage.Off, ArtifactsStage.Watch })
        {
            var pending = Pending(T);
            Assert.Equal(new StatsRefreshDecision(null, null, T.AddSeconds(1)), Next(pending, T.AddSeconds(1), stage));
            Assert.Equal(T, pending.Since);                   // erledigt erst der fertige Durchgang
            Assert.Equal(T.AddSeconds(1), pending.LastStart);  // der Abstand gilt ab hier
        }
        Assert.Equal(2, _standReads);
        var live = Pending(T);
        Assert.Equal(default, Next(live, T.AddSeconds(1), ArtifactsStage.Live));   // in Live zählt der reguläre Durchgang ohnehin
        Assert.Equal(T, live.Since);
        Assert.Null(live.LastStart);
        Assert.Equal(2, _standReads);   // Live liest keinen Stand
        Assert.Equal(2, _firstChecks);
    }

    [Fact]
    public void Next_Bitte_verfaellt_nach_2_min_ohne_Stand()
    {
        var old = Pending(T);
        Assert.Equal(default, Next(old, T + StatsRefreshRequest.MaxAge + TimeSpan.FromTicks(1)));
        Assert.Null(old.Since);
        Assert.Null(old.LastStart);
        Assert.Equal(0, _standReads);
        // auch während der Sperre (sonst wartete eine verfallene Bitte die Sperre ab und liefe danach)
        var blocked = Pending(T);
        Assert.Equal(default, Next(blocked, T.AddMinutes(3), ArtifactsStage.Watch, storeWait: TimeSpan.FromSeconds(40)));
        Assert.Null(blocked.Since);
        // genau 2 min: noch nicht verfallen
        var edge = Pending(T);
        Assert.Equal(T + StatsRefreshRequest.MaxAge, Next(edge, T + StatsRefreshRequest.MaxAge).Run);
    }

    [Fact]
    public void Next_Sperre_nach_Fehlern_wartet_ohne_Stand_und_behaelt_die_Bitte()
    {
        var pending = Pending(T);
        Assert.Equal(Wait(TimeSpan.FromSeconds(40)), Next(pending, T.AddSeconds(1), storeWait: TimeSpan.FromSeconds(40)));
        Assert.Equal(T, pending.Since);
        Assert.Null(pending.LastStart);
        Assert.Equal(0, _standReads);
        Assert.Equal(0, _firstChecks);
    }

    [Fact]
    public void Next_Stand_nicht_erlaubt_ohne_Wirkung_mit_Grund_und_ohne_Merker()
    {
        var cases = new (StatsStand? Stand, bool NoStand, string Reason)[]
        {
            (null, true, StatsLog.RefreshUnreadable),
            (Complete with { Schema = StatsStore.SchemaVersion - 1 }, false, StatsLog.RefreshOtherSchema),
            (Complete with { Complete = false }, false, StatsLog.RefreshNotComplete),
        };
        foreach (var (stand, noStand, reason) in cases)
        {
            var pending = Pending(T);
            Assert.Equal(new StatsRefreshDecision(null, reason, null), Next(pending, T.AddSeconds(1), stand: stand, noStand: noStand));
            Assert.Null(pending.Since);   // Merker weg
            Assert.Null(pending.LastStart);
        }
        Assert.Equal(3, _standReads);
        Assert.Equal(0, _firstChecks);   // erst der Stand, dann das erste Zählen
    }

    [Fact]
    public void Next_waehrend_des_ersten_Zaehlens_ohne_Wirkung()   // nie das erste Zählen, nie stats.db anlegen
    {
        var pending = Pending(T);
        Assert.Equal(new StatsRefreshDecision(null, StatsLog.RefreshNotComplete, null), Next(pending, T.AddSeconds(1), countingFirst: true));
        Assert.Null(pending.Since);
        Assert.Null(pending.LastStart);
        Assert.Equal(1, _standReads);
        Assert.Equal(1, _firstChecks);
        // auch dann, wenn der Abstand noch läuft: ohne Wirkung geht vor Warten
        var throttled = Pending(T);
        Assert.NotNull(Next(throttled, T).Run);
        Assert.Equal(new StatsRefreshDecision(null, StatsLog.RefreshNotComplete, null), Next(throttled, T.AddSeconds(5), countingFirst: true));
        Assert.Null(throttled.Since);
    }

    [Fact]
    public void Next_hoechstens_alle_30_s_ab_dem_Beginn_des_letzten_Bitte_Durchgangs()   // Drossel
    {
        var pending = Pending(T);
        Assert.Equal(T, Next(pending, T).Run);
        pending.PassFinished(T, onRequest: true);
        Assert.Null(pending.Since);
        pending.Take([T.AddSeconds(5)]);
        Assert.Equal(Wait(TimeSpan.FromSeconds(20)), Next(pending, T.AddSeconds(10)));
        Assert.Equal(T.AddSeconds(5), pending.Since);   // die Bitte bleibt gemerkt
        Assert.Equal(T, pending.LastStart);
        Assert.Equal(Wait(TimeSpan.FromSeconds(1)), Next(pending, T.AddSeconds(29), ArtifactsStage.Watch));
        Assert.Equal(T.AddSeconds(30), Next(pending, T.AddSeconds(30)).Run);
        Assert.Equal(T.AddSeconds(30), pending.LastStart);
        // gescheitert oder übersprungen (kein PassFinished): der Abstand gilt trotzdem ab dem Beginn
        Assert.Equal(Wait(StatsRefreshRule.MinGap), Next(pending, T.AddSeconds(30)));
        Assert.Equal(T.AddSeconds(5), pending.Since);
    }

    [Fact]
    public void PassFinished_erledigt_nur_einen_Durchgang_der_nicht_vor_der_Bitte_begann()
    {
        // regulär fortgesetzt: der erste Lauf begann vor der Bitte → nicht erledigt (der Stand sagt den Beginn des ersten Laufs)
        var pending = Pending(T);
        pending.PassFinished(T.AddSeconds(-30), onRequest: false);
        Assert.Equal(T, pending.Since);
        pending.PassFinished(T, onRequest: false);   // begann mit der Bitte
        Assert.Null(pending.Since);
        var later = Pending(T);
        later.PassFinished(T.AddSeconds(1), onRequest: false);
        Assert.Null(later.Since);
        // Bitte-Durchgang: begann nach dem Holen jeder gemerkten Bitte – erledigt sie auch bei zurückgesprungener Uhr (sonst liefe
        // minimiert alle 30 s ein neuer)
        var request = Pending(T);
        request.PassFinished(T.AddSeconds(-1), onRequest: true);
        Assert.Null(request.Since);
        // ohne Bitte: nichts; der Abstand bleibt
        var none = new StatsRefreshPending();
        none.PassFinished(T, onRequest: false);
        Assert.Null(none.Since);
        Assert.Null(none.LastStart);
    }

    [Fact]
    public void Drop_nimmt_nur_die_Bitte()
    {
        var pending = Pending(T);
        Assert.NotNull(Next(pending, T).Run);
        pending.Drop();
        Assert.Null(pending.Since);
        Assert.Equal(T, pending.LastStart);
    }

    [Fact]
    public void Argumente()
    {
        var pending = new StatsRefreshPending();
        Assert.Throws<ArgumentNullException>(() => pending.Take(null!));
        Assert.Throws<ArgumentNullException>(() => pending.Next(ArtifactsStage.Off, T, null, null!, () => false));
        Assert.Throws<ArgumentNullException>(() => pending.Next(ArtifactsStage.Off, T, null, () => Complete, null!));
    }
}
