// AutoTaskRunsTests.cs – Zählung der laufenden Läufe (AutoTaskRuns.CountRunning)
// Zweck: keine Läufe, ein lebender, ein toter, ohne Pid oder Startzeit, mit Ende (zählt nie).
//        Die Zählung folgt AutoTaskRunPolicy.Orphan (Übernahme beim Ausführer).
// Stand: 2026-12-17
using ClaudeCockpit.Core.AutoTasks;

namespace ClaudeCockpit.Core.Tests;

public sealed class AutoTaskRunsTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    private static AutoTaskRunRecord Run(int? pid, long? ticks, DateTimeOffset? ended = null) =>
        new("0000000a", "20261217-100000", At, CatchUp: false, Manual: false, Started: At, Ended: ended,
            State: ended is null ? AutoTaskRunState.Running : AutoTaskRunState.Done, ExitCode: null, Pid: pid,
            ProcessCreatedUtcTicks: ticks, Detail: null);

    [Fact]
    public void Ohne_Laeufe_null() => Assert.Equal(0, AutoTaskRuns.CountRunning([], (_, _) => true));

    [Fact]
    public void Ein_lebender_Lauf_zaehlt()
    {
        var asked = new List<(int, long)>();
        var n = AutoTaskRuns.CountRunning([Run(4711, 123)], (pid, ticks) => { asked.Add((pid, ticks)); return true; });
        Assert.Equal(1, n);
        Assert.Equal([(4711, 123L)], asked);   // Pid und Startzeit aus run.json
    }

    [Fact]
    public void Ein_toter_Lauf_zaehlt_nicht() => Assert.Equal(0, AutoTaskRuns.CountRunning([Run(4711, 123)], (_, _) => false));

    [Fact]
    public void Lebender_und_toter_Lauf_zusammen()
    {
        var n = AutoTaskRuns.CountRunning([Run(1, 10), Run(2, 20), Run(3, 30)], (pid, _) => pid != 2);
        Assert.Equal(2, n);
    }

    [Fact]
    public void Ohne_Pid_oder_Startzeit_zaehlt_nicht()
    {
        Assert.Equal(0, AutoTaskRuns.CountRunning([Run(null, 5), Run(4711, null), Run(0, 5)], (_, _) => true));
    }

    [Fact]
    public void Beendeter_Lauf_zaehlt_nie_und_wirft_nicht() =>
        Assert.Equal(0, AutoTaskRuns.CountRunning([Run(4711, 123, ended: At)], (_, _) => true));
}
