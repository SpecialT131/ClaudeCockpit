// StatsSweepPassTests.cs – Tests des Durchgangs der Statistik über mehrere Läufe
// Zweck: StatsSweepPass merkt die fertigen Projekte eines abgebrochenen Laufs und den zuletzt gezeigten Anteil; der nächste Lauf
//        liest nur die offenen Projekte und zählt bei k von m weiter. Reine Regeln (Order,
//        Map, Interrupted, Reset) und das Zusammenspiel mit StatsSweep.Run an künstlichen Protokollen. Seit „Statistik für Claude“
//        dazu StartRun/StartedAt: der Beginn des Durchgangs ist der Beginn seines ersten Laufs.
// Stand: 2026-12-02
using System.Text;
using ClaudeCockpit.Core.Artifacts;
using ClaudeCockpit.Core.Stats;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ClaudeCockpit.Core.Tests;

public sealed class StatsSweepPassTests : IDisposable
{
    private const string Alpha = "C--Alpha";
    private const string Beta = "C--Beta";
    private const string Gamma = "C--Gamma";
    private static readonly UTF8Encoding Utf8 = new(false);

    private readonly TempDir _tmp = new();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _tmp.Dispose();
    }

    private string Projects => _tmp.Combine("claude", "projects");

    private void Write(string project, string session, string id)
    {
        var path = Path.Combine(Projects, project, session + ".jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var line = StatsLines.Assistant(id, "claude-opus-5-5", StatsLines.Usage(10, 1, 0), uuid: "u-" + id, ts: "2026-11-24T09:00:00.000Z");
        File.WriteAllText(path, line + "\n", Utf8);
    }

    [Fact]
    public void Ohne_Rest_Folge_wie_StatsSweep_und_Fortschritt_unveraendert()
    {
        var pass = new StatsSweepPass();
        Assert.False(pass.HasRest);
        Assert.Equal(0, pass.DoneBefore);
        Assert.Equal(StatsSweep.Order([Gamma], [Alpha, Gamma, "ungültig/name", Beta]), pass.Order([Gamma], [Alpha, Gamma, "ungültig/name", Beta]));
        var p = new CatalogSweepProgress(1, 3, 33, 5, 100);
        Assert.Same(p, pass.Map(p));
    }

    [Fact]
    public void Nach_Unterbrechung_ohne_die_fertigen_und_Fortschritt_verschoben()
    {
        var pass = new StatsSweepPass();
        pass.Interrupted([Alpha, "c--beta"], 40);   // Groß/Klein egal
        Assert.True(pass.HasRest);
        Assert.Equal(2, pass.DoneBefore);
        Assert.Equal(40, pass.LastPercent);
        Assert.Equal([Gamma], pass.Order([], [Alpha, Beta, Gamma]));
        Assert.Equal([Gamma], pass.Order([Beta], [Alpha, Gamma]));

        // Done und Total um die fertigen verschoben, NewRefs und BytesDone die des Laufs, nie unter dem zuletzt gezeigten Anteil
        Assert.Equal(new CatalogSweepProgress(2, 5, 40, 5, 100), pass.Map(new CatalogSweepProgress(0, 3, 0, 5, 100)));
        Assert.Equal(new CatalogSweepProgress(3, 5, 70, 7, 200), pass.Map(new CatalogSweepProgress(1, 3, 50, 7, 200)));
        // abgebrochen nach dem letzten Projekt, ehe die Folge leer war: höchstens 99; 100 nur nach einer leeren Folge
        Assert.Equal(99, pass.Map(new CatalogSweepProgress(3, 3, 99, 0, 0)).Percent);
        Assert.Equal(new CatalogSweepProgress(5, 5, 100, 0, 0), pass.Map(new CatalogSweepProgress(3, 3, 100, 0, 0)));

        // eine weitere Unterbrechung: die Liste wächst ohne Doppel, der Anteil sinkt nie und bleibt unter 100
        pass.Interrupted([Gamma, Alpha], 20);
        Assert.Equal(3, pass.DoneBefore);
        Assert.Equal(40, pass.LastPercent);
        pass.Interrupted([], 120);
        Assert.Equal(99, pass.LastPercent);
        Assert.Empty(pass.Order([], [Alpha, Beta, Gamma]));

        pass.Reset();
        Assert.False(pass.HasRest);
        Assert.Equal(0, pass.LastPercent);
        Assert.Equal([Alpha, Beta, Gamma], pass.Order([], [Alpha, Beta, Gamma]));
    }

    [Fact]
    public void Nur_ein_Anteil_ohne_fertige_Projekte_ist_auch_ein_Rest()
    {
        var pass = new StatsSweepPass();
        pass.Interrupted([], 12);   // abgebrochen mitten im ersten Projekt
        Assert.True(pass.HasRest);
        Assert.Equal(0, pass.DoneBefore);
        Assert.Equal(new CatalogSweepProgress(0, 3, 12, 0, 0), pass.Map(new CatalogSweepProgress(0, 3, 0, 0, 0)));
    }

    [Fact]
    public void Fortsetzen_mit_StatsSweep_liest_nur_den_Rest_und_zaehlt_weiter()
    {
        Write(Alpha, "sA", "mA");
        Write(Beta, "sB", "mB");
        Write(Gamma, "sC", "mC");
        using var store = StatsStore.Open(StatsPaths.ForTesting(_tmp.Combine("stats")), out _, out _);
        var pass = new StatsSweepPass();
        IReadOnlyList<string> Order() => pass.Order([], [Alpha, Beta, Gamma]);

        // Lauf 1: nach dem ersten Projekt abgebrochen
        var first = new List<CatalogSweepProgress>();
        var done = new List<string>();
        using (var cts = new CancellationTokenSource())
        {
            var r = StatsSweep.Run(store, Projects, Order, [], p =>
            {
                first.Add(pass.Map(p));
                if (p.Done == 1) cts.Cancel();
            }, null, (_, _) => true, cts.Token, done.Add);
            Assert.True(r.Cancelled);
            Assert.Equal(1, r.Projects);
        }
        Assert.Equal([Alpha], done);
        pass.Interrupted(done, first[^1].Percent);
        Assert.Equal(33, pass.LastPercent);

        // Lauf 2: nur Beta und Gamma, Fortschritt ab 1 von 3, am Ende 3 von 3 mit 100
        var second = new List<CatalogSweepProgress>();
        var read = new List<string>();
        var r2 = StatsSweep.Run(store, Projects, Order, [], p => second.Add(pass.Map(p)), null, (_, _) => true, default, read.Add);
        Assert.False(r2.Cancelled);
        Assert.Equal([Beta, Gamma], read);
        Assert.Equal((1, 3, 33), (second[0].Done, second[0].Total, second[0].Percent));
        Assert.Equal((3, 3, 100), (second[^1].Done, second[^1].Total, second[^1].Percent));
        for (var i = 1; i < second.Count; i++) Assert.True(second[i].Percent >= second[i - 1].Percent, "Anteil monoton");
        Assert.Equal(3, store.Overview(new DateOnly(2026, 1, 1)).Sessions.Count);
    }

    [Fact]
    public void Beginn_des_Durchgangs_ist_der_Beginn_seines_ersten_Laufs()
    {
        var t = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var pass = new StatsSweepPass();
        Assert.Null(pass.StartedAt);
        Assert.Equal(t, pass.StartRun(t));
        pass.Interrupted([Alpha], 40);
        Assert.Equal(t, pass.StartRun(t.AddHours(3)));
        Assert.Equal(t, pass.StartedAt);
        pass.Interrupted([Beta], 70);
        Assert.Equal(t, pass.StartRun(t.AddHours(4)));       // auch nach mehreren Läufen
        pass.Reset();                                        // fertig (oder neue Datei)
        Assert.Null(pass.StartedAt);
        Assert.Equal(t.AddHours(5), pass.StartRun(t.AddHours(5)));
        // Abbruch ohne fertiges Projekt und ohne gezeigten Anteil: kein Rest, der nächste Lauf liest alles und beginnt neu
        var empty = new StatsSweepPass();
        empty.StartRun(t);
        empty.Interrupted([], 0);
        Assert.Equal(t.AddMinutes(1), empty.StartRun(t.AddMinutes(1)));
        // nur ein gezeigter Anteil ist auch ein Rest („Zählen fortgesetzt“): der Beginn bleibt (vorsichtig, nie zu neu)
        var percent = new StatsSweepPass();
        percent.StartRun(t);
        percent.Interrupted([], 12);
        Assert.Equal(t, percent.StartRun(t.AddMinutes(1)));
        // fortgesetzt ohne bekannten Beginn (Interrupted ohne StartRun): dieser Lauf
        var unknown = new StatsSweepPass();
        unknown.Interrupted([Alpha], 10);
        Assert.Equal(t, unknown.StartRun(t));
    }

    [Fact]
    public void Argumente()
    {
        var pass = new StatsSweepPass();
        Assert.Throws<ArgumentNullException>(() => pass.Order(null!, []));
        Assert.Throws<ArgumentNullException>(() => pass.Order([], null!));
        Assert.Throws<ArgumentNullException>(() => pass.Map(null!));
        Assert.Throws<ArgumentNullException>(() => pass.Interrupted(null!, 0));
    }
}
